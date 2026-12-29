#!/bin/zsh
# Suzu.app を build/ に作成する。使い方: scripts/build_app.sh [debug|release]
#   UNIVERSAL=1 scripts/build_app.sh   # Apple Silicon / Intel 両対応（Xcode が必要）
set -euo pipefail
cd "$(dirname "$0")/.."
CONFIG=${1:-release}
VERSION=$(tr -d '[:space:]' < VERSION)
ARCH_ARGS=()
if [[ "${UNIVERSAL:-0}" == "1" ]]; then ARCH_ARGS=(--arch arm64 --arch x86_64); fi
swift build -c "$CONFIG" "${ARCH_ARGS[@]}"
BIN="$(swift build -c "$CONFIG" "${ARCH_ARGS[@]}" --show-bin-path)/Suzu"
APP=build/Suzu.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/Suzu"
cp -R Resources/Sprites "$APP/Contents/Resources/Sprites"
# 自動更新の部品（Sparkle）。XPCServices はサンドボックスのアプリ用なので外す
mkdir -p "$APP/Contents/Frameworks"
ditto "${BIN:h}/Sparkle.framework" "$APP/Contents/Frameworks/Sparkle.framework"
FW="$APP/Contents/Frameworks/Sparkle.framework"
cp .build/checkouts/Sparkle/LICENSE "$APP/Contents/Resources/Sparkle-LICENSE.txt"
rm -rf "$FW/XPCServices" "$FW/Versions/B/XPCServices"
cp Resources/AppIcon/Suzu.icns "$APP/Contents/Resources/Suzu.icns"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>jp.suzu.desktop</string>
  <key>CFBundleName</key><string>Suzu</string>
  <key>CFBundleDisplayName</key><string>鈴</string>
  <key>CFBundleExecutable</key><string>Suzu</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$(date -u +%Y%m%d.%H%M%S)</string>
  <key>SUFeedURL</key><string>${SUZU_FEED:-https://github.com/Lis-louis/suzu-desktop-focus/releases/latest/download/appcast.xml}</string>
  <key>SUPublicEDKey</key><string>${SUZU_FEED_KEY:-ZPYUTGp0PfhHH8gn+POwxQ86FcTctRK7f1X18j7i+wk=}</string>
  <key>SURequireSignedFeed</key><true/>
  <key>SUVerifyUpdateBeforeExtraction</key><true/>
  <key>SUEnableAutomaticChecks</key><true/>
  <key>SUAutomaticallyUpdate</key><true/>
  <key>SUScheduledCheckInterval</key><integer>10800</integer>
  <key>CFBundleDevelopmentRegion</key><string>ja</string>
  <key>CFBundleLocalizations</key><array><string>ja</string><string>en</string></array>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>CFBundleIconFile</key><string>Suzu</string>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST
for part in "$FW/Versions/B/Autoupdate" "$FW/Versions/B/Updater.app" "$FW" "$APP"; do codesign --force --sign - "$part"; done
codesign --verify --deep --strict "$APP"
echo "built: $APP"
