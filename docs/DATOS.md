# De dónde salen los datos

## Base de datos del perfil: bmw-unified-db

La aplicación no lee ninguna base de datos de BMW en marcha: genera **en tu ordenador** un perfil de los dos BMW con lo que
necesita (variantes, códigos de avería, causas, datos ambientales, parámetros y escalas). [El Škoda](#en-el-škoda-rapid) no lo
necesita: lo suyo va dentro del programa.

- Origen: [gediz/bmw-unified-db](https://github.com/gediz/bmw-unified-db), datos extraídos de
  EDIABAS/SP-DATEN y publicados para interoperabilidad. Los derechos de los datos son de BMW.
- Versión: siempre la **v1.2.0**. Las sumas SHA-256 del fichero descargado y de la base de datos están escritas
  en el código (`ProfileDownloader`). Si no coinciden, el perfil no se genera: una versión distinta podría
  describir otra cosa.

Ni la base de datos ni el perfil se incluyen en el repositorio (`.gitignore` y
`scripts/check_repo.py` lo impiden).

Si actualizas desde una versión anterior de la aplicación, tendrás que **volver a generar el perfil** en
Conexión: el de antes solo tenía el E90. Al terminar, el viejo se borra.

Del F31 se guardan las centralitas que las tablas de BMW asignan a la serie F. De su motor, solo las tres DDE del N47 de esa
generación, porque por la fecha del coche puede llevar cualquiera: `d72n47a0`, `d70bx7a0` y `d75bx7a0`.

## De dónde sale cada parte de una avería

### En el 320d E90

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

### En el 318d F31

| Lo que ves | De dónde sale |
|---|---|
| Avería, con su causa | Texto del código, de tres bytes, en las tablas de la variante. La causa ya va dentro: no hay síntoma aparte |
| Presente, pendiente o guardada | El byte de estado de ISO 14229: falla ahora (bit 0), pendiente (2), confirmada (3) y sin comprobar todavía (6) |
| Apariciones | Los contadores que da la propia centralita (`19 06`) |
| Kilometraje y datos al producirse | Lo que guardó la centralita (`19 04`), con los nombres y las escalas de su variante |
| «Lo que pide BMW» | Un dato que acompaña a la avería: revisarla en la próxima visita al taller, en la próxima parada o de inmediato |
| Código P | No lo dan |

Los **intervalos de servicio** de la serie F tienen otro formato, y ninguna fuente pública consultada dice cómo se interpreta.
La aplicación no los lee: enseñar unos kilómetros supuestos sería peor que no enseñar ninguno.

### En el Škoda Rapid

| Lo que ves | De dónde sale |
|---|---|
| Código y significado de las averías del motor | El código, como `P0171`, lo fija la norma (ISO 15031-6) y es igual en todas las marcas. Están en español 1.653: los 1.432 que ya había para el diésel y 221 propios de un motor de gasolina |
| Confirmada, pendiente o permanente | La lista en la que sale: son tres preguntas distintas de la norma (ISO 15031-5) |
| Datos al producirse | Los que guardó el motor, con las escalas de la norma. Solo guarda los de una de sus averías |
| Valores en vivo | El motor dice cuáles tiene, y solo se le piden esos. La aplicación sabe interpretar 67 |
| Averías de las demás centralitas | El número y el estado que da cada una (ISO 14229). **Su significado no es público**, y se dice |
| Veces y kilómetros de esas averías | Su reparto en la respuesta tampoco es público. Se interpretan como dedujo el autor de [dtcsweep](https://github.com/NinjaStyle82/dtcsweep) con un Golf, y solo si la respuesta tiene esa forma exacta; si no, se dejan en bruto |
| Qué centralitas puede llevar, y cómo preguntarles | Los escaneos publicados de un Rapid de 2020 y de un Fabia de 2015 con el mismo motor, y la lista de identificadores de [vag-uds-ids](https://github.com/connorhowell/vag-uds-ids) |

Un código del motor propio de la marca, como `P1xxx`, sale con su número y sin significado: el mismo código puede ser otra cosa en
otro coche.

## Traducciones propias (`data/i18n/es`)

Traducciones al español de las 30 variantes que puede llevar el E90 y de 33 del F31, las tres DDE y treinta módulos: averías,
causas, síntomas, datos ambientales, valores de lista y los parámetros en vivo que tienen descripción, además de los códigos P.
Cada entrada guarda una huella del texto original: si el alemán cambia, la traducción deja de aplicarse en lugar de describir
otra cosa.

- Están marcadas como `automatic`: **no las ha revisado una persona**. La interfaz lo dice en cada
  avería y siempre muestra el original.
- El repositorio no contiene los textos originales en alemán.
- **Códigos P:** están los 1.432 genéricos (P0, P2 y U0) que puede dar un diésel de cuatro cilindros. En un BMW, los demás (gasolina,
  híbridos, cambio y los propios de cada marca) se muestran en alemán, con su aviso. Los de gasolina que usa el Škoda van aparte,
  en `data/obd`.
- **Parámetros en vivo:** de los 1.055 de la DDE `d71n47c0`, 1.005 tienen nombre en español; de los 1.787 de la `d72n47a0` del
  F31, 1.672. A los demás, las tablas de BMW no les ponen más descripción que su nombre interno, y así se muestran.
- **Del F31 queda en alemán**, con su aviso, parte de la memoria de información de los módulos, y las averías de los que no
  están en esa lista.

## Fichas de causas y comprobaciones (`data/knowledge`)

Redacción propia a partir de conocimientos generales de motores. Los dos BMW llevan el mismo diésel, así que las 58
fichas del motor son las mismas: solo cambian los códigos, 265 en el E90 y 371 en el F31. Otras tres, solo del F31, son de las
luces exteriores y de la calefacción de los asientos. Para el Škoda hay 34, de un motor de gasolina con turbo, que valen para 319
códigos. No se han contrastado con documentación del fabricante ni las ha revisado una
persona; cada ficha lo indica en pantalla. La causa de BMW va en el título de la avería: la ficha solo ayuda a buscar.

Una ficha no agrupa averías de sentido contrario (presión alta y baja, filtro obstruido y ausente), y solo
aparece si las tablas de tu centralita describen ese código.

## Nombres de los intervalos de servicio (`data/service`)

Nombres en español, propios, para los tipos de intervalo que declara cada variante (aceite, frenos,
filtro de partículas…). Las cifras (lo que queda, el porcentaje, los reinicios) salen de las centralitas
del coche; la aplicación no las calcula ni las cambia.

## Datos inventados

El simulador (`--simulate`) usa tres coches inventados y su propia base de datos, `simulador.sqlite`. Todo lo que sale
de él lo dice: los nombres de fichero empiezan por `SIMULADO-`, el informe lleva un aviso, el CSV una columna
`origen` y la copia de seguridad su marca. Una base de datos o una copia de un modo no se abre en el otro.
