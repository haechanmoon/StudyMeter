#!/bin/zsh
set -e
cd "$(dirname "$0")"
mkdir -p build
swiftc -swift-version 5 -target "$(uname -m)-apple-macosx15.0" Sources/Core.swift Sources/Sensors.swift Tests/main.swift -o build/tests
./build/tests
