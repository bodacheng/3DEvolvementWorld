#!/bin/bash
set -euo pipefail
stage="${1:?Usage: ci/ios.sh preflight|unity|archive|export}"
case "$stage" in
  preflight)
    test "$(uname -s)" = Darwin
    command -v python3 >/dev/null
    command -v xcodebuild >/dev/null
    command -v openssl >/dev/null
    test -x "$UNITY_EXECUTABLE"
    test -d "/Applications/Unity/Hub/Editor/$UNITY_VERSION/PlaybackEngines/iOSSupport"
    python3 - <<'PY'
import os, re
from pathlib import Path
root = Path.cwd().resolve()
if root != Path(os.environ['WORKSPACE']).resolve() or not (root / 'ci/ios.sh').is_file():
    raise SystemExit('Run only inside the prepared Jenkins workspace.')
if root == Path(os.environ['LOCAL_SOURCE_PATH']).expanduser().resolve():
    raise SystemExit('Refusing to build inside the source checkout.')
checks = {'APP_BUNDLE_ID': r'[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+', 'APPLE_TEAM_ID': r'[A-Z0-9]{10}',
          'APP_VERSION': r'[0-9]+(?:\.[0-9]+){0,2}', 'IOS_BUILD_NUMBER': r'[1-9][0-9]*'}
for name, pattern in checks.items():
    if not re.fullmatch(pattern, os.environ[name]):
        raise SystemExit('Invalid ' + name)
PY
    if [ "$CLEAN_LIBRARY" = true ]; then rm -rf "$WORKSPACE/Library"; fi
    mkdir -p Logs/Jenkins Builds
    xcodebuild -version
    ;;
  unity)
    "$UNITY_EXECUTABLE" -projectPath "$WORKSPACE" -quit -batchmode -nographics \
      -buildTarget iOS -executeMethod EnvTestIOSBuild.Build -logFile "$WORKSPACE/Logs/Jenkins/unity-ios.log"
    test -s Logs/Jenkins/unity-build.txt
    test -d Builds/iOS/Unity-iPhone.xcodeproj
    ;;
  archive)
    if [ -d Builds/iOS/Unity-iPhone.xcworkspace ]; then
      CONTAINER_ARGS=(-workspace Builds/iOS/Unity-iPhone.xcworkspace)
    else
      CONTAINER_ARGS=(-project Builds/iOS/Unity-iPhone.xcodeproj)
    fi
    xcodebuild "${CONTAINER_ARGS[@]}" \
      -scheme Unity-iPhone -configuration Release -destination 'generic/platform=iOS' \
      -archivePath "$WORKSPACE/Builds/DreamRoom.xcarchive" -derivedDataPath "$WORKSPACE/Builds/DerivedData" \
      archive \
      MARKETING_VERSION="$APP_VERSION" CURRENT_PROJECT_VERSION="$IOS_BUILD_NUMBER" \
      2>&1 | python3 -u ci/redact-apple-log.py | tee Logs/Jenkins/xcode-archive.log
    test -s Builds/DreamRoom.xcarchive/Info.plist
    ;;
  export)
    xcodebuild -exportArchive -archivePath "$WORKSPACE/Builds/DreamRoom.xcarchive" \
      -exportPath "$WORKSPACE/Builds/iOSIPA" -exportOptionsPlist "$WORKSPACE/Builds/iOSExportOptions.plist" \
      2>&1 | tee Logs/Jenkins/xcode-export.log
    python3 ci/verify-ipa.py
    ;;
  *) echo "Unknown iOS stage: $stage" >&2; exit 2 ;;
esac
