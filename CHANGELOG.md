# Novedades

Qué cambia en cada versión. El formato sigue [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y los números,
[SemVer](https://semver.org/lang/es/). Los paquetes están en [Releases](https://github.com/robertcanoe/obd-carscan/releases).

> Ninguna versión se ha probado todavía con un cable real ni en un coche. [Qué está verificado, y cómo](docs/VERIFICACION.md).

## [2.2.0] · 2026-12-28

La aplicación deja de ser de un solo coche.

### Añadido

- **El segundo coche:** el BMW 318d Touring F31 (2015). Habla UDS en lugar de KWP2000, y se leen sus averías con lo que se guardó
  al producirse, los valores en vivo, el filtro de partículas, el kilometraje y el bastidor. Sus intervalos de servicio no: el
  formato no es público.
- **Selector de coche.** Al conectar, la aplicación reconoce cuál es y se cambia sola si no era el elegido. Escaneos, libro,
  paneles, límites de aviso y grabaciones van aparte para cada uno.
- Textos en español de las tres electrónicas de motor que puede llevar el F31 y de otros treinta módulos.
- Las fichas de causas del motor valen para los dos coches. Nuevas: gasóleo en el aceite, enfriador de la EGR, ventilador del
  radiador, luces exteriores y asientos calefactados.
- Presentación nueva del proyecto y [guía para añadir otro coche](docs/AMPLIAR.md).

### Corregido

- Si se desenchufa el cable mientras se comprueba, ya no se dice que no es de fiar.
- Una tensión de batería antigua se sigue leyendo bien en la cabecera.

### Al actualizar

- Vuelve a pulsar **Generar perfil** en Conexión: los datos de BMW de antes solo tenían el E90.

## [2.1.0] · 2026-12-23

Preparada para la primera conexión con el coche, y **solo de lectura**.

### Añadido

- **Comprobación del cable** con cientos de lecturas, comparación de varios escaneos seguidos e informe de conexión sin el
  bastidor. [Primera conexión, paso a paso](docs/PRIMERA_CONEXION.md).
- Notas en los escaneos, comparación descargable, averías en CSV, libro de mantenimiento para imprimir, y mínimo, media y máximo
  de cada valor grabado.
- Nombres en español de los valores en vivo y de los 1.432 códigos P genéricos que puede dar un diésel de cuatro cilindros.
- Los documentos, dentro de la aplicación, y [qué está verificado y cómo](docs/VERIFICACION.md).
- Ensayo repetible del programa instalado, en Ubuntu 24.04 y con un cable emulado.

### Cambiado

- **El borrado de averías queda cerrado**, sin ninguna opción para activarlo, hasta comprobar en el coche que lo que se lee es
  cierto. [Cómo funciona el cierre](docs/SOLO_LECTURA.md).
- Abrir el programa dos veces lleva al que ya está abierto, y se puede cerrar desde Ajustes.
- Se guarda una copia de los datos antes de cambiar su formato.

### Corregido

- Desenchufar el cable a mitad de una respuesta dejaba el programa esperando para siempre.
- Con el ordenador ocupado se daban por dañadas respuestas que habían llegado bien.
- Los botones de conectar no elegían el cable cuando era uno de verdad.
- Si el disco se llenaba al hacer una copia, quedaba un fichero a medias con nombre de copia buena.

## 2.0.0 · 2026-12-22

La aplicación se rehace entera. No llegó a publicarse: salió ya como 2.1.0.

- Servicio local en .NET 10 sobre EdiabasLib, con cable **K+DCAN**, en lugar de un adaptador ELM327: lee todas las centralitas del
  320d E90, no solo los códigos genéricos del motor.
- Averías con su causa concreta según las tablas de BMW, en español; historial, comparación e informes.
- Valores en vivo, grabaciones, modo conducción, intervalos de servicio, filtro de partículas, libro y copias de seguridad.
- Instalador para Linux y modo simulador.
- Licencia GPL-3.0-or-later.

## Prototipo · 2026-07

El principio: un panel con los datos básicos del motor de un 320d E90, con un adaptador ELM327, Python (FastAPI) y React. No tuvo
número de versión.

[2.2.0]: https://github.com/robertcanoe/obd-carscan/compare/v2.1.0...v2.2.0
[2.1.0]: https://github.com/robertcanoe/obd-carscan/releases/tag/v2.1.0
