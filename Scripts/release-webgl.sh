#!/usr/bin/env bash
# Local release of the YAFE WebGL build to GitHub Pages.
#
# A Unity Personal license only works on the machine that activated it, so the
# Unity steps run here and not in GitHub Actions.
#
# Steps:
#   1. Repository checks (Scripts/check_repo.py).
#   2. EditMode and PlayMode tests, with graphics.
#   3. Missing-script check on the build scenes.
#   4. WebGL build (YAFE.Build.YAFEBuild.BuildWebGL).
#   5. Commit the build to the gh-pages branch and push it (GitHub Pages serves it).
#
# Usage:
#   Scripts/release-webgl.sh               all steps; needs a clean tree on master, also without untracked files
#                                          in Assets, Packages and ProjectSettings
#   Scripts/release-webgl.sh --no-deploy   steps 1-4 only, any branch, dirty tree allowed
#   Scripts/release-webgl.sh --skip-tests  skip step 2 (use only for a re-deploy)
#   Scripts/release-webgl.sh --allow-battery  start also when the Mac is not on AC power
#
# caffeinate stops the idle sleep of the Mac while the script runs. A closed lid or a person can still make it sleep:
# then the end of the output says in which steps it slept, and for how long.
#
# Environment:
#   UNITY      Unity editor binary (default: Unity Hub path for ProjectSettings/ProjectVersion.txt)
#   YAFE_OUT   output folder for logs, test results and the build (default: ~/yafe-release)
#   PAGES_URL  site to check after the deploy (default: https://www.0xadriatorralba.me/YAFE/)
#
# Close the project in the Unity editor first; batch mode cannot open a project that is open.
set -euo pipefail

DEPLOY=1
TESTS=1
BATTERY=0
for arg in "$@"; do
  case "$arg" in
    --no-deploy) DEPLOY=0 ;;
    --skip-tests) TESTS=0 ;;
    --allow-battery) BATTERY=1 ;;
    -h|--help) sed -n '2,29p' "$0"; exit 0 ;;
    *) echo "Unknown argument: $arg" >&2; exit 2 ;;
  esac
done

PROJECT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$PROJECT"
VERSION="$(sed -n 's/^m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/$VERSION/Unity.app/Contents/MacOS/Unity}"
COMMIT="$(git rev-parse HEAD)"
SHA="$(git rev-parse --short HEAD)"
OUT="${YAFE_OUT:-$HOME/yafe-release}/$SHA-$(date +%Y%m%d-%H%M%S)"
PAGES_URL="${PAGES_URL:-https://www.0xadriatorralba.me/YAFE/}"
mkdir -p "$OUT"

die() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }

# Seconds that the Mac has slept since it started. The first clock counts the time asleep and the second one does not.
slept_seconds() {
  python3 -I -c 'from time import *; print(int(clock_gettime(CLOCK_MONOTONIC_RAW) - clock_gettime(CLOCK_UPTIME_RAW)))'
}

STEP=""        # the step that runs now
SLEPT=0        # slept_seconds at its start
SLEEPS=""      # one line for each step in which the Mac slept
end_step() {
  local now seconds
  now="$(slept_seconds)"
  seconds=$((now - SLEPT))
  SLEPT="$now"
  # One second can be the rounding of the two clocks.
  if [ -n "$STEP" ] && [ "$seconds" -gt 1 ]; then
    SLEEPS="$SLEEPS  $STEP: $((seconds / 60)) min $((seconds % 60)) s"$'\n'
  fi
}
step() { end_step; STEP="$*"; printf '\n== %s\n' "$*"; }

PAGES=""       # the gh-pages worktree of step 5
finish() {
  set +e       # without "exit" here, the script keeps its exit code, also after Ctrl-C
  if [ -n "$PAGES" ]; then
    git worktree remove --force "$PAGES" >/dev/null 2>&1
    rm -rf "$PAGES"
  fi
  if [ -n "$STEP" ]; then end_step; fi
  if [ -n "$SLEEPS" ]; then
    printf '\nWARNING: the Mac slept during this release. The time of these steps is not the time of the work:\n%s' "$SLEEPS"
  fi
}
trap finish EXIT

# Unity builds the files that are in these folders, also the ones that git does not track or that .gitignore hides. With
# such a file the site is not the commit that version.txt names. Unity itself skips names that start with ".", end with
# "~" or end with ".tmp".
no_untracked_inputs() {
  local files
  files="$(git -c core.quotePath=false ls-files --others -- Assets Packages ProjectSettings)"
  files="$(grep -vE '(^|/)(\.[^/]*|[^/]*~)(/|$)|\.tmp$' <<<"$files" || true)"
  [ -z "$files" ] || die "untracked files that Unity would build; commit them or move them away:
$files"
}

# Unity can also write to files of the commit, for example when it saves an old asset in its new format.
no_changes() {
  local files
  files="$(git status --porcelain --untracked-files=no)"
  [ -z "$files" ] || die "$1:
$files"
}

# A pull or a commit of a person during the release.
same_commit() { [ "$(git rev-parse HEAD)" = "$COMMIT" ] || die "the release started on $SHA, and the folder is now on another commit"; }

if [ "$BATTERY" = 0 ]; then
  POWER="$(pmset -g batt)"
  [[ "$POWER" == *"'AC Power'"* ]] || die "the Mac is not on AC power (${POWER%%$'\n'*}), so it can sleep during the release; connect it, or use --allow-battery"
fi
[ -x "$UNITY" ] || die "Unity $VERSION not found at $UNITY (set UNITY=...)"
if pgrep -f "Unity.app/Contents/MacOS/Unity.*-[pP]roject[pP]ath[ =]*$PROJECT" >/dev/null 2>&1; then
  die "the project is open in Unity; close the editor first"
fi

if [ "$DEPLOY" = 1 ]; then
  BRANCH="$(git rev-parse --abbrev-ref HEAD)"
  [ "$BRANCH" = master ] || die "deploy only from master (current: $BRANCH); use --no-deploy for a test build"
  no_changes "the working tree has changes; commit them first"
  no_untracked_inputs
  git fetch -q origin master gh-pages
  [ "$COMMIT" = "$(git rev-parse origin/master)" ] || die "master is not the same as origin/master; push or pull first"
fi

caffeinate -is -w $$ &   # it ends when this script ends, also after a kill
echo "YAFE release $SHA  Unity $VERSION  output $OUT"

step "1/5 Repository checks"
python3 -I Scripts/check_repo.py

run_tests() {
  local platform="$1" xml="$OUT/$1-results.xml" code=0
  "$UNITY" -batchmode -projectPath "$PROJECT" -runTests -testPlatform "$platform" \
    -testResults "$xml" -logFile "$OUT/$platform.log" || code=$?
  [ -f "$xml" ] || die "$platform: no results file (exit $code); see $OUT/$platform.log"
  local summary
  summary="$(grep -m1 -o '<test-run [^>]*>' "$xml")"
  local total passed failed skipped
  total="$(sed -n 's/.* total="\([0-9]*\)".*/\1/p' <<<"$summary")"
  passed="$(sed -n 's/.* passed="\([0-9]*\)".*/\1/p' <<<"$summary")"
  failed="$(sed -n 's/.* failed="\([0-9]*\)".*/\1/p' <<<"$summary")"
  skipped="$(sed -n 's/.* skipped="\([0-9]*\)".*/\1/p' <<<"$summary")"
  echo "$platform: total=$total passed=$passed failed=$failed skipped=$skipped (exit $code)"
  [ "$code" = 0 ] && [ "${failed:-1}" = 0 ] || die "$platform tests failed; see $xml"
}

if [ "$TESTS" = 1 ]; then
  step "2/5 EditMode and PlayMode tests"
  run_tests EditMode
  run_tests PlayMode
else
  step "2/5 Tests skipped (--skip-tests)"
fi

step "3/5 Missing-script check"
"$UNITY" -batchmode -quit -projectPath "$PROJECT" -executeMethod YAFE.Verify.MissingScriptCheck.Run \
  -logFile "$OUT/missing-scripts.log" || die "missing scripts in the build scenes; see $OUT/missing-scripts.log"
echo "no missing scripts"

step "4/5 WebGL build"
if [ "$DEPLOY" = 1 ]; then   # again: the tests run in this folder and can change or leave a file
  same_commit
  no_changes "files changed after the start, so the build would not be the commit $SHA"
  no_untracked_inputs
fi
"$UNITY" -batchmode -quit -projectPath "$PROJECT" -buildTarget WebGL -executeMethod YAFE.Build.YAFEBuild.BuildWebGL \
  -yafeOut "$OUT/build" -logFile "$OUT/webgl.log" || die "WebGL build failed; see $OUT/webgl.log"
SITE="$OUT/build/webgl"
[ -f "$SITE/index.html" ] && ls "$SITE/Build" | grep -q '\.wasm' || die "the build has no index.html or .wasm in $SITE"
echo "build: $SITE ($(du -sh "$SITE" | cut -f1))"

if [ "$DEPLOY" = 0 ]; then
  step "5/5 Deploy skipped (--no-deploy)"
  echo "RESULT PASS (no deploy)  output: $OUT"
  exit 0
fi

same_commit   # the build can take an hour
step "5/5 Deploy to gh-pages"
PAGES="$(mktemp -d "${TMPDIR:-/tmp}/yafe-gh-pages.XXXXXX")"
git worktree add -q --detach "$PAGES" origin/gh-pages
find "$PAGES" -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
cp -R "$SITE"/. "$PAGES"/
touch "$PAGES/.nojekyll"
printf '%s\n' "$COMMIT" > "$PAGES/version.txt"
# macOS checkouts ignore letter case: without this, a renamed file (WebGL.loader.js -> webgl.loader.js) keeps its
# old name in the commit and the case-sensitive Pages server answers 404.
git -C "$PAGES" rm -r -q --cached .
git -C "$PAGES" add -A
if git -C "$PAGES" diff --cached --quiet; then
  echo "gh-pages already has this build; nothing to push"
else
  git -C "$PAGES" commit -q -m "Deploy YAFE WebGL build of master $SHA"
  git -C "$PAGES" push -q origin HEAD:gh-pages
  echo "pushed gh-pages $(git -C "$PAGES" rev-parse --short HEAD)"
fi

echo "waiting for GitHub Pages to serve $SHA ($PAGES_URL)"
for _ in $(seq 1 30); do
  served="$(curl -fsS -H 'Cache-Control: no-cache' "${PAGES_URL}version.txt?t=$(date +%s)" 2>/dev/null || true)"
  if [ "$served" = "$COMMIT" ]; then
    # Every file of the build must be served under its exact name.
    missing=""
    for f in index.html $(cd "$SITE" && ls Build/*); do
      curl -fsSI "${PAGES_URL}${f}?t=$(date +%s)" >/dev/null 2>&1 || missing="$missing $f"
    done
    [ -z "$missing" ] || die "Pages serves version $SHA but not:$missing"
    echo "RESULT PASS  $PAGES_URL serves the build of $SHA  (output: $OUT)"
    exit 0
  fi
  sleep 10
done
die "Pages did not serve $SHA within 5 minutes; check https://github.com/0xAdriaTorralba/YAFE/deployments"
