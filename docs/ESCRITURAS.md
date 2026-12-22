# Escrituras en el coche

La aplicación **solo sabe hacer una escritura: borrar la memoria de averías** de una centralita. No codifica,
no programa, no reinicia intervalos, no registra baterías ni mueve actuadores.

> **Nunca se ha ejecutado en un coche.** Se ha probado contra el simulador. La primera vez en el coche,
> empieza por una avería leve y antigua de un módulo que no sea de seguridad.

## Qué hace el borrado

Borra las averías de esa centralita **y los datos que guardó al aparecer cada una**, y reinicia los monitores
de emisiones. **No se puede deshacer:** solo queda la copia que la aplicación guarda antes. Las averías cuya
causa siga presente volverán.

No está disponible en airbag, DSC (frenos y estabilidad), EPS (dirección) ni CAS (arranque y llaves).

## Cuándo aparece

En un coche real el botón está oculto hasta que declaras en **Ajustes → Comprobaciones en tu coche**:

1. **Hito 2:** los intervalos coinciden con el cuadro; el FRM señala una bombilla de la matrícula al quitarla y
   deja de darla por presente al ponerla; y el escaneo coincide con otra herramienta (Deep OBD o ISTA).
2. **Un cargador o fuente que mantenga 13 V o más.** Sin confirmarlo no se ofrece ninguna escritura.

Con `--simulate` no hace falta declarar nada: no hay ningún coche.

## Qué se comprueba antes de enviar

| Condición | Cómo se sabe |
|---|---|
| Copia previa de las averías | La aplicación vuelve a leer el módulo y la guarda como lectura |
| Coche detenido (0 km/h) | Velocidad que da la DDE |
| Motor parado | Régimen que da la DDE |
| Batería a 12,4 V o más, estable 10 s (variación de 0,3 V como mucho) | Tensión que da la DDE. **Los dos límites son criterio propio y prudente, no datos de BMW** |
| Contacto puesto | **Lo confirmas tú:** la aplicación no sabe leerlo con seguridad |
| Freno de mano puesto | Lo confirmas tú |

Además hay que escribir el nombre del módulo. La preparación vale **60 s y una sola vez**, deja de valer si se
vuelve a conectar, y justo antes de enviar se vuelven a leer las condiciones y la identificación del módulo.
Si algo ha cambiado, no se envía nada.

## Cómo se envía y qué puede pasar

Se manda **una sola petición** (`14 FF FF`), sin reintentos y con la telemetría en pausa. Después se vuelve a
leer el módulo y se dice de cada avería si se ha borrado, ha vuelto, sigue o es nueva.

| Resultado | Significado |
|---|---|
| Borrado y comprobado | La centralita aceptó y la nueva lectura lo confirma, avería por avería |
| La centralita lo ha rechazado | Contestó que no |
| No se sabe si se ha borrado | Se envió y no hubo respuesta. **No se repite:** se vuelve a leer y se muestra cómo quedó |
| No se ha enviado nada | Una condición dejó de cumplirse o se canceló antes de enviar |

Todo queda en **Actividad**: lo preparado, lo rechazado, lo enviado y el resultado, además de cada telegrama en
el registro.

## Garantías en el código

- La política deniega todo lo que no esté en la lista permitida (`data/policy/database-source.json`).
- Aunque alguien añada algo al fichero por error, los límites escritos en el código (`HardLimits`) solo dejan
  construir las lecturas conocidas y `14 FF FF`, y nunca escribir en airbag, DSC, EPS ni CAS.
- En el coche real solo se escribe en variantes cuyas tablas se han revisado (`reviewedVariants`).
- No existe ninguna consola para enviar telegramas libres.
