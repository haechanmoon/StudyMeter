#!/bin/zsh
set -eu
cd "$(dirname "$0")"
if [[ $# != 1 || ( "$1" != --build-only && "$1" != --live ) ]]; then
  echo 'Usage: ./cloudtest.sh --build-only | --live' >&2
  echo '--live creates two temporary anonymous Supabase users and removes their app profiles.' >&2
  exit 2
fi
umask 077
sandbox=$(mktemp -d "${TMPDIR:-/tmp}/studymeter-smoke.XXXXXXXX")
trap 'rm -rf -- "$sandbox"' EXIT
swiftc -module-cache-path "$sandbox/modules" -swift-version 5 -D METER_TEST \
  -target "$(uname -m)-apple-macosx15.0" Sources/MeterNetwork.swift Tools/CloudSmoke.swift -o "$sandbox/CloudSmoke"
if [[ "$1" == --build-only ]]; then
  echo 'Compiled. No accounts created.'
  exit 0
fi
cp Resources/MeterCloud.plist "$sandbox/MeterCloud.plist"
TMPDIR="$sandbox" "$sandbox/CloudSmoke" --live
