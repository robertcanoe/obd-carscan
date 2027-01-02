#!/usr/bin/env bash
# Instala OBD CarScan en tu carpeta personal y prepara Linux para el cable K+DCAN y el adaptador OBDLink.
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

# Por la ruta del ejecutable y no por el nombre: así no se confunde con otra copia ni con este mismo script.
en_marcha() {
    local pid
    for pid in $(pgrep -u "$usuario" obd-carscan || true); do
        case "$(readlink "/proc/$pid/exe" 2>/dev/null || true)" in
            "$programa"/*) return 0 ;;
        esac
    done
    return 1
}

if en_marcha; then
    echo "OBD CarScan está abierto. Ciérralo (en Ajustes, o cerrando su terminal) y vuelve a ejecutar esto." >&2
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
# Primero al lado: si la copia falla (disco lleno), lo que hubiera instalado sigue funcionando.
nuevo="$programa.nuevo"
rm -rf "$nuevo"
mkdir -p "$nuevo" "$(dirname "$orden")" "$(dirname "$acceso")"
cp -R "$aqui/app/." "$nuevo/"
rm -rf "$programa"
mv "$nuevo" "$programa"
ln -sfn "$programa/obd-carscan" "$orden"
cat > "$acceso" <<DESKTOP
[Desktop Entry]
Type=Application
Name=OBD CarScan
Comment=Diagnóstico del BMW 320d E90, el 318d F31 y el Škoda Rapid 1.2 TSI
Exec="$programa/obd-carscan" --menu
Icon=$programa/wwwroot/favicon.svg
Terminal=true
Categories=Utility;
DESKTOP

if ! cmp -s "$aqui/99-kdcan.rules" "$regla"; then
    echo
    echo "Voy a poner la latencia del cable, o del adaptador, a 1 ms con una regla de udev en $regla (pide tu contraseña)."
    sudo install -m 0644 "$aqui/99-kdcan.rules" "$regla"
    sudo udevadm control --reload
    # También para un cable que ya estuviera enchufado.
    sudo udevadm trigger --action=add --subsystem-match=usb-serial
fi

en_dialout() { tr ' ' '\n' | grep -qx dialout; }

reiniciar=no
if ! getent group dialout > /dev/null; then
    echo
    echo "Este sistema no tiene el grupo dialout: mira de qué grupo es el puerto con «ls -l /dev/ttyUSB0» y añádete a él."
elif ! id -nG "$usuario" | en_dialout; then
    echo
    echo "Voy a añadirte al grupo dialout para que puedas abrir el cable o el adaptador (pide tu contraseña)."
    sudo usermod -aG dialout "$usuario"
    reiniciar=si
elif ! id -nG | en_dialout; then
    # Ya tiene el permiso, pero esta sesión empezó antes de dárselo.
    reiniciar=si
fi

echo
echo "Instalado. Ábrelo desde el menú de aplicaciones («OBD CarScan») o con: $orden"
if [ "$reiniciar" = si ]; then
    echo
    echo "IMPORTANTE: reinicia el ordenador antes de conectar nada. Hasta entonces no tendrás permiso para abrir el puerto"
    echo "(cerrar la sesión no siempre basta). El resto de la aplicación ya funciona."
fi
