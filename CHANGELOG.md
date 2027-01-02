# Historial de versiones

Cada versión lleva tres números, como **2.3.0**:

- El primero cambia si la aplicación se rehace.
- El segundo, cuando trae algo nuevo.
- El tercero, cuando solo mejora o arregla lo que ya había.

La ves en la primera línea de la terminal al abrirla. Ninguna se ha probado todavía con un cable ni un adaptador reales, ni en un coche: [qué está verificado, y cómo](https://github.com/robertcanoe/obd-carscan/blob/main/docs/VERIFICACION.md).

## 2.3.0 · 2 de enero de 2027

Entra el primer coche de otra marca.

Nuevo:

- **El tercer coche:** el Škoda Rapid 1.2 TSI (2017), con un adaptador **OBDLink EX** por USB. El cable K+DCAN solo habla con BMW.
- De su motor se leen las averías, con su significado en español y los datos del momento, y los valores en vivo que diga tener. De las demás centralitas, cuáles contestan, su pieza y sus averías, **con su número**: el grupo Volkswagen no publica qué significan, y la aplicación lo dice.
- Se dice también qué centralitas no han contestado. Hasta conectarlo no se sabe cuáles lleva.
- **Solo lee el coche que es.** Al conectar el adaptador mira el bastidor: si está en otro coche, lo suelta y no guarda nada.
- **Comprobación del adaptador**, con cientos de lecturas, como la del cable. Y un aviso si tu OBDLink EX puede ser de los que el fabricante reconoce con un fallo.
- 34 fichas de causas de un motor de gasolina con turbo.
- Una [hoja de primera conexión](https://github.com/robertcanoe/obd-carscan/blob/main/docs/PRIMERA_CONEXION_SKODA.md) para él.

Arreglos:

- El informe de conexión cuenta solo lo enviado al coche elegido. Antes sumaba lo de todos.
- Una grabación se exporta siempre a nombre de su coche, aunque estés viendo otro.
- Al cambiar de coche ya no se ve ni un instante lo del anterior.
- Los documentos llaman a cada botón por su nombre: los datos de BMW se preparan con **Generar los datos**.

Los dos BMW se leen igual que antes. Al actualizar desde la 2.2.0 no hay que generar nada.

## 2.2.0 · 28 de diciembre de 2026

La aplicación deja de ser de un solo coche.

Nuevo:

- **El segundo coche:** el BMW 318d Touring F31 (2015). Se leen sus averías con lo que se guardó al producirse, los valores en vivo, el filtro de partículas, el kilometraje y el bastidor. Sus intervalos de servicio no: el formato no es público.
- **Selector de coche.** Al conectar, la aplicación reconoce cuál es y se cambia sola si no era el elegido. Escaneos, libro, paneles, límites y grabaciones van aparte para cada uno.
- Textos en español de las tres electrónicas de motor que puede llevar el F31 y de otros treinta módulos.
- Fichas de causas nuevas: gasóleo en el aceite, enfriador de la EGR, ventilador del radiador, luces exteriores y asientos calefactados. Las del motor valen para los dos coches.
- Documentación completa y con capturas: [recorrido por las pantallas](https://github.com/robertcanoe/obd-carscan/blob/main/docs/PANTALLAS.md), [arquitectura](https://github.com/robertcanoe/obd-carscan/blob/main/docs/ARQUITECTURA.md) y [cómo añadir otro coche](https://github.com/robertcanoe/obd-carscan/blob/main/docs/AMPLIAR.md).
- Versiones con sus paquetes para descargar.

Arreglos:

- Si se desenchufa el cable mientras se comprueba, ya no se dice que no es de fiar.
- Una tensión de batería antigua se sigue leyendo bien en la cabecera.

Al actualizar, vuelve a pulsar **Generar los datos** en Conexión: los datos de BMW de antes solo tenían el E90.

## 2.1.0 · 23 de diciembre de 2026

Preparada para la primera conexión con el coche, y **solo de lectura**.

Nuevo:

- **Comprobación del cable** con cientos de lecturas, comparación de varios escaneos seguidos e informe de conexión sin el bastidor.
- [Primera conexión con el coche](https://github.com/robertcanoe/obd-carscan/blob/main/docs/PRIMERA_CONEXION.md), paso a paso.
- Notas en los escaneos, comparación para descargar, averías en CSV, libro para imprimir, y mínimo, media y máximo de cada valor grabado.
- Nombres en español de los valores en vivo y de los 1.432 códigos P genéricos que puede dar un diésel de cuatro cilindros.
- Los documentos, dentro de la aplicación.
- Un ensayo repetible del programa instalado, en Ubuntu 24.04 y con un cable emulado.

Mejoras:

- **El borrado de averías queda cerrado**, sin ninguna opción para activarlo, hasta comprobar en el coche que lo que se lee es cierto.
- Abrir el programa dos veces lleva al que ya está abierto, y se puede cerrar desde Ajustes.
- Se guarda una copia de los datos antes de cambiar su formato.

Arreglos:

- Desenchufar el cable a mitad de una respuesta dejaba el programa esperando para siempre.
- Con el ordenador ocupado se daban por dañadas respuestas que habían llegado bien.
- Los botones de conectar no elegían el cable cuando era uno de verdad.
- Si el disco se llenaba al hacer una copia, quedaba un fichero a medias con nombre de copia buena.

## 2.0.0 · 22 de diciembre de 2026

La aplicación se rehace entera. No llegó a publicarse: salió ya como 2.1.0.

- Servicio local en .NET 10 sobre EdiabasLib y cable **K+DCAN**, en lugar de un adaptador ELM327. Lee todas las centralitas del 320d E90, y no solo los códigos genéricos del motor.
- Averías con su causa concreta según las tablas de BMW, en español, con historial, comparación e informes.
- Valores en vivo, grabaciones, modo conducción, intervalos de servicio, filtro de partículas, libro y copias de seguridad.
- Instalador para Linux y modo simulador.
- Licencia GPL-3.0-or-later.

## Prototipo · julio de 2026

El principio: un panel con los datos básicos del motor de un 320d E90, con un adaptador ELM327, Python y React. No tuvo número de versión.
