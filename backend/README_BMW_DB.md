# Base de datos BMW (bmw-unified-db)

La versión actual de la aplicación **ya no consulta** esta base de datos: la consulta anterior leía
una tabla genérica de terceros que dejaba sin texto el 77 % de los códigos y daba descripciones
equivocadas en otros.

El servicio nuevo la usará para generar un perfil local del E90 (variantes, averías y escalas).

- Origen: [gediz/bmw-unified-db](https://github.com/gediz/bmw-unified-db), datos extraídos de
  EDIABAS/SP-DATEN y publicados para interoperabilidad. Los derechos de los datos son de BMW.
- Descarga: `https://github.com/gediz/bmw-unified-db/releases/latest/download/bmw.sqlite.gz`
- Suma de comprobación: `https://github.com/gediz/bmw-unified-db/releases/latest/download/SHA256SUMS`

La base de datos no se incluye en el repositorio y `.gitignore` la excluye.
