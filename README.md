# obd-carscan

Diagnóstico para dos BMW con el mismo motor, el diésel **N47**: un **320d E90 LCI (2009)** y un **318d Touring F31 (2015)**.
Desde un portátil con Ubuntu y un solo cable **K+DCAN**, con interfaz web y sin depender de ningún programa de BMW.

![Pantalla de inicio: selector de coche, estado general, último escaneo, vehículo, próximos servicios, filtro de partículas y centralitas](docs/capturas/inicio.png)

| Averías, con su causa concreta | Valores del motor en vivo |
|---|---|
| ![Lista de averías con su gravedad y su estado, y los escaneos guardados](docs/capturas/averias.png) | ![Panel del turbo en vivo](docs/capturas/en-vivo.png) |

> **Aún no se ha probado con un cable real ni en ningún coche.** Lo que se sabe de su comportamiento sale del simulador, de
> grabaciones públicas, de las tablas de BMW y de un cable emulado en Ubuntu 24.04. Hasta superar las pruebas en el coche,
> considera las lecturas **sin validar** y contrástalas con otra herramienta antes de cambiar una pieza.
> [Qué está verificado, y cómo](docs/VERIFICACION.md).

## Qué hace hoy

- **Dos coches, un programa:** eliges el coche arriba y, al conectar, la aplicación comprueba cuál es y se cambia sola si es
  el otro. Cada uno tiene sus escaneos, su libro y sus paneles.
- Detecta el cable, dice qué chip declara ser, se conecta y descubre qué centralitas contestan. **Por su cuenta solo habla
  con la del motor**; a las demás les pregunta cuando tú escaneas y con el coche parado. Si el coche calla, deja de
  preguntarle.
- **Comprueba si el cable es de fiar** (cientos de lecturas, y cuenta las que fallan), si varios escaneos leen lo mismo, y
  lo reúne en un informe de conexión sin el bastidor.
- Lee averías, sus datos ambientales y su historial; compara escaneos, admite notas, y genera informes en HTML y CSV.
- Dice qué falla y **por qué causa concreta**, según las tablas de BMW, en español (traducciones propias
  automáticas, con el original a la vista), con fichas de comprobaciones para las averías más habituales del N47, comunes a
  los dos coches.
- **En vivo:** los parámetros de la DDE de tu variante (más de mil, con nombre en español), con su antigüedad, paneles de
  motor, turbo y filtro de partículas, gráficas, grabación con marcas y exportación a CSV, límites de
  aviso puestos por ti y un modo de conducción que solo muestra y graba.
- **Mantenimiento:** los intervalos de servicio que guarda el E90 (los del F31 no los lee: su formato no es público); el
  filtro de partículas (hollín, regeneraciones y distancias; todavía no puede decir si hay una en curso); un libro con
  recordatorios por kilómetros o fecha, que se exporta e importa, y la ficha del vehículo con el bastidor oculto.
- **Solo lectura:** no puede borrar averías ni escribir nada en el coche, y no hay ninguna opción para activarlo. El
  último punto antes del cable solo deja pasar una lista corta de lecturas conocidas
  ([docs/SOLO_LECTURA.md](docs/SOLO_LECTURA.md)).
- **Copia de seguridad:** todos tus datos en un fichero que se restaura aquí o en otro equipo. Al actualizar, guarda antes
  cómo estaban.
- **Lo inventado, aparte:** todo lo que sale del simulador lo dice y no se mezcla con lo de tu coche.
- Registra cada operación y telegrama.

Cada parámetro aparece «sin validar» hasta que lo contrastes en tu coche con otro medio. La frecuencia
de lectura se mide y se muestra; con el cable real todavía no se ha medido.

**[Manual de uso](docs/MANUAL.md)** · **[Primera conexión con el coche, paso a paso](docs/PRIMERA_CONEXION.md)**. Los dos están
también dentro de la aplicación, en «Ayuda».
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
`--port`, `--data` (carpeta de datos), `--profile`, `--no-browser` y `--simulate` (dos coches inventados,
para conocer la aplicación sin cable; el motor y el cargador simulados se manejan desde el aviso amarillo).

La primera vez, en **Conexión**, genera el perfil con los datos de los dos coches: descarga una base de datos pública,
comprueba su suma y la convierte en tu ordenador. Ver [docs/DATOS.md](docs/DATOS.md).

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
  && dotnet build ../service/tools/DemoData -c Release && pnpm e2e   # en Chromium, con un perfil inventado (e2e:firefox, en Firefox)
python3 ../scripts/check_repo.py                # impide subir ficheros de BMW, bastidores o bases de datos
pnpm rehearsal                                  # el paquete instalado, con un cable emulado (frontend/rehearsal/README.md)
```

Para desarrollar la interfaz: arranca el servicio con `--dev-origin http://localhost:5173`, ejecuta
`pnpm dev` y abre `http://localhost:5173/#k=<la clave que imprime el servicio>`.
