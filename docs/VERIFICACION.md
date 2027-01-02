# Qué está verificado, y cómo

**Nada se ha probado todavía con un cable ni un adaptador reales, ni con ninguno de los tres coches.** Estas tablas dicen en qué se apoya cada
función, para que sepas cuánto te puedes fiar de ella.

| Forma de comprobarlo | Qué significa |
|---|---|
| **Código** | Pruebas automáticas de esa pieza, con datos preparados |
| **Simulador** | El programa entero contra un coche inventado, también con fallos provocados |
| **Grabación** | Respuestas reales de otros coches, que publican otros proyectos: un BMW E90 con motor N47; para el F31, un Serie 5 G31, que habla como él pero no es de la misma serie; para el Škoda, un Audi A7 de 2014, del mismo grupo |
| **Cable o adaptador emulado** | El programa instalado en Ubuntu 24.04 (núcleos 6.8 y 7.0), con el controlador real de Linux, un chip FTDI emulado por software y el coche inventado detrás. Es un ensayo que se puede repetir: está en `frontend/rehearsal`, en el repositorio |
| **Coche** | En el tuyo, con tu cable o tu adaptador |

## Comunicación, con los dos BMW

| Función | Código | Simulador | Grabación | Cable emulado | Coche |
|---|:-:|:-:|:-:|:-:|:-:|
| Abrir el puerto y configurarlo (115200 baudios, latencia, permisos) | sí | — | — | sí | **no** |
| Reconocer el cable, y avisos sobre su chip | sí | — | — | en parte | **no** |
| Conectar, reintentar y volver a buscar | sí | sí | — | sí | **no** |
| Desenchufarlo en cualquier momento: escaneando, comprobando el cable o en vivo | sí | sí | — | sí | **no** |
| Puerto ocupado por otro programa | sí | — | — | sí | **no** |
| Respuestas dañadas, tardías, repetidas o ajenas | sí | sí | — | — | **no** |
| Un telegrama que se pierde por el camino: se repite una vez y se anota | sí | sí | — | sí | **no** |
| Con el ordenador ocupado, no dar por perdido lo que llegó bien | sí | — | — | sí | **no** |
| Comprobación del cable | sí | sí | — | sí | **no** |
| Dejar de preguntar con el contacto quitado | sí | sí | — | sí | **no** |
| Saber cuál de los dos ha contestado, y no mezclar sus datos | sí | sí | — | sí | **no** |

El chip emulado se identifica con otra revisión (4.00, no 6.00) y no tiene los defectos de una copia: los que se han probado son
los que se han provocado a propósito. Aun así, ese ensayo encontró tres fallos que el simulador no podía enseñar, porque no usa un
puerto de verdad: al desenchufar el cable en mal momento el programa se quedaba esperando para siempre, con el ordenador ocupado
se perdía alguna respuesta, y si se desenchufaba durante la comprobación del cable se decía que no era de fiar. Los tres están
corregidos.

## Comunicación, con el Škoda

| Función | Código | Simulador | Grabación | Adaptador emulado | Coche |
|---|:-:|:-:|:-:|:-:|:-:|
| Abrir el puerto y preparar el adaptador | sí | sí | en parte, de un OBDLink EX | sí | **no** |
| Reconocer el OBDLink EX y avisar de su fallo conocido | sí | sí | sí, su nombre y su revisión | en parte | **no** |
| Elegir a mano un adaptador que no dice su nombre | sí | — | — | sí | **no** |
| Conectar, reintentar y volver a buscar | sí | sí | — | sí | **no** |
| Desenchufarlo escaneando o leyendo en vivo | sí | sí | — | sí | **no** |
| Una letra que llega cambiada: se vuelve a escribir, y al coche no le llega otra cosa | sí | sí | — | sí | **no** |
| Respuestas largas, en varias tramas; tramas que faltan, sobran o se repiten | sí | sí | — | sí | **no** |
| Una centralita que pide tiempo antes de contestar | sí | sí | — | — | **no** |
| Comprobación del adaptador | sí | sí | — | sí | **no** |
| Soltar el adaptador si está en otro coche | sí | sí | — | — | **no** |

El adaptador simulado se ha hecho imitando registros públicos de un OBDLink EX de verdad: lo que dice al encenderse, cómo escribe las
respuestas, cuánto espera y qué hace si se le interrumpe. El chip emulado, en cambio, no dice ser un OBDLink, así que ahí solo se ha
probado a elegirlo a mano.

## Diagnosis del 320d E90

| Función | Código | Simulador | Grabación | Cable emulado | Coche |
|---|:-:|:-:|:-:|:-:|:-:|
| Averiguar qué centralitas hay y su variante | sí | sí | sí | sí | **no** |
| Leer averías y su detalle | sí | sí | sí | sí | **no** |
| Texto y causa de cada avería, según las tablas de BMW | sí | — | en parte | — | **no** |
| Traducciones al español | sí (que estén y sean de ese texto) | — | — | — | **no** |
| Código P de la DDE | sí | — | no concluyente | — | **no**: oculto hasta contrastarlo |
| Valores en vivo y sus escalas | sí | sí | sí, algunos | sí | **no** |
| Intervalos de servicio y filtro de partículas | sí | sí | en parte | sí | **no** |
| Fichas de causas y comprobaciones | no: son redacción propia | — | — | — | **no** |

La grabación es de otro coche: demuestra que se entienden las respuestas de esas centralitas, no que las tuyas contesten igual. Su
electrónica del motor es una versión anterior, con tablas provisionales, así que sus averías solo se pudieron leer en bruto.

## Diagnosis del 318d F31

| Función | Código | Simulador | Grabación | Cable emulado | Coche |
|---|:-:|:-:|:-:|:-:|:-:|
| Averiguar qué centralitas hay y su variante | sí | sí | sí | sí | **no** |
| Leer averías, lo que se guardó al producirse y cuántas veces han aparecido | sí | sí | sí | sí | **no** |
| Texto de cada avería, según las tablas de BMW | sí | — | en parte | — | **no** |
| Traducciones al español | sí (que estén y sean de ese texto) | — | — | — | **no** |
| Valores en vivo y sus escalas | sí | sí | sí, de otro motor | sí | **no** |
| Filtro de partículas y kilometraje | sí | sí | — | sí | **no** |
| Bastidor | sí | sí | sí | sí | **no** |
| Fichas de causas y comprobaciones | no: son redacción propia | — | — | — | **no** |
| Intervalos de servicio | no se leen: su formato no es público | — | — | — | — |

Con la grabación se comprobó a mano que la aplicación entiende respuestas reales de esa generación: 24 centralitas, 15 detalles
de averías y 174 valores, todos sin errores. No es una prueba automática, porque la grabación no se incluye en el repositorio, y
no demuestra que un F31 conteste igual.

## Diagnosis del Škoda Rapid 1.2 TSI

| Función | Código | Simulador | Grabación | Adaptador emulado | Coche |
|---|:-:|:-:|:-:|:-:|:-:|
| Averías del motor, con sus códigos estándar | sí | sí | — | sí | **no** |
| Significado de esos códigos, en español | sí (que estén, comparados con dos listas) | — | — | — | **no** |
| Datos del momento en que se produjo una avería | sí | sí | — | sí | **no** |
| Valores en vivo del motor y sus escalas | sí | sí | sí, de otro motor | sí | **no** |
| Qué centralitas lleva, y con qué identificador se les pregunta | sí | sí | sí, 12 de las 22 | sí | **no** |
| Pieza, programa y nombre de cada centralita | sí | sí | sí | sí | **no** |
| Averías de las demás centralitas: número y estado | sí | sí | sí, tres | sí | **no** |
| Veces y kilómetros de esas averías | sí | sí | — | sí | **no** |
| Qué significan las averías de las demás centralitas | no se sabe: no es público | — | — | — | — |
| Bastidor | sí | sí | en parte | sí | **no** |
| Fichas de causas y comprobaciones | no: son redacción propia | — | — | — | **no** |
| Filtro de partículas e intervalos de servicio | no lo lleva; no se publica dónde están | — | — | — | — |

Con las respuestas del Audi, leídas en su día con un OBDLink EX, se comprobó a mano que la aplicación entiende las de doce centralitas
que también puede llevar el Rapid, con sus mismos identificadores, y 33 valores del motor: todas sin errores. Están publicadas ya
juntas, así que el reparto en tramas lo puso el simulador. No es una prueba automática, y no demuestra que el Rapid conteste igual.

**De los tres coches, es del que menos se sabe.** No se ha encontrado ningún escaneo publicado de un Rapid de 2017 con este motor: la
lista de centralitas sale de un Rapid de 2020 y de un Fabia de 2015 con el mismo motor. Y las veces y los kilómetros de sus averías se
interpretan como dedujo el autor de otro programa con un Golf.

## Datos, informes y programa

| Función | Código | Simulador | Ubuntu 24.04, instalado |
|---|:-:|:-:|:-:|
| Solo lectura: nada que no sea una lectura conocida llega al cable ni al adaptador | sí | sí | sí |
| Historial, comparación de escaneos y notas | sí | sí | — |
| Informes, CSV y registro sin el bastidor | sí | sí | — |
| Copia de seguridad y restauración | sí | sí | sí |
| Instalar, actualizar desde la 2.2.0 y desinstalar | sí | — | sí |
| Descargar los datos de BMW y generar el perfil | sí | — | sí, con el paquete sin instalar |
| La interfaz en Chromium | sí | sí | sí |
| La interfaz en Firefox, el navegador de Ubuntu | — | sí | — |
| Windows | pasan las pruebas automáticas y el programa arranca | — | — |

## Lo que solo se puede comprobar en el coche

1. Que tu cable o tu adaptador funcione, y con qué latencia y fiabilidad.
2. Que tus centralitas contesten a estas peticiones, y cuáles llevas. En el Škoda, si alguna usa un protocolo más antiguo (TP 2.0),
   que la aplicación no conoce.
3. Que la variante de tu DDE sea la esperada: `d71n47c0` en el E90; `d72n47a0`, `d70bx7a0` o `d75bx7a0` en el F31.
4. Que las averías, los intervalos y los valores coincidan con los que dan el cuadro, un polímetro y otra herramienta.
5. A qué ritmo se leen los valores en vivo.
6. En el E90, que el código P que se decodifica sea el correcto.
7. En el Škoda, que las veces y los kilómetros de las averías de sus centralitas sean los que enseña otra herramienta.

Cómo hacerlo, paso a paso, está en la hoja de primera conexión: la [de los BMW](PRIMERA_CONEXION.md) o la
[del Škoda](PRIMERA_CONEXION_SKODA.md).
