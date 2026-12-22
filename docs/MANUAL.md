# Manual de uso

> **Aún no se ha probado en el coche.** La aplicación se ha probado con un simulador, con grabaciones públicas y con
> las tablas de BMW. Hasta que superes las comprobaciones en tu coche, considera las lecturas **sin validar** y
> contrástalas con otra herramienta antes de cambiar una pieza.

## Antes de empezar

- **Con el coche parado**, en llano y con el freno de mano puesto. En marcha, la aplicación solo muestra y
  graba (modo conducción), y debe manejarla el acompañante.
- **Batería:** 12,4 V o más. Si no, conecta un cargador. Para sesiones largas, mejor con cargador.
- **Detente y desconecta** si se enciende un testigo nuevo, aparece el aviso «Batería baja» (menos de 12,0 V) o se
  repiten los errores de comunicación.
- La aplicación solo lee, salvo un botón: [borrar averías](#borrar-averías).
- Tus datos y sus copias llevan el bastidor del coche: son privados.

## Instalar

Necesitas un cable **K+DCAN con chip FTDI** (USB `0403:6001`). Los adaptadores ELM327 no sirven.

- **Ubuntu:** descomprime el paquete `obd-carscan-…-linux-x64.tar.gz` y ejecuta `./instalar.sh`. Pide la
  contraseña solo para la regla del cable y el grupo `dialout`. **La primera vez te añade a ese grupo y te pide
  reiniciar el ordenador:** hazlo antes de usar el cable. Las siguientes no hace falta. Queda como «OBD CarScan»
  en el menú.
- **Actualizar:** cierra el programa y ejecuta el `./instalar.sh` del paquete nuevo. **Quitarlo:**
  `./instalar.sh --quitar`. En los dos casos tus datos se conservan.
- **Windows** (solo se ha comprobado que arranca): descomprime y ejecuta `app\obd-carscan.exe`. Antes, pon la
  latencia del puerto COM del cable en 1 ms (Administrador de dispositivos).
- **Sin cable:** arranca con `--simulate` para conocer la aplicación con un coche inventado. Lo verás escrito en
  todas las pantallas y en todo lo que descargues.

Al arrancar se abre el navegador con una dirección que lleva una clave; también aparece en la terminal. Solo
funciona en este ordenador. Para cerrar, Ctrl+C en su terminal. Si hay varias pestañas, solo una tiene el
control: en las demás, «Tomar el control».

## Conectar por primera vez

En **Conexión**, tres pasos:

1. **Datos del E90 → «Generar perfil».** Descarga una base de datos pública (hace falta internet esta vez),
   comprueba su suma y la prepara en tu ordenador. Sin el perfil, las averías salen sin nombre. Si vienes de una
   versión anterior, genéralo otra vez. Ver [DATOS.md](DATOS.md).
2. **Cable en un USB.** Aparece solo, al cabo de unos segundos. Lo normal es que diga FT232R, revisión 6.00 y
   latencia 1 ms. Si algo falla (permisos, latencia, otro programa que lo está usando), lo dice y cómo arreglarlo.
   **Que se identifique como FT232R no demuestra que sea auténtico:** las copias se identifican igual.
3. **Cable en el coche**, en la toma OBD bajo el volante, con el **contacto puesto sin arrancar** (START/STOP sin
   pisar embrague ni freno). Si el cable tiene un interruptor para unir los pines 7 y 8, déjalo en D-CAN.

Pulsa «Conectar». Arriba verás «Conectado · DDE» y la tensión de la batería. Si hay varios cables, elige el del
coche con «Usar este cable»; la próxima vez lo recordará.

**La primera vez**, apaga luces, clima y radio, escanea varias veces y comprueba que salen siempre las mismas
centralitas. Anota la variante de la DDE (en Centralitas → DDE).

### Qué le pregunta al coche, y cuándo

- **Por su cuenta, la aplicación solo habla con la DDE** (el motor), cada 2 segundos: quién es, tensión, velocidad y
  régimen. A las demás centralitas solo les pregunta cuando tú escaneas.
- **Si el coche no contesta** (contacto quitado), pregunta cada vez menos y, a los **5 minutos, deja de preguntar**
  para no mantenerlo despierto. Verás «búsqueda en pausa». Pon el contacto y pulsa «Volver a buscar el coche».
- **Sin ninguna ventana abierta** no pregunta nada, salvo que haya una grabación en marcha.
- Aun así, no dejes el cable enchufado al coche cuando no lo uses.

## Averías

Pulsa **«Escanear»**. Un escaneo pregunta también al airbag, a los frenos y a la dirección, así que **solo se hace
con el coche parado**:

- Si la DDE dice que se mueve, no empieza. Si arrancas a la mitad, se detiene.
- Si la DDE no da la velocidad, te pregunta si el coche está parado. Confírmalo solo si lo está.
- Si la DDE no contesta, pon el contacto. Si ya lo está, «Preguntar a las demás» escanea el resto: una DDE muda
  también es una avería.

Cada centralita queda en uno de estos estados:

| Estado | Significa |
|---|---|
| Sin averías | Leída y vacía |
| N averías | Leída; el color y el texto indican la más grave |
| Averías sin leer | Contestó, pero no se pudieron leer: **no se sabe si tiene** |
| No ha contestado | **No se sabe nada** de ella. «Reintentar» la vuelve a leer |
| Aún no escaneado | Todavía no se ha preguntado |

Las centralitas que tu coche puede no llevar solo aparecen si contestan.

### Cómo leer una avería

El título dice **el sitio y, si BMW la da, la causa concreta**: «Sistema del filtro de partículas: resistencia al paso
demasiado alta (filtro obstruido)». Debajo está el original alemán. La traducción es automática y propia.

- **Presente:** ocurre ahora y está guardada. **Pendiente:** ocurre, aún sin confirmar. **Guardada:** ocurrió y
  ahora no está. **No producida:** registrada sin haber llegado a ocurrir.
- **«Es de las averías que pueden encender un testigo»** no significa que esté encendido ahora: mira el cuadro.
- **Gravedad**, orientativa y propia: *Alta*, presente y de las que encienden un testigo; *Media*, de las que
  encienden un testigo, presente, o repetida 5 veces o más; *Baja*, guardada o pendiente y sin testigo;
  *Informativa*, no producida.

Al abrirla: apariciones, kilómetros de la primera y la última, datos del momento en que ocurrió, historial
entre escaneos y, en las más habituales del N47, una **ficha de causas y comprobaciones** (redacción propia, sin
revisar). El código P de la DDE se ve cuando declaras en Ajustes que coincide con el de otra herramienta.

Un código señala un circuito o un síntoma, **no una pieza rota**. Comprueba antes de cambiar nada; las fichas
enlazan a la vista en vivo de lo que conviene mirar.

En **Averías** puedes filtrar, **comparar dos escaneos** del mismo coche (nuevas, desaparecidas, las que siguen) y
**descargar el informe HTML** (imprímelo como PDF desde el navegador). El bastidor solo va en el informe si lo
marcas. El informe avisa si la batería estaba baja: con poca tensión salen averías que no son reales.

## En vivo

- Paneles de motor, turbo y filtro de partículas, que puedes editar. Con el buscador añades cualquier parámetro
  de tu DDE (hasta 22 a la vez, 6 en gráfica, últimos 60 s o 5 min).
- Cada valor dice su antigüedad. Si lleva más de 2 s sin renovarse, se apaga y pone «sin actualizar».
- **«sin validar»**: compáralo con otro medio (cuadro, otra herramienta, polímetro) y, si coincide, pulsa
  «Contrastado en el coche». Vale para ese coche y esa variante. La velocidad pide haberla visto a 20 km/h o más, y
  el régimen, a 500 rpm o más.
- **Grabar:** sigue aunque cierres la pestaña; se detiene a las 4 horas, si el coche lleva 10 minutos callado o si la
  batería pasa un minuto por debajo de 11,8 V. «Marcar un momento» señala lo que notes. En «Grabaciones guardadas»
  las revisas, amplías y exportas a CSV.
- **Límites de aviso** (en Ajustes): los pones tú; la aplicación no conoce los de BMW.
- **Modo conducción:** se activa solo en cuanto el coche se mueve. Muestra cifras grandes y permite marcar.

## Mantenimiento

- **Intervalos de servicio** que guardan DDE, DSC, cuadro y climatizador. Compáralos con los del cuadro: aún no
  se ha hecho con este coche. La aplicación no los reinicia.
- **Filtro de partículas:** masa de hollín en el filtro y según el modelo de la DDE, distancias y regeneraciones. **No
  puede saber si hay una regeneración en curso.**
- **Libro y recordatorios:** anota lo que haces y programa avisos por kilómetros o fecha. Se exporta e importa.
- En **Inicio**, la ficha del vehículo oculta el bastidor hasta que pulsas «Mostrar».

La aplicación distingue coches por su bastidor. Si conectas otro, no mezcla sus lecturas con las del tuyo.

## Borrar averías

Es la **única escritura** y **no se puede deshacer**: borra las averías del módulo, los datos guardados con ellas
y los monitores de emisiones. Solo existe en siete módulos; nunca en airbag, frenos, dirección ni arranque. Léelo
entero en [ESCRITURAS.md](ESCRITURAS.md).

1. Antes, en **Ajustes → Comprobaciones en tu coche**: declara que la aplicación lee bien (cada casilla pide una
   lectura guardada de tu coche) y que tienes un cargador. Contrasta también la tensión, la velocidad y el régimen
   en «En vivo».
2. Apunta las averías (la aplicación guarda además una copia con su detalle).
3. Con el coche y el motor parados, el contacto puesto y el **cargador conectado y encendido** (13,0 V o más), abre
   la centralita → «Borrar averías…». El primer borrado se hace en un módulo de confort: teléfono, techo, radio o
   climatización.
4. Revisa las condiciones, marca las confirmaciones, escribe el nombre del módulo y pulsa «Borrar» (la
   preparación vale 60 s).
5. Mira el resultado avería por avería. Las que sigan presentes volverán.

Si dice **«No se sabe si se ha borrado»** o **«No lo ha borrado todo»**, no lo repitas sin más: lee el módulo y mira
cómo está. El resultado queda a la vista en la centralita como «Último borrado».

## Copia de seguridad

En **Ajustes → Copia de seguridad**:

- **«Descargar copia»** guarda escaneos, libro, grabaciones, ajustes y registro en un fichero.
- **«Restaurar una copia…»** (con el coche desconectado) sustituye todos los datos por los de la copia; los
  actuales se guardan antes en la carpeta de datos (`antes-de-restaurar-….sqlite`). Las comprobaciones hechas en tu
  coche y el cargador no se restauran, y el perfil del E90 se genera de nuevo en cada equipo.
- Una copia hecha con el simulador se llama `SIMULADO-…` y **solo se restaura en el simulador**, y al revés.

## Actividad y dónde están tus datos

**Actividad** recoge los avisos y un registro, que no se puede editar, de lo que se ha hecho en el coche.
«Exportar registro y telegramas» sirve para informar de un fallo (los bastidores y los números de serie van
ocultos; revísalo antes de compartirlo).

Todo se guarda en `~/.local/share/obd-carscan` (Windows: `%LOCALAPPDATA%\obd-carscan`), en una carpeta que en Linux
solo puede leer tu usuario. El simulador usa su propia base de datos, `simulador.sqlite`.

## Si algo falla

| Lo que ves | Qué hacer |
|---|---|
| «Sin cable» / no aparece ningún puerto | Prueba otro USB. `lsusb` debe mostrar `0403:6001`; si no sale nada, el cable está averiado |
| «Tu usuario no puede abrir el puerto» | Haz lo que dice el aviso (`sudo usermod -aG dialout "$USER"`) y **reinicia el ordenador**: cerrar la sesión no siempre basta |
| «El cable lo está usando otro programa» | Cierra el programa que nombra. Se reconecta solo en cuanto quede libre |
| «Hay varios cables» | Elige el del coche con «Usar este cable» |
| «La latencia del chip es … ms» | Ejecuta la orden que muestra el aviso y vuelve a enchufar el cable |
| «brltty está en marcha» | Si no usas una línea braille, desinstálalo con la orden del aviso |
| «Cable en el USB, sin respuesta del coche» | El cable no está en la toma OBD, o el interruptor no está en D-CAN |
| «El coche no contesta» | Contacto puesto; cable bien metido en la toma; batería cargada. Se reintenta solo |
| «El coche no contesta · búsqueda en pausa» | Pon el contacto y pulsa «Volver a buscar el coche» |
| «Cable desconectado.» | Vuelve a enchufarlo: se reconecta solo. Si estabas escaneando, lo leído hasta ese momento queda guardado como incompleto |
| «Batería baja» | Conecta un cargador antes de seguir con el contacto puesto |
| Una centralita «No ha contestado» | «Reintentar». Si nunca contesta, no se sabe si tiene averías (o tu coche no la lleva) |
| El perfil no se genera | Comprueba internet. Si no coincide la suma, inténtalo más tarde |
| «OBD CarScan ya está abierto con estos datos» | Usa la ventana que ya está abierta, o ciérrala antes |
| «El puerto 8720 está ocupado» | La aplicación ya está abierta, o arranca con `--port 8721` |
| «Abre la dirección que muestra el servicio» | La clave cambia al reiniciar: usa la dirección nueva de la terminal |
| «Otra ventana tiene el control» | «Tomar el control» |
| «Borrar averías no está disponible: …» | El texto dice qué falta (cargador, valores sin contrastar, motor en marcha…) |

Si algo no cuadra con lo que ves en el coche, fíate del coche y no borres nada.
