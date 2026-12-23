# De dónde salen los datos

## Base de datos del perfil: bmw-unified-db

La aplicación no lee ninguna base de datos de BMW en marcha: genera **en tu ordenador** un perfil del
E90 con lo que necesita (variantes, códigos de avería, causas, datos ambientales, parámetros y escalas).

- Origen: [gediz/bmw-unified-db](https://github.com/gediz/bmw-unified-db), datos extraídos de
  EDIABAS/SP-DATEN y publicados para interoperabilidad. Los derechos de los datos son de BMW.
- Versión: siempre la **v1.2.0**. Las sumas SHA-256 del fichero descargado y de la base de datos están escritas
  en el código (`ProfileDownloader`). Si no coinciden, el perfil no se genera: una versión distinta podría
  describir otra cosa.

Ni la base de datos ni el perfil se incluyen en el repositorio (`.gitignore` y
`scripts/check_repo.py` lo impiden).

Si actualizas desde una versión anterior de la aplicación, tendrás que **volver a generar el perfil** en
Conexión: el formato antiguo no guardaba las causas de cada avería.

## De dónde sale cada parte de una avería

| Lo que ves | De dónde sale |
|---|---|
| Sitio de la avería | Texto del código en las tablas de la variante de tu centralita |
| **Causa concreta** | Tabla de BMW que asocia cada código a sus causas (`FARTTYP` y `FARTTEXTEINDIVIDUELL`). La tienen los 772 códigos de la DDE `d71n47c0`, además del cambio, el climatizador y parte del DSC |
| Síntoma, si no hay causa propia | Los **cuatro bits bajos del byte de estado**, con la tabla `FARTTEXTE` |
| Presente, guardada o pendiente | Los bits 5 y 6 del byte de estado |
| «Puede encender un testigo» | El bit 7. Dice que esa avería **puede** encenderlo, no que esté encendido ahora |
| Kilometraje y datos al producirse | El detalle que guarda la centralita, con las escalas de su variante |

Si la variante identificada tiene tablas inmaduras (versión 0.x), como `d71n47a0`, sus averías se muestran en
bruto, sin nombre: usar las tablas de otra sería inventar.

## Traducciones propias (`data/i18n/es`)

Traducciones al español de las 30 variantes que puede llevar este coche: averías, causas, síntomas, datos ambientales,
valores de lista y todos los parámetros en vivo que tienen descripción, además de los códigos P. Cada entrada guarda una
huella del texto original: si el alemán cambia, la traducción deja de aplicarse en lugar de describir otra cosa.

- Están marcadas como `automatic`: **no las ha revisado una persona**. La interfaz lo dice en cada
  avería y siempre muestra el original.
- El repositorio no contiene los textos originales en alemán.
- **Códigos P:** están los 1.432 genéricos (P0, P2 y U0) que puede dar un diésel de cuatro cilindros. Los demás (gasolina,
  híbridos, cambio y los propios de cada marca) se muestran en alemán, con su aviso.
- **Parámetros en vivo:** de los 1.055 de la DDE `d71n47c0`, 1.005 tienen nombre en español. A los otros 50, las tablas de
  BMW no les ponen más descripción que su nombre interno, y así se muestran.

## Fichas de causas y comprobaciones (`data/knowledge`)

Redacción propia a partir de conocimientos generales de motores diésel, para 259 códigos de la DDE. No se han
contrastado con documentación de BMW ni las ha revisado una persona; cada ficha lo indica en pantalla. La causa
de BMW, si la hay, va en el título de la avería: la ficha solo ayuda a buscar.

Una ficha no agrupa averías de sentido contrario (presión alta y baja, filtro obstruido y ausente), y solo
aparece si las tablas de tu centralita describen ese código.

## Nombres de los intervalos de servicio (`data/service`)

Nombres en español, propios, para los tipos de intervalo que declara cada variante (aceite, frenos,
filtro de partículas…). Las cifras (lo que queda, el porcentaje, los reinicios) salen de las centralitas
del coche; la aplicación no las calcula ni las cambia.

## Datos inventados

El simulador (`--simulate`) usa un coche inventado y su propia base de datos, `simulador.sqlite`. Todo lo que sale
de él lo dice: los nombres de fichero empiezan por `SIMULADO-`, el informe lleva un aviso, el CSV una columna
`origen` y la copia de seguridad su marca. Una base de datos o una copia de un modo no se abre en el otro.
