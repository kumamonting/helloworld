#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"

APP_NAME="HelloWorld"
APP_BUNDLE="${APP_NAME}.app"

rm -rf "$APP_BUNDLE"
mkdir -p "${APP_BUNDLE}/Contents/MacOS" "${APP_BUNDLE}/Contents/Resources"

swiftc main.swift -framework AppKit -framework CoreLocation -o "${APP_BUNDLE}/Contents/MacOS/${APP_NAME}"
cp AppIcon.icns "${APP_BUNDLE}/Contents/Resources/AppIcon.icns"

cat << 'EOF' > "${APP_BUNDLE}/Contents/Info.plist"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleExecutable</key>
    <string>HelloWorld</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon</string>
    <key>CFBundleIdentifier</key>
    <string>com.example.HelloWorld</string>
    <key>CFBundleName</key>
    <string>HelloWorld</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>1.0</string>
    <key>LSUIElement</key>
    <true/>
    <key>NSLocationUsageDescription</key>
    <string>用于获取当前所在城市以显示实时天气信息</string>
    <key>NSLocationWhenInUseUsageDescription</key>
    <string>用于获取当前所在城市以显示实时天气信息</string>
</dict>
</plist>
EOF

chmod +x "${APP_BUNDLE}/Contents/MacOS/${APP_NAME}"
codesign --force --deep --sign - "$APP_BUNDLE"

echo "Build complete: $(pwd)/${APP_BUNDLE}"
