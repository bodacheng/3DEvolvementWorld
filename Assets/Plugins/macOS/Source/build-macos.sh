#!/bin/sh
# Rebuild the universal plugin without reading or requesting access to Photos.
set -eu
AD_SOURCE_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
AD_BUNDLE_DIR="$AD_SOURCE_DIR/../AlbumDreamPhotos.bundle"
mkdir -p "$AD_BUNDLE_DIR/Contents/MacOS" "$AD_BUNDLE_DIR/Contents/Resources"
xcrun --sdk macosx clang++ -fobjc-arc -std=c++17 -O2 -bundle \
  -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 \
  -framework AppKit -framework Photos -framework ImageIO -framework Vision \
  "$AD_SOURCE_DIR/AlbumDreamPhotos.mm" \
  -o "$AD_BUNDLE_DIR/Contents/MacOS/AlbumDreamPhotos"
cat > "$AD_BUNDLE_DIR/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>AlbumDreamPhotos</string>
<key>CFBundleIdentifier</key><string>local.albumdream.photos</string>
<key>CFBundlePackageType</key><string>BNDL</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>11.0</string>
</dict></plist>
PLIST
shasum -a 256 "$AD_SOURCE_DIR/AlbumDreamPhotos.mm" | awk '{print $1}' > "$AD_BUNDLE_DIR/Contents/Resources/source.sha256"
codesign --force --sign - "$AD_BUNDLE_DIR"
