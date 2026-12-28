# Manual de uso

OBD CarScan es una aplicación de diagnóstico hecha para un coche, un BMW 320d E90, que se va ampliando a los de familiares y
amigos. Hoy conoce dos, con el mismo cable: el **320d E90 LCI de 2009** y el **318d Touring F31 de 2015**.

> **Aún no se ha probado en ningún coche.** La aplicación se ha probado con un simulador, con grabaciones públicas y con
> las tablas de BMW. Hasta que superes las comprobaciones en tu coche, considera las lecturas **sin validar** y
> contrástalas con otra herramienta antes de cambiar una pieza. [Qué está verificado, y cómo](VERIFICACION.md).

## Antes de empezar

- **Con el coche parado**, en llano y con el freno de mano puesto. En marcha, la aplicación solo muestra y
  graba (modo conducción), y debe manejarla el acompañante.
- **Batería:** 12,4 V o más. Si no, conecta un cargador. Para sesiones largas, mejor con cargador.
- **Detente y desconecta** si se enciende un testigo nuevo, aparece el aviso «Batería baja» (menos de 12,0 V) o se
  repiten los errores de comunicación.
- La aplicación [solo lee](#solo-lectura): no puede cambiar nada en el coche.
- Tus datos y sus copias llevan el bastidor del coche: son privados.

## Instalar

Necesitas un cable **K+DCAN con chip FTDI** (USB `0403:6001`). Los adaptadores ELM327 no sirven.

- **Ubuntu:** descomprime el paquete `obd-carscan-…-linux-x64.tar.gz` y ejecuta `./instalar.sh`. Pide la
  contraseña solo para la regla del cable y el grupo `dialout`. **La primera vez te añade a ese grupo y te pide
  reiniciar el ordenador:** hazlo antes de usar el cable. Las siguientes no hace falta. Queda como «OBD CarScan»
  en el menú.
- **Actualizar:** cierra el programa y ejecuta el `./instalar.sh` del paquete nuevo. **Quitarlo:**
  `./instalar.sh --quitar`. En los dos casos tus datos se conservan. Si vienes de la 2.1 o anterior, vuelve a generar los datos
  de BMW en **Conexión**: los de antes solo tenían el E90.
- **Windows** (solo se ha comprobado que arranca): descomprime y ejecuta `app\obd-carscan.exe`. Antes, pon la
  latencia del puerto COM del cable en 1 ms (Administrador de dispositivos).
- **Sin cable:** arranca con `--simulate` para conocer la aplicación con dos coches inventados. Lo verás escrito en
  todas las pantallas y en todo lo que descargues.

Al arrancar se abre el navegador (vale Firefox, el de Ubuntu, o Chrome) con una dirección que lleva una clave; también
aparece en la terminal. Solo funciona en este ordenador. Si hay varias pestañas, solo una tiene el control: en las demás, «Tomar el control».

- **Has cerrado la pestaña:** ábrelo otra vez desde el menú y vuelves a donde estabas. Recargarla no corta nada. Si no vuelves
  en unos segundos, se paran el escaneo o la comprobación que hubiera en marcha, y lo leído se guarda; una grabación sigue.
- **Para cerrarlo del todo:** Ajustes → «Cerrar OBD CarScan», o cierra su terminal. Lo que hubiera en marcha se guarda.

Este manual y los demás documentos están también dentro de la aplicación, en **Ayuda**.

## Elegir el coche

Arriba a la izquierda están los dos: **320d E90** y **318d F31**. Todo lo que ves es del que esté marcado; cada uno tiene sus
escaneos, su libro, sus paneles y sus límites de aviso.

- **Al conectar, la aplicación comprueba cuál es.** Si contesta el otro, se cambia sola y lo dice. No hace falta que aciertes.
- Para ver lo guardado de un coche sin conectarlo, púlsalo.
- Con una grabación o un escaneo en marcha no se puede cambiar: termínalos antes.

| | 320d E90 | 318d F31 |
|---|---|---|
| Averías, historial, informes, valores en vivo y filtro de partículas | sí | sí |
| Fichas de causas del motor | sí | sí, las mismas: llevan el mismo motor |
| Intervalos de servicio que guarda el coche | sí | no: BMW cambió el formato y no hay con qué comprobar cómo se lee |
| Código P de las averías del motor | sí, tras contrastarlo | no lo dan sus centralitas |
| Número de pieza de cada centralita | sí | no se pide |

## Conectar

**La primera vez, sigue [el procedimiento completo](PRIMERA_CONEXION.md):** dice qué mirar antes, qué esperar en cada paso y
cuándo parar. Este es el resumen. En **Conexión**, seis pasos:

1. **Datos de BMW → «Generar perfil».** Descarga una base de datos pública (hace falta internet esta vez),
   comprueba su suma y prepara en tu ordenador los datos de los dos coches. Sin el perfil, las averías salen sin nombre. Si vienes
   de una versión anterior, genéralo otra vez. [De dónde salen los datos](DATOS.md).
2. **Cable en un USB.** Aparece solo, al cabo de unos segundos. Lo normal es que diga FT232R, revisión 6.00 y
   latencia 1 ms. Si algo falla (permisos, latencia, otro programa que lo está usando), lo dice y cómo arreglarlo.
   **Que se identifique como FT232R no demuestra que sea auténtico:** las copias se identifican igual.
3. **Cable en el coche**, en la toma OBD bajo el volante, con el **contacto puesto sin arrancar** (START/STOP sin
   pisar embrague ni freno). Si el cable tiene un interruptor para unir los pines 7 y 8, déjalo en D-CAN. Pulsa
   «Conectar»: arriba verás «Conectado · DDE» y la tensión de la batería. Si hay varios cables, elige el del coche con
   «Usar este cable»; la próxima vez lo recordará.
4. **Comprobación del cable.** Le hace cientos de preguntas a la electrónica del motor y cuenta las que fallan. Es la forma
   de saber si un cable es de fiar, diga lo que diga su chip. Repítela si algún día notas lecturas raras.
5. **Tres escaneos que lean lo mismo.** Si algo aparece en uno y no en otro, todavía no te fíes.
6. **Lo que lees, contrastado** con el cuadro y un polímetro.

«**Descargar el informe de conexión**» reúne qué cable es, qué ha contestado, qué ha fallado y qué se ha enviado. No lleva
el bastidor: es lo que hay que enviar para pedir ayuda. Si un telegrama se pierde por el camino, la aplicación lo repite una vez
y sigue; el informe los cuenta en «Repetidas». Con un cable bueno son cero.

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
demasiado alta (filtro obstruido)». Debajo está el original alemán. La traducción es automática y propia. Los códigos del E90
tienen cuatro cifras (`4CE0`) y los del F31, seis (`245C00`).

- **Presente:** ocurre ahora y está guardada. **Pendiente:** ocurre, aún sin confirmar. **Guardada:** ocurrió y
  ahora no está. **No producida:** registrada sin haber llegado a ocurrir.
- **«Es de las averías que pueden encender un testigo»** no significa que esté encendido ahora: mira el cuadro.
- **Gravedad**, orientativa y propia: *Alta*, presente y de las que encienden un testigo; *Media*, de las que
  encienden un testigo, presente, o repetida 5 veces o más; *Baja*, guardada o pendiente y sin testigo;
  *Informativa*, no producida.

Al abrirla: apariciones, kilómetros de la primera y la última, datos del momento en que ocurrió, historial
entre escaneos y, en las más habituales del motor N47, una **ficha de causas y comprobaciones** (redacción propia, sin
revisar). En el F31 también las hay de las luces exteriores y de la calefacción de los asientos, y algunas averías dicen lo que
pide BMW: revisarla en la próxima visita al taller, en la próxima parada o de inmediato. En el E90, el código P de la DDE se ve
cuando declaras en Ajustes que coincide con el de otra herramienta.

Un código señala un circuito o un síntoma, **no una pieza rota**. Comprueba antes de cambiar nada; las fichas
enlazan a la vista en vivo de lo que conviene mirar.

En **Averías** puedes filtrar y, en la lista de escaneos:

- **Ponerle una nota** a cada uno («antes de cambiar la EGR»), que también sale al compararlos y en los informes.
- **Comparar dos** del mismo coche (nuevas, desaparecidas, las que siguen) y descargar la comparación.
- **Descargar el informe** en HTML (imprímelo como PDF desde el navegador) o las averías en **CSV** para una hoja de cálculo.

El bastidor solo va en el informe si lo marcas. El informe avisa si la batería estaba baja: con poca tensión salen averías
que no son reales.

## En vivo

- Paneles de motor, turbo y filtro de partículas, que puedes editar. Con el buscador añades cualquier parámetro
  de tu DDE (hasta 22 a la vez, 6 en gráfica, últimos 60 s o 5 min). Busca por varias palabras: «presión turbo».
- Cada valor dice su antigüedad. Si lleva más de 2 s sin renovarse, se apaga y pone «sin actualizar».
- **«sin validar»**: compáralo con otro medio (cuadro, otra herramienta, polímetro) y, si coincide, pulsa
  «Contrastado en el coche». Vale para ese coche y esa variante. La velocidad pide haberla visto a 20 km/h o más, y
  el régimen, a 500 rpm o más.
- **Grabar:** sigue aunque cierres la pestaña; se detiene a las 4 horas, si el coche lleva 10 minutos callado o si la
  batería pasa un minuto por debajo de 11,8 V. «Marcar un momento» señala lo que notes. En «Grabaciones guardadas»
  las revisas, amplías, ves el mínimo, la media y el máximo de cada valor, y las exportas a CSV.
- **Límites de aviso** (en Ajustes): los pones tú; la aplicación no conoce los de BMW.
- **Modo conducción:** se activa solo en cuanto el coche se mueve. Muestra cifras grandes y permite marcar.

## Mantenimiento

- **Intervalos de servicio** que guardan DDE, DSC, cuadro y climatizador del E90. Compáralos con los del cuadro: aún no
  se ha hecho con este coche. La aplicación no los reinicia. Los del F31 no los lee: míralos en su cuadro o en el iDrive.
- **Filtro de partículas:** masa de hollín en el filtro y según el modelo de la DDE, distancias y regeneraciones. **No
  puede saber si hay una regeneración en curso.**
- **Libro y recordatorios:** anota lo que haces y programa avisos por kilómetros o fecha. Se exporta e importa, y «Para
  imprimir» lo saca en una hoja con el gasto y lo pendiente.
- En **Inicio**, la ficha del vehículo oculta el bastidor hasta que pulsas «Mostrar».

La aplicación distingue coches por su bastidor. Si conectas otro, no mezcla sus lecturas con las del tuyo.

## Solo lectura

La aplicación no puede borrar averías ni escribir nada en el coche, y no hay ningún ajuste para activarlo. Lo pone en la
cabecera, y el porqué está en [otro documento](SOLO_LECTURA.md). Si una avería ya está reparada, desaparecerá de las
presentes; para borrarla de la memoria hace falta otra herramienta.

En **Ajustes → Comprobaciones en tu coche** puedes dejar constancia de lo que has contrastado en el E90: los intervalos con el
cuadro, una bombilla quitada y puesta, y un escaneo con otra herramienta. Cada una se apoya en una lectura guardada de tu coche.
En el F31 se contrastan los valores en vivo. Nada de esto habilita nada: sirve para saber cuánto te puedes fiar de lo que lees.

## Copia de seguridad

En **Ajustes → Copia de seguridad**:

- **«Descargar copia»** guarda escaneos, libro, grabaciones, ajustes y registro en un fichero. Arriba dice cuándo fue la
  última y qué no está en ella. Guárdala en otro sitio: una copia en el mismo disco se pierde con él.
- **«Restaurar una copia…»** (con el coche desconectado) sustituye todos los datos por los de la copia; los
  actuales se guardan antes en la carpeta de datos (`antes-de-restaurar-….sqlite`). Las comprobaciones hechas en tu
  coche y el cable elegido no se restauran, y los datos de BMW se generan de nuevo en cada equipo.
- **Al actualizar la aplicación**, si cambia la forma de guardar los datos, antes hace una copia de cómo estaban
  (`antes-de-actualizar-….sqlite`), en la misma carpeta.
- **Para volver a una de esas dos**, cópiala a Descargas y restáurala como cualquier otra. La carpeta de datos está oculta:
  en Archivos, Ctrl+H enseña las ocultas.
- Una copia hecha con el simulador se llama `SIMULADO-…` y **solo se restaura en el simulador**, y al revés.

## Actividad y dónde están tus datos

**Actividad** recoge los avisos y un registro, que no se puede editar, de lo que se ha hecho en el coche.
«Exportar registro y telegramas» sirve para informar de un fallo (los bastidores y los números de serie van
ocultos; revísalo antes de compartirlo).

Todo se guarda en `~/.local/share/obd-carscan` (Windows: `%LOCALAPPDATA%\obd-carscan`), en una carpeta que en Linux
solo puede leer tu usuario. El simulador usa su propia base de datos, `simulador.sqlite`.

**Para empezar de cero**, cierra el programa y cámbiale el nombre a esa carpeta: al abrirlo se crea otra vacía. Tendrás que
generar el perfil otra vez.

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
| «Los datos de BMW que hay son de una versión anterior» | En **Conexión**, paso 1, «Generar perfil» |
| Arriba está marcado el coche que no es | Conecta: se corrige solo. Si no hay cable, púlsalo tú |
| El perfil no se genera | Comprueba internet. Si no coincide la suma, inténtalo más tarde |
| «OBD CarScan ya está abierto con estos datos» | El programa abierto no responde. Cierra su terminal y ábrelo otra vez |
| «Los datos guardados … están dañados» | Haz lo que dice el mensaje: aparta ese fichero y restaura tu última copia |
| «Abre la dirección que muestra el servicio» | La clave cambia en cada arranque. Ábrelo otra vez desde el menú: te trae a la buena |
| «Otra ventana tiene el control» | «Tomar el control» |

Si algo no cuadra con lo que ves en el coche, fíate del coche.
