# Arquitectura

Cómo está hecho OBD CarScan por dentro y por qué. Para compilarlo, probarlo y publicarlo, mira [Desarrollo](DESARROLLO.md).

- [De un vistazo](#de-un-vistazo)
- [Carpetas](#carpetas)
- [Los coches](#los-coches)
- [De un botón al coche](#de-un-botón-al-coche)
- [El cable](#el-cable)
- [De unos bytes a una avería](#de-unos-bytes-a-una-avería)
- [En vivo](#en-vivo)
- [Datos guardados](#datos-guardados)
- [Interfaz](#interfaz)
- [Seguridad](#seguridad)
- [El simulador](#el-simulador)

## De un vistazo

Un servicio local en .NET 10 habla con el coche y sirve una interfaz web en React. Todo ocurre en el mismo ordenador.

```mermaid
flowchart LR
    subgraph Navegador
        UI[Interfaz<br/>React y TypeScript]
    end
    subgraph Servicio[Servicio local, .NET 10]
        API[API y WebSocket<br/>solo en 127.0.0.1]
        W[Un solo hilo<br/>de diagnosis]
        G[GuardedBus<br/>política y movimiento]
        E[EdiabasBus<br/>última lista de lecturas]
        L[EdiabasLib]
    end
    D[(Tus datos<br/>SQLite)]
    P[(Perfil con las<br/>tablas de BMW)]
    C[Centralitas<br/>del coche]
    UI <--> API
    API --> W
    W --> G --> E --> L
    L <-->|cable K+DCAN| C
    API <--> D
    P --> W
```

## Carpetas

```text
service/
├── src/Diagnostics/   Coches, protocolos, averías, perfil y política de solo lectura. No conoce el cable ni la red
├── src/Engine/        El puerto serie y EdiabasLib
├── src/Service/       API, escaneos, valores en vivo, mantenimiento, informes y base de datos
├── tools/             Simulador, perfil inventado, generador del perfil y puente para el cable emulado
├── tests/             Pruebas del servicio
└── vendor/            EdiabasLib, sin modificar
frontend/
├── src/               La interfaz
├── e2e/               Recorridos en el navegador, con el simulador
├── rehearsal/         Ensayo del programa instalado, con un cable emulado
└── capturas/          Las capturas de esta documentación
data/                  Traducciones propias, fichas de causas y reglas de lo que se puede pedir
packaging/             Instalador y notas de los paquetes
scripts/               Paquetes y comprobaciones del repositorio
```

## Los coches

Cada coche es un `CarModel`: sus centralitas, su forma de hablar y a quién se le pide el bastidor. La interfaz recibe la lista del servicio, así que uno nuevo aparece solo en el selector.

| | Serie E | Serie F |
| --- | --- | --- |
| Protocolo | KWP2000 (`KwpSource`) | UDS, ISO 14229 (`UdsSource`) |
| Código de avería | Dos bytes | Tres bytes |
| Valores en vivo | Varios a la vez, con una lista temporal | De uno en uno |
| Hoy | 320d E90 | 318d F31 |

Los dos cumplen `IDiagnosisSource`, y el resto del programa no distingue uno de otro. En [Añadir otro coche](AMPLIAR.md) está qué hay que tocar para sumar uno.

## De un botón al coche

```mermaid
sequenceDiagram
    actor U as Usuario
    participant I as Interfaz
    participant S as API
    participant H as Hilo de diagnosis
    participant B as GuardedBus
    participant C as Coche
    U->>I: Escanear
    I->>S: POST /api/scans
    S->>H: encarga el trabajo
    loop una petición por paso
        H->>B: leer averías de una centralita
        alt está en la lista y el coche está parado
            B->>C: petición
            C-->>B: respuesta
            B-->>H: averías
        else no lo está
            B-->>H: se rechaza y queda anotado
        end
        H-->>I: progreso, por WebSocket
    end
    H->>S: guarda el escaneo
```

- **Un solo hilo toca el cable.** `DiagnosisWorker` hace los trabajos paso a paso, con una petición como mucho en cada uno, y antes de cada paso elige el de más prioridad: detener, escribir (hoy cerrado), leer, escanear y, al final, los valores en vivo.
- **En marcha solo se habla con el motor.** A las demás centralitas no les llega nada si no consta que el coche está parado.
- **Un coche callado puede dormirse.** Se le pregunta cada vez menos y, a los cinco minutos, se deja de hacerlo.

## El cable

`EdiabasBus` es la última puerta: compara cada telegrama con la lista de lecturas conocidas, y lo que no está no sale. Debajo va [EdiabasLib](https://github.com/uholeschak/ediabaslib), sin modificar.

`SystemPortInterface` corrige por encima dos cosas del puerto serie que encontró el ensayo con el cable emulado: desenchufarlo a mitad de una respuesta dejaba el programa esperando para siempre, y con el ordenador ocupado se perdían respuestas que habían llegado bien.

## De unos bytes a una avería

1. La centralita dice quién es. `VariantResolver` busca su **variante** en el perfil. Si hay dos posibles no elige: queda sin identificar.
2. Con las tablas de esa variante, `FaultInterpreter` convierte el código y el estado en un sitio y una **causa concreta**.
3. `Translations` le pone el texto en español. Cada traducción guarda la huella del original: si el alemán cambia, deja de usarse.
4. `KnowledgeBase` añade la **ficha de causas**, si la hay para ese código en esa variante.
5. `SeverityRule` le da una gravedad orientativa.

El **perfil** es una base de datos que se genera en cada ordenador a partir de una fuente pública fijada por su suma SHA-256. [De dónde sale cada dato](DATOS.md).

## En vivo

La interfaz pide los parámetros que está mirando y el servicio lee solo esos, además de la tensión y la velocidad, que se leen siempre. Las muestras llegan por WebSocket, y las gráficas se dibujan con [uPlot](https://github.com/leeoniya/uPlot).

Las grabaciones las hace el servicio, no el navegador: siguen aunque se cierre la pestaña.

## Datos guardados

| Fichero | Qué contiene |
| --- | --- |
| `obd-carscan.sqlite` | Coches, escaneos, averías, libro, recordatorios, grabaciones, paneles, ajustes y registros |
| `simulador.sqlite` | Lo mismo, inventado |
| `perfil.sqlite` | Las tablas de BMW que necesitan los coches |

- **Lo inventado y lo real no se mezclan.** Cada base de datos nace de una clase y no cambia: lo impide un disparador de SQLite.
- **Los registros no se editan.** Los telegramas y la auditoría solo admiten añadir filas.
- **Antes de cambiar el formato** se guarda una copia de cómo estaban los datos.

## Interfaz

React 19 con su compilador, Tailwind CSS 4 y sin biblioteca de estado: un almacén propio sobre `useSyncExternalStore`. Los tipos de la API se generan del documento OpenAPI del servicio, y la integración continua comprueba que coinciden.

Puede haber varias ventanas abiertas, pero solo una tiene el control. Los documentos de **Ayuda** son los de esta carpeta, convertidos al compilar: así no hay dos versiones.

## Seguridad

- El servicio escucha solo en `127.0.0.1`. Que sea local no lo hace seguro, porque cualquier página podría intentar llamarlo: exige que `Host` y `Origin` sean los suyos y una **clave que cambia en cada arranque**.
- La carpeta de datos solo la puede leer tu usuario.
- Escribir en el coche está cerrado en cuatro sitios, y ninguno es un ajuste. [Cómo funciona](SOLO_LECTURA.md).

## El simulador

`SimulatedCable` se hace pasar por el puerto serie, con un coche detrás que contesta byte a byte, también mal: tarde, a medias o con la suma equivocada. Por eso el modo `--simulate` y las pruebas pasan por el mismo código que usará el cable de verdad.
