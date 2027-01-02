# Añadir otro coche

OBD CarScan nació para un coche, un BMW 320d E90, y crece con los de familiares y amigos. Cada coche es un **modelo** con sus
centralitas, su forma de hablar y el cable o el adaptador con el que se conecta; el resto (las pantallas, los informes, el libro, las
copias) es común.

Ya ha crecido dos veces, y esos cambios son el mejor ejemplo a seguir:

- **Otro BMW,** el 318d F31: [`0304348`](https://github.com/robertcanoe/obd-carscan/commit/0304348) añadió su lectura,
  [`c094c9e`](https://github.com/robertcanoe/obd-carscan/commit/c094c9e) el selector y
  [`4fd2285`](https://github.com/robertcanoe/obd-carscan/commit/4fd2285) sus textos.
- **Otra marca,** el Škoda Rapid: [`cebafcf`](https://github.com/robertcanoe/obd-carscan/commit/cebafcf) añadió el adaptador OBD y su
  lectura, y [`dca3ab8`](https://github.com/robertcanoe/obd-carscan/commit/dca3ab8) lo llevó a la interfaz.

## ¿Encaja?

Hacen falta cuatro datos: marca y modelo, generación, año y motor. El bastidor no.

| El coche | Con qué | Qué se podría leer |
|---|---|---|
| **BMW E8x o E9x de 2007 en adelante, o F01 a F36** | El cable K+DCAN | Todo lo que se lee de los otros dos. La forma de hablar (KWP2000 o UDS) ya está programada y el perfil trae las tablas de sus centralitas. Si lleva el diésel N47, aprovecha además los paneles, las fichas de causas y buena parte de las traducciones |
| **Otro BMW** | Depende | Hay que ampliar lo que extrae el perfil y comprobar que habla de una de esas dos maneras por D-CAN |
| **Del grupo Volkswagen, con electrónica UDS** | El OBDLink EX | Lo mismo que del Škoda: el motor entero, y de las demás centralitas el número de cada avería, sin su significado. Falta su lista de centralitas |
| **Del grupo Volkswagen, con electrónica anterior** | El OBDLink EX | El motor. Las centralitas que usan TP 2.0, no: habría que programar ese protocolo |
| **De otra marca** | El OBDLink EX | El motor, si es un Euro 6: la norma europea le obliga a contestar a OBD-II por CAN. Las demás centralitas, según lo que publique su fabricante |

## Qué hay que tocar

| | Dónde | Qué |
|:-:|---|---|
| 1 | `service/src/Diagnostics/Vehicle/CarModel.cs` | Un `CarModel` nuevo: identificador (no cambia nunca), marca, versión, generación, año, con qué se conecta, protocolo, dónde están el motor y el bastidor, y cómo se llaman su velocidad, su régimen y su tensión. Al añadirlo a `CarModel.All` sale en el selector: la interfaz recibe la lista del servicio |
| 2 | `service/src/Diagnostics/Modules/` | Sus centralitas: dirección, siglas, nombre y si las lleva siempre, según el equipamiento o rara vez. Con un adaptador, también su identificador CAN |
| 3 | `DiagnosisSession.IdentifyEngine` | **Reconocerlo al conectar.** Los dos BMW se distinguen porque cada uno rechaza la pregunta del otro, y el código da por hecho que solo hay dos con ese cable. Con el adaptador se mira el bastidor (`CarModel.VinPattern`): con un segundo coche habría que elegir entre ellos, y hoy lo que se hace es soltarlo |
| 4 | `service/src/Diagnostics/Profile/` | En un BMW, qué tablas entran en el perfil (`ProfileBuilder`). De los E8x y E9x están todas, con sus motores; de la serie F, todas menos los motores que no son el N47. Si cambia, sube `ProfileSchema.Version`: así la aplicación pide generarlo otra vez. En los demás, las tablas van en el programa (`ObdTables`) |
| 5 | `data/i18n/es/` o `data/obd/` | Los textos en español. De un BMW, un fichero por variante: sin él se ve el alemán, con su aviso. Se guarda la huella del original, **nunca el original** |
| 6 | `data/knowledge/` | Fichas de causas. Con el mismo motor basta con sumar su variante a un grupo que ya exista, o sus códigos a cada ficha |
| 7 | `service/src/Service/Live/Panels.cs` | Los paneles de serie: hay unos para esta familia de diésel de BMW y otros para un motor de gasolina con los valores de OBD-II |
| 8 | `HardLimits` y `data/policy/database-source.json`, u `ObdRequests` y `data/policy/obd.json` | Solo si necesita una petición nueva, que tiene que ser de lectura |
| 9 | `service/tools/CableSimulator` y `DemoData` | Su versión inventada, para el modo simulador y las pruebas |

## Cómo se da por bueno

1. **Pruebas:** que se reconoce, que no se mezcla con los demás y que al coche solo llegan lecturas (`CarRecognitionTests`,
   `TouringTests`, `RapidTests`, `ReadOnlyTests` y `AdapterBusTests` son el ejemplo a seguir), y el recorrido en el navegador
   (`frontend/e2e/flows.spec.ts`).
2. **Ensayo** con el programa instalado y el cable o el adaptador emulado ([cómo se hace](../frontend/rehearsal/README.md)).
3. **Documentos:** qué lee y qué no en el [manual](MANUAL.md#elegir-el-coche), qué se le envía en
   [Solo lectura](SOLO_LECTURA.md#qué-se-envía-al-coche), y una tabla propia en [Qué está verificado](VERIFICACION.md), que
   empieza con la columna «Coche» entera en **no**.
4. **En el coche,** con su dueño y su hoja de primera conexión: la [de los BMW](PRIMERA_CONEXION.md) o la
   [del Škoda](PRIMERA_CONEXION_SKODA.md).

## Lo que no cambia

- **Solo lectura**, también en el coche nuevo.
- **Ni ficheros ni textos de ninguna marca** en el repositorio, ni bastidores. Lo vigila `scripts/check_repo.py`.
- **Lo que no se sabe leer, se dice.** Si no hay con qué comprobar un dato, como los intervalos de servicio del F31, no se enseña. Si
  de una avería solo se sabe el número, como en el Škoda, se enseña el número.
