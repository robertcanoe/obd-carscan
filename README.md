# obd-carscan

Diagnóstico para un **BMW 320d E90 LCI (2009), motor N47**, desde un portátil con Ubuntu y un cable
**K+DCAN**, con interfaz web. Lee las centralitas del coche sin depender de ningún programa de BMW.

> **Aún no se ha probado en el coche.** Todo lo que se sabe de su comportamiento sale del simulador, de
> grabaciones públicas y de las tablas de BMW. Hasta superar las pruebas en el coche, considera las lecturas
> **sin validar** y contrástalas con otra herramienta antes de cambiar una pieza.

## Qué hace hoy

- Detecta el cable, se conecta y descubre qué centralitas contestan. **Por su cuenta solo habla con la del motor**;
  a las demás les pregunta cuando tú escaneas y con el coche parado. Si el coche calla, deja de preguntarle.
- Lee averías, sus datos ambientales y su historial; compara escaneos y genera un informe HTML.
- Dice qué falla y **por qué causa concreta**, según las tablas de BMW, en español (traducciones propias
  automáticas, con el original a la vista), con fichas de comprobaciones para las averías más habituales del N47.
- **En vivo:** los parámetros de la DDE de tu variante (más de mil), con su antigüedad, paneles de
  motor, turbo y filtro de partículas, gráficas, grabación con marcas y exportación a CSV, límites de
  aviso puestos por ti y un modo de conducción que solo muestra y graba.
- **Mantenimiento:** los intervalos de servicio que guardan DDE, DSC, cuadro y climatizador; el filtro de
  partículas (hollín, regeneraciones y distancias; todavía no puede decir si hay una en curso); un libro
  con recordatorios por kilómetros o fecha, que se exporta e importa, y la ficha del vehículo con el
  bastidor oculto.
- **Borrar averías**, la única escritura: en siete módulos que no son de seguridad, con copia previa completa,
  condiciones comprobadas por dos caminos (coche y motor parados, 13 V con cargador), confirmación escrita y
  relectura. Si falta un dato o no cuadra, no se envía. No aparece hasta que compruebas en tu coche que la
  aplicación lee bien, y **nunca se ha ejecutado en un coche** ([docs/ESCRITURAS.md](docs/ESCRITURAS.md)).
- **Copia de seguridad:** todos tus datos en un fichero que se restaura aquí o en otro equipo.
- **Lo inventado, aparte:** todo lo que sale del simulador lo dice y no se mezcla con lo de tu coche.
- Registra cada operación y telegrama.

Cada parámetro aparece «sin validar» hasta que lo contrastes en tu coche con otro medio. La frecuencia
de lectura se mide y se muestra; con el cable real todavía no se ha medido.

**[Manual de uso](docs/MANUAL.md):** conexión, cómo interpretar las averías, operaciones y qué hacer si algo falla.
Por qué funciona así: [docs/DECISIONES.md](docs/DECISIONES.md).

## Qué necesitas

- Un cable K+DCAN **con chip FTDI** (USB `0403:6001`). Un ELM327 **no sirve**: solo ofrece los códigos
  genéricos del motor.
- Ubuntu (u otro Linux). Con el paquete no hace falta instalar .NET ni Node.

## Instalación

Cada ejecución del CI deja un paquete listo en la pestaña
[Actions](https://github.com/robertcanoe/obd-carscan/actions) (artefacto `obd-carscan-linux-x64`, durante
30 días; GitHub lo entrega dentro de un `.zip`). Descomprímelo dos veces y ejecuta `./instalar.sh`: copia
el programa a tu carpeta, crea el acceso en el menú y prepara el cable (regla de udev y grupo `dialout`).

Para generarlo tú, con [.NET SDK 10](https://dotnet.microsoft.com/download), Node.js 22 y pnpm:

```bash
python3 scripts/package.py linux-x64 --smoke   # deja el .tar.gz en artifacts/
```

## Desde el código

```bash
cd frontend && corepack enable && pnpm install && pnpm build && cd ..
dotnet run --project service/src/Service -c Release
```

El servicio escucha solo en `127.0.0.1` y abre el navegador con una clave de sesión. Opciones:
`--port`, `--data` (carpeta de datos), `--profile`, `--no-browser` y `--simulate` (un coche inventado,
para conocer la aplicación sin cable; el motor y el cargador simulados se manejan desde el aviso amarillo).

La primera vez, en **Conexión**, genera el perfil del E90: descarga una base de datos pública, comprueba
su suma y la convierte en tu ordenador. Ver [docs/DATOS.md](docs/DATOS.md).

## Ficheros de BMW y licencia

El proyecto **no distribuye ningún fichero de BMW** (`.prg`, `.grp`, bases de datos ni textos
originales) ni enlaza descargas de ellos.

Se publica bajo **GPL-3.0-or-later** (ver [LICENSE](LICENSE)); [NOTICE](NOTICE) cita los componentes
de terceros, entre ellos [EdiabasLib](https://github.com/uholeschak/ediabaslib).

## Desarrollo y pruebas

```bash
dotnet test service/ObdCarScan.slnx             # motor, decodificador, política y API, con simulador
cd frontend && pnpm lint && pnpm test           # interfaz: los cinco estados y los flujos principales
pnpm build && dotnet build ../service/src/Service -c Release \
  && dotnet build ../service/tools/DemoData -c Release && pnpm e2e   # en un navegador, con un perfil inventado
python3 ../scripts/check_repo.py                # impide subir ficheros de BMW, bastidores o bases de datos
```

Para desarrollar la interfaz: arranca el servicio con `--dev-origin http://localhost:5173`, ejecuta
`pnpm dev` y abre `http://localhost:5173/#k=<la clave que imprime el servicio>`.
