# Recorrido por las pantallas

Todo lo que se ve en OBD CarScan, pantalla por pantalla. Las capturas salen del simulador: los coches, las averías y los kilómetros son inventados, y por eso todas llevan el aviso amarillo. Siguen el tema claro u oscuro que tengas en GitHub.

Para las instrucciones paso a paso está el [manual](MANUAL.md).

- [Inicio](#inicio)
- [El coche](#el-coche)
- [Averías](#averías)
- [Centralitas](#centralitas)
- [En vivo](#en-vivo)
- [Modo conducción](#modo-conducción)
- [Mantenimiento](#mantenimiento)
- [Conexión](#conexión)
- [Actividad, Ajustes y Ayuda](#actividad-ajustes-y-ayuda)
- [Lo que no puede hacer](#lo-que-no-puede-hacer)

## Inicio

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/inicio-dark.webp"><img src="capturas/inicio-light.webp" alt="Inicio: estado general, último escaneo, ficha del coche, próximos servicios, filtro de partículas y centralitas"></picture>

El coche de un vistazo: cuántas averías están presentes, cuándo fue el último escaneo, qué servicios se acercan, cómo está el filtro de partículas y en qué estado quedó cada centralita. El bastidor va oculto hasta que pulsas **Mostrar**.

Arriba, siempre a la vista: el coche elegido, si está conectado, la tensión de la batería y cuándo se leyó.

## El coche

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/otro-coche-dark.webp"><img src="capturas/otro-coche-light.webp" alt="Inicio con el Škoda: otras centralitas, otras averías y sin filtro de partículas"></picture>

Arriba a la izquierda se elige el coche. Cada uno tiene sus escaneos, su libro, sus paneles y sus límites de aviso. Al conectar, la aplicación comprueba cuál es. Entre los dos BMW, si contesta el otro, se cambia sola y lo dice. Con el Škoda, que aquí es el elegido, mira el bastidor: si el adaptador está en otro coche, no lee nada.

Lo que un coche no da, se dice en lugar de dejarlo en blanco: el kilometraje en este Škoda inventado, o los intervalos de servicio del F31, que los guarda en un formato que no es público.

## Averías

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/averias-dark.webp"><img src="capturas/averias-light.webp" alt="Lista de averías con su gravedad y su estado, y los escaneos guardados"></picture>

**Escanear** pregunta a todas las centralitas, con el coche parado. Cada avería dice el sitio y, si BMW la da, la causa concreta. Se ordenan por gravedad y se pueden filtrar.

| Estado | Significa |
| --- | --- |
| Presente | Ocurre ahora y está guardada |
| Pendiente | Ocurre, aún sin confirmar |
| Guardada | Ocurrió, y ahora no está |
| No producida | Registrada sin haber llegado a ocurrir |

Debajo quedan los escaneos hechos. A cada uno se le puede poner una **nota**, y de cada uno sale un **informe** en HTML o una lista en **CSV**. También se comparan dos: qué averías son nuevas, cuáles han desaparecido y cuáles siguen.

### La ficha de una avería

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/causas-dark.webp"><img src="capturas/causas-light.webp" alt="Datos del motor cuando se produjo la avería, causas probables y qué comprobar"></picture>

Al abrirla: cuántas veces ha aparecido, a qué kilómetros, qué hacía el motor en ese momento y, en las más habituales, una ficha con las **causas probables** y lo que conviene **comprobar** antes de cambiar nada. **Ver en vivo** abre los valores que ayudan a encontrarla.

Un código señala un circuito o un síntoma, no una pieza rota.

### Cuando solo se sabe el número

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/numero-dark.webp"><img src="capturas/numero-light.webp" alt="Una avería del Škoda con su número, cuántas veces ha salido y a qué kilometraje, y el aviso de que su significado no es público"></picture>

Las averías del motor del Škoda llevan un código estándar, con su significado. Las de sus demás centralitas, un número: el grupo Volkswagen no publica qué quieren decir, y la aplicación no se lo inventa. Con ese número, un taller, VCDS u OBDeleven dicen qué es.

## Centralitas

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/centralitas-dark.webp"><img src="capturas/centralitas-light.webp" alt="Las centralitas del coche, con lo que hace cada una y su estado"></picture>

Todas las que contestan, con lo que hacen, cómo se identifican y sus averías. Al entrar en una se ve cómo se identifica (pieza, versión, fabricante) y se puede volver a leer sola. Si alguna no contesta, se dice: no saber nada de ella no es lo mismo que estar sin averías. En el Škoda, del que no se sabe todavía cuáles lleva, hay debajo una lista con las que se han buscado y no han contestado.

## En vivo

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/en-vivo-dark.webp"><img src="capturas/en-vivo-light.webp" alt="Panel del turbo, con cada valor, su antigüedad y su mínimo y máximo"></picture>

Tres paneles de serie, **Motor**, **Turbo** y **Filtro de partículas** (o **Mezcla y encendido**, en el Škoda), que se pueden cambiar. Con el buscador se añade cualquier parámetro de los que da la electrónica del motor: más de mil en un BMW y, en el Škoda, los de la norma OBD-II que diga tener.

- Cada valor dice hace cuánto se leyó y su mínimo y su máximo. Si deja de renovarse, se apaga y lo dice.
- **Sin validar** quiere decir que todavía no lo has comparado con otro medio en tu coche. Cuando lo hagas, pulsa **Contrastado en el coche**.
- **Grabar** guarda lo que se muestra, aunque cierres la pestaña. Luego se revisa, se amplía y se exporta a CSV.

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/graficas-dark.webp"><img src="capturas/graficas-light.webp" alt="Gráficas del último minuto: presión del turbo y masa de aire, reales y pedidas"></picture>

Hasta seis valores en gráfica, del último minuto o de los últimos cinco. Comparar lo que el motor pide con lo que recibe ayuda, por ejemplo, a ver una fuga en el circuito del turbo.

## Modo conducción

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/conduccion-dark.webp"><img src="capturas/conduccion-light.webp" alt="Seis valores en grande y un solo botón para marcar un momento"></picture>

Se activa solo en cuanto el coche se mueve. Cifras grandes, sin menús y con una sola acción, **Marcar un momento**, para señalar en la grabación cuándo has notado algo. Lo maneja el acompañante.

## Mantenimiento

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/mantenimiento-dark.webp"><img src="capturas/mantenimiento-light.webp" alt="Intervalos de servicio con lo que queda de cada uno, y los datos del filtro de partículas"></picture>

Los intervalos de servicio que guarda el coche y los datos del **filtro de partículas**: hollín, regeneraciones y distancias. Solo donde se pueden leer: los intervalos, en el E90, y el filtro, en los dos BMW.

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/libro-dark.webp"><img src="capturas/libro-light.webp" alt="Recordatorios por kilómetros o fecha, y el libro de mantenimiento"></picture>

El **libro** recoge lo que se le hace al coche, con sus piezas y su coste, y los **recordatorios** avisan por kilómetros o por fecha. Se exporta, se importa y sale en una hoja para imprimir.

## Conexión

<picture><source media="(prefers-color-scheme: dark)" srcset="capturas/conexion-dark.webp"><img src="capturas/conexion-light.webp" alt="Los pasos para conectar: datos de BMW, cable, coche, comprobación del cable y escaneos repetidos"></picture>

Los pasos de la primera vez, en orden: preparar los datos de BMW, enchufar el cable, conectarlo al coche, **comprobar el cable** con cientos de lecturas y repetir el escaneo para ver si lee siempre lo mismo. Con el Škoda son los mismos, con su adaptador en lugar del cable y sin datos que preparar. Una hoja los explica con lo que se espera en cada uno: la [de los BMW](PRIMERA_CONEXION.md) o la [del Škoda](PRIMERA_CONEXION_SKODA.md).

## Actividad, Ajustes y Ayuda

| Sección | Qué hay |
| --- | --- |
| **Actividad** | Los avisos y un registro, que no se puede editar, de todo lo que se ha hecho con el coche |
| **Ajustes** | Tema claro, para usar el portátil al sol; límites de aviso; lo que has contrastado en tu coche; copia de seguridad, y cerrar el programa |
| **Ayuda** | El manual y los demás documentos, sin internet |

## Lo que no puede hacer

- **Borrar averías ni cambiar nada en el coche.** [Por qué](SOLO_LECTURA.md).
- **Saber si hay una regeneración del filtro en curso.** Los datos públicos no dicen cómo se lee.
- **Leer los intervalos de servicio del F31 ni del Škoda.**
- **Decir qué significan las averías de las centralitas del Škoda**, salvo las del motor.
- **Hablar con un coche que no sea de los que conoce.** [Cómo se añade otro](AMPLIAR.md).
