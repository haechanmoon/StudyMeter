#!/bin/zsh
# Prepare signed release files locally. This script never pushes to the remote.
set -euo pipefail
cd "$(dirname "$0")"
APP="$PWD/build/StudyMeter.app"
INFO="$APP/Contents/Info.plist"
TOOLS=$(cat build/release-tools)
SIGN="$TOOLS/bin/sign_update"
ACCOUNT=local.studymeter.release.v1
test -f "$APP/Contents/Resources/MeterCloud.plist"
codesign --verify --deep --strict "$APP"
lipo "$APP/Contents/MacOS/StudyMeter" -verify_arch arm64 x86_64
codesign --verify --strict "$SIGN"
codesign --verify --strict "$TOOLS/bin/generate_keys"
[[ "$("$TOOLS/bin/generate_keys" --account "$ACCOUNT" -p)" == "$(plutil -extract SUPublicEDKey raw -o - "$INFO")" ]] || {
  echo '이 Mac의 배포 서명 키를 확인하세요.' >&2
  exit 1
}
VERSION=$(plutil -extract CFBundleShortVersionString raw -o - "$INFO")
BUILD=$(plutil -extract CFBundleVersion raw -o - "$INFO")
OUT=$(mktemp -d "$PWD/build/package.XXXXXXXX")
ZIP="$OUT/StudyMeter.zip"
FEED="$OUT/appcast.xml"
ditto -c -k --norsrc --keepParent "$APP" "$ZIP"
SIG=$("$SIGN" --account "$ACCOUNT" -p "$ZIP")
"$SIGN" --account "$ACCOUNT" --verify "$ZIP" "$SIG"
LENGTH=$(stat -f%z "$ZIP")
cat > "$FEED" <<XML
<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0" xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
  <channel>
    <title>StudyMeter</title>
    <sparkle:bundleIdentifier>local.studymeter</sparkle:bundleIdentifier>
    <item>
      <title>StudyMeter $VERSION</title>
      <pubDate>$(LC_ALL=C date -u '+%a, %d %b %Y %H:%M:%S +0000')</pubDate>
      <sparkle:version>$BUILD</sparkle:version>
      <sparkle:shortVersionString>$VERSION</sparkle:shortVersionString>
      <sparkle:minimumSystemVersion>15.0</sparkle:minimumSystemVersion>
      <enclosure url="https://github.com/haechanmoon/StudyMeter/releases/download/v$VERSION/StudyMeter.zip" length="$LENGTH" type="application/octet-stream" sparkle:edSignature="$SIG" />
    </item>
  </channel>
</rss>
XML
"$SIGN" --account "$ACCOUNT" "$FEED"
"$SIGN" --account "$ACCOUNT" --verify "$FEED"
xmllint --noout "$FEED"
ditto -x -k "$ZIP" "$OUT/verification"
codesign --verify --strict --deep "$OUT/verification/StudyMeter.app"
echo "$OUT" > build/package-location
echo "검증 완료 $OUT"
