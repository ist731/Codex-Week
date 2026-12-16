#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
app="build/Codex Week.app"
binary="$app/Contents/MacOS/CodexWeek"
mkdir -p "$app/Contents/MacOS"
plutil -lint Info.plist
cp Info.plist "$app/Contents/"
sources=(Limits.swift Client.swift Menu.swift main.swift)
swiftc -swift-version 5 -D TESTING "${sources[@]}" Tests.swift -o build/tests
./build/tests
for arch in arm64 x86_64; do
  swiftc -swift-version 5 -O -target "$arch-apple-macos13.0" "${sources[@]}" -o "build/$arch"
done
lipo -create build/arm64 build/x86_64 -output "$binary"
lipo "$binary" -verify_arch arm64 x86_64
lipo "$binary" -archs
codesign --force --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"
ditto -c -k --keepParent "$app" build/CodexWeek-macOS-universal.zip
unzip -t build/CodexWeek-macOS-universal.zip
if [[ "${GITHUB_ACTIONS:-}" == true ]]; then
  # Verify that the exact packaged application launches with no user account.
  smoke=$(mktemp -d)
  ditto -x -k build/CodexWeek-macOS-universal.zip "$smoke"
  codesign --verify --deep --strict "$smoke/Codex Week.app"
  "$smoke/Codex Week.app/Contents/MacOS/CodexWeek" &
  pid=$!
  sleep 4
  kill -0 "$pid"
  kill "$pid"
  wait "$pid" || test "$?" -eq 143
  echo "Packaged application launch OK on $(uname -m)"
fi
