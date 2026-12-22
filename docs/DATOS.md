# De dónde salen los datos

## Base de datos del perfil: bmw-unified-db

La aplicación no lee ninguna base de datos de BMW en marcha: genera **en tu ordenador** un perfil del
E90 con lo que necesita (variantes, códigos de avería, datos ambientales, parámetros y escalas).

- Origen: [gediz/bmw-unified-db](https://github.com/gediz/bmw-unified-db), datos extraídos de
  EDIABAS/SP-DATEN y publicados para interoperabilidad. Los derechos de los datos son de BMW.
- Descarga: `https://github.com/gediz/bmw-unified-db/releases/latest/download/bmw.sqlite.gz`
- Suma de comprobación: `https://github.com/gediz/bmw-unified-db/releases/latest/download/SHA256SUMS`.
  Si no coincide, el perfil no se genera.

Ni la base de datos ni el perfil se incluyen en el repositorio (`.gitignore` y
`scripts/check_repo.py` lo impiden).

## Traducciones propias (`data/i18n/es`)

Traducciones al español de los textos de avería, síntomas, datos ambientales y de los parámetros en
vivo más usados de las variantes más probables del coche. Cada entrada guarda una huella del texto original: si la base de datos cambia el
alemán, la traducción deja de aplicarse en lugar de describir otra cosa.

- Están marcadas como `automatic`: **no las ha revisado una persona**. La interfaz lo dice en cada
  avería y siempre muestra el original.
- El repositorio no contiene los textos originales en alemán.

## Fichas de causas y comprobaciones (`data/knowledge`)

Redacción propia a partir de conocimientos generales de motores diésel. No se han contrastado con
documentación de BMW ni las ha revisado una persona; cada ficha lo indica en pantalla.

## Nombres de los intervalos de servicio (`data/service`)

Nombres en español, propios, para los tipos de intervalo que declara cada variante (aceite, frenos,
filtro de partículas…). Las cifras (lo que queda, el porcentaje, los reinicios) salen de las centralitas
del coche; la aplicación no las calcula ni las cambia.
