#!/bin/zsh
# Local source build. Never erase data, reset privacy permissions, or force quit an active timer.
set -euo pipefail
cd "$(dirname "$0")"
./build.sh
ROOT="$HOME/Applications"
LIVE="$ROOT/StudyMeter.app"
mkdir -p "$ROOT"
if pgrep -x StudyMeter >/dev/null; then
    echo '기존 StudyMeter를 ⌘Q로 종료한 뒤 다시 실행하세요.'
    exit 1
fi
BACKUP=$(mktemp -d "$ROOT/.studymeter-backup.XXXXXXXX")
ditto build/StudyMeter.app "$BACKUP/new.bundle"
codesign --verify --strict --deep "$BACKUP/new.bundle"
if [[ -e "$LIVE" ]]; then
   [[ "$(plutil -extract CFBundleIdentifier raw -o - "$LIVE/Contents/Info.plist")" = local.studymeter ]]
   mv "$LIVE" "$BACKUP/previous.bundle"
fi
if ! mv "$BACKUP/new.bundle" "$LIVE"; then
   if [[ -d "$BACKUP/previous.bundle" ]]; then mv "$BACKUP/previous.bundle" "$LIVE"; fi
   exit 1
fi
open "$LIVE"
