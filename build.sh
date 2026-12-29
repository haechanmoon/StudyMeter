#!/bin/zsh
set -euo pipefail
unsetopt BG_NICE
cd "$(dirname "$0")"
SPARKLE=2.11.1
CHECKSUM=d1ab0b72bb04127d1bc3c530a65521a69399149c772d18937e4b5a18a73ade98
mkdir -p build/modules
ARCHIVE="build/Sparkle-$SPARKLE.tar.xz"
if [[ ! -f "$ARCHIVE" ]]; then
    curl --proto '=https' --proto-redir '=https' -fsSL "https://github.com/sparkle-project/Sparkle/releases/download/$SPARKLE/Sparkle-$SPARKLE.tar.xz" -o "$ARCHIVE.part"
    mv "$ARCHIVE.part" "$ARCHIVE"
fi
echo "$CHECKSUM  $ARCHIVE" | shasum -a 256 -c -
WORK=$(mktemp -d "$PWD/build/compile.XXXXXXXX")
tar -xJf "$ARCHIVE" -C "$WORK" Sparkle.framework LICENSE bin/sign_update bin/generate_keys
codesign --verify --deep --strict "$WORK/Sparkle.framework"
APP="$WORK/StudyMeter.app"
mkdir -p "$APP/Contents/"{MacOS,Resources/TierCrests,Frameworks}
cat > "$APP/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.studymeter</string>
<key>CFBundleName</key><string>StudyMeter</string>
<key>CFBundleExecutable</key><string>StudyMeter</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>2.1.4</string>
<key>CFBundleVersion</key><string>20104</string>
<key>LSMinimumSystemVersion</key><string>15.0</string>
<key>NSCameraUsageDescription</key><string>연결 테스트와 입력이 없을 때 자리 확인에 사용해요. 이 Mac에서만 처리해요. 사진은 저장하지 않아요.</string>
<key>NSScreenCaptureUsageDescription</key><string>ChatGPT 창 제목으로 공부 시간을 나누고, 분류가 어려운 앱은 현재 창의 글자를 이 Mac에서 확인해요. 화면 이미지는 저장하지 않아요.</string>
<key>NSAppleEventsUsageDescription</key><string>활성 탭의 사이트를 확인하고 ChatGPT 공부 시간은 대화 제목별로 나눠요. 제목은 이 Mac에만 저장해요.</string>
<key>SUFeedURL</key><string>https://github.com/haechanmoon/StudyMeter/releases/latest/download/appcast.xml?channel=stable</string>
<key>SUPublicEDKey</key><string>3jmf7Odl0FyaZ/2OAoKk3X13u6EXfQka0zX7IHEp4nI=</string>
<key>SUVerifyUpdateBeforeExtraction</key><true/>
<key>SURequireSignedFeed</key><true/>
<key>SURequireFeedBundleIdentifier</key><true/>
<key>SUEnableAutomaticChecks</key><true/>
<key>SUAutomaticallyUpdate</key><true/>
<key>SUScheduledCheckInterval</key><integer>21600</integer>
</dict></plist>
P
plutil -lint "$APP/Contents/Info.plist"
ditto "$WORK/Sparkle.framework" "$APP/Contents/Frameworks/Sparkle.framework"
cp "$WORK/LICENSE" "$APP/Contents/Resources/Sparkle-LICENSE.txt"
cp Resources/AppIcon.icns "$APP/Contents/Resources/"
cp Resources/TierCrests/*.png "$APP/Contents/Resources/TierCrests/"
if [[ -f Resources/MeterCloud.plist ]]; then
    # Only these client fields may enter the app, never a service key.
    python3 - "$APP/Contents/Resources/MeterCloud.plist" <<'PY'
import plistlib, re, sys
with open('Resources/MeterCloud.plist','rb') as f: cfg=plistlib.load(f)
if (set(cfg) != {"URL","PublishableKey"} or
    not re.fullmatch(r"https://[a-z0-9-]+\.supabase\.co/?",cfg["URL"]) or
    not re.fullmatch(r"sb_publishable_[A-Za-z0-9_-]{15,150}",cfg["PublishableKey"])):
    raise SystemExit("Unexpected friend service configuration")
with open(sys.argv[1],'wb') as f: plistlib.dump(cfg,f)
PY
else
    echo '로컬 전용 빌드입니다. 친구 기능을 사용하려면 MeterCloud.plist가 필요합니다.'
fi
for ARCH in arm64 x86_64; do
    swiftc -module-cache-path build/modules -O -swift-version 5 -parse-as-library -target "$ARCH-apple-macosx15.0" \
        -F "$WORK" -framework Sparkle -Xlinker -rpath -Xlinker '@executable_path/../Frameworks' \
        Sources/*.swift -o "$WORK/StudyMeter-$ARCH" &
    if [[ "$ARCH" == arm64 ]]; then ARM=$!; else INTEL=$!; fi
done
wait "$ARM"
wait "$INTEL"
lipo -create "$WORK/StudyMeter-arm64" "$WORK/StudyMeter-x86_64" -output "$APP/Contents/MacOS/StudyMeter"
codesign --force --sign - "$APP"
codesign --verify --deep --strict "$APP"
lipo -archs "$APP/Contents/MacOS/StudyMeter"
clang -fobjc-arc -F "$WORK" -framework Foundation -framework Sparkle -Wl,-rpath,"$WORK" Tools/CheckUpdater.m -o "$WORK/check-updater"
"$WORK/check-updater" "$APP"
if [[ -d build/StudyMeter.app ]]; then mv build/StudyMeter.app "$WORK/previous.bundle"; fi
mv "$APP" build/StudyMeter.app
echo "$WORK" >build/release-tools
echo '완성: build/StudyMeter.app'
