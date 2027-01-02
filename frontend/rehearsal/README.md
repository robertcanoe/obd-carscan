# Ensayo con un cable y un adaptador emulados

Prueba la aplicación **instalada** en Ubuntu 24.04, con el controlador real de Linux (`ftdi_sio`), udev y los permisos de verdad,
sin tener ni el cable ni el adaptador. QEMU emula el chip FTDI y detrás se pone un coche inventado del simulador: el E90 y el F31 con
un cable K+DCAN, y el Škoda Rapid con un OBDLink EX. No sustituye a nada de verdad: el chip emulado es otra revisión (FT232B), no
tiene los defectos de una copia y no dice ser un OBDLink, así que al adaptador hay que elegirlo a mano, como a un ELM327.

Es una sesión entera, desde el navegador: actualizar desde la versión anterior, instalar, conectar con cada botón, comprobar el
cable, escanear, desenchufar en mal momento, compartir el puerto con otro programa, intentar escribir por la API, restaurar una
copia, desinstalar y cambiar de coche. Comprueba, en el registro de lo que ha salido del ordenador, que a cada coche solo le han
llegado lecturas conocidas.

## La máquina virtual

Un Ubuntu 24.04 con SSH por clave y `sudo` sin contraseña. La imagen de servidor no trae el controlador del chip: instala
`linux-modules-extra-$(uname -r)`. Arráncala con el puerto USB en el que se enchufará el cable:

```bash
qemu-system-x86_64 -enable-kvm -m 3072 -smp 2 -drive file=ubuntu-24.04.qcow2,if=virtio \
  -netdev user,id=red,hostfwd=tcp:127.0.0.1:2222-:22 -device virtio-net-pci,netdev=red \
  -device qemu-xhci,id=usb \
  -chardev socket,id=cable,path=/tmp/cable.sock,server=on,wait=off -device usb-serial,chardev=cable,bus=usb.0
```

**Usa una máquina que no te importe:** el ensayo instala y desinstala la aplicación en ella, y borra los datos que tuviera.

## Lanzarlo

```bash
python3 scripts/package.py linux-x64                                        # el paquete que se va a ensayar
dotnet build service/tools/CableBridge -c Release                           # lo que hay detrás del chip
dotnet build service/tools/DemoData -c Release
dotnet service/tools/DemoData/bin/Release/net10.0/obd-carscan-demo-data.dll /tmp/perfil.sqlite

cd frontend
export ENSAYO_SSH="-p 2222 -i ~/.ssh/ensayo prueba@127.0.0.1"               # cómo entrar en la máquina
export ENSAYO_CABLE=/tmp/cable.sock
export ENSAYO_PAQUETE=$PWD/../artifacts/obd-carscan-2.3.0-linux-x64.tar.gz
export ENSAYO_PERFIL=/tmp/perfil.sqlite
export ENSAYO_ANTERIOR=~/obd-carscan-2.2.0-linux-x64.tar.gz                 # opcional: desde qué versión actualizar
export ENSAYO_LARGO=1                                                       # opcional: incluye la pausa de cinco minutos
pnpm rehearsal --trace off
pnpm rehearsal --trace off -g F31                                           # solo el 318d F31
pnpm rehearsal --trace off -g Škoda                                         # solo el Škoda, con su adaptador
```
