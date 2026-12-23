#!/usr/bin/env python3
"""Tests of Scripts/release-webgl.sh and Scripts/check_repo.py. They need git and bash, not Unity.

Run from anywhere:  python3 -I Scripts/test_scripts.py

Each test copies the scripts to a new git repository in a temporary folder. Its "origin" is a folder too and its Unity is a
small script, so a test cannot build or publish the site.
"""
import hashlib
import os
import shutil
import subprocess
import tempfile
import unittest

SCRIPTS = os.path.dirname(os.path.abspath(__file__))

FAKE_UNITY = """#!/bin/bash
# Writes the results that the release script reads. Leaves a file in Assets when LEAVE_FILE is set, as an interrupted test does.
while [ $# -gt 0 ]; do
  if [ "$1" = -testResults ]; then
    echo '<test-run id="2" total="1" passed="1" failed="0" skipped="0">' > "$2"
    [ -z "${LEAVE_FILE:-}" ] || touch "$LEAVE_FILE"
  fi
  shift
done
"""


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
        unity = os.path.join(self.tmp, "unity")
        with open(unity, "w") as handle:
            handle.write(FAKE_UNITY)
        os.chmod(unity, 0o755)
        self.env.update(UNITY=unity, YAFE_OUT=os.path.join(self.tmp, "out"), PAGES_URL="http://127.0.0.1:9/")

    def release(self, *args, **env):
        result = subprocess.run(["bash", "Scripts/release-webgl.sh", *args], cwd=self.repo, env={**self.env, **env},
                                capture_output=True, text=True, timeout=60)
        # The Unity of the test makes no site: no run can get to the deploy.
        self.assertNotIn("5/5 Deploy to gh-pages", result.stdout)
        self.assertNotEqual(0, result.returncode)
        return result.stdout + result.stderr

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
