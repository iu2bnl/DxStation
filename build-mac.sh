#!/bin/bash
# Crea DxStation.app per i Mac con chip Apple. Richiede .NET 8 SDK (fuori da macOS anche python3 con Pillow).
# Su macOS firma con codesign (certificato "DxStation firma" del Portachiavi se c'è, altrimenti ad-hoc),
# altrove con rcodesign (cargo install apple-codesign).
set -euo pipefail
cd "$(dirname "$0")"
OUT=dist/mac; APP="$OUT/DxStation.app"
rm -rf "$OUT"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
# la versione è una sola, quella del progetto Windows
VER=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/App/DxStation.csproj)
[ -n "$VER" ] || { echo "Versione non trovata"; exit 1; }
dotnet publish src/Mac -c Release -r osx-arm64 --self-contained true -nologo -v q -p:DebugType=none -p:Version="$VER" -o "$APP/Contents/MacOS"
for f in wwwroot data mac.js; do mv "$APP/Contents/MacOS/$f" "$APP/Contents/Resources/"; done
ICNS="$APP/Contents/Resources/DxStation.icns"
if [ "$(uname)" = Darwin ]; then
  # sips non sa più scrivere .icns sui macOS recenti (errore 13): si passa da un iconset con iconutil
  sips -s format png -z 1024 1024 src/App/app.ico --out "$OUT/icona.png" >/dev/null
  IS="$OUT/DxStation.iconset"; mkdir -p "$IS"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$OUT/icona.png" --out "$IS/icon_${s}x${s}.png" >/dev/null
    sips -z $((s*2)) $((s*2)) "$OUT/icona.png" --out "$IS/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$IS" -o "$ICNS"
  rm -rf "$IS" "$OUT/icona.png"
else
  python3 -c "from PIL import Image; Image.open('src/App/app.ico').convert('RGBA').resize((1024,1024), Image.LANCZOS).save('$ICNS')"
fi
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
if [ "$(uname)" = Darwin ]; then
  # Firma e zip in una cartella temporanea: in iCloud gli attributi estesi tornano durante la firma
  # e codesign la rifiuta. Le .dll in Contents/MacOS hanno la firma negli attributi estesi
  # (com.apple.cs.*): zip li perde e l'app estratta risulta danneggiata, ditto li conserva.
  TMP=$(mktemp -d); trap 'rm -rf "$TMP"' EXIT
  ditto --norsrc --noextattr "$APP" "$TMP/DxStation.app"
  # Con il certificato "DxStation firma" del Portachiavi l'identità dell'app resta la stessa da una
  # versione all'altra e il Portachiavi non richiede la password a ogni aggiornamento. Senza
  # certificato si firma ad-hoc: funziona, ma ogni build è un'app nuova per il Portachiavi.
  SIGN_ID=${DXSTATION_SIGN_ID:-$(security find-identity -p codesigning 2>/dev/null | awk '/"DxStation firma"/ {print $2; exit}')}
  if [ -n "$SIGN_ID" ]; then echo "Firma con il certificato DxStation firma ($SIGN_ID)"
  else SIGN_ID=-; echo "Certificato DxStation firma non trovato: firma ad-hoc"; fi
  codesign --force --deep --sign "$SIGN_ID" "$TMP/DxStation.app"
  codesign --verify --deep --strict "$TMP/DxStation.app"
  (cd "$TMP" && ditto -c -k --keepParent DxStation.app DxStation-mac-arm64.zip)
  rm -rf "$APP"; ditto "$TMP/DxStation.app" "$APP"; mv "$TMP/DxStation-mac-arm64.zip" "$OUT/"
else
  rcodesign sign "$APP" >/dev/null
  (cd "$OUT" && zip -qry DxStation-mac-arm64.zip DxStation.app)
fi
echo "Fatto: $OUT/DxStation-mac-arm64.zip"
