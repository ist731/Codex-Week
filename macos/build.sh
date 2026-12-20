#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
app="build/Codex Week.app"
binary="$app/Contents/MacOS/CodexWeek"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
plutil -lint Info.plist
cp Info.plist "$app/Contents/"
cp ../release/Update.cer "$app/Contents/Resources/"
swiftc -swift-version 5 Icon.swift -o build/icon
build/icon build/CodexWeek.iconset
iconutil -c icns build/CodexWeek.iconset -o "$app/Contents/Resources/CodexWeek.icns"
sources=(Limits.swift Client.swift Menu.swift Update.swift Activity.swift ActivityView.swift main.swift)
swiftc -swift-version 5 -D TESTING "${sources[@]}" Tests.swift -o build/tests
./build/tests -AppleAccentColor 4 -AppleAquaColorVariant 1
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
./build/tests --test-package
if [[ "${GITHUB_ACTIONS:-}" == true ]]; then
  # Run the packaged binary with an isolated fake Codex CLI. No account login.
  smoke=$(mktemp -d "$PWD/build/check.XXXXXXXX")
  if command -v codex >/dev/null; then echo "Another Codex CLI is installed on this runner"; fi
  ditto -x -k build/CodexWeek-macOS-universal.zip "$smoke"
  codesign --verify --deep --strict "$smoke/Codex Week.app"
  build/icon "$smoke/Codex Week.app"
  iconutil -c iconset "$smoke/Codex Week.app/Contents/Resources/CodexWeek.icns" -o "$smoke/check.iconset"
  for png in build/CodexWeek.iconset/*.png; do
    test -s "$smoke/check.iconset/$(basename "$png")"
  done
  cat > "$smoke/codex" <<'STUB'
#!/bin/bash
set -eu
echo "Started isolated test client" > "$WEEK_SMOKE/progress"
[[ "$*" == "app-server --stdio" ]]
read -r request
[[ "$request" == *initialize* ]]
echo "Received initialize" >> "$WEEK_SMOKE/progress"
echo '{"id":1,"result":{}}'
read -r ready
[[ "$ready" == *initialized* ]]
echo "Client ready" >> "$WEEK_SMOKE/progress"
read -r request
[[ "$request" == *excludeResetCreditDetails* ]]
echo "Received limits request" >> "$WEEK_SMOKE/progress"
touch "$WEEK_SMOKE/ack"
echo '{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":70,"windowDurationMins":300},"credits":{"balance":"17.8"}}}}'
STUB
  chmod 700 "$smoke/codex"
  WEEK_SMOKE="$smoke" PATH="$smoke:$PATH" "$smoke/Codex Week.app/Contents/MacOS/CodexWeek" &
  pid=$!
  for i in {1..20}; do
    [[ -f "$smoke/ack" ]] && break
    sleep 1
  done
  sleep 2
  if [[ -f "$smoke/progress" ]]; then cat "$smoke/progress"; fi
  kill -0 "$pid"
  kill "$pid"
  wait "$pid" || test "$?" -eq 143
  test -f "$smoke/ack"
  echo "Packaged application launch and CLI handshake OK on $(uname -m)"
fi
