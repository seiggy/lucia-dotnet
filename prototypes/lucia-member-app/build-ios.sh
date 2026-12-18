#!/usr/bin/env bash
# Builds and runs the Lucia iPhone app from a Mac.
#   bash build-ios.sh                 # iPhone 16 Pro simulator
#   bash build-ios.sh device          # a connected iPhone; needs a signing identity, see README
#   bash build-ios.sh device <udid>   # a specific iPhone
# Needs the .NET 11 SDK and matching Xcode and iOS workload versions (see README).
set -euo pipefail
cd "$(dirname "$0")"
project=LuciaMemberApp/LuciaMemberApp.csproj

if ! dotnet workload list | grep -q '^ios '; then
  echo "Installing the .NET iOS workload..."
  sudo dotnet workload install ios
fi

case "${1:-simulator}" in
  simulator)
    udid=$(xcrun simctl list devices available | grep -m1 -E 'iPhone 16 Pro \(' | grep -oE '[0-9A-F-]{36}' || true)
    if [[ -z "$udid" ]]; then
      echo "No iPhone 16 Pro simulator. Add one in Xcode › Window › Devices and Simulators." >&2
      exit 1
    fi
    xcrun simctl boot "$udid" 2>/dev/null || true
    open -a Simulator
    dotnet build "$project" -f net11.0-ios -t:Run -p:RuntimeIdentifier=iossimulator-arm64 -p:_DeviceName=":v2:udid=$udid"
    ;;
  device)
    target=()
    if [[ -n "${2:-}" ]]; then target=(-p:_DeviceName=":v2:udid=$2"); fi
    # Signing: set CODESIGN_KEY (such as "Apple Development: you@example.com (TEAMID)") and, unless Xcode
    # manages it, CODESIGN_PROVISION (a profile name for the app id). LUCIA_APP_ID overrides com.lucia.member.
    dotnet build "$project" -f net11.0-ios -t:Run -p:RuntimeIdentifier=ios-arm64 \
      ${LUCIA_APP_ID:+-p:ApplicationId="$LUCIA_APP_ID"} \
      ${CODESIGN_KEY:+-p:CodesignKey="$CODESIGN_KEY"} \
      ${CODESIGN_PROVISION:+-p:CodesignProvision="$CODESIGN_PROVISION"} \
      "${target[@]}"
    ;;
  *)
    echo "usage: bash build-ios.sh [simulator|device [udid]]" >&2
    exit 2
    ;;
esac