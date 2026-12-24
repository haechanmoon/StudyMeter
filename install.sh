#!/bin/zsh
# 빌드해서 내 응용 프로그램 폴더(~/Applications)에 설치하고 다시 켠다.
set -e
cd "$(dirname "$0")"
./build.sh
pkill -x StudyMeter || true
while pgrep -x StudyMeter >/dev/null; do sleep 0.2; done
mkdir -p ~/Applications
rm -rf ~/Applications/StudyMeter.app
mv build/StudyMeter.app ~/Applications/StudyMeter.app
# 새로 빌드하면 예전 권한이 맞지 않으므로 이 앱의 권한만 지우고 다시 묻게 한다.
tccutil reset Camera local.studymeter || true
tccutil reset ScreenCapture local.studymeter || true
open ~/Applications/StudyMeter.app
