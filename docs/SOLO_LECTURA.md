# Solo lectura

La aplicación **solo lee**. No puede borrar averías, codificar, programar, reiniciar intervalos, registrar baterías ni
mover ningún componente, y **no hay ninguna opción para activarlo**: ni en la interfaz, ni al arrancar, ni en un
fichero. Será así hasta que las lecturas se hayan comprobado en el coche y se revise la seguridad de escribir.

## Qué se envía al coche

Estas son todas las peticiones que pueden salir por el cable, con su forma exacta. Están escritas en el código
(`HardLimits`):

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

## Cuatro cierres, uno detrás de otro

| Dónde | Qué hace si algo intenta escribir |
|---|---|
| **Interfaz** | No tiene ningún botón ni pantalla de borrado |
| **API** | `/api/operations/prepare` y `/execute` contestan siempre **403** y el intento queda anotado en Actividad |
| **Servicio** | El código de borrado comprueba el cierre lo primero, antes de mirar cualquier otra condición; el bus de la aplicación (`GuardedBus`) lo comprueba otra vez, aunque la petición traiga una autorización en regla |
| **Puerto** | El último punto antes del cable (`EdiabasBus`) compara cada telegrama con la tabla de arriba. Lo que no está no sale, venga de donde venga |

El cierre (`WriteLock`) no es un ajuste. En el programa solo existe un ejemplar, cerrado, y no hay forma de crear otro:
abrirlo exige cambiar el código y volver a compilar. El puerto serie de verdad ni siquiera admite que se le pase uno.

Nada de lo que declares o restaures lo cambia: ni las comprobaciones en tu coche, ni una base de datos o una copia de una
versión anterior, ni el modo simulador.

## Cómo se ha comprobado

Con pruebas automáticas (`ReadOnlyTests` y las del navegador), no en un coche:

- Se intenta borrar desde la interfaz, desde la API en las 256 direcciones, llamando al servicio por dentro y pidiéndoselo
  directamente al puerto, con todas las demás condiciones cumplidas. Al cable no llega nada.
- Se le piden al puerto los servicios de escritura, actuación, sesión y programación conocidos y 60.000 peticiones al
  azar, la mitad de ellas lecturas con un solo bit cambiado. Al cable solo llegan lecturas.
- Se prueba con datos guardados por una versión que sí ofrecía borrar, con variables de entorno y con opciones de arranque
  inventadas.
- Con el programa **instalado** en Ubuntu 24.04 y un cable emulado, se repite el intento en las 256 direcciones y se mira el
  registro del propio cable: solo le han llegado lecturas (`frontend/rehearsal`).

Después de una sesión puedes comprobarlo tú: en **Actividad → «Exportar registro y telegramas»** consta cada petición. Las
lecturas automáticas que salen bien no se anotan, porque serían miles.

## Qué queda para más adelante

El código que borraba averías se conserva en el repositorio, cerrado, con sus pruebas contra un coche simulado. Su diseño
está en [otro documento](ESCRITURAS.md). Antes de plantearse abrirlo hará falta, como mínimo:

1. Que el cable y las lecturas estén comprobados en el coche.
2. Contrastar con otros medios la tensión, la velocidad y el régimen, de los que dependen sus condiciones.
3. Una revisión de seguridad nueva y una decisión expresa.
