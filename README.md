<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/capturas/portada-dark.webp">
    <img src="docs/capturas/portada-light.webp" alt="OBD CarScan: el diagnóstico de mi coche, y el de los míos. La pantalla de inicio con las averías, el estado del coche y sus centralitas">
  </picture>
</p>

# OBD CarScan

La app de diagnóstico de mi coche, que iré ampliando a los de familiares y amigos. Explica las averías en español, enseña los datos del motor en vivo y lleva el mantenimiento, desde un portátil, con un solo cable y sin depender de ningún programa de BMW.

[![CI](https://github.com/robertcanoe/obd-carscan/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/robertcanoe/obd-carscan/actions/workflows/ci.yml)
[![Versión](https://img.shields.io/github/v/release/robertcanoe/obd-carscan?label=versi%C3%B3n&color=E08A1E)](https://github.com/robertcanoe/obd-carscan/releases/latest)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![React 19](https://img.shields.io/badge/React-19-087EA4)
![Solo lectura](https://img.shields.io/badge/en_el_coche-solo_lectura-38B28A)

Versión actual: **2.2.0** · [Descargar](https://github.com/robertcanoe/obd-carscan/releases/latest) · [Novedades](CHANGELOG.md) · [Documentación](docs/README.md)

> **Todavía no se ha probado con un cable real ni en ningún coche.** Lo que se sabe sale del simulador, de grabaciones públicas, de las tablas de BMW y de un cable emulado. Hasta probarla en el coche, toma las lecturas como **sin validar** y contrástalas con otra herramienta antes de cambiar una pieza. [Qué está verificado, y cómo](docs/VERIFICACION.md).

## Los coches

La hago para el mío. Cada coche que se suma aprovecha lo que ya hay y lleva aparte sus averías, su libro y sus ajustes.

| Coche | Qué lee |
| --- | --- |
| **BMW 320d E90** (2009), el mío | Averías, valores en vivo, filtro de partículas e intervalos de servicio |
| **BMW 318d Touring F31** (2015) | Lo mismo, salvo los intervalos de servicio: su formato no es público |
| **Los de familiares y amigos** | Se irán añadiendo. [Qué coches encajan y cómo se añade uno](docs/AMPLIAR.md) |

Al conectar, la aplicación reconoce qué coche es y se cambia sola si no era el elegido.

## Qué hace

| Parte | Qué ves | Qué puedes hacer |
| --- | --- | --- |
| **Averías** | Qué falla y por qué, en español, con los datos del momento y una ficha de causas | Comparar escaneos, ponerles notas y sacar informes |
| **En vivo** | Más de mil valores del motor, con paneles de motor, turbo y filtro de partículas | Ver gráficas, poner límites de aviso y grabar un trayecto |
| **Mantenimiento** | Los intervalos del coche y el estado del filtro de partículas | Llevar un libro con lo que se le hace y recordatorios por kilómetros o fecha |
| **Centralitas** | Todas las que contestan, no solo la del motor | Leer una sola y ver cómo se identifica |
| **Conexión** | Si el cable es de fiar y si varios escaneos leen lo mismo | Descargar un informe sin el bastidor para pedir ayuda |

**Solo lee.** No puede borrar averías ni escribir nada en el coche, y no hay ninguna opción para activarlo. [Qué se le envía exactamente](docs/SOLO_LECTURA.md).

## Empezar

1. **Consigue el cable.** Un K+DCAN con chip FTDI. Los adaptadores ELM327 no sirven.
2. **Instálala.** Descarga el paquete de la [última versión](https://github.com/robertcanoe/obd-carscan/releases/latest) en un portátil con Ubuntu, descomprímelo y ejecuta `./instalar.sh`. No hace falta instalar nada más.
3. **Prepara los datos.** En **Conexión**, pulsa **Generar perfil**.
4. **Conéctala al coche** siguiendo la hoja de [primera conexión](docs/PRIMERA_CONEXION.md), paso a paso.

¿Sin coche a mano? `./app/obd-carscan --simulate` la abre con dos coches inventados. Así están hechas las capturas.

## Documentación

| Para usarla | Por dentro |
| --- | --- |
| [Recorrido por las pantallas](docs/PANTALLAS.md), con capturas | [Arquitectura](docs/ARQUITECTURA.md) |
| [Manual de uso](docs/MANUAL.md) | [Desarrollo, pruebas y publicación](docs/DESARROLLO.md) |
| [Primera conexión con el coche](docs/PRIMERA_CONEXION.md) | [Añadir otro coche](docs/AMPLIAR.md) |
| [Qué está verificado, y cómo](docs/VERIFICACION.md) | [Decisiones técnicas](docs/DECISIONES.md) |
| [Solo lectura](docs/SOLO_LECTURA.md) | [Historial de versiones](CHANGELOG.md) |

Se publica con licencia [GPL-3.0-or-later](LICENSE), porque incluye [EdiabasLib](https://github.com/uholeschak/ediabaslib); [NOTICE](NOTICE) cita los demás componentes. No distribuye ningún fichero de BMW ni enlaza descargas de ellos, y no tiene relación con BMW.
