#!/bin/bash
# Crea DxStation.app per i Mac con chip Apple. Richiede .NET 8 SDK e python3 con Pillow.
# Su macOS firma con codesign, altrove con rcodesign (cargo install apple-codesign).
set -euo pipefail
cd "$(dirname "$0")"
OUT=dist/mac; APP="$OUT/DxStation.app"
rm -rf "$OUT"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
dotnet publish src/Mac -c Release -r osx-arm64 --self-contained true -nologo -v q -p:DebugType=none -o "$APP/Contents/MacOS"
for f in wwwroot data mac.js; do mv "$APP/Contents/MacOS/$f" "$APP/Contents/Resources/"; done
VER=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Mac/DxStation.Mac.csproj)
python3 -c "from PIL import Image; im=Image.open('src/App/app.ico').convert('RGBA'); im.resize((1024,1024), Image.LANCZOS).save('$APP/Contents/Resources/DxStation.icns')"
cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>DxStation</string>
  <key>CFBundleIdentifier</key><string>it.iu2bnl.dxstation</string>
  <key>CFBundleExecutable</key><string>DxStation</string>
  <key>CFBundleIconFile</key><string>DxStation</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VER</string>
  <key>CFBundleVersion</key><string>$VER</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSMicrophoneUsageDescription</key><string>DxStation ascolta l'audio della radio per decodificare i segnali.</string>
  <key>NSCameraUsageDescription</key><string>DxStation mostra il video dell'acquisitore HDMI della radio.</string>
  <key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
</dict></plist>
PLIST
chmod +x "$APP/Contents/MacOS/DxStation"
if [ "$(uname)" = Darwin ]; then codesign --force --deep --sign - "$APP"
else rcodesign sign "$APP" >/dev/null; fi
(cd "$OUT" && zip -qry DxStation-mac-arm64.zip DxStation.app)
echo "Fatto: $OUT/DxStation-mac-arm64.zip"
