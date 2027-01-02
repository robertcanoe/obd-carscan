# Primera conexión con un BMW

Paso a paso, desde que llega el cable hasta saber si te puedes fiar de lo que lee. **Todo es de lectura**: la aplicación no
puede borrar ni cambiar nada en el coche ([por qué](SOLO_LECTURA.md)). Reserva una hora, de la que el contacto estará
puesto unos 15 minutos.

Sirve para los dos BMW, el **320d E90** y el **318d F31**, con el mismo cable. Haz la hoja entera con uno y repite los pasos 3
a 7 con el otro. Si puedes elegir, empieza por el E90: es del que más se sabe. El Škoda se conecta con otro aparato y tiene
[su propia hoja](PRIMERA_CONEXION_SKODA.md).

## Para y desconecta si…

- se enciende un testigo que no estaba en la foto del [paso 3](#3-el-coche-antes-de-conectar);
- aparece el aviso «Batería baja» (menos de 12,0 V);
- el cable huele o quema (que se temple es normal);
- el coche hace algo raro: cierres, luces, ventiladores.

Cómo: pulsa «Desconectar», quita el contacto y saca el cable de la toma. Anota lo que has visto y no lo repitas.

## Antes de comprar el cable

- **K+DCAN con chip FTDI FT232RL** y conector OBD de 16 patillas. Ni un ELM327 ni el OBDLink del Škoda sirven.
- Con **interruptor** entre K y DCAN, o que diga que vale para coches de 2007 en adelante sin tocar nada. Los dos BMW usan DCAN.
- En un sitio que **admita devoluciones**: hasta acabar esta hoja no sabrás si el cable vale.
- Nada en el anuncio demuestra que el chip sea auténtico, y tampoco lo demuestra lo que diga Linux: las copias se identifican
  igual. Lo que decide es la «Comprobación del cable», en el coche.

## 1. El cable en la mesa, sin enchufar

1. Haz fotos de la etiqueta y del conector. Guarda la caja.
2. **Busca la posición DCAN del interruptor** con el polímetro en continuidad. En el conector OBD, mide las dos últimas patillas
   de cada extremo, en las dos filas. Una pareja pita en una posición del interruptor y en la otra no: son la 7 y la 8.
   **Déjalo donde no pita.** Si el rótulo dice lo contrario, manda la medida. Si ninguna pareja cambia, usa la que ponga
   «DCAN» y anótalo.
3. No muevas el interruptor con el cable enchufado, ni al USB ni al coche.
4. No lo estrenes en un ordenador con Windows: los controladores de FTDI para Windows han llegado a inutilizar chips copiados.
   En Linux no pasa.

## 2. En casa, sin el coche

1. Instala la aplicación con `./instalar.sh` y, si lo pide, **reinicia el ordenador**.
2. Ábrela desde el menú. En **Conexión**, paso 1, pulsa «Generar los datos» (necesita internet).
3. Enchufa el cable **solo al USB**. En unos segundos aparece en el paso 2. Lo esperado:

   | Dato | Esperado | Si no |
   |---|---|---|
   | Chip | FT232R, `0403:6001`, revisión 6.00 | La aplicación dice qué es y si conviene devolverlo |
   | Número de serie | Uno propio | Si es `A50285BI` o `00000000`, casi seguro que es una copia |
   | Latencia | 1 ms | Copia y ejecuta la orden del aviso |
   | Permiso | Sin avisos | Reinicia el ordenador |

   Si no aparece nada, prueba otro USB. Si `lsusb` tampoco lo ve, está averiado.
4. Pulsa «Usar este cable». Debe salir **«Cable en el USB, sin respuesta del coche»**: es lo correcto, porque sin el coche no
   tiene corriente. También vale «El coche no contesta»: depende de cómo esté hecho el cable.
5. Pulsa «Desconectar». Desenchufa el USB, vuelve a enchufarlo y comprueba que reaparece.

## 3. El coche, antes de conectar

1. Parado, en llano, freno de mano puesto y en punto muerto o en P. En un sitio ventilado.
2. Batería en reposo a **12,4 V o más**, con el polímetro. Si tiene menos, cárgala y déjalo para otro momento.
3. Luces, climatizador, radio y asientos calefactados, apagados.
4. El portátil, con la batería cargada, sin su cargador y con la suspensión automática quitada.
5. Pon el contacto sin arrancar (START/STOP sin pisar embrague ni freno), **haz una foto del cuadro** y quita el contacto. Esa
   foto dice qué testigos había antes de tocar nada.
6. No dejes otro aparato en la toma OBD ni abras otro programa de diagnóstico.

## 4. Conectar

1. **Con el contacto quitado**, el cable en la toma OBD y después el USB en el portátil.
2. Pon el contacto sin arrancar. Desde aquí, no más de unos 15 minutos sin cargador (es un límite de prudencia propio, no un
   dato de BMW).
3. En **Conexión**, pulsa «Conectar». En unos segundos debe salir **«Conectado · DDE»** y la tensión de la batería, y arriba tiene
   que quedar marcado el coche en el que estás. Si no era el elegido, la aplicación se cambia sola y lo dice.
4. Mira el cuadro: los mismos testigos que en la foto.
5. Compara la tensión con la del polímetro. Una diferencia de 0,2 V entra en lo normal.

## 5. Comprobar el cable

En **Conexión**, paso 4, pulsa «Comprobar el cable». Le hace unas 600 preguntas a la electrónica del motor y cuenta las que
fallan. Tarda menos de un minuto.

| Resultado | Qué hacer |
|---|---|
| **Bien** | Sigue |
| **Sirve, con algún fallo** | Repítelo. Si siempre falla alguna, prueba otro USB antes de seguir |
| **No es de fiar** | No sigas: lo que leyeras podría ser falso. Prueba otro USB; si no mejora, devuelve el cable |
| **El coche no contesta** | Contacto puesto, y el interruptor en DCAN. Si las dos cosas están bien, el cable puede tener apagado su modo CAN: anótalo y para |
| **Sin corriente** | Encaja mejor el cable en la toma. Si sigue igual, está averiado |

## 6. Leer

1. En **Conexión**, paso 5, pulsa «Escanear». Si pregunta «¿El coche está parado?», confírmalo solo si lo está.
2. **Repítelo hasta tener tres.** La aplicación los compara: deben haber leído lo mismo. Que una centralita no conteste es
   normal si tu coche no la lleva, pero siempre tiene que ser la misma.
3. En **Centralitas → DDE**, mira la variante. En el E90 se espera `d71n47c0`; en el F31, `d72n47a0`, `d70bx7a0` o `d75bx7a0`.
   Si sale otra, sigue: queda en el informe.

## 7. Cerrar y guardar las pruebas

1. «Desconectar», contacto quitado y cable fuera de la toma. Pon el contacto otra vez, sin el cable: los mismos testigos que en
   la foto.
2. En **Conexión**, «Descargar el informe de conexión». Dice qué cable es, qué ha contestado, qué ha fallado y **qué se ha
   enviado al coche**. En «Peticiones anotadas» tiene que poner que **todas son lecturas conocidas**. Si pone otra cosa, no lo
   uses más y enséñaselo a quien lleve el programa. En la tabla de lo enviado, «Repetidas» debería ser cero: si no, el cable
   pierde datos aunque la aplicación lo arregle.
3. En **Actividad**, «Exportar registro y telegramas». En **Ajustes**, «Descargar copia».

Con esos ficheros se puede corregir lo que no haya ido bien. El informe de conexión no lleva el bastidor; la copia de seguridad,
sí.

## Otro día: comprobar que lo leído es verdad

Hasta aquí sabes que el cable lee siempre lo mismo, no que sea cierto. Para eso:

1. **Régimen:** arranca el motor y compara «Régimen del motor» con el cuentarrevoluciones.
2. **Velocidad:** graba un trayecto, con un acompañante manejando el portátil, y compárala con el cuadro.
3. **Una avería conocida:** en el E90, quita una bombilla de la matrícula y escanea; debe salir en el FRM. Ponla y escanea otra
   vez; ya no debe estar presente. En el F31 vale cualquier bombilla trasera que puedas quitar, y sale en la REM; si sus luces son
   de LED, sáltate este paso.
4. **Otra herramienta:** compara las averías con las que lea un taller u otro programa.
5. **Intervalos:** en el E90, compara Mantenimiento con el menú de servicio del cuadro. Los del F31 la aplicación no los lee.
6. **Kilometraje:** en el F31, compara el de Inicio con el del cuadro.

Apunta lo que coincida en **Ajustes → Comprobaciones en tu coche**. No habilita nada: sirve para saber cuánto te puedes fiar.

## Qué demuestra y qué no

Si todo sale, ese cable lee tu coche de forma estable con esta aplicación. No demuestra que el chip sea auténtico, ni que los
textos de las averías sean correctos. [Qué está verificado](VERIFICACION.md) dice qué se ha comprobado de cada cosa, y cómo.
