# Qué está verificado, y cómo

**Nada se ha probado todavía con un cable real ni con el coche.** Esta tabla dice en qué se apoya cada función, para que sepas
cuánto te puedes fiar de ella.

| Forma de comprobarlo | Qué significa |
|---|---|
| **Código** | Pruebas automáticas de esa pieza, con datos preparados |
| **Simulador** | El programa entero contra un coche inventado, también con fallos provocados |
| **Grabación** | Telegramas reales de otro E90 con motor N47, que publica el proyecto EdiabasLib |
| **Cable emulado** | El programa instalado en Ubuntu 24.04 (núcleos 6.8 y 7.0), con el controlador real de Linux, un chip FTDI emulado por software y el coche inventado detrás. Es un ensayo que se puede repetir: está en `frontend/rehearsal`, en el repositorio |
| **Coche** | En tu BMW, con tu cable |

## Comunicación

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

El chip emulado se identifica con otra revisión (4.00, no 6.00) y no tiene los defectos de una copia: los que se han probado son
los que se han provocado a propósito. Aun así, ese ensayo encontró dos fallos que el simulador no podía enseñar, porque no usa un
puerto de verdad: al desenchufar el cable en mal momento el programa se quedaba esperando para siempre, y con el ordenador ocupado
se perdía alguna respuesta. Los dos están corregidos.

## Diagnosis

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

## Datos, informes y programa

| Función | Código | Simulador | Ubuntu 24.04, instalado |
|---|:-:|:-:|:-:|
| Solo lectura: nada que no sea una lectura conocida llega al cable | sí | sí | sí |
| Historial, comparación de escaneos y notas | sí | sí | — |
| Informes, CSV y registro sin el bastidor | sí | sí | — |
| Copia de seguridad y restauración | sí | sí | sí |
| Instalar, actualizar desde la 2.0.0 y desinstalar | sí | — | sí |
| Descargar los datos del E90 y generar el perfil | sí | — | sí, con el paquete sin instalar |
| La interfaz en Chromium | sí | sí | sí |
| La interfaz en Firefox, el navegador de Ubuntu | — | sí, un recorrido completo por todas las páginas | — |
| Windows | pasan las pruebas automáticas y el programa arranca | — | — |

## Lo que solo se puede comprobar en el coche

1. Que tu cable funcione, y con qué latencia y fiabilidad.
2. Que tus centralitas contesten a estas peticiones, y cuáles llevas.
3. Que la variante de tu DDE sea la esperada (`d71n47c0`).
4. Que las averías, los intervalos y los valores coincidan con los que dan el cuadro, un polímetro y otra herramienta.
5. A qué ritmo se leen los valores en vivo.
6. Que el código P que se decodifica sea el correcto.

[Primera conexión con el coche](PRIMERA_CONEXION.md) explica cómo hacerlo, paso a paso.
