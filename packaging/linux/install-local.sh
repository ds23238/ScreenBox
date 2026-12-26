#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
BIN_DIR="${HOME}/.local/share/screenbox"
APP_DIR="${HOME}/.local/share/applications"
ICON_DIR="${HOME}/.local/share/icons/hicolor/256x256/apps"
LINK_DIR="${HOME}/.local/bin"

dotnet publish "$REPO_ROOT/Screenbox.App/Screenbox.App.csproj" -c Release -r linux-x64 --no-self-contained -o "$BIN_DIR"
chmod +x "$BIN_DIR/Screenbox"

mkdir -p "$APP_DIR" "$ICON_DIR" "$LINK_DIR"
cp "$REPO_ROOT/Screenbox.App/Assets/AppIcon.png" "$ICON_DIR/screenbox.png"
sed "s|^Exec=screenbox|Exec=$LINK_DIR/screenbox|" "$SCRIPT_DIR/screenbox.desktop" > "$APP_DIR/screenbox.desktop"
ln -sf "$BIN_DIR/Screenbox" "$LINK_DIR/screenbox"

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database "$APP_DIR" || true
fi

echo "Screenbox installed locally to $BIN_DIR (launcher: $LINK_DIR/screenbox)"
