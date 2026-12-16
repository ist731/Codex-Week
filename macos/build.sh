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
lipo -verify_arch arm64 x86_64 "$binary"
codesign --force --sign - "$app"
codesign --verify --deep --strict --verbose=2 "$app"
ditto -c -k --keepParent "$app" build/CodexWeek-macOS-universal.zip
unzip -t build/CodexWeek-macOS-universal.zip
