<div align="center">

<img src="frontend/public/favicon.svg" width="76" alt="">

# OBD CarScan

**La app de diagnóstico de mi coche, que iré ampliando a los de familiares y amigos.**

Explica las averías en español, enseña los datos del motor en vivo y lleva el mantenimiento.<br>
Con un portátil, un solo cable y sin depender de ningún programa de BMW.

[![CI](https://github.com/robertcanoe/obd-carscan/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/robertcanoe/obd-carscan/actions/workflows/ci.yml)
[![Versión](https://img.shields.io/github/v/release/robertcanoe/obd-carscan?label=versi%C3%B3n&color=ffa033)](https://github.com/robertcanoe/obd-carscan/releases/latest)
[![Licencia](https://img.shields.io/badge/licencia-GPL--3.0--or--later-2b6cb0)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-20232A?logo=react&logoColor=61DAFB)
![Solo lectura](https://img.shields.io/badge/en_el_coche-solo_lectura-38B28A)

[Descargar](https://github.com/robertcanoe/obd-carscan/releases/latest) ·
[Manual](docs/MANUAL.md) ·
[Primera conexión](docs/PRIMERA_CONEXION.md) ·
[Añadir un coche](docs/AMPLIAR.md) ·
[Novedades](CHANGELOG.md)

</div>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset="docs/capturas/inicio-claro.png">
    <img src="docs/capturas/inicio-oscuro.png" alt="Pantalla de inicio: estado general, último escaneo, ficha del coche, próximos servicios, filtro de partículas y todas las centralitas con su estado">
  </picture>
  <br>
  <sub>Capturas hechas con el simulador: los coches, las averías y los kilómetros son inventados.</sub>
</p>

La hago para mi coche, un **BMW 320d E90**. Empezó siendo un panel con los datos del motor y hoy es un programa de diagnóstico
completo. La idea es que sirva también para los coches de la gente cercana: cada uno que entra aprovecha todo lo que ya hay y
lleva aparte sus averías, su mantenimiento y sus ajustes.

> [!WARNING]
> **Todavía no se ha probado con un cable real ni en ningún coche.** Lo que se sabe de su comportamiento sale del simulador, de
> grabaciones públicas, de las tablas de BMW y de un cable emulado en Ubuntu 24.04. Hasta superar las pruebas en el coche,
> considera las lecturas **sin validar** y contrástalas con otra herramienta antes de cambiar una pieza.
> [Qué está verificado, y cómo](docs/VERIFICACION.md).

## Los coches

| Coche | Desde la versión | Qué lee |
|---|:-:|---|
| **BMW 320d E90** (2009), el mío | La primera | Averías, valores en vivo, filtro de partículas e intervalos de servicio |
| **BMW 318d Touring F31** (2015) | 2.2 | Lo mismo, salvo los intervalos de servicio: BMW cambió el formato y no es público |
| Los de familiares y amigos | Según vayan llegando | [Qué coches encajan y cómo se añade uno](docs/AMPLIAR.md) |

Se elige arriba, a la izquierda, y **al conectar la aplicación comprueba cuál es**: si contesta otro, se cambia sola y lo dice.
Los datos de uno nunca se mezclan con los del otro.

![El segundo coche: la misma pantalla de inicio, con sus propias centralitas, sus averías y su kilometraje](docs/capturas/otro-coche.png)

## Qué hace

### Dice qué falla, y por qué

Lee todas las centralitas, no solo la del motor. De cada avería dice **el sitio y la causa concreta**, según las tablas de BMW y
en español, si está presente o guardada, a qué kilómetros apareció y qué pasaba en el motor en ese momento. Las más habituales
llevan una ficha con sus causas probables y lo que conviene comprobar antes de cambiar nada.

| Todas las averías, por gravedad | Los datos del momento y la ficha de causas |
|---|---|
| ![Lista de averías con su gravedad y su estado, y los escaneos guardados](docs/capturas/averias.png) | ![Detalle de una avería: los valores del motor cuando se produjo, las causas probables y qué comprobar](docs/capturas/causas.png) |

Guarda cada escaneo, compara dos y admite notas («antes de cambiar la EGR»). Saca informes en HTML y listas en CSV.

### Enseña el motor en vivo

Más de mil valores de la electrónica del motor, casi todos con su nombre en español. Paneles de motor, turbo y filtro de
partículas que se pueden cambiar, gráficas, límites de aviso puestos por ti y grabación con marcas, que se exporta a CSV. En
marcha solo enseña y graba, con cifras grandes: lo maneja el acompañante.

| Gráficas del último minuto o de los últimos cinco | Modo conducción |
|---|---|
| ![Panel del turbo con la presión y la masa de aire, reales y pedidas](docs/capturas/en-vivo.png) | ![Seis valores en grande y un solo botón para marcar un momento](docs/capturas/conduccion.png) |

### Lleva el mantenimiento

Los intervalos de servicio que guarda el coche, el estado del filtro de partículas, un libro con lo que se le hace y su coste, y
recordatorios por kilómetros o por fecha.

![Intervalos de servicio con lo que queda de cada uno, y los datos del filtro de partículas](docs/capturas/mantenimiento.png)

### Solo lee

**No puede borrar averías ni escribir nada en el coche**, y no hay ninguna opción para activarlo. El último punto antes del
cable compara cada petición con una lista corta de lecturas conocidas, y lo que no está en ella no sale.
[Qué se envía exactamente](docs/SOLO_LECTURA.md).

### Y además

- **Comprueba si el cable es de fiar** con cientos de lecturas, y si varios escaneos seguidos leen lo mismo.
- **No molesta al coche:** por su cuenta solo habla con el motor. A las demás centralitas les pregunta cuando escaneas, con el
  coche parado; y si no contesta, deja de insistir.
- **Copias de seguridad** en un fichero, que se restaura aquí o en otro ordenador.
- **Tus datos se quedan en tu ordenador.** El bastidor va oculto en pantalla, informes y registros, salvo que pidas verlo; las
  copias de seguridad sí lo llevan.
- **Lo inventado, aparte:** todo lo que sale del simulador lo dice y no se mezcla con lo de tu coche.

## Qué necesitas

- Un cable **K+DCAN con chip FTDI** (USB `0403:6001`). Un ELM327 **no sirve**: solo ofrece los códigos genéricos del motor.
- Un portátil con **Ubuntu** u otro Linux. No hace falta instalar .NET ni Node. En Windows arranca, pero no se ha probado más.

## Instalación

1. Descarga `obd-carscan-…-linux-x64.tar.gz` de la [última versión](https://github.com/robertcanoe/obd-carscan/releases/latest).
2. Descomprímelo y ejecuta el instalador. Copia el programa a tu carpeta, crea el acceso «OBD CarScan» en el menú y prepara el
   cable. Pide la contraseña solo para eso último:

   ```bash
   tar xzf obd-carscan-*-linux-x64.tar.gz
   cd obd-carscan-*-linux-x64
   ./instalar.sh
   ```

3. Ábrelo y, en **Conexión**, pulsa «Generar perfil»: descarga una base de datos pública, comprueba su suma y prepara en tu
   ordenador los datos de los coches. [De dónde sale cada dato](docs/DATOS.md).

**La primera vez con el coche, sigue [Primera conexión](docs/PRIMERA_CONEXION.md) paso a paso.** Y para conocer la aplicación sin
coche ni cable, con datos inventados:

```bash
./app/obd-carscan --simulate
```

## Cómo funciona

```mermaid
flowchart LR
  subgraph PC["Tu portátil"]
    direction LR
    UI["Interfaz web<br/>React y TypeScript"] <-->|"solo en 127.0.0.1"| S["Servicio local<br/>.NET 10"]
    S <--> D[("Tus datos<br/>SQLite")]
    F[("Perfil con las<br/>tablas de BMW")] --> S
    S --> L{{"Lista de lecturas<br/>permitidas"}}
    L --> E["EdiabasLib"]
  end
  E <-->|"cable K+DCAN"| C["Centralitas<br/>del coche"]
```

El servicio escucha solo en tu ordenador y abre el navegador con una clave que cambia en cada arranque. Cada coche es un modelo
con sus centralitas y su forma de hablar: KWP2000 en la serie E y UDS en la F.

| Carpeta | Qué hay |
|---|---|
| `service/src/Diagnostics` | Los coches, los protocolos, la interpretación de averías y valores, y la política de solo lectura |
| `service/src/Engine` | El puerto serie y EdiabasLib |
| `service/src/Service` | La API local, los escaneos, las grabaciones, el mantenimiento y los informes |
| `frontend` | La interfaz, sus pruebas en el navegador y el ensayo con un cable emulado |
| `data` | Traducciones propias, fichas de causas y reglas de lo que se puede pedir |
| `packaging`, `scripts` | Instalador, paquetes y comprobaciones del repositorio |

## Desde el código

Con [.NET SDK 10](https://dotnet.microsoft.com/download), Node.js 22 y pnpm:

```bash
cd frontend && corepack enable && pnpm install && pnpm build && cd ..
dotnet run --project service/src/Service -c Release -- --simulate
```

Sin `--simulate`, busca un cable de verdad. Otras opciones: `--port`, `--data` (carpeta de datos), `--profile` y `--no-browser`.

<details>
<summary><b>Pruebas y paquetes</b></summary>

```bash
dotnet test service/ObdCarScan.slnx             # motor, decodificador, política y API, con simulador
cd frontend && pnpm lint && pnpm test           # interfaz: los cinco estados y los flujos principales
pnpm build && dotnet build ../service/src/Service -c Release \
  && dotnet build ../service/tools/DemoData -c Release && pnpm e2e   # en Chromium, con un perfil inventado (e2e:firefox, en Firefox)
python3 ../scripts/check_repo.py                # impide subir ficheros de BMW, bastidores o bases de datos
pnpm rehearsal                                  # el paquete instalado, con un cable emulado (frontend/rehearsal/README.md)
python3 ../scripts/package.py linux-x64 --smoke # crea el paquete en artifacts/ y comprueba que arranca
```

Para desarrollar la interfaz: arranca el servicio con `--dev-origin http://localhost:5173`, ejecuta `pnpm dev` y abre
`http://localhost:5173/#k=<la clave que imprime el servicio>`.

</details>

## Documentación

Todos, menos la guía para añadir un coche, están también dentro de la aplicación, en **Ayuda**.

| Documento | Para qué |
|---|---|
| [Manual de uso](docs/MANUAL.md) | Instalar, conectar, leer una avería, grabar, y qué hacer si algo falla |
| [Primera conexión con el coche](docs/PRIMERA_CONEXION.md) | Desde que llega el cable hasta saber si te puedes fiar de lo que lee |
| [Añadir otro coche](docs/AMPLIAR.md) | Qué coches encajan y qué hay que tocar para que entre uno más |
| [Solo lectura](docs/SOLO_LECTURA.md) | Cada petición que se envía al coche y los cierres que impiden escribir |
| [Qué está verificado, y cómo](docs/VERIFICACION.md) | En qué se apoya cada función, y lo que solo se sabrá en el coche |
| [De dónde salen los datos](docs/DATOS.md) | El perfil, las traducciones y las fichas |
| [Decisiones técnicas](docs/DECISIONES.md) | Por qué funciona así, y los supuestos que resultaron falsos |
| [Diseño del borrado de averías](docs/ESCRITURAS.md) | Cómo se haría algún día. Hoy está cerrado |

## Licencia

**GPL-3.0-or-later** ([LICENSE](LICENSE)), porque incluye [EdiabasLib](https://github.com/uholeschak/ediabaslib). [NOTICE](NOTICE)
cita los componentes de terceros.

El proyecto **no distribuye ningún fichero de BMW** (`.prg`, `.grp`, bases de datos ni textos originales) ni enlaza descargas de
ellos. BMW es una marca de Bayerische Motoren Werke AG, que no tiene relación con este proyecto.

---

<div align="center">

Un proyecto personal de [Roberto Cano Estévez](https://robertcanoe.dev)

</div>
