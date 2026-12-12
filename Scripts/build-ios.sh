#!/usr/bin/env bash
# Build the YAFE iOS app.
#
# Steps:
#   1. Unity batch build (YAFE.Build.YAFEBuild.BuildIOS) -> Xcode project in $OUT/xcode.
#   2. xcodebuild of the Unity-iPhone scheme for the chosen SDK.
#   3. Print the path of the .app.
#
# Usage:
#   Scripts/build-ios.sh                    simulator build (arm64), Release
#   Scripts/build-ios.sh --sdk device       device build (arm64); unsigned unless DEVELOPMENT_TEAM is set
#   Scripts/build-ios.sh --debug            Debug configuration instead of Release
#   Scripts/build-ios.sh --development      Unity development build (profiler, script debugging)
#   Scripts/build-ios.sh --skip-unity       only step 2 and 3, on the existing Xcode project
#
# Environment:
#   UNITY             Unity editor binary (default: Unity Hub path for ProjectSettings/ProjectVersion.txt)
#   YAFE_IOS_OUT      output folder (default: ~/yafe-work/ios-out): xcode/, DerivedData/, logs/
#   DEVELOPMENT_TEAM  Apple team ID for a signed device build (never needed for the simulator)
#
# A simulator build needs no signing. Install it with
#   xcrun simctl install <udid> <app> && xcrun simctl launch <udid> me.0xadriatorralba.yafe
# Close the project in the Unity editor first; batch mode cannot open a project that is open.
set -euo pipefail

SDK=simulator
CONFIG=Release
DEVELOPMENT=0
UNITY_STEP=1
while [ $# -gt 0 ]; do
  case "$1" in
    --sdk) SDK="${2:-}"; shift ;;
    --sdk=*) SDK="${1#--sdk=}" ;;
    --debug) CONFIG=Debug ;;
    --development) DEVELOPMENT=1 ;;
    --skip-unity) UNITY_STEP=0 ;;
    -h|--help) sed -n '2,24p' "$0"; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
  shift
done
case "$SDK" in
  simulator) XSDK=iphonesimulator; DEST='generic/platform=iOS Simulator' ;;
  device) XSDK=iphoneos; DEST='generic/platform=iOS' ;;
  *) echo "--sdk must be simulator or device" >&2; exit 2 ;;
esac

PROJECT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$PROJECT"
VERSION="$(sed -n 's/^m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/$VERSION/Unity.app/Contents/MacOS/Unity}"
OUT="${YAFE_IOS_OUT:-$HOME/yafe-work/ios-out}"
XCODE_DIR="$OUT/xcode"
DERIVED="$OUT/DerivedData"
LOGS="$OUT/logs"
STAMP="$(date +%Y%m%d-%H%M%S)"
mkdir -p "$LOGS"

step() { printf '\n== %s\n' "$*"; }
die() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }

echo "YAFE iOS build  sdk=$SDK  config=$CONFIG  Unity $VERSION  output $OUT"

if [ "$UNITY_STEP" = 1 ]; then
  step "1/3 Unity build (Xcode project)"
  [ -x "$UNITY" ] || die "Unity $VERSION not found at $UNITY (set UNITY=...)"
  [ -d "$(dirname "$UNITY")/../../../PlaybackEngines/iOSSupport" ] || die "Unity $VERSION has no iOS Build Support module"
  if pgrep -f "Unity.app/Contents/MacOS/Unity.*-[pP]roject[pP]ath[ =]*$PROJECT( |$)" >/dev/null 2>&1; then
    die "the project is open in Unity; close the editor first"
  fi
  UNITY_LOG="$LOGS/unity-ios-$SDK-$STAMP.log"
  DEV_ARG=()
  [ "$DEVELOPMENT" = 1 ] && DEV_ARG=(-yafeDevelopment)
  "$UNITY" -batchmode -quit -projectPath "$PROJECT" -buildTarget iOS \
    -executeMethod YAFE.Build.YAFEBuild.BuildIOS -yafeOut "$OUT" -yafeIosSdk "$SDK" ${DEV_ARG[@]+"${DEV_ARG[@]}"} \
    -logFile "$UNITY_LOG" || die "Unity iOS build failed; see $UNITY_LOG"
  grep -m1 '\[YAFEBuild\] result=' "$UNITY_LOG" || true
else
  step "1/3 Unity build skipped (--skip-unity)"
fi
[ -d "$XCODE_DIR/Unity-iPhone.xcodeproj" ] || die "no Xcode project at $XCODE_DIR"

step "2/3 xcodebuild ($XSDK, $CONFIG)"
XCODE_LOG="$LOGS/xcodebuild-$SDK-$STAMP.log"
SIGN_ARGS=()
if [ "$SDK" = simulator ]; then
  SIGN_ARGS=(CODE_SIGN_IDENTITY=- CODE_SIGN_STYLE=Manual DEVELOPMENT_TEAM= PROVISIONING_PROFILE_SPECIFIER=)
elif [ -n "${DEVELOPMENT_TEAM:-}" ]; then
  SIGN_ARGS=(DEVELOPMENT_TEAM="$DEVELOPMENT_TEAM" CODE_SIGN_STYLE=Automatic -allowProvisioningUpdates)
else
  echo "No DEVELOPMENT_TEAM: the device build is not signed (a compile check; it cannot be installed)."
  SIGN_ARGS=(CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO)
fi
xcodebuild -project "$XCODE_DIR/Unity-iPhone.xcodeproj" -scheme Unity-iPhone -configuration "$CONFIG" \
  -sdk "$XSDK" -destination "$DEST" -derivedDataPath "$DERIVED" ARCHS=arm64 ONLY_ACTIVE_ARCH=NO \
  "${SIGN_ARGS[@]}" build >"$XCODE_LOG" 2>&1 || { tail -40 "$XCODE_LOG" >&2; die "xcodebuild failed; see $XCODE_LOG"; }
grep -E '^\*\* BUILD (SUCCEEDED|FAILED)' "$XCODE_LOG" || true

step "3/3 App"
APP="$DERIVED/Build/Products/$CONFIG-$XSDK/YAFE.app"
[ -d "$APP" ] || APP="$(find "$DERIVED/Build/Products/$CONFIG-$XSDK" -maxdepth 1 -name '*.app' | head -1)"
[ -n "$APP" ] && [ -d "$APP" ] || die "no .app in $DERIVED/Build/Products/$CONFIG-$XSDK"
BUNDLE_ID="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$APP/Info.plist")"
echo "bundle id: $BUNDLE_ID  size: $(du -sh "$APP" | cut -f1)"
echo "APP $APP"
