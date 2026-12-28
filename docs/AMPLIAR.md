# Añadir otro coche

OBD CarScan nació para un coche, un BMW 320d E90, y crece con los de familiares y amigos. Cada coche es un **modelo** con sus
centralitas y su forma de hablar; el resto (el cable, las pantallas, los informes, el libro, las copias) es común. El segundo, el
318d F31, ya entró así: [`0304348`](https://github.com/robertcanoe/obd-carscan/commit/0304348) añadió su lectura,
[`c094c9e`](https://github.com/robertcanoe/obd-carscan/commit/c094c9e) el selector y
[`4fd2285`](https://github.com/robertcanoe/obd-carscan/commit/4fd2285) sus textos.

## ¿Encaja?

Hacen falta cuatro datos: versión, generación, año y motor. El bastidor no.

| Pregunta | Si es que sí | Si es que no |
|---|---|---|
| ¿Es un BMW? | Sigue | Hoy no. El cable, los telegramas y las tablas son de BMW: sería empezar otro programa |
| ¿Es un E8x o E9x de 2007 en adelante, o un F01 a F36? | El cable vale, la forma de hablar (KWP2000 o UDS) ya está programada y el perfil trae las tablas de sus centralitas | Hay que ampliar lo que extrae el perfil y comprobar que habla de una de esas dos maneras por D-CAN |
| ¿Lleva el diésel N47? | Aprovecha los paneles, las fichas de causas y buena parte de las traducciones | Hay que añadir su motor: paneles, nombres y fichas. En la serie F, también sus tablas |

## Qué hay que tocar

| | Dónde | Qué |
|:-:|---|---|
| 1 | `service/src/Diagnostics/Vehicle/CarModel.cs` | Un `CarModel` nuevo: identificador (no cambia nunca), versión, generación, año, carrocería, protocolo, pasarela, centralita del bastidor y las que guardan intervalos. Al añadirlo a `CarModel.All` sale en el selector: la interfaz recibe la lista del servicio |
| 2 | `service/src/Diagnostics/Modules/` | Sus centralitas: dirección, siglas, nombre y si las lleva siempre, según el equipamiento o rara vez |
| 3 | `DiagnosisSession.IdentifyEngine` | **Reconocerlo al conectar.** Hoy se distinguen porque cada coche rechaza la pregunta del otro, y el código da por hecho que solo hay dos. Con un tercero hay que decidirlo de otra manera entre los que hablan igual: por la variante de su motor o por el bastidor |
| 4 | `service/src/Diagnostics/Profile/ProfileBuilder.cs` | Qué tablas entran en el perfil. De los E8x y E9x están todas, con sus motores; de la serie F, todas menos los motores que no son el N47. Si cambia, sube `ProfileSchema.Version`: así la aplicación pide generarlo otra vez |
| 5 | `data/i18n/es/` | Un fichero por variante con los textos en español. Sin él se ve el alemán, con su aviso. Se guarda la huella del original, **nunca el original** |
| 6 | `data/knowledge/` | Fichas de causas. Con el mismo motor basta con sumar su variante a un grupo que ya exista, o sus códigos a cada ficha |
| 7 | `service/src/Service/Live/Panels.cs` | Los paneles de serie valen para las electrónicas de esta familia de diésel. Otro motor llama de otra forma a sus valores |
| 8 | `HardLimits` y `data/policy/database-source.json` | Solo si necesita una petición nueva, que tiene que ser de lectura |
| 9 | `service/tools/CableSimulator` y `DemoData` | Su versión inventada, para el modo simulador y las pruebas |

## Cómo se da por bueno

1. **Pruebas:** que se reconoce, que no se mezcla con los demás y que al cable solo llegan lecturas (`CarRecognitionTests`,
   `TouringTests` y `ReadOnlyTests` son el ejemplo a seguir), y el recorrido en el navegador (`frontend/e2e/flows.spec.ts`).
2. **Ensayo** con el programa instalado y el cable emulado ([cómo se hace](../frontend/rehearsal/README.md)).
3. **Documentos:** qué lee y qué no en el [manual](MANUAL.md#elegir-el-coche), qué se le envía en
   [Solo lectura](SOLO_LECTURA.md#qué-se-envía-al-coche), y una tabla propia en [Qué está verificado](VERIFICACION.md), que
   empieza con la columna «Coche» entera en **no**.
4. **En el coche,** con su dueño y la hoja de [Primera conexión](PRIMERA_CONEXION.md).

## Lo que no cambia

- **Solo lectura**, también en el coche nuevo.
- **Ni ficheros ni textos de BMW** en el repositorio, ni bastidores. Lo vigila `scripts/check_repo.py`.
- **Lo que no se sabe leer, se dice.** Si no hay con qué comprobar un dato, como los intervalos de servicio del F31, no se enseña.
