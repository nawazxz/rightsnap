#!/bin/bash
# Builds mac/build/RightSnap.app for Apple silicon and Intel. Needs Xcode or its command line tools.
set -euo pipefail
cd "$(dirname "$0")"
rm -rf build && mkdir -p build/RightSnap.app/Contents/MacOS
for arch in arm64 x86_64; do
  swiftc -O -swift-version 5 -target $arch-apple-macos13.0 main.swift SelfTest.swift -o build/RightSnap-$arch
done
lipo -create build/RightSnap-arm64 build/RightSnap-x86_64 -output build/RightSnap.app/Contents/MacOS/RightSnap
cp Info.plist build/RightSnap.app/Contents/
codesign --force --sign - build/RightSnap.app
codesign --verify --strict build/RightSnap.app
ditto -c -k --keepParent build/RightSnap.app build/RightSnap-Mac.zip
