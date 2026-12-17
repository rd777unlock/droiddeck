#!/usr/bin/env bash
set -euo pipefail

echo "=== Instalando DroidDeck 2.9.0 para Linux (x64) ==="
INSTALL_DIR="$HOME/.local/opt/droiddeck"
BIN_DIR="$HOME/.local/bin"
APP_DIR="$HOME/.local/share/applications"

mkdir -p "$INSTALL_DIR" "$BIN_DIR" "$APP_DIR"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"

cp "$SCRIPT_DIR/droiddeck" "$INSTALL_DIR/droiddeck"
cp "$SCRIPT_DIR/DroidDeck.Mcp" "$INSTALL_DIR/DroidDeck.Mcp"
chmod +x "$INSTALL_DIR/droiddeck" "$INSTALL_DIR/DroidDeck.Mcp"
ln -sf "$INSTALL_DIR/droiddeck" "$BIN_DIR/droiddeck"
ln -sf "$INSTALL_DIR/DroidDeck.Mcp" "$BIN_DIR/droiddeck-mcp"

cat > "$APP_DIR/droiddeck.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=DroidDeck 2.9
Comment=Android, iPhone, Kernels, Flash e IA Local
Exec=$INSTALL_DIR/droiddeck
Terminal=false
Categories=Utility;Development;
EOF

echo "Dependencias opcionais recomendadas:"
echo "  Ubuntu/Debian: sudo apt install android-tools-adb android-tools-fastboot scrcpy libimobiledevice-utils heimdall-flash"
echo "  Arch/Manjaro:  sudo pacman -S android-tools scrcpy libimobiledevice heimdall"
echo ""
echo "Instalacao concluida! Execute: droiddeck"
