# Manual de uso

> **Aún no se ha probado en el coche.** La aplicación se ha probado con un simulador y con la documentación
> pública. Hasta que superes las comprobaciones en tu coche, considera las lecturas **sin validar** y
> contrástalas con otra herramienta antes de cambiar una pieza.

## Antes de empezar

- **Con el coche parado**, en llano y con el freno de mano puesto. En marcha, la aplicación solo muestra y
  graba (modo conducción), y debe manejarla el acompañante.
- **Batería:** 12,4 V o más. Si no, conecta un cargador. Para sesiones largas, mejor con cargador.
- **Detente y desconecta** si se enciende un testigo nuevo, la tensión baja de 12,0 V o se repiten los errores
  de comunicación.
- La aplicación solo lee, salvo un botón: [borrar averías](#borrar-averías).
- Tus datos y sus copias llevan el bastidor del coche: son privados.

## Instalar

Necesitas un cable **K+DCAN con chip FTDI** (USB `0403:6001`). Los adaptadores ELM327 no sirven.

- **Ubuntu:** descomprime el paquete `obd-carscan-…-linux-x64.tar.gz` y ejecuta `./instalar.sh`. Pide la
  contraseña solo para la regla del cable y el grupo `dialout`; si te añade al grupo, cierra la sesión y vuelve
  a entrar. Queda como «OBD CarScan» en el menú. Para quitarlo, `./instalar.sh --quitar` (tus datos se
  conservan).
- **Windows** (solo se ha comprobado que arranca): descomprime y ejecuta `app\obd-carscan.exe`. Antes, pon la
  latencia del puerto COM del cable en 1 ms (Administrador de dispositivos).
- **Sin cable:** arranca con `--simulate` para conocer la aplicación con un coche inventado. Lo verás escrito en
  todas las pantallas.

Al arrancar se abre el navegador con una dirección que lleva una clave; también aparece en la terminal. Solo
funciona en este ordenador. Para cerrar, Ctrl+C en su terminal. Si hay varias pestañas, solo una tiene el
control: en las demás, «Tomar el control».

## Conectar por primera vez

En **Conexión**, tres pasos:

1. **Datos del E90 → «Generar perfil».** Descarga una base de datos pública (hace falta internet esta vez),
   comprueba su suma y la prepara en tu ordenador. Sin el perfil, las averías salen sin nombre. Ver
   [DATOS.md](DATOS.md).
2. **Cable en un USB.** Debe verse como FTDI FT232R, con latencia 1 ms. Si algo falla (permisos, latencia,
   `brltty`, `ModemManager`), aparece el aviso con la orden para arreglarlo.
3. **Cable en el coche**, en la toma OBD bajo el volante, con el **contacto puesto sin arrancar** (START/STOP sin
   pisar embrague ni freno). Si el cable tiene un interruptor para unir los pines 7 y 8, déjalo en D-CAN.

Pulsa «Conectar». Arriba verás «Conectado · DDE, N más» y la tensión de la batería.

**La primera vez**, apaga luces, clima y radio, escanea varias veces y comprueba que salen siempre las mismas
centralitas. Anota la variante de la DDE (en Centralitas → DDE).

## Averías

Pulsa **«Escanear»** (solo con el coche parado). Cada centralita queda en uno de estos estados:

| Estado | Significa |
|---|---|
| Sin averías | Leída y vacía |
| N averías | Leída; el color y el texto indican la más grave |
| Averías sin leer | Contestó, pero no se pudieron leer: **no se sabe si tiene** |
| No ha contestado | **No se sabe nada** de ella. «Reintentar» la vuelve a leer |
| Aún no escaneado | Todavía no se ha preguntado |

Cada avería muestra su código, el texto en español (traducción automática propia, con el original alemán
debajo), la gravedad y el estado:

- **Presente:** ocurre ahora y está guardada. **Pendiente:** ocurre, aún sin confirmar. **Guardada:** ocurrió y
  ahora no está. **No producida:** registrada sin haber llegado a ocurrir.
- **Gravedad**, orientativa y propia: *Alta*, presente con testigo encendido; *Media*, con testigo, presente, o
  repetida 5 veces o más; *Baja*, guardada o pendiente sin testigo; *Informativa*, no producida.

Al abrirla: apariciones, kilómetros de la primera y la última, datos del momento en que ocurrió, historial
entre escaneos y, en las más habituales del N47, una **ficha de causas y comprobaciones** (redacción propia, sin
revisar). El código P y el síntoma de la DDE se ven cuando declaras en Ajustes que coinciden con los de otra
herramienta.

Un código señala un circuito o un síntoma, **no una pieza rota**. Comprueba antes de cambiar nada; las fichas
enlazan a la vista en vivo de lo que conviene mirar.

En **Averías** puedes filtrar, **comparar dos escaneos** (nuevas, desaparecidas, las que siguen) y **descargar el
informe HTML** (imprímelo como PDF desde el navegador). El bastidor solo va en el informe si lo marcas.

## En vivo

- Paneles de motor, turbo y filtro de partículas, que puedes editar. Con el buscador añades cualquier parámetro
  de tu DDE (hasta 22 a la vez, 6 en gráfica, últimos 60 s o 5 min).
- Cada valor dice su antigüedad. Si lleva más de 2 s sin renovarse, se apaga y pone «sin actualizar».
- **«sin validar»**: compáralo con otro medio (cuadro, otra herramienta, multímetro) y, si coincide, pulsa
  «Contrastado en el coche».
- **Grabar:** sigue aunque cierres la pestaña; se detiene a las 4 horas o si la batería pasa un minuto por debajo
  de 11,8 V. «Marcar un momento» señala lo que notes. En «Grabaciones guardadas» las revisas, amplías y
  exportas a CSV.
- **Límites de aviso** (en Ajustes): los pones tú; la aplicación no conoce los de BMW.
- **Modo conducción:** se activa solo en cuanto el coche se mueve. Muestra cifras grandes y permite marcar.

## Mantenimiento

- **Intervalos de servicio** que guardan DDE, DSC, cuadro y climatizador. Compáralos con los del cuadro: aún no
  se ha hecho con este coche. La aplicación no los reinicia.
- **Filtro de partículas:** hollín (medido y simulado), distancias y regeneraciones según la DDE. **No puede saber
  si hay una regeneración en curso.**
- **Libro y recordatorios:** anota lo que haces y programa avisos por kilómetros o fecha. Se exporta e importa.
- En **Inicio**, la ficha del vehículo oculta el bastidor hasta que pulsas «Mostrar».

## Borrar averías

Es la **única escritura** y **no se puede deshacer**: borra las averías del módulo, los datos guardados con ellas
y los monitores de emisiones. No existe en airbag, DSC, EPS ni CAS. Léelo entero en
[ESCRITURAS.md](ESCRITURAS.md).

1. Solo aparece cuando en **Ajustes → Comprobaciones en tu coche** declaras que la aplicación lee bien (hito 2)
   y que tienes un cargador.
2. Apunta antes las averías (la aplicación guarda además una copia).
3. Con el coche y el motor parados, contacto puesto, abre la centralita → «Borrar averías…».
4. Revisa las condiciones, marca las confirmaciones, escribe el nombre del módulo y pulsa «Borrar» (la
   preparación vale 60 s).
5. Mira el resultado avería por avería. Las que sigan presentes volverán.

Si dice **«No se sabe si se ha borrado»**, no lo repitas sin más: lee el módulo y mira cómo está.

## Copia de seguridad

En **Ajustes → Copia de seguridad**:

- **«Descargar copia»** guarda escaneos, libro, grabaciones, ajustes y registro en un fichero.
- **«Restaurar una copia…»** (con el coche desconectado) sustituye todos los datos por los de la copia; los
  actuales se guardan antes en la carpeta de datos (`antes-de-restaurar-….sqlite`). Las comprobaciones del coche y
  el cargador no se restauran, y el perfil del E90 se genera de nuevo en cada equipo.

## Actividad y dónde están tus datos

**Actividad** recoge los avisos y un registro, que no se puede editar, de lo que se ha hecho en el coche.
«Exportar registro y telegramas» sirve para informar de un fallo (el bastidor y los números de serie van
ocultos; revísalo antes de compartirlo).

Todo se guarda en `~/.local/share/obd-carscan` (Windows: `%LOCALAPPDATA%\obd-carscan`); el simulador usa su
propia base de datos, `simulador.sqlite`.

## Si algo falla

| Lo que ves | Qué hacer |
|---|---|
| «Sin cable» / no aparece ningún puerto | `lsusb` debe mostrar `0403:6001`. Prueba otro USB y otro cable. Mira los avisos de Conexión |
| «Tu usuario no puede abrir el puerto» | `sudo usermod -aG dialout "$USER"`, cierra la sesión y vuelve a entrar |
| «La latencia del chip es … ms» | Ejecuta la orden que muestra el aviso y vuelve a enchufar el cable |
| «brltty» o «ModemManager» en marcha | Desactívalos con la orden del aviso si no los usas |
| «Cable listo, sin respuesta aún» o «El coche no contesta» | Contacto puesto; cable bien metido en la toma del coche; interruptor en D-CAN; batería cargada. Se reintenta solo |
| «Cable desconectado.» | Vuelve a enchufarlo: se reconecta solo |
| Una centralita «No ha contestado» | «Reintentar». Si nunca contesta, no se sabe si tiene averías (o tu coche no la lleva) |
| El perfil no se genera | Comprueba internet. Si no coincide la suma, inténtalo más tarde |
| «El puerto 8720 está ocupado» | La aplicación ya está abierta, o arranca con `--port 8721` |
| «Abre la dirección que muestra el servicio» | La clave cambia al reiniciar: usa la dirección nueva de la terminal |
| «Otra ventana tiene el control» | «Tomar el control» |
| «Borrar averías no está disponible: …» | El texto dice qué falta (cargador, motor parado, conexión…) |

Si algo no cuadra con lo que ves en el coche, fíate del coche y no borres nada.
