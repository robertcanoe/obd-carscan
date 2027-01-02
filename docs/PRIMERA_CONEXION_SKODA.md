# Primera conexión con el Škoda

Paso a paso, desde que llega el adaptador hasta saber si te puedes fiar de lo que lee. **Todo es de lectura**: la aplicación no
puede borrar ni cambiar nada en el coche ([por qué](SOLO_LECTURA.md)). Reserva una hora, de la que el contacto estará
puesto unos 15 minutos.

Es para el **Škoda Rapid 1.2 TSI con motor CJZC**, de año-modelo 2016 en adelante. Los BMW tienen [otra hoja](PRIMERA_CONEXION.md):
se conectan con un cable distinto.

**Nadie ha leído todavía este coche con esta aplicación.** El motor tiene que contestar, porque lo obliga la norma europea. De las
demás centralitas solo se sabe lo que llevan coches parecidos: cuáles tiene el tuyo, y cuáles contestan, se verá en el
[paso 6](#6-leer).

## Para y desconecta si…

- se enciende un testigo que no estaba en la foto del [paso 3](#3-el-coche-antes-de-conectar);
- aparece el aviso «Batería baja» (menos de 12,0 V);
- el adaptador huele o quema (que se temple es normal);
- el coche hace algo raro: cierres, luces, ventiladores.

Cómo: pulsa «Desconectar», quita el contacto y saca el adaptador de la toma. Anota lo que has visto y no lo repitas.

## Antes de comprar el adaptador

- **OBDLink EX, con USB.** Es para el que está hecha la aplicación. El cable K+DCAN de los BMW no habla con este coche.
- En un sitio que **admita devoluciones**: hasta acabar esta hoja no sabrás si el tuyo vale.
- El fabricante reconoce un fallo en algunos, de la **revisión 2.7.1** y con un número de serie mayor que **223230440700**: dejan de
  comunicar si el USB del ordenador da más de 5,10 V. Según él, les pasa a menos del 0,5 % de sus usuarios. La aplicación lee los
  dos datos y te avisa si el tuyo puede ser uno de ellos.
- Un **ELM327** por USB solo sirve si entiende las mismas órdenes, y a muchas copias baratas les faltan. La aplicación las prueba al
  conectar: si no acepta alguna, lo dice y no lo usa.

## 1. El adaptador en la mesa, sin enchufar

Haz fotos de la etiqueta y del conector, guarda la caja y apunta el número de serie. No tiene ningún interruptor que mover.

## 2. En casa, sin el coche

1. Instala la aplicación con `./instalar.sh` y, si lo pide, **reinicia el ordenador**.
2. Ábrela desde el menú y elige arriba **Rapid 1.2 TSI**. Para este coche no hay que generar los datos de BMW.
3. Ve a **Conexión** y enchufa el adaptador **solo al USB**. En unos segundos aparece en el paso 1. Lo esperado:

   | Dato | Esperado | Si no |
   |---|---|---|
   | Nombre | OBDLink, `0403:6015` | Si sale otro, mira que sea tu adaptador y elígelo tú en el punto siguiente |
   | Latencia | 1 ms | Copia y ejecuta la orden del aviso |
   | Permiso | Sin avisos | Reinicia el ordenador |

   Si no aparece nada, prueba otro USB. Si `lsusb` tampoco lo ve, está averiado.
4. Pulsa «Usar este adaptador». Debe salir **«Adaptador en el USB, sin respuesta del coche»**: es lo correcto, porque no está en
   ningún coche. Debajo verás su modelo, su revisión y su número de serie.
5. Pulsa «Desconectar». Desenchufa el USB, vuelve a enchufarlo y comprueba que reaparece.

## 3. El coche, antes de conectar

1. Parado, en llano, freno de mano puesto y en punto muerto. En un sitio ventilado.
2. Batería en reposo a **12,4 V o más**, con el polímetro. Si tiene menos, cárgala y déjalo para otro momento.
3. Luces, climatizador y radio, apagados.
4. El portátil, con la batería cargada, sin su cargador y con la suspensión automática quitada.
5. Pon el contacto sin arrancar (con llave, gírala hasta que se encienda el cuadro; con botón, púlsalo sin pisar el embrague),
   **haz una foto del cuadro** y quita el contacto. Esa foto dice qué testigos había antes de tocar nada.
6. No dejes otro aparato en la toma OBD ni abras otro programa de diagnóstico.

## 4. Conectar

1. **Con el contacto quitado**, el adaptador en la toma OBD y después el USB en el portátil.
2. Pon el contacto sin arrancar. Desde aquí, no más de unos 15 minutos sin cargador (es un límite de prudencia propio, no un
   dato de Škoda).
3. En **Conexión**, pulsa «Conectar». En unos segundos debe salir **«Conectado · motor»** y la tensión.
4. Mira el cuadro: los mismos testigos que en la foto.
5. Compara la tensión con la del polímetro. Es la que le llega a la electrónica del motor: unas décimas menos que en la batería entra
   en lo normal.

Lo primero que lee es el bastidor. Si dice **«El coche que contesta no es un Škoda Rapid»**, suelta el adaptador y no lee nada más.
Si aun así es tu Rapid, no insistas: descarga el informe de conexión y enséñaselo a quien lleve el programa.

## 5. Comprobar el adaptador

En **Conexión**, paso 3, pulsa «Comprobar el adaptador». Le hace unas 600 preguntas a la electrónica del motor y cuenta las que
fallan. Debería tardar menos de un minuto.

| Resultado | Qué hacer |
|---|---|
| **Bien** | Sigue |
| **Sirve, con algún fallo** | Repítelo. Si siempre falla alguna, prueba otro USB antes de seguir |
| **No es de fiar** | No sigas: lo que leyeras podría ser falso. Prueba otro USB; si no mejora, devuelve el adaptador |
| **El coche no contesta** | Mira que el contacto esté puesto. Si lo está y la aplicación te ha avisado del fallo del fabricante, prueba en otro ordenador |
| **Sin corriente** | Encaja mejor el adaptador en la toma. Si sigue igual, no llegan los 12 V o está averiado |

## 6. Leer

1. En **Conexión**, paso 4, pulsa «Escanear». Si pregunta «¿El coche está parado?», confírmalo solo si lo está.
2. **Repítelo hasta tener tres.** La aplicación los compara: deben haber leído lo mismo.
3. Abre **Centralitas** y mira cuáles han contestado. Abajo están las que no: de esas **no se sabe** si tu coche no las lleva o si no
   se pueden leer. Deberían salir siempre el motor, los frenos (ABS), la electrónica central (BCM), el airbag, el cuadro, la pasarela
   y la dirección. Si falta alguna, queda en el informe: puede que tu coche lleve una electrónica más antigua, que la aplicación no
   sabe leer.
4. Las averías del motor salen con su texto y, si el coche los guardó, con los datos del momento. Las de las demás centralitas salen
   **solo con su número**, porque el grupo Volkswagen no publica qué significan. Ese número es el que enseñan VCDS y OBDeleven.

## 7. Cerrar y guardar las pruebas

1. «Desconectar», contacto quitado y adaptador fuera de la toma. Pon el contacto otra vez, sin el adaptador: los mismos testigos que
   en la foto.
2. En **Conexión**, «Descargar el informe de conexión». Dice qué adaptador es, qué ha contestado, qué ha fallado y **qué se ha
   enviado al coche**. En «Peticiones anotadas» tiene que poner que **todas son lecturas conocidas**. Si pone otra cosa, no lo
   uses más y enséñaselo a quien lleve el programa.
3. En **Actividad**, «Exportar registro y telegramas». En **Ajustes**, «Descargar copia».

Con esos ficheros se puede corregir lo que no haya ido bien. El informe de conexión no lleva el bastidor; la copia de seguridad,
sí.

## Otro día: comprobar que lo leído es verdad

Hasta aquí sabes que el adaptador lee siempre lo mismo, no que sea cierto. Para eso:

1. **Régimen:** arranca el motor y compara «Régimen del motor» con el cuentarrevoluciones.
2. **Velocidad:** graba un trayecto, con un acompañante manejando el portátil, y compárala con el cuadro. El cuadro suele marcar
   algo más.
3. **Temperatura:** con el motor caliente, el refrigerante ronda los 90 °C.
4. **Otra herramienta:** compara las averías con las que lea un taller, VCDS u OBDeleven. Los números tienen que ser los mismos.

Cuando un valor coincida, pulsa «Contrastado en el coche» en **En vivo**. No habilita nada: sirve para saber cuánto te puedes fiar.

## Qué demuestra y qué no

Si todo sale, ese adaptador lee tu coche de forma estable con esta aplicación. No demuestra que se lean todas sus centralitas, ni que
las que no han contestado estén sin averías. [Qué está verificado](VERIFICACION.md) dice qué se ha comprobado de cada cosa, y cómo.
