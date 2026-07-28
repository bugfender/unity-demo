#!/usr/bin/env bash
# Run the Bugfender Unity demo on iOS Simulator and/or Android device.
# Usage:
#   ./run.sh ios              Run on iOS Simulator (builds if needed)
#   ./run.sh ios-device        Build/run on a connected physical iPhone (USB)
#   ./run.sh android          Run on connected Android device (builds if needed)
#   ./run.sh ios --build      Force Unity + Xcode/APK build before running
#   ./run.sh android --build  Force Unity + APK build before running

set -e
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

resolve_unity() {
  local candidates=(
    "${UNITY_EDITOR:-}"
    "$HOME/Applications/Unity/Hub/Editor/6000.5.5f1/Unity.app/Contents/MacOS/Unity"
    "$HOME/Applications/Unity/Hub/Editor/6000.3.11f1/Unity.app/Contents/MacOS/Unity"
    "/Applications/Unity/Hub/Editor/6000.3.11f1/Unity.app/Contents/MacOS/Unity"
    "/Applications/Unity/Hub/Editor/6000.3.10f1/Unity.app/Contents/MacOS/Unity"
  )
  local c
  for c in "${candidates[@]}"; do
    if [[ -n "$c" && -x "$c" ]]; then
      echo "$c"
      return 0
    fi
  done
  # Fall back to newest Hub editor
  local newest
  newest="$(ls -1d /Applications/Unity/Hub/Editor/*/Unity.app/Contents/MacOS/Unity 2>/dev/null | sort -V | tail -1 || true)"
  if [[ -n "$newest" && -x "$newest" ]]; then
    echo "$newest"
    return 0
  fi
  return 1
}

if ! UNITY_EDITOR="$(resolve_unity)"; then
  echo "Error: Unity Editor not found. Install Unity 6000.3.x via Unity Hub," >&2
  echo "  or set UNITY_EDITOR to the Unity binary path." >&2
  echo "  Expected e.g. /Applications/Unity/Hub/Editor/6000.3.11f1/Unity.app/Contents/MacOS/Unity" >&2
  exit 1
fi
echo "==> Using Unity: $UNITY_EDITOR"

IOS_SIM="iPhone 16 Pro"
IOS_SIM_OS="18.6"
BUNDLE_ID="com.Bugfender.BugfenderGame"
IOS_DEVICE_UDID="${IOS_DEVICE_UDID:-00008120-001445840E82201E}"

do_build_ios() {
  echo "==> Building for iOS (Unity)..."
  "$UNITY_EDITOR" -quit -batchmode -projectPath . -executeMethod iOSBuild.BuildSimulator -logFile - >/dev/null 2>&1
  echo "==> Building for iOS Simulator (Xcode)..."
  xcodebuild -project Builds/iOS/Unity-iPhone.xcodeproj -scheme Unity-iPhone \
    -sdk iphonesimulator -configuration Debug -derivedDataPath Builds/iOS/build \
    -destination "platform=iOS Simulator,name=$IOS_SIM,OS=$IOS_SIM_OS" build \
    -quiet 2>/dev/null || xcodebuild -project Builds/iOS/Unity-iPhone.xcodeproj -scheme Unity-iPhone \
    -sdk iphonesimulator -configuration Debug -derivedDataPath Builds/iOS/build \
    -destination "platform=iOS Simulator,name=$IOS_SIM,OS=$IOS_SIM_OS" build
}

do_build_ios_device() {
  echo "==> Building for iOS (Unity)..."
  mkdir -p Builds
  "$UNITY_EDITOR" -quit -batchmode -projectPath . -executeMethod iOSBuild.Build -logFile Builds/ios-unity-build.log
  echo "==> Building for physical iOS device (Xcode)..."
  local team="${DEVELOPMENT_TEAM:-K88ZYCC29F}"
  if ! xcodebuild -project Builds/iOS/Unity-iPhone.xcodeproj -scheme Unity-iPhone \
    -sdk iphoneos -configuration Debug -derivedDataPath Builds/iOS/build-device \
    -destination "id=$IOS_DEVICE_UDID" \
    -allowProvisioningUpdates \
    DEVELOPMENT_TEAM="$team" \
    CODE_SIGN_STYLE=Automatic \
    build; then
    echo "==> Device UDID destination unavailable; building generic iphoneos..."
    xcodebuild -project Builds/iOS/Unity-iPhone.xcodeproj -scheme Unity-iPhone \
      -sdk iphoneos -configuration Debug -derivedDataPath Builds/iOS/build-device \
      -destination "generic/platform=iOS" \
      -allowProvisioningUpdates \
      DEVELOPMENT_TEAM="$team" \
      CODE_SIGN_STYLE=Automatic \
      build
  fi
}

do_build_android() {
  echo "==> Building for Android (Unity)..."
  mkdir -p Builds
  "$UNITY_EDITOR" -quit -batchmode -projectPath . -executeMethod iOSBuild.BuildAndroid -logFile Builds/android-unity-build.log
}

run_ios() {
  if [[ "$FORCE_BUILD" == "1" ]] || [[ ! -d Builds/iOS/Unity-iPhone.xcodeproj ]]; then
    do_build_ios
  else
    # Ensure app is built
    if [[ ! -f Builds/iOS/build/Build/Products/Debug-iphonesimulator/BugfenderGame.app/BugfenderGame ]]; then
      do_build_ios
    fi
  fi
  local APP="$SCRIPT_DIR/Builds/iOS/build/Build/Products/Debug-iphonesimulator/BugfenderGame.app"
  echo "==> Booting simulator and installing app..."
  xcrun simctl boot "$IOS_SIM" 2>/dev/null || true
  xcrun simctl install "$IOS_SIM" "$APP"
  xcrun simctl launch "$IOS_SIM" "$BUNDLE_ID"
  open -a Simulator
  echo "==> Launched on iOS Simulator ($IOS_SIM)."
}

run_ios_device() {
  if [[ "$FORCE_BUILD" == "1" ]] || [[ ! -d Builds/iOS/Unity-iPhone.xcodeproj ]]; then
    do_build_ios_device
  elif [[ ! -d Builds/iOS/build-device/Build/Products/Debug-iphoneos/BugfenderGame.app ]]; then
    do_build_ios_device
  fi
  local APP="$SCRIPT_DIR/Builds/iOS/build-device/Build/Products/Debug-iphoneos/BugfenderGame.app"
  if [[ ! -d "$APP" ]]; then
    echo "Error: device app not found at $APP" >&2
    exit 1
  fi
  echo "==> Installing on device $IOS_DEVICE_UDID..."
  xcrun devicectl device install app --device "$IOS_DEVICE_UDID" "$APP"
  xcrun devicectl device process launch --device "$IOS_DEVICE_UDID" "$BUNDLE_ID" || true
  echo "==> Launched on physical iOS device."
}

run_android() {
  local APK="$SCRIPT_DIR/Library/Bee/Android/Prj/IL2CPP/Gradle/launcher/build/outputs/apk/release/launcher-release.apk"
  local APK_ALT="$SCRIPT_DIR/Builds/Android.apk"
  if [[ "$FORCE_BUILD" == "1" ]] || { [[ ! -f "$APK" ]] && [[ ! -f "$APK_ALT" ]]; }; then
    do_build_android
  fi
  if [[ ! -f "$APK" && -f "$APK_ALT" ]]; then
    APK="$APK_ALT"
  fi
  if [[ ! -f "$APK" ]]; then
    echo "Error: APK not found. Run with --build to build first." >&2
    exit 1
  fi
  if ! adb devices | grep -q 'device$'; then
    echo "Error: No Android device connected. Connect a device and enable USB debugging." >&2
    exit 1
  fi
  echo "==> Installing and launching on Android device..."
  adb install -r "$APK"
  adb shell monkey -p "$BUNDLE_ID" -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1
  echo "==> Launched on Android device."
}

FORCE_BUILD="0"
for arg in "$@"; do
  if [[ "$arg" == "--build" ]]; then
    FORCE_BUILD="1"
    break
  fi
done

case "${1:-}" in
  ios)
    run_ios
    ;;
  ios-device)
    run_ios_device
    ;;
  android)
    run_android
    ;;
  *)
    echo "Usage: $0 ios|ios-device|android [--build]"
    echo "  ios         Run on iOS Simulator ($IOS_SIM)."
    echo "  ios-device  Run on physical iPhone (UDID=$IOS_DEVICE_UDID)."
    echo "  android     Run on connected Android device/emulator."
    echo "  --build     Force Unity (and platform) build before running."
    exit 1
    ;;
esac
