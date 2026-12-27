# Diseño del borrado de averías (no disponible)

> **La aplicación es de solo lectura y no puede hacer nada de lo que sigue** ([por qué](SOLO_LECTURA.md)). Este
> documento describe el código de borrado que se conserva, cerrado, para estudiarlo cuando las lecturas estén comprobadas
> en el coche. Solo se ejecuta en las pruebas automáticas, contra un coche simulado. **Nunca se ha ejecutado en un coche.**
> Todo se refiere al 320d E90. En el 318d F31 no hay nada que abrir: la aplicación no conoce ninguna escritura.

La única escritura diseñada es **borrar la memoria de averías** de una centralita. No hay código para codificar, programar,
reiniciar intervalos, registrar baterías o inyectores ni mover actuadores. La interfaz que tenía se retiró: habría que
recuperarla del historial de git.

## Qué hace el borrado

Borra las averías de esa centralita **y los datos que guardó al aparecer cada una**, y reinicia los monitores
de emisiones. **No se puede deshacer:** solo queda la copia que la aplicación guarda antes. Las averías cuya
causa siga presente volverán.

## En qué centralitas

Hay una lista cerrada, escrita en el código. En las demás no se puede escribir aunque alguien cambie los
ficheros de datos.

| Módulo | Se puede borrar | Motivo |
|---|---|---|
| ULF, RLS/FZD, Radio 63, IHKA | Sí, son de **confort** | Si algo saliera mal, el coche circularía igual |
| DDE, EKPS, EGS | Sí, **tras uno de confort** | Hacen falta para circular |
| Airbag, DSC, EPS, CAS, AFS, VGSG, LDM | Nunca | Seguridad o inmovilizador |
| JBE | No | Es la pasarela hacia los demás módulos |
| Cuadro (KOMBI) | No | Da los avisos de seguridad y guarda el kilometraje |
| FRM | No | BMW reconoce que puede averiarse durante una diagnosis (SIB 01 20 16) |
| PDC, Radio 62 | No | Los datos de BMW no describen cómo borrar todas sus averías |
| Los demás | No | No se ha comprobado cómo se borran |

Además, la variante exacta que se identifica en tu coche tiene que estar en `documentedVariants`
(`data/policy/database-source.json`) con la misma huella de sus tablas. Estar en esa lista significa que **los
datos de BMW describen ese borrado y que las tablas no han cambiado**. No significa que alguien lo haya revisado
ni probado. El sensor de lluvia (`rls_87`) y varias radios se quedan fuera por eso.

## Cuándo se ofrecería

En un coche real, solo tras superar el **hito 2** en **Ajustes → Comprobaciones en tu coche**. Cada
casilla exige una lectura guardada **de ese mismo coche** (se apunta a su bastidor y no vale para otro):

1. Los intervalos de servicio coinciden con los del cuadro.
2. Al quitar una bombilla de la matrícula, el FRM señala una avería presente, y al ponerla deja de estarlo.
3. El escaneo coincide con otra herramienta (Deep OBD o ISTA) en módulos, códigos y estado.

Aun así, no estaría disponible, y diría por qué, mientras falte algo de esto:

- El coche está conectado, no se mueve y se conoce su bastidor.
- Has contrastado en **En vivo**, en ese coche, la **tensión** (con un polímetro), la **velocidad** y el
  **régimen** (con el cuadro). La velocidad solo se puede dar por buena si se ha visto a 20 km/h o más, y el
  régimen, a 500 rpm o más: un valor que siempre dice cero no demuestra nada.
- Has dicho que tienes un cargador o una fuente que mantiene 13 V o más.
- Las averías de ese módulo están leídas.
- **El primer borrado** se hace en un módulo de confort si alguno tiene averías. Si ninguno las tiene, puedes
  empezar por otro, con una confirmación aparte.

## Qué se comprueba antes de enviar

Al pulsar «Borrar averías…» la aplicación observa el coche durante **10 segundos**. Lo que falta, lo imposible y
lo que se contradice cuenta como **no cumplido**.

| Condición | Cómo se sabe |
|---|---|
| Es el coche escaneado | Se vuelve a leer su bastidor. Si no se lee o es otro, no se borra |
| Copia completa | Se releen las averías y **el detalle de todas**. Si falta uno, no se borra |
| Coche detenido | Dos velocidades de la DDE, a 0 km/h y de acuerdo entre sí |
| Motor parado | Dos regímenes de la DDE, a 0 rpm y de acuerdo entre sí |
| Contacto | La DDE no dice que esté quitado, **y lo confirmas tú** |
| Batería a **13,0 V o más**, estable (0,3 V como mucho) | Dos tensiones de la DDE, que no pueden diferir más de 0,5 V |
| Freno de mano puesto y cargador conectado y encendido | Lo confirmas tú |

Los límites son **criterio propio y prudente, no datos de BMW**. Con el motor parado, 13 V solo los da un
cargador: es lo que mantiene la tensión si la centralita tarda.

Después marcas las confirmaciones y escribes el nombre del módulo. La preparación vale **60 segundos y una sola
vez**. Justo antes de enviar se releen el estado del coche, la identificación del módulo y la lista de averías: si
algo ha cambiado, aunque sea una avería nueva, **no se envía nada**.

## Cómo se envía

Se manda **una sola petición** (`14 FF FF`), sin reintentos y con la telemetría en pausa. Antes de enviarla se
anota en el disco que va a salir; si no se puede anotar, no se envía. Si la centralita pide tiempo, se la espera
hasta 30 segundos.

## Cómo puede acabar

El resultado lo decide **lo que se lee después**, no lo que contestó la centralita.

| Resultado | Significado |
|---|---|
| Borrado y comprobado | Aceptó, y al releer no queda ninguna de las anteriores sin borrar |
| No lo ha borrado todo | Dijo que sí, pero alguna sigue igual o no consta que se borrara |
| La centralita lo ha rechazado | Dijo que no, y no consta que haya cambiado nada |
| No se sabe si se ha borrado | No contestó, no se pudo releer, o dijo que no y algo cambió. **No se repite** |
| No se ha enviado nada | Una condición dejó de cumplirse, o se canceló antes de enviar |

De cada avería se dice si está borrada, si ha vuelto, si sigue igual o si es nueva. El último borrado de cada
módulo se puede volver a ver en su pantalla, aunque recargues la página o se cierre la aplicación a la mitad: en
ese caso consta como «no se sabe».

Si el resultado es «no se sabe» o «no lo ha borrado todo», **no lo repitas sin más**: escanea el módulo y mira
cómo ha quedado.

Todo queda en **Actividad**, con cada telegrama en el registro.

## Garantías en el código

- La política deniega todo lo que no esté en la lista permitida (`data/policy/database-source.json`).
- Aunque alguien añada algo al fichero por error, los límites del código (`HardLimits`) solo dejan construir las
  lecturas conocidas y `14 FF FF`, y solo escribir en la lista cerrada de módulos.
- Las lecturas y las escrituras van por caminos separados: una escritura no puede salir por el de lectura.
- No existe ninguna consola para enviar telegramas libres.
