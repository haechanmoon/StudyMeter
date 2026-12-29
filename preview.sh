#!/bin/zsh
set -eu
cd "$(dirname "$0")"
mkdir -p build/modules
swiftc -module-cache-path build/modules -D PREVIEW -swift-version 5 -target "$(uname -m)-apple-macosx15.0" -parse-as-library Sources/*.swift Tools/Preview.swift -o build/preview
./build/preview
