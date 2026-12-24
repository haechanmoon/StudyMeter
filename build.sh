#!/bin/zsh
set -e
cd "$(dirname "$0")"
APP=build/StudyMeter.app
mkdir -p "$APP/Contents/MacOS"
cat > "$APP/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.studymeter</string>
<key>CFBundleName</key><string>StudyMeter</string>
<key>CFBundleExecutable</key><string>StudyMeter</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>LSMinimumSystemVersion</key><string>15.0</string>
<key>NSCameraUsageDescription</key><string>1분마다 자리에 있는지 확인해요. 사진은 저장하거나 보내지 않아요.</string>
</dict></plist>
P
# 애플 실리콘과 인텔 맥 둘 다 되게 만든다.
for ARCH in arm64 x86_64; do
  swiftc -O -swift-version 5 -parse-as-library -target $ARCH-apple-macosx15.0 Sources/*.swift -o build/bin-$ARCH &
done
wait
lipo -create build/bin-arm64 build/bin-x86_64 -output "$APP/Contents/MacOS/StudyMeter"
rm build/bin-arm64 build/bin-x86_64
codesign --force --sign - "$APP"
echo "완성: $APP"
