# Desarrollo

Cómo compilar, probar, documentar y publicar OBD CarScan. El diseño del código está en [Arquitectura](ARQUITECTURA.md).

- [Compilar](#compilar)
- [Pruebas](#pruebas)
- [Integración continua](#integración-continua)
- [Versiones](#versiones)
- [Capturas de la documentación](#capturas-de-la-documentación)
- [Documentos de la aplicación](#documentos-de-la-aplicación)
- [Normas](#normas)

## Compilar

Con [.NET SDK 10](https://dotnet.microsoft.com/download), Node.js 22 y pnpm:

```bash
cd frontend && corepack enable && pnpm install && pnpm build && cd ..
dotnet run --project service/src/Service -c Release -- --simulate
```

| Opción | Qué hace |
| --- | --- |
| `--simulate` | Tres coches inventados, sin cable |
| `--port N` | Puerto local; por defecto, 8720 |
| `--data RUTA` | Carpeta de datos |
| `--profile RUTA` | Perfil con los datos de BMW |
| `--no-browser` | No abre el navegador |
| `--dev-origin URL` | Admite además el servidor de desarrollo de la interfaz |

Para trabajar en la interfaz, arranca el servicio con `--dev-origin http://localhost:5173`, ejecuta `pnpm dev` y abre `http://localhost:5173/#k=<la clave que imprime el servicio>`.

El paquete instalable se crea con:

```bash
python3 scripts/package.py linux-x64 --smoke
```

Queda en `artifacts/`, con su propio .NET. `--smoke` lo arranca y comprueba que contesta.

## Pruebas

| Qué | Cómo |
| --- | --- |
| Servicio: motor, protocolos, política y API | `dotnet test service/ObdCarScan.slnx` |
| Interfaz | `cd frontend && pnpm lint && pnpm test` |
| Recorridos en el navegador, con accesibilidad WCAG AA | `pnpm e2e`, o `pnpm e2e:firefox`. Antes, `pnpm build` y `dotnet build -c Release` de `service/src/Service` y `service/tools/DemoData` |
| Instalador y comprobaciones del repositorio | `python3 -m unittest discover -s scripts` |
| Que no se cuele nada de BMW ni un bastidor | `python3 scripts/check_repo.py` |
| El programa instalado, con un cable y un adaptador emulados | `pnpm rehearsal` ([cómo se prepara](../frontend/rehearsal/README.md)) |

Usan un perfil inventado: no hace falta ningún dato de BMW.

## Integración continua

En cada *push*:

| Trabajo | Qué hace |
| --- | --- |
| Repository checks | Ficheros prohibidos, enlaces de la documentación, versión e instalador |
| Service | Compila y prueba en Ubuntu y Windows, y comprueba el documento OpenAPI |
| Frontend | Tipos, estilo, pruebas, compilación y avisos de seguridad |
| Main flows in a browser | Los recorridos, en Chromium y Firefox |
| Installable package | Crea los paquetes de Linux y Windows y los arranca |
| Release | En `main`, si lo anterior pasa: publica la versión con sus paquetes, si su número es nuevo |

## Versiones

Tres números, como **2.3.0**: principal, novedades y arreglos. El [historial](../CHANGELOG.md) explica cuándo sube cada uno.

Para publicar una:

1. Sube `<Version>` en `service/Directory.Build.props`.
2. Añade la versión al principio de `CHANGELOG.md`, con su fecha. Escríbelo para quien usa la aplicación: es lo que saldrá como novedades.
3. Cambia **Versión actual** en el `README.md`.
4. Comprueba que todo coincide:

   ```bash
   .github/scripts/version.py check
   ```

5. Llévalo a `main`. Si pasan las pruebas, se crea la versión con sus paquetes y sus novedades.

Cada número se publica una sola vez. Un cambio que solo toca la documentación no crea una versión.

## Capturas de la documentación

Se hacen solas con el simulador, en claro y en oscuro, y de paso se compone la portada:

```bash
dotnet run --project service/src/Service -c Release -- --simulate --no-browser --data /tmp/capturas
node frontend/capturas/capturas.mjs 'http://127.0.0.1:8720/#k=…'
```

La dirección es la que imprime el servicio. Para que las averías salgan con su nombre hace falta el perfil: genéralo en **Conexión** o pásalo con `--profile`. Tarda unos tres minutos, porque espera a que las gráficas tengan un minuto de datos.

En la ficha de una avería se deja fuera la línea con el texto original de BMW, que no se publica. `.github/scripts/check-docs.py` avisa de enlaces rotos y de imágenes que sobran.

## Documentos de la aplicación

`frontend/build/docs.ts` convierte ocho de estas páginas al compilar y las mete en **Ayuda**. En ellas no puede haber imágenes ni enlaces a páginas que no estén en esa lista: la compilación y las pruebas fallan si las hay.

## Normas

- El código y los commits, en inglés; la interfaz, los comentarios y la documentación, en español.
- **Solo lectura.** Una petición nueva al coche tiene que ser de lectura y pasar por `HardLimits` o, en un coche con adaptador, por `ObdRequests`.
- Ni ficheros ni textos de BMW ni del grupo Volkswagen, ni bastidores, tampoco en las pruebas ni en una captura.
- Lo que no se ha comprobado en un coche se dice.
- Sin dependencias nuevas sin una razón. EdiabasLib obliga a la licencia GPL-3.0.
