# Manual de uso

OBD CarScan es una aplicación de diagnóstico hecha para un coche, un BMW 320d E90, que se va ampliando a los de familiares y
amigos. Hoy conoce tres: el **320d E90 LCI de 2009** y el **318d Touring F31 de 2015**, con un mismo cable, y el **Škoda Rapid 1.2 TSI
de 2017**, con un adaptador.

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

Qué hay que enchufar depende del coche, y **lo de uno no sirve para el otro**:

| Coche | Qué necesitas |
|---|---|
| Los dos BMW | Un cable **K+DCAN con chip FTDI** (USB `0403:6001`). Los adaptadores ELM327 y OBDLink no sirven |
| Škoda Rapid | Un adaptador **OBDLink EX**, por USB. El cable K+DCAN no sirve |

- **Ubuntu:** descomprime el paquete `obd-carscan-…-linux-x64.tar.gz` y ejecuta `./instalar.sh`. Pide la
  contraseña solo para la regla del cable, que vale también para el adaptador, y el grupo `dialout`. **La primera vez te añade a ese
  grupo y te pide reiniciar el ordenador:** hazlo antes de conectar nada. Las siguientes no hace falta. Queda como «OBD CarScan»
  en el menú.
- **Actualizar:** cierra el programa y ejecuta el `./instalar.sh` del paquete nuevo. **Quitarlo:**
  `./instalar.sh --quitar`. En los dos casos tus datos se conservan. Si vienes de la 2.1 o anterior, vuelve a generar los datos
  de BMW en **Conexión**: los de antes solo tenían el E90.
- **Windows** (solo se ha comprobado que arranca): descomprime y ejecuta `app\obd-carscan.exe`. Antes, pon la
  latencia del puerto COM en 1 ms (Administrador de dispositivos). Ahí la aplicación no sabe qué hay en cada puerto: el cable o el
  adaptador hay que elegirlos a mano.
- **Sin cable:** arranca con `--simulate` para conocer la aplicación con tres coches inventados. Lo verás escrito en
  todas las pantallas y en todo lo que descargues.

Al arrancar se abre el navegador (vale Firefox, el de Ubuntu, o Chrome) con una dirección que lleva una clave; también
aparece en la terminal. Solo funciona en este ordenador. Si hay varias pestañas, solo una tiene el control: en las demás, «Tomar el control».

- **Has cerrado la pestaña:** ábrelo otra vez desde el menú y vuelves a donde estabas. Recargarla no corta nada. Si no vuelves
  en unos segundos, se paran el escaneo o la comprobación que hubiera en marcha, y lo leído se guarda; una grabación sigue.
- **Para cerrarlo del todo:** Ajustes → «Cerrar OBD CarScan», o cierra su terminal. Lo que hubiera en marcha se guarda.

Este manual y los demás documentos están también dentro de la aplicación, en **Ayuda**.

## Elegir el coche

Arriba a la izquierda están los tres: **320d E90**, **318d F31** y **Rapid 1.2 TSI**. Todo lo que ves es del que esté marcado; cada
uno tiene sus escaneos, su libro, sus paneles y sus límites de aviso.

- **Al conectar, la aplicación comprueba qué coche es.** Entre los dos BMW no hace falta que aciertes: si contesta el otro, se cambia
  sola y lo dice. Con el Škoda mira el bastidor: si el adaptador está en otro coche, lo suelta y no lee nada, para no mezclar datos.
- Para ver lo guardado de un coche sin conectarlo, púlsalo.
- Con una grabación o un escaneo en marcha no se puede cambiar: termínalos antes.

| | 320d E90 | 318d F31 | Rapid 1.2 TSI |
|---|---|---|---|
| Averías, historial, informes y valores en vivo | sí | sí | sí |
| Qué significa cada avería | sí, según las tablas de BMW | sí, según las tablas de BMW | solo las del motor: de las demás, su número |
| Datos del momento en que ocurrió | sí | sí | del motor, y solo de una de sus averías: es lo que guarda |
| Fichas de causas del motor | sí | sí, las mismas: llevan el mismo motor | sí, las de un motor de gasolina |
| Filtro de partículas | sí | sí | no lo lleva |
| Intervalos de servicio que guarda el coche | sí | no: BMW cambió el formato y no hay con qué comprobar cómo se lee | no: no se publica dónde los guarda |
| Kilometraje | sí | sí | solo si el motor lo da |
| Número de pieza de cada centralita | sí | no se pide | sí |

**Del Škoda no se sabe todavía qué centralitas contestan.** La aplicación pregunta por 22, las que llevan coches parecidos, y en
**Centralitas** dice cuáles no han contestado. De esas no se sabe si tu coche no las lleva o si no se pueden leer: que no salgan **no
quiere decir que no tengan averías**.

## Conectar

**La primera vez, sigue el procedimiento completo:** dice qué mirar antes, qué esperar en cada paso y cuándo parar. Hay uno
[para los BMW](PRIMERA_CONEXION.md) y otro [para el Škoda](PRIMERA_CONEXION_SKODA.md). Este es el resumen.

### Con un BMW

En **Conexión**, seis pasos:

1. **Datos de BMW → «Generar los datos».** Descarga una base de datos pública (hace falta internet esta vez),
   comprueba su suma y prepara en tu ordenador los datos de los dos BMW. Sin ellos, las averías salen sin nombre. Si vienes
   de la 2.1 o anterior, genéralos otra vez. [De dónde salen los datos](DATOS.md).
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

### Con el Škoda

Los mismos, menos el primero: no necesita los datos de BMW. Lo que cambia:

- **El adaptador en un USB.** Aparece con el nombre de OBDLink. Si tienes enchufado también el cable de los BMW, cada coche usa el
  suyo. Un ELM327 no dice lo que es: elígelo tú con «Usar este adaptador».
- **En el coche**, en la toma OBD y con el **contacto puesto sin arrancar**. Al conectar verás «Conectado · motor» y, en **Conexión**,
  el modelo, la versión y el número de serie del adaptador.
- Si tu OBDLink EX es de los que pueden tener **el fallo que reconoce el fabricante**, lo dice ahí mismo, con qué hacer.

### El informe de conexión

«**Descargar el informe de conexión**» reúne, del coche que tengas elegido, con qué se ha conectado, qué ha contestado, qué ha fallado y
qué se le ha enviado. No lleva el bastidor: es lo que hay que enviar para pedir ayuda. Si un telegrama se pierde por el camino, la aplicación lo repite una vez
y sigue; el informe los cuenta en «Repetidas». Con un cable o un adaptador bueno son cero.

### Qué le pregunta al coche, y cuándo

- **Por su cuenta, la aplicación solo habla con la electrónica del motor** (en un BMW, la DDE), cada 2 segundos: quién es, tensión,
  velocidad y régimen. Al Škoda, además, le pregunta el bastidor una vez al conectar. A las demás centralitas solo les pregunta cuando
  tú escaneas.
- **Si el coche no contesta** (contacto quitado), pregunta cada vez menos y, a los **5 minutos, deja de preguntar**
  para no mantenerlo despierto. Verás «búsqueda en pausa». Pon el contacto y pulsa «Volver a buscar el coche».
- **Sin ninguna ventana abierta** no pregunta nada, salvo que haya una grabación en marcha.
- Aun así, no dejes el cable ni el adaptador enchufados al coche cuando no los uses.

## Averías

Pulsa **«Escanear»**. Un escaneo pregunta también al airbag, a los frenos y a la dirección, así que **solo se hace
con el coche parado**:

- Si el motor dice que se mueve, no empieza. Si arrancas a la mitad, se detiene.
- Si no da la velocidad, te pregunta si el coche está parado. Confírmalo solo si lo está.
- Si la electrónica del motor no contesta, pon el contacto. Si ya lo está, «Preguntar a las demás» escanea el resto: que esté muda
  también es una avería.

Cada centralita queda en uno de estos estados:

| Estado | Significa |
|---|---|
| Sin averías | Leída y vacía |
| N averías | Leída; el color y el texto indican la más grave |
| Averías sin leer | Contestó, pero no se pudieron leer: **no se sabe si tiene** |
| No ha contestado | **No se sabe nada** de ella. «Reintentar» la vuelve a leer |
| Aún no escaneado | Todavía no se ha preguntado |

Las centralitas que tu coche puede no llevar solo aparecen si contestan. En el Škoda, debajo se dice cuáles no lo han hecho.

### Cómo leer una avería

**En un BMW**, el título dice **el sitio y, si BMW la da, la causa concreta**: «Sistema del filtro de partículas: resistencia al paso
demasiado alta (filtro obstruido)». Debajo está el original alemán. La traducción es automática y propia. Los códigos del E90
tienen cuatro cifras (`4CE0`) y los del F31, seis (`245C00`).

**En el Škoda**, las averías del motor llevan un código estándar, como `P0171`, con su significado en español. Las de las demás
centralitas llevan un número, el mismo que enseñan VCDS y OBDeleven, y **sin significado**: el grupo Volkswagen no lo publica. Con ese
número puedes preguntar en un taller o buscarlo. Las veces y los kilómetros que salen en ellas se interpretan como en otro coche del
grupo: no están contrastados.

- **Presente:** ocurre ahora y está guardada. **Pendiente:** ocurre, aún sin confirmar. **Guardada:** ocurrió y
  ahora no está. **No producida:** registrada sin haber llegado a ocurrir.
- **«Es de las averías que pueden encender un testigo»** no significa que esté encendido ahora: mira el cuadro.
- **Permanente** (solo en el motor del Škoda): la quita el propio coche cuando comprueba que ya no falla. Ningún aparato puede borrarla.
- **Gravedad**, orientativa y propia: *Alta*, presente y de las que encienden un testigo; *Media*, de las que
  encienden un testigo, presente, o repetida 5 veces o más; *Baja*, guardada o pendiente y sin testigo;
  *Informativa*, no producida.

Al abrirla: apariciones, kilómetros de la primera y la última, datos del momento en que ocurrió, historial
entre escaneos y, en las más habituales del motor, una **ficha de causas y comprobaciones** (redacción propia, sin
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

- Paneles de motor, turbo y filtro de partículas (en el Škoda, motor, turbo y mezcla), que puedes editar. Con el buscador añades
  cualquier parámetro de tu motor (hasta 22 a la vez, 6 en gráfica, últimos 60 s o 5 min). El Škoda da menos que un BMW: los de la
  norma OBD-II que su motor diga tener. Busca por varias palabras: «presión turbo».
- Cada valor dice su antigüedad. Si lleva más de 2 s sin renovarse, se apaga y pone «sin actualizar».
- **«sin validar»**: compáralo con otro medio (cuadro, otra herramienta, polímetro) y, si coincide, pulsa
  «Contrastado en el coche». Vale para ese coche y esa variante. La velocidad pide haberla visto a 20 km/h o más, y
  el régimen, a 500 rpm o más.
- **Grabar:** sigue aunque cierres la pestaña; se detiene a las 4 horas, si el coche lleva 10 minutos callado o si la
  batería pasa un minuto por debajo de 11,8 V. «Marcar un momento» señala lo que notes. En «Grabaciones guardadas»
  las revisas, amplías, ves el mínimo, la media y el máximo de cada valor, y las exportas a CSV.
- **Límites de aviso** (en Ajustes): los pones tú; la aplicación no conoce los del fabricante.
- **Modo conducción:** se activa solo en cuanto el coche se mueve. Muestra cifras grandes y permite marcar.

## Mantenimiento

- **Intervalos de servicio** que guardan DDE, DSC, cuadro y climatizador del E90. Compáralos con los del cuadro: aún no
  se ha hecho con este coche. La aplicación no los reinicia. Los del F31 y los del Škoda no los lee: míralos en el coche.
- **Filtro de partículas**, en los BMW: masa de hollín en el filtro y según el modelo de la DDE, distancias y regeneraciones. **No
  puede saber si hay una regeneración en curso.**
- **Libro y recordatorios:** anota lo que haces y programa avisos por kilómetros o fecha. Se exporta e importa, y «Para
  imprimir» lo saca en una hoja con el gasto y lo pendiente.
- En **Inicio**, la ficha del vehículo oculta el bastidor hasta que pulsas «Mostrar».
- En el Škoda quedan el libro y los recordatorios. Si su motor no da el kilometraje, apúntalo tú en cada entrada.

La aplicación distingue coches por su bastidor. Si conectas otro, no mezcla sus lecturas con las del tuyo.

## Solo lectura

La aplicación no puede borrar averías ni escribir nada en el coche, y no hay ningún ajuste para activarlo. Lo pone en la
cabecera, y el porqué está en [otro documento](SOLO_LECTURA.md). Si una avería ya está reparada, desaparecerá de las
presentes; para borrarla de la memoria hace falta otra herramienta.

En **Ajustes → Comprobaciones en tu coche** puedes dejar constancia de lo que has contrastado en el E90: los intervalos con el
cuadro, una bombilla quitada y puesta, y un escaneo con otra herramienta. Cada una se apoya en una lectura guardada de tu coche.
En el F31 y en el Škoda se contrastan los valores en vivo. Nada de esto habilita nada: sirve para saber cuánto te puedes fiar de lo que lees.

## Copia de seguridad

En **Ajustes → Copia de seguridad**:

- **«Descargar copia»** guarda escaneos, libro, grabaciones, ajustes y registro en un fichero. Arriba dice cuándo fue la
  última y qué no está en ella. Guárdala en otro sitio: una copia en el mismo disco se pierde con él.
- **«Restaurar una copia…»** (con el coche desconectado) sustituye todos los datos por los de la copia; los
  actuales se guardan antes en la carpeta de datos (`antes-de-restaurar-….sqlite`). Las comprobaciones hechas en tu
  coche y el cable o el adaptador elegido no se restauran, y los datos de BMW se generan de nuevo en cada equipo.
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
generar los datos de BMW otra vez.

## Si algo falla

| Lo que ves | Qué hacer |
|---|---|
| «Sin cable» o «Sin adaptador» / no aparece ningún puerto | Prueba otro USB. `lsusb` debe mostrar `0403:6001` con el cable o `0403:6015` con el OBDLink; si no sale nada, está averiado |
| «Tu usuario no puede abrir el puerto» | Haz lo que dice el aviso (`sudo usermod -aG dialout "$USER"`) y **reinicia el ordenador**: cerrar la sesión no siempre basta |
| «El cable lo está usando otro programa», o el adaptador | Cierra el programa que nombra. Se reconecta solo en cuanto quede libre |
| «Hay varios cables», o varios adaptadores | Elige el del coche con «Usar este cable» o «Usar este adaptador» |
| «Lo que hay en el USB es un adaptador OBDLink, y con él no se leen los BMW» | Enchufa el cable K+DCAN, o elige arriba el Škoda |
| «Lo que hay en el USB no contesta como un adaptador OBD» | Has elegido el cable de los BMW u otro aparato. Enchufa el OBDLink |
| «El adaptador no acepta una orden que hace falta» | Es un ELM327 al que le faltan órdenes: no sirve |
| «El coche que contesta no es un Škoda Rapid» | El adaptador está en otro coche. Si es el tuyo, envía el informe de conexión |
| «La latencia del chip es … ms» | Ejecuta la orden que muestra el aviso y vuelve a enchufar el cable |
| «brltty está en marcha» | Si no usas una línea braille, desinstálalo con la orden del aviso |
| «Cable en el USB, sin respuesta del coche» | El cable no está en la toma OBD, o el interruptor no está en D-CAN |
| «Adaptador en el USB, sin respuesta del coche» | El adaptador no está en la toma OBD, o no hace contacto |
| «El coche no contesta» | Contacto puesto; cable o adaptador bien metido en la toma; batería cargada. Se reintenta solo |
| «El adaptador tiene corriente del coche, pero en su red no le contesta nadie» | Pon el contacto. Si ya está puesto y la aplicación avisa de un fallo del fabricante, prueba en otro ordenador |
| «El coche no contesta · búsqueda en pausa» | Pon el contacto y pulsa «Volver a buscar el coche» |
| «Cable desconectado.» o «Adaptador desconectado.» | Vuelve a enchufarlo: se reconecta solo. Si estabas escaneando, lo leído hasta ese momento queda guardado como incompleto |
| «Batería baja» | Conecta un cargador antes de seguir con el contacto puesto |
| Una centralita «No ha contestado» | «Reintentar». Si nunca contesta, no se sabe si tiene averías (o tu coche no la lleva) |
| «Los datos de BMW que hay son de una versión anterior» | En **Conexión**, paso 1, «Generar los datos» |
| Arriba está marcado el coche que no es | Entre los dos BMW, conecta: se corrige solo. Si no, púlsalo tú |
| Los datos de BMW no se generan | Comprueba internet. Si no coincide la suma, inténtalo más tarde |
| «OBD CarScan ya está abierto con estos datos» | El programa abierto no responde. Cierra su terminal y ábrelo otra vez |
| «Los datos guardados … están dañados» | Haz lo que dice el mensaje: aparta ese fichero y restaura tu última copia |
| «Abre la dirección que muestra el servicio» | La clave cambia en cada arranque. Ábrelo otra vez desde el menú: te trae a la buena |
| «Otra ventana tiene el control» | «Tomar el control» |

Si algo no cuadra con lo que ves en el coche, fíate del coche.
