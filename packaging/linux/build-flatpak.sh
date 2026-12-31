#!/usr/bin/env bash
set -euo pipefail

# Usage: build-flatpak.sh <publish_dir> <version> <arch: x64|arm64> <output_dir>
PUBLISH_DIR="${1:?Publish directory required}"
VERSION="${2:?Version required}"
ARCH="${3:?Architecture (x64|arm64) required}"
OUTPUT_DIR="${4:?Output directory required}"

APP_ID="io.github.jav76.ParityProof"
RUNTIME="org.freedesktop.Platform"
RUNTIME_VERSION="26.08"
RUNTIME_REPO="https://dl.flathub.org/repo/flathub.flatpakrepo"
SOURCE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [ "$ARCH" = "x64" ]; then
    FLATPAK_ARCH="x86_64"
elif [ "$ARCH" = "arm64" ]; then
    FLATPAK_ARCH="aarch64"
else
    echo "Unsupported architecture: $ARCH" >&2
    exit 1
fi

if [[ "$VERSION" == *-* ]]; then
    BRANCH="beta"
    RELEASE_TYPE="development"
else
    BRANCH="stable"
    RELEASE_TYPE="stable"
fi

BUNDLE="$OUTPUT_DIR/ParityProof-v${VERSION}-linux-${ARCH}.flatpak"
WORK_DIR=$(mktemp -d -t "parityproof-flatpak-XXXXXX")
trap 'rm -rf "$WORK_DIR"' EXIT

BUILD_DIR="$WORK_DIR/build"
REPO_DIR="$WORK_DIR/repo"

# The app is already compiled, so the runtime stands in for the much larger SDK.
flatpak build-init --arch="$FLATPAK_ARCH" "$BUILD_DIR" "$APP_ID" "$RUNTIME" "$RUNTIME" "$RUNTIME_VERSION"

INSTALL_DIR="$BUILD_DIR/files/lib/parityproof"
BIN_DIR="$BUILD_DIR/files/bin"
DESKTOP_FILE="$BUILD_DIR/files/share/applications/$APP_ID.desktop"
METAINFO_FILE="$BUILD_DIR/files/share/metainfo/$APP_ID.metainfo.xml"
CATALOG_FILE="$BUILD_DIR/files/share/app-info/xmls/$APP_ID.xml.gz"

mkdir -p "$INSTALL_DIR" "$BIN_DIR"
mkdir -p "$(dirname "$DESKTOP_FILE")" "$(dirname "$METAINFO_FILE")" "$(dirname "$CATALOG_FILE")"

# Copy published binaries and libraries (exclude debug symbols)
cp -r "$PUBLISH_DIR"/* "$INSTALL_DIR"/
rm -f "$INSTALL_DIR"/*.pdb "$INSTALL_DIR"/*.dbg

# Ensure executable permissions
chmod 755 "$INSTALL_DIR/ParityProof.App"

# Create launcher script in /app/bin
cat << 'LAUNCHER' > "$BIN_DIR/parityproof"
#!/bin/sh
exec /app/lib/parityproof/ParityProof.App "$@"
LAUNCHER
chmod 755 "$BIN_DIR/parityproof"

# There is no Icon entry until the project has its own icon.
sed 's|^Exec=.*|Exec=parityproof|' "$SOURCE_DIR/parityproof.desktop" > "$DESKTOP_FILE"
sed -e "s|@VERSION@|$VERSION|" -e "s|@DATE@|$(date -u +%Y-%m-%d)|" -e "s|@TYPE@|$RELEASE_TYPE|" \
    "$SOURCE_DIR/$APP_ID.metainfo.xml" > "$METAINFO_FILE"

# Flatpak reads the version it lists from this catalog. appstreamcli would write it, but only for apps with an icon.
{
    echo '<?xml version="1.0" encoding="UTF-8"?>'
    echo "<components version=\"1.0\" origin=\"$APP_ID\">"
    tail -n +2 "$METAINFO_FILE"
    echo '</components>'
} | gzip -n > "$CATALOG_FILE"
chmod 644 "$DESKTOP_FILE" "$METAINFO_FILE" "$CATALOG_FILE"

# ldd also succeeds when a library is missing, so its output is what counts.
LDD_OUTPUT=$(flatpak build "$BUILD_DIR" sh -c 'cd /app/lib/parityproof && ldd ./ParityProof.App ./*.so')
echo "$LDD_OUTPUT"
if grep -q "not found" <<< "$LDD_OUTPUT"; then
    echo "The $RUNTIME $RUNTIME_VERSION runtime lacks a library that ParityProof needs." >&2
    exit 1
fi

# X11 is the only display protocol the app uses. Cards and backups must be reachable directly, not through the
# document portal, or a check could read a stale copy from memory.
flatpak build-finish "$BUILD_DIR" \
    --command=parityproof \
    --socket=x11 \
    --share=ipc \
    --device=dri \
    --filesystem=home \
    --filesystem=/media \
    --filesystem=/run/media \
    --filesystem=/mnt

flatpak build-export --arch="$FLATPAK_ARCH" --subject="ParityProof $VERSION" "$REPO_DIR" "$BUILD_DIR" "$BRANCH"

mkdir -p "$OUTPUT_DIR"
flatpak build-bundle --arch="$FLATPAK_ARCH" --runtime-repo="$RUNTIME_REPO" "$REPO_DIR" "$BUNDLE" "$APP_ID" "$BRANCH"
echo "Generated $BUNDLE"
