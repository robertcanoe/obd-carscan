# Solo lectura

La aplicación **solo lee**. No puede borrar averías, codificar, programar, reiniciar intervalos, registrar baterías ni
mover ningún componente, y **no hay ninguna opción para activarlo**: ni en la interfaz, ni al arrancar, ni en un
fichero. Será así hasta que las lecturas se hayan comprobado en el coche y se revise la seguridad de escribir.

## Qué se envía al coche

Estas son todas las peticiones que pueden salir del ordenador hacia el coche, con su forma exacta. Están escritas en el código
(`HardLimits` y, para el Škoda, `ObdRequests`). Cada coche habla a su manera.

**320d E90:**

| Petición | Para qué | A quién |
|---|---|---|
| `1A 80` | Saber qué centralita es | A todas a la vez o a una |
| `18 02 FF FF` | Lista de averías | A una |
| `17 xx xx` | Detalle de una avería | A una |
| `22 20 00` | Memoria de información | A una |
| `22 10 01` | Intervalos de servicio | DDE, DSC, cuadro y climatizador |
| `22 10 10` | Bastidor | CAS |
| `2C 10 …` | Valores en vivo | DDE |

`2C 10` le da a la DDE una **lista temporal** con los valores que se quieren leer. Es la forma en que esa centralita los
entrega, y la que describen sus tablas para leerlos: no cambia nada de lo que tiene guardado.

**318d F31:**

| Petición | Para qué | A quién |
|---|---|---|
| `22 F1 50` | Saber qué centralita es | A todas a la vez o a una |
| `19 02 0C` | Lista de averías | A una |
| `19 04 xx xx xx FF` | Lo que se guardó al producirse una avería | A una |
| `19 06 xx xx xx FF` | Cuántas veces ha aparecido | A una |
| `22 20 00` | Memoria de información | A una |
| `22 F1 90` | Bastidor | Pasarela central (ZGW) |
| `22 F1 01` | Una respuesta larga, para comprobar el cable | DDE |
| `22 4x xx` y `22 5x xx` | Valores en vivo, de uno en uno | DDE |

Al conectar con un BMW, la aplicación le pregunta a la DDE quién es a la manera del coche elegido (`1A 80` o `22 F1 50`). Si la
rechaza, prueba con la del otro: así sabe cuál de los dos tiene delante.

**Škoda Rapid 1.2 TSI:**

| Petición | Para qué | A quién |
|---|---|---|
| `01 …` | Valores en vivo, cuáles hay y si el testigo está encendido | Motor |
| `02 xx 00` | Un dato de los que se guardaron al producirse una avería | Motor |
| `03`, `07` y `0A` | Averías confirmadas, pendientes y permanentes | Motor |
| `09 02` | Bastidor | Motor |
| `09 04` | Una respuesta larga, para comprobar el adaptador | Motor |
| `22 F1 87`, `22 F1 89` y `22 F1 97` | Número de pieza, versión del programa y nombre | A una |
| `19 02 2D` | Lista de averías | A una |
| `19 06 xx xx xx FF` | Cuántas veces ha aparecido una avería y a qué kilometraje | A una |

Las del motor son las de la norma OBD-II, las mismas que usa cualquier lector genérico. Las demás son las lecturas corrientes del
grupo Volkswagen. La aplicación no conoce ninguna que escriba: ni la de borrar averías (`04` y `14`) ni las de actuar.

El adaptador necesita además **órdenes propias**, que no salen de él: reiniciarse, hablar a la velocidad de ese coche, a quién dirige
la siguiente petición y qué adaptador es. Son 18 y también están escritas en el código (`AdapterBus`). Una de ellas le dice qué enviar
para que una centralita siga con una respuesta larga (`30 00 00`), y eso sí llega al coche: es el acuse de recibo que pide la norma.

## Cuatro cierres, uno detrás de otro

| Dónde | Qué hace si algo intenta escribir |
|---|---|
| **Interfaz** | No tiene ningún botón ni pantalla de borrado |
| **API** | `/api/operations/prepare` y `/execute` contestan siempre **403** y el intento queda anotado en Actividad |
| **Servicio** | El código de borrado comprueba el cierre lo primero, antes de mirar cualquier otra condición; el bus de la aplicación (`GuardedBus`) lo comprueba otra vez, aunque la petición traiga una autorización en regla |
| **Puerto** | El último punto antes del cable (`EdiabasBus`) o del adaptador (`AdapterBus`) compara cada petición con las tablas de arriba. Lo que no está no sale, venga de donde venga |

El cierre (`WriteLock`) no es un ajuste. En el programa solo existe un ejemplar, cerrado, y no hay forma de crear otro:
abrirlo exige cambiar el código y volver a compilar. El puerto serie de verdad ni siquiera admite que se le pase uno.

Con el adaptador hay un cuidado más. Lo que se le manda es texto, y una letra cambiada por el camino podría convertir una lectura en
otra cosa. Él repite cada letra que oye y no hace nada hasta el final de la línea: la aplicación comprueba que ha oído exactamente lo
que se le ha escrito, y solo entonces le da paso.

Nada de lo que declares o restaures lo cambia: ni las comprobaciones en tu coche, ni una base de datos o una copia de una
versión anterior, ni el modo simulador.

## Cómo se ha comprobado

Con pruebas automáticas (`ReadOnlyTests` y las del navegador), no en un coche:

- Se intenta borrar desde la interfaz, desde la API en las 256 direcciones, llamando al servicio por dentro y pidiéndoselo
  directamente al puerto, con todas las demás condiciones cumplidas. Al cable no llega nada.
- Se le piden al puerto los servicios de escritura, actuación, sesión y programación conocidos y 60.000 peticiones al
  azar, la mitad de ellas lecturas con un solo bit cambiado. Al cable solo llegan lecturas, con los dos BMW.
- Con el adaptador se le piden los 256 servicios que existen, y se cambia **cada uno de los bits** de cada lectura mientras viaja por
  el cable. Al coche simulado solo llegan las lecturas de la tabla.
- Se prueba con datos guardados por una versión que sí ofrecía borrar, con variables de entorno y con opciones de arranque
  inventadas.
- Con el programa **instalado** en Ubuntu 24.04 y un cable y un adaptador emulados, se repite el intento en las 256 direcciones y se
  mira el registro de lo que ha salido del ordenador: solo lecturas (`frontend/rehearsal`).

Después de una sesión puedes comprobarlo tú: en **Actividad → «Exportar registro y telegramas»** consta cada petición. Las
lecturas automáticas que salen bien no se anotan, porque serían miles.

## Qué queda para más adelante

El código que borraba averías se conserva en el repositorio, cerrado, con sus pruebas contra un E90 simulado. Su diseño
está en [otro documento](ESCRITURAS.md). Del F31 y del Škoda no hay ninguno: la aplicación no conoce la petición. Antes de plantearse abrir
el del E90 hará falta, como mínimo:

1. Que el cable y las lecturas estén comprobados en el coche.
2. Contrastar con otros medios la tensión, la velocidad y el régimen, de los que dependen sus condiciones.
3. Una revisión de seguridad nueva y una decisión expresa.
