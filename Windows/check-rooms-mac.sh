#!/bin/zsh
# Explicit live interoperability check with fresh anonymous profiles only.
set -euo pipefail
cd "$(dirname "$0")/.."
[[ "${1:-}" == "--live" && "$(uname)" == Darwin && -f Resources/MeterCloud.plist ]] || {
    echo 'Requires Mac, --live, and the production publishable client configuration.' >&2
    exit 2
}
umask 077
stage=$(mktemp -d "${TMPDIR:-/tmp}/sm-cross.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
cp Resources/MeterCloud.plist "$stage/MeterCloud.plist"
swiftc -module-cache-path "$stage/modules" -swift-version 5 -D METER_TEST -target "$(uname -m)-apple-macosx15.0" Sources/MeterNetwork.swift Windows/Tests/MacRoomPeer.swift -o "$stage/MacRoomPeer"
TMPDIR="$stage" STUDYMETER_SWIFT_PEER="$stage/MacRoomPeer" dotnet run --project Windows/Tests -c Release --no-build -- --live "$stage/MeterCloud.plist"
