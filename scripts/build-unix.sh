#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
name=AIAgent-CapslockBlinker
version=${1:-1.0.0}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Expected a version such as 1.0.0" >&2; exit 2; }
case "$(uname -m)" in
    x86_64) arch=x64 ;;
    arm64|aarch64) arch=arm64 ;;
    *) echo "Unsupported architecture" >&2; exit 2 ;;
esac
case "$(uname -s)" in
    Darwin) platform=macOS; rid=osx-$arch ;;
    Linux) platform=Linux; rid=linux-$arch ;;
    *) echo "Run this script on macOS or Linux." >&2; exit 2 ;;
esac

mkdir -p dist
stage=$(mktemp -d "$PWD/dist/build-$rid.XXXXXX")
trap 'rm -r -- "$stage"' EXIT

dotnet publish portable/Capslock.Worker.csproj -c Release -r "$rid" --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:DebugType=None -o "$stage/publish"

if [[ "$platform" == macOS ]]; then
    app="$stage/$name.app"
    bin="$app/Contents/MacOS"
    mkdir -p "$bin" "$app/Contents/Resources" "$stage/AppIcon.iconset"
    cp macos/Info.plist "$app/Contents/Info.plist"
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $version" -c "Set :CFBundleVersion $version" "$app/Contents/Info.plist"
    for size in 16 32 128 256 512; do
        sips -z "$size" "$size" assets/AIAgent-CapslockBlinker.png --out "$stage/AppIcon.iconset/icon_${size}x${size}.png" > /dev/null
        double=$((size * 2))
        sips -z "$double" "$double" assets/AIAgent-CapslockBlinker.png --out "$stage/AppIcon.iconset/icon_${size}x${size}@2x.png" > /dev/null
    done
    iconutil -c icns "$stage/AppIcon.iconset" -o "$app/Contents/Resources/AppIcon.icns"
    xcrun clang -Wall -Wextra -Werror -mmacosx-version-min=15.0 -c macos/KeyboardLed.c -o "$stage/KeyboardLed.o"
    compiler_arch=$([[ "$arch" == x64 ]] && echo x86_64 || echo arm64)
    xcrun swiftc -swift-version 5 -O -target "$compiler_arch-apple-macosx15.0" \
        -import-objc-header macos/KeyboardLed.h -framework AppKit -framework IOKit \
        -framework ApplicationServices -framework ServiceManagement \
        macos/Indicator.swift "$stage/KeyboardLed.o" -o "$bin/$name"
    install -m 755 "$stage/publish/capslock-worker" "$bin/capslock-worker"
    codesign --force --sign - "$bin/capslock-worker"
    codesign --force --sign - "$app"
    codesign --verify --deep --strict "$app"
    ditto -c -k --keepParent "$app" "dist/$name-$platform-$arch.zip"
else
    mkdir "$stage/$name"
    install -m 755 "$stage/publish/capslock-worker" "linux/$name" "$stage/$name"
    install -m 644 linux/capslock_led.py linux/70-capslock-blinker.rules "$stage/$name"
    tar -czf "dist/$name-$platform-$arch.tar.gz" -C "$stage" "$name"
fi
