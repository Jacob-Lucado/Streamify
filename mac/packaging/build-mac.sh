#!/bin/bash
# Builds a Mac app (.app inside a .dmg) on a macOS machine. Used by the release workflow.
# build-mac.sh <csproj> <exe name> <app name> <bundle id> <category> <apple events text> <icon png> <version> <arm64|x64> <dmg path>
set -euo pipefail
PROJ=$1; EXE=$2; NAME=$3; BUNDLE=$4; CATEGORY=$5; EVENTS=$6; ICON=$7; VERSION=$8; ARCH=$9; DMG=${10}
HERE=$(cd "$(dirname "$0")" && pwd)
WORK=$(mktemp -d)

dotnet publish "$PROJ" -c Release -r "osx-$ARCH" --self-contained true -p:Version="$VERSION" -p:UseAppHost=true -o "$WORK/out"

APP="$WORK/stage/$NAME.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$WORK/out/." "$APP/Contents/MacOS/"
sed -e "s|__NAME__|$NAME|g" -e "s|__DISPLAY__|$NAME|g" -e "s|__BUNDLEID__|$BUNDLE|g" -e "s|__EXE__|$EXE|g" \
    -e "s|__VERSION__|$VERSION|g" -e "s|__CATEGORY__|$CATEGORY|g" -e "s|__APPLEEVENTS__|$EVENTS|g" "$HERE/Info.plist" > "$APP/Contents/Info.plist"

# the Dock icon, in every size macOS asks for
SET="$WORK/AppIcon.iconset"; mkdir -p "$SET"
for s in 16 32 128 256 512; do
  sips -z $s $s "$ICON" --out "$SET/icon_${s}x${s}.png" >/dev/null
  d=$((s * 2)); sips -z $d $d "$ICON" --out "$SET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$SET" -o "$APP/Contents/Resources/AppIcon.icns"

chmod +x "$APP/Contents/MacOS/$EXE"
# signed for this Mac only (no Apple developer certificate), which Apple Silicon needs to run it at all
codesign --force --deep --sign - "$APP"

ln -s /Applications "$WORK/stage/Applications"
rm -f "$DMG"
hdiutil create -volname "$NAME" -srcfolder "$WORK/stage" -ov -format UDZO "$DMG"
echo "Built $DMG"
