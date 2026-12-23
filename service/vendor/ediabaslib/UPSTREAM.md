# EdiabasLib (copia fijada)

- Origen: <https://github.com/uholeschak/ediabaslib>
- Commit: `e61924d6f14551c53396298896cee822a117f4cd` (2026-12-21)
- Licencia: GPL-3.0 (`license.md`, copiado del repositorio de origen)

## Qué se ha copiado

Todos los `.cs` de `EdiabasLib/EdiabasLib/` salvo los que solo compilan para
Android o Bluetooth LE:

- `BtLeGattSpp.cs`
- `BtLeGattSppAndroid.cs`
- `EdBluetoothInterfaceAndroid.cs`
- `EdFtdiInterfaceAndroid.cs`
- `MemoryStreamReaderAndroid.cs`

No se ha modificado ningún fichero. El proyecto `EdiabasLib.csproj` de esta
carpeta es nuestro (compila para `net10.0` en Linux y Windows).

## Cómo actualizar

1. Copiar de nuevo los mismos ficheros desde el commit elegido.
2. Anotar aquí el commit y la fecha, y actualizar `NOTICE`.
3. Ejecutar todas las pruebas (`dotnet test` en `service/`): el comportamiento
   que depende del motor (reintentos, ecos, errores, respuestas parciales) está
   cubierto en `ObdCarScan.Tests/Engine`.
