#!/usr/bin/env python3
"""Tests of Scripts/release-webgl.sh and Scripts/check_repo.py. They need git and bash, not Unity.

Run from anywhere:  python3 -I Scripts/test_scripts.py

Each test copies the scripts to a new git repository in a temporary folder. Its "origin" is a folder too and its Unity is a
small script, so a test cannot build or publish the site. The tools that ask macOS about power and sleep are small scripts
too: the tests run on Linux and on battery, and no test waits for a real sleep.
"""
import hashlib
import os
import shutil
import signal
import subprocess
import sys
import tempfile
import unittest

SCRIPTS = os.path.dirname(os.path.abspath(__file__))

FAKE_UNITY = """#!/bin/bash
# Writes the results that the release script reads. Leaves a file in Assets when LEAVE_FILE is set, as an interrupted test does.
# The tests add a line to CHANGE_FILE. The call that has the word COMMIT_IN also makes a commit, as a person can do.
# The Mac "sleeps" for SLEEP_SECONDS in each call that has the word SLEEP_IN. MAKE_SITE makes the files of a build.
# INTERRUPT stops the release as Ctrl-C does: the signal goes to the release script and to Unity.
case " $* " in
  *" ${SLEEP_IN:-nothing} "*) echo $(( $(cat "$FAKE_SLEPT") + SLEEP_SECONDS )) > "$FAKE_SLEPT" ;;
esac
case " $* " in
  *" ${COMMIT_IN:-nothing} "*) git commit -q --allow-empty -m other ;;
esac
[ -z "${INTERRUPT:-}" ] || { kill -INT "$PPID"; kill -INT $$; }
while [ $# -gt 0 ]; do
  if [ "$1" = -testResults ]; then
    echo '<test-run id="2" total="1" passed="1" failed="0" skipped="0">' > "$2"
    [ -z "${LEAVE_FILE:-}" ] || touch "$LEAVE_FILE"
    [ -z "${CHANGE_FILE:-}" ] || echo >> "$CHANGE_FILE"
  fi
  if [ "$1" = -yafeOut ] && [ -n "${MAKE_SITE:-}" ]; then
    mkdir -p "$2/webgl/Build"
    touch "$2/webgl/index.html" "$2/webgl/Build/webgl.wasm"
  fi
  shift
done
"""

FAKE_TOOLS = {
    "pmset": """#!/bin/bash
echo "Now drawing from '${FAKE_POWER:-AC Power}'"
""",
    # Writes the process that started it and its arguments.
    "caffeinate": """#!/bin/bash
echo "$PPID $*" >> "$CAFFEINATED"
""",
    # Only the question about the clocks gets the answer of the test.
    "python3": f"""#!/bin/bash
case "$*" in
  *CLOCK_UPTIME_RAW*) cat "$FAKE_SLEPT" ;;
  *) exec "{sys.executable}" "$@" ;;
esac
""",
}


class Repo(unittest.TestCase):

    def setUp(self):
        self.tmp = os.path.realpath(tempfile.mkdtemp(prefix="yafe-scripts-"))
        self.addCleanup(shutil.rmtree, self.tmp)
        self.repo = os.path.join(self.tmp, "repo")
        self.env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        self.env.update(GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM="1",
                        GIT_AUTHOR_NAME="Test", GIT_AUTHOR_EMAIL="test@example.invalid",
                        GIT_COMMITTER_NAME="Test", GIT_COMMITTER_EMAIL="test@example.invalid")
        os.mkdir(self.repo)
        self.git("init", "-q")
        self.git("symbolic-ref", "HEAD", "refs/heads/master")
        for name in ("release-webgl.sh", "check_repo.py"):
            with open(os.path.join(SCRIPTS, name), "rb") as handle:
                self.write("Scripts/" + name, handle.read())
        self.write("ProjectSettings/ProjectVersion.txt", b"m_EditorVersion: 0.0.0f0\n")
        self.write("Packages/manifest.json", b"{}\n")
        self.write(".gitignore", b"*.user\n")
        self.asset("Assets/code.cs", b"class A { }\n")

    def git(self, *args):
        subprocess.run(["git", *args], cwd=self.repo, env=self.env, check=True, capture_output=True)

    def write(self, path, data):
        path = os.path.join(self.repo, path)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as handle:
            handle.write(data)

    def asset(self, path, data):
        """A file of Assets with its .meta, and the .meta of its folders."""
        self.write(path, data)
        while path != "Assets":
            guid = hashlib.md5(path.encode()).hexdigest()
            self.write(path + ".meta", f"fileFormatVersion: 2\nguid: {guid}\n".encode())
            path = os.path.dirname(path)

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "test")


class ReleaseTests(Repo):

    def setUp(self):
        super().setUp()
        self.write("THIRD_PARTY.md", b"")
        self.commit()
        origin = os.path.join(self.tmp, "origin.git")
        subprocess.run(["git", "init", "-q", "--bare", origin], env=self.env, check=True, capture_output=True)
        self.git("remote", "add", "origin", origin)
        self.git("push", "-q", "origin", "HEAD:refs/heads/master", "HEAD:refs/heads/gh-pages")
        tools = os.path.join(self.tmp, "tools")
        os.mkdir(tools)
        for name, script in {"unity": FAKE_UNITY, **FAKE_TOOLS}.items():
            with open(os.path.join(tools, name), "w") as handle:
                handle.write(script)
            os.chmod(os.path.join(tools, name), 0o755)
        self.caffeinated = os.path.join(self.tmp, "caffeinated")
        slept = os.path.join(self.tmp, "slept")
        with open(slept, "w") as handle:
            handle.write("5586\n")   # the Mac also slept before the release
        self.env.update(UNITY=os.path.join(tools, "unity"), YAFE_OUT=os.path.join(self.tmp, "out"),
                        PAGES_URL="http://127.0.0.1:9/", PATH=tools + os.pathsep + self.env["PATH"],
                        CAFFEINATED=self.caffeinated, FAKE_SLEPT=slept)

    def release(self, *args, passes=False, signalled=None, **env):
        # Without a site no run can get to the deploy, and a run that has a site must not deploy.
        self.assertTrue("MAKE_SITE" not in env or "--no-deploy" in args or "COMMIT_IN" in env)
        result = subprocess.run(["bash", "Scripts/release-webgl.sh", *args], cwd=self.repo, env={**self.env, **env},
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=60,
                                # A shell that starts these tests in the background makes them ignore Ctrl-C.
                                preexec_fn=lambda: signal.signal(signal.SIGINT, signal.SIG_DFL))
        self.assertNotIn("5/5 Deploy to gh-pages", result.stdout)
        self.assertEqual(passes, result.returncode == 0, result.stdout)
        if signalled:
            self.assertEqual(-signalled, result.returncode, "the signal ended the script, not a failed step")
        return result.stdout

    def assertStopped(self, output, path):
        self.assertIn("untracked files that Unity would build", output)
        self.assertIn(path, output)

    def test_an_untracked_file_in_a_folder_of_unity_stops_the_deploy(self):
        for path in ("Assets/nuevo.cs", "Packages/extra/package.json", "ProjectSettings/New.asset", "Assets/hidden.user"):
            with self.subTest(path):
                self.write(path, b"x")
                output = self.release()
                self.assertStopped(output, path)
                self.assertNotIn("1/5", output, "it stops before the first step")
                os.remove(os.path.join(self.repo, path))

    def test_a_file_that_the_tests_leave_stops_the_deploy(self):
        output = self.release(LEAVE_FILE="Assets/InitTestScene.unity")
        self.assertIn("PlayMode: total=1", output)
        self.assertStopped(output, "Assets/InitTestScene.unity")

    def test_a_file_of_the_commit_that_the_tests_change_stops_the_deploy(self):
        output = self.release(CHANGE_FILE="Assets/code.cs")
        self.assertIn("PlayMode: total=1", output)
        self.assertIn("files changed after the start", output)
        self.assertIn(" M Assets/code.cs", output)

    def test_another_commit_during_the_release_stops_the_deploy(self):
        for word, site in (("PlayMode", {}), ("WebGL", {"MAKE_SITE": "1"})):
            with self.subTest(word):
                output = self.release(COMMIT_IN=word, **site)
                self.assertIn("the folder is now on another commit", output)
                self.git("reset", "-q", "--hard", "origin/master")

    def test_a_build_without_deploy_can_have_changes(self):
        output = self.release("--no-deploy", passes=True, MAKE_SITE="1", CHANGE_FILE="Assets/code.cs", COMMIT_IN="PlayMode")
        self.assertIn("RESULT PASS (no deploy)", output)

    def test_other_untracked_files_do_not_stop_it(self):
        for path in ("notes.txt", "Assets/.DS_Store", "Assets/Backup~/old.cs", "Assets/copy.tmp", "Assets/\u00f1.tmp"):
            self.write(path, b"x")
        output = self.release()
        self.assertNotIn("untracked files", output)
        self.assertIn("the build has no index.html", output, "it gets to the build")

    def test_a_build_without_deploy_can_have_untracked_files(self):
        self.write("Assets/nuevo.cs", b"x")
        output = self.release("--no-deploy", "--skip-tests")
        self.assertNotIn("untracked files", output)
        self.assertIn("the build has no index.html", output, "it gets to the build")

    def test_on_battery_it_stops_before_the_first_step(self):
        output = self.release("--no-deploy", FAKE_POWER="Battery Power")
        self.assertIn("the Mac is not on AC power", output)
        self.assertIn("--allow-battery", output)
        self.assertNotIn("1/5", output)
        self.assertFalse(os.path.exists(self.caffeinated))

    def test_the_option_allows_battery(self):
        output = self.release("--no-deploy", "--skip-tests", "--allow-battery", passes=True, FAKE_POWER="Battery Power", MAKE_SITE="1")
        self.assertIn("RESULT PASS", output)

    def test_it_keeps_the_mac_awake_only_while_it_runs(self):
        self.release("--no-deploy", "--skip-tests", passes=True, MAKE_SITE="1")
        with open(self.caffeinated) as handle:
            calls = handle.read().splitlines()
        self.assertEqual(1, len(calls), calls)
        parent, arguments = calls[0].split(" ", 1)
        self.assertEqual(f"-is -w {parent}", arguments, "caffeinate ends when the release script ends")

    def test_a_release_that_passes_reports_the_sleep_of_each_step(self):
        output = self.release("--no-deploy", passes=True, MAKE_SITE="1", SLEEP_IN="-batchmode", SLEEP_SECONDS="1830")
        report = output[output.index("RESULT PASS"):]
        self.assertIn("the Mac slept", report, "it is at the end")
        self.assertIn("2/5 EditMode and PlayMode tests: 61 min 0 s", report)
        self.assertIn("3/5 Missing-script check: 30 min 30 s", report)
        self.assertIn("4/5 WebGL build: 30 min 30 s", report)
        self.assertNotIn("1/5", report)

    def test_a_release_that_fails_reports_the_sleep_too(self):
        output = self.release("--no-deploy", "--skip-tests", SLEEP_IN="WebGL", SLEEP_SECONDS="3660")
        self.assertIn("4/5 WebGL build: 61 min 0 s", output[output.index("the build has no index.html"):])

    def test_a_release_that_a_person_stops_does_not_pass(self):
        output = self.release("--no-deploy", "--skip-tests", signalled=signal.SIGINT, INTERRUPT="1", SLEEP_IN="-batchmode",
                              SLEEP_SECONDS="60")
        self.assertNotIn("4/5", output)
        self.assertIn("3/5 Missing-script check: 1 min 0 s", output)

    def test_without_sleep_there_is_no_report(self):
        output = self.release("--no-deploy", passes=True, MAKE_SITE="1")
        self.assertNotIn("the Mac slept", output)


class ThirdPartyTests(Repo):

    LIBRARY = b"MZ\x90\0 a library"
    PATH = "Assets/Plugins/Some Library.dll"

    def row(self, path, data):
        return f"| `{path}` | A | 1 | Not verified | No | `{hashlib.sha256(data).hexdigest()}` |\n".encode()

    def check(self):
        self.git("add", "-A")
        result = subprocess.run(["python3", "-I", "Scripts/check_repo.py"], cwd=self.repo, env=self.env, capture_output=True,
                                text=True, timeout=60)
        return result.returncode, result.stdout + result.stderr

    def test_a_listed_binary_passes(self):
        self.asset(self.PATH, self.LIBRARY)
        self.write("THIRD_PARTY.md", self.row(self.PATH, self.LIBRARY))
        code, output = self.check()
        self.assertEqual(0, code, output)
        self.assertIn("1 third-party binaries match", output)

    def test_a_changed_binary_fails(self):
        self.asset(self.PATH, self.LIBRARY + b" with a change")
        self.write("THIRD_PARTY.md", self.row(self.PATH, self.LIBRARY))
        code, output = self.check()
        self.assertEqual(1, code, output)
        self.assertIn("not the one in THIRD_PARTY.md", output)

    def test_a_new_binary_fails_also_without_an_extension(self):
        self.write("THIRD_PARTY.md", b"")
        self.asset("Assets/Plugins/A.bundle/Contents/MacOS/A", b"\xcf\xfa\xed\xfe\x07\0\0\x01")
        code, output = self.check()
        self.assertEqual(1, code, output)
        self.assertIn("Contents/MacOS/A: not in THIRD_PARTY.md", output)

    def test_a_row_without_its_file_fails(self):
        self.write("THIRD_PARTY.md", self.row(self.PATH, self.LIBRARY))
        code, output = self.check()
        self.assertEqual(1, code, output)
        self.assertIn("but not a tracked binary", output)


if __name__ == "__main__":
    unittest.main()
