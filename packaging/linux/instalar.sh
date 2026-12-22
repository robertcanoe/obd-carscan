#!/usr/bin/env bash
# Instala OBD CarScan en tu carpeta personal y prepara Linux para el cable K+DCAN.
#
#   ./instalar.sh            instala o actualiza
#   ./instalar.sh --quitar   desinstala el programa (los datos se conservan)
#
# Solo pide la contraseña (sudo) para la regla del cable y el grupo dialout, y dice antes para qué.
set -euo pipefail

: "${HOME:?No hay carpeta personal}"
aqui="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
datos="${XDG_DATA_HOME:-$HOME/.local/share}"
programa="$HOME/.local/lib/obd-carscan"
orden="$HOME/.local/bin/obd-carscan"
acceso="$datos/applications/obd-carscan.desktop"
regla=/etc/udev/rules.d/99-kdcan.rules
usuario="$(id -un)"

if [ "$(id -u)" = 0 ]; then
    echo "Ejecútalo con tu usuario, no con sudo: pedirá la contraseña cuando la necesite." >&2
    exit 1
fi

if [ "${1:-}" = "--quitar" ]; then
    rm -rf "$programa"
    rm -f "$orden" "$acceso"
    echo "Desinstalado. Tus datos siguen en $datos/obd-carscan."
    if [ -f "$regla" ]; then
        echo "La regla del cable sigue puesta; para quitarla: sudo rm $regla"
    fi
    exit 0
fi

if [ ! -x "$aqui/app/obd-carscan" ]; then
    echo "No encuentro app/obd-carscan junto a este script. Ejecútalo desde el paquete descomprimido." >&2
    exit 1
fi

echo "Copiando el programa a $programa"
rm -rf "$programa"
mkdir -p "$programa" "$(dirname "$orden")" "$(dirname "$acceso")"
cp -R "$aqui/app/." "$programa/"
ln -sfn "$programa/obd-carscan" "$orden"
cat > "$acceso" <<DESKTOP
[Desktop Entry]
Type=Application
Name=OBD CarScan
Comment=Diagnóstico del BMW 320d E90
Exec="$programa/obd-carscan"
Icon=$programa/wwwroot/favicon.svg
Terminal=true
Categories=Utility;
DESKTOP

if ! cmp -s "$aqui/99-kdcan.rules" "$regla"; then
    echo
    echo "Voy a poner la latencia del cable a 1 ms con una regla de udev en $regla (pide tu contraseña)."
    sudo install -m 0644 "$aqui/99-kdcan.rules" "$regla"
    sudo udevadm control --reload
fi

if ! id -nG "$usuario" | tr ' ' '\n' | grep -qx dialout; then
    echo
    echo "Voy a añadirte al grupo dialout para que puedas abrir el cable (pide tu contraseña)."
    sudo usermod -aG dialout "$usuario"
    echo "Cierra la sesión y vuelve a entrar antes de conectar el cable."
fi

echo
echo "Instalado. Ábrelo desde el menú de aplicaciones («OBD CarScan») o con: $orden"
