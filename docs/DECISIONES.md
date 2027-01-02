# Decisiones técnicas y correcciones al plan

El plan inicial y la primera versión contenían supuestos equivocados. Una auditoría los encontró y el código los corrige.
Este documento manda sobre el plan donde no coincidan. Nada de lo que sigue se ha comprobado en un coche.

## Protocolo y tablas de BMW

| Se suponía | Es así | Cómo se sabe |
|---|---|---|
| El síntoma de una avería es el primer byte de su detalle (`F_ART_ERW`) | Son los **cuatro bits bajos del byte de estado**. `F_ART_ERW` es otro dato, el «tipo ampliado» | Tablas `FARTTEXTE` y `FARTTEXTEERWEITERT`, y una grabación de un E90 |
| Basta el texto del código para nombrar la avería | 585 de los 772 códigos de la DDE `d71n47c0` compartían nombre con otro. **La causa va aparte**, en `FARTTYP` y `FARTTEXTEINDIVIDUELL` | Las propias tablas: los 772 códigos tienen causa |
| El bit 7 del estado indica que un testigo está encendido | Indica que esa avería **puede** encenderlo | Definición de BMW de ese bit |
| Una centralita ocupada termina enseguida; tras unas pocas respuestas de «ocupada» era un rechazo | Puede estar trabajando: se la espera (10 s al leer, 30 s al borrar) y, si no termina, **no se sabe** qué hizo | ISO 14230-3 (NR 78) y pruebas con respuestas tardías |
| Una respuesta que no cuadra es un fallo del cable | Puede ser de otra centralita o de la petición anterior: se descarta y se sigue esperando | Pruebas con respuestas rezagadas y ecos mezclados |
| Buscar centralitas da una respuesta por módulo | Puede haber repetidas o contradictorias, y las lentas no llegan a tiempo: se pregunta a esas por separado | Pruebas con un puerto que las provoca |

## Más de un coche

La aplicación se hace para un coche, el 320d E90, y desde el principio se pensó para poder sumar otros. El 318d F31 es el primero
que entra, y con él se decidió cómo se añade uno:

| Se pensó en | Se ha hecho | Por qué |
|---|---|---|
| Un programa para cada coche | Uno solo, con un selector arriba | Comparten el cable, el motor, las pantallas y las fichas. Cambia cómo se les pregunta y qué centralitas llevan |
| Que lo elijas tú y ya está | Elegirlo **y comprobarlo**: al conectar, se le pregunta a la electrónica del motor | Con el coche equivocado, todo saldría sin nombre o, peor, con el de otro. Si contesta el otro, la aplicación se cambia sola y lo dice |
| Una lista única de escaneos y paneles | Cada coche, los suyos | Una avería del E90 no dice nada del F31. El libro y la ficha van con el bastidor |
| Pedirle varios valores a la vez, como al E90 | En el F31, de uno en uno | La lista temporal del E90 no existe en esa generación, y crear otra sería escribir en la centralita |
| Enseñar los intervalos de servicio en los dos | Solo en el E90 | En la serie F cambia el formato, y no hay con qué comprobar cómo se interpreta |
| Dar por hecho qué DDE lleva el F31 | Admitir las tres que BMW montó con el N47 en esa generación | Por la fecha del coche puede ser cualquiera: la que sea lo dirá ella misma |

El F31 habla UDS (ISO 14229) y numera sus averías con tres bytes; el E90, KWP2000 y dos. Las lecturas de cada uno están en
[Solo lectura](SOLO_LECTURA.md), y no hay ninguna escritura para el F31.

## Un coche de otra marca

El Škoda Rapid 1.2 TSI es el tercero, y el primero que no es un BMW:

| Se pensó en | Se ha hecho | Por qué |
|---|---|---|
| Leerlo con el mismo cable | Otro aparato, un adaptador OBDLink EX | El cable K+DCAN solo manda y oye las direcciones que usa BMW, y a muchos ELM327 baratos les faltan órdenes |
| Otra interfaz como VCDS u OBDeleven | El OBDLink EX | Sus aparatos solo trabajan con sus propios programas. El OBDLink tiene las órdenes publicadas |
| Programar también el protocolo antiguo del grupo (TP 2.0) | No, de momento | Los Rapid con este motor llevan, hasta donde se sabe, la electrónica nueva, que usa UDS. Si el tuyo no, se verá al conectarlo |
| Un perfil que generar, como en los BMW | Tablas dentro del programa | Todo lo que se sabe de él es público: la norma OBD-II y textos propios |
| Buscar en internet qué significa cada número de avería de sus centralitas | Enseñar el número y decir que no es público | Las listas que circulan no dicen de dónde salen. Un texto equivocado lleva a cambiar una pieza buena |
| Reconocerlo por su electrónica, como a los BMW | Por el bastidor | A la norma OBD-II contesta el motor de cualquier coche |
| Cambiar solo de coche si contesta otro | Soltar el adaptador y no leer nada | Con ese adaptador no hay otro coche conocido al que cambiar, y lo leído quedaría guardado como si fuera del Škoda |
| Llamar «sin averías» a lo que no sale | Decir qué centralitas no han contestado | De un coche del que no hay escaneos publicados no se sabe cuáles lleva |

## Solo lectura

La aplicación nació con una escritura, borrar averías, protegida con condiciones. Hoy está **cerrada**: primero hay que
comprobar en el coche que lo que se lee es cierto, porque esas condiciones (parado, sin motor, con batería) dependen de
lecturas. El cierre no es un ajuste: solo se abre cambiando el código ([cómo funciona](SOLO_LECTURA.md)).

| Se pensó en | Se ha hecho | Por qué |
|---|---|---|
| Un interruptor «solo lectura» en Ajustes o al arrancar | Un cierre sin interruptor | Lo que se puede activar se acaba activando, por error o con prisa |
| Quitar el código de borrado | Conservarlo cerrado, con sus pruebas | Hará falta más adelante, y sin pruebas se estropearía |
| Comprobarlo solo en el servicio | Cuatro cierres, el último en el propio puerto | Un error en una capa no basta para que salga un telegrama |
| Dejar que el simulador borre | Tampoco | Enseñaría una función que la aplicación no tiene |

## Condiciones para escribir (diseño conservado, hoy sin efecto)

| Se pedía | Ahora | Por qué |
|---|---|---|
| 12,4 V o más | **13,0 V o más**, con cargador | Con el motor parado, 12,4 V no demuestra que haya un cargador, y la tensión puede caer a mitad |
| Leer velocidad, régimen y tensión una vez | Cada uno **por dos caminos** de la DDE, y contrastados antes en ese coche | Un cero mal leído daba por parado un motor en marcha |
| Copia previa de las averías | Copia **con el detalle de todas**, releída justo antes de enviar | La lista sola pierde los kilómetros y los datos para siempre |
| Resultado según la respuesta de la centralita | Resultado **según lo que se relee** | Puede decir que sí y no borrar, o no llegar a contestar |
| Prohibir airbag, DSC, EPS y CAS | **Lista cerrada** de siete módulos; se empieza por los de confort | Lo que no se conoce tampoco se escribe. El FRM queda fuera por el boletín SIB 01 20 16 |
| Variantes «revisadas» | Variantes **documentadas**: las tablas describen ese borrado y no han cambiado | Nadie las había revisado: eran huellas calculadas |
| Declarar el hito 2 con unas casillas | Cada casilla se apoya en una lectura guardada de ese coche | Se podía declarar sin haber escaneado nunca |

## El cable

| Se pensó en | Se ha hecho | Por qué |
|---|---|---|
| Dar por bueno un cable porque se identifica como FTDI `0403:6001` | Decir qué **declara** ser, y medirlo | Ese número lo copia cualquiera. Lo que importa es si se puede leer con él |
| Juzgarlo por si «conecta» | Una **comprobación**: 400 lecturas cortas y 200 largas seguidas, sin repetir ninguna, y se cuentan las que fallan | Un cable malo también conecta; falla de vez en cuando, y al repetir la petición no se nota |
| Dar el cable por perdido si no vuelve un eco | Repetir esa lectura una vez, y **anotarla** | Un chip copiado puede comerse un byte suelto, y eso cortaba el escaneo entero. Pero tampoco se esconde: el informe de conexión cuenta las repetidas. Una escritura no se repetiría nunca |
| Fiarse de un escaneo | Comparar varios seguidos | Si el cable o la aplicación leyeran mal, dos escaneos iguales no saldrían iguales |
| Avisar de ModemManager | No avisar | En Ubuntu 24.04 no toca los chips FTDI: se comprobó con el controlador real |
| Usar el puerto serie de .NET y de EdiabasLib tal cual | Corregirlo por encima en dos cosas (`SystemPortInterface`), sin tocar EdiabasLib | Si se desenchufaba a mitad de una respuesta, el siguiente envío, o el cierre, no acababan **nunca**. Y con el ordenador ocupado se perdía alguna respuesta que había llegado bien (14 de 6000, con una línea perfecta). Los dos los encontró el ensayo con el cable emulado |
| Culpar al cable en cuanto falla el puerto | Esperar hasta dos segundos por si desaparece | Al desenchufarlo, el puerto falla un instante antes de irse, y en ese hueco se decía que el cable no era de fiar |
| Probarlo con el cable cuando llegue | Un ensayo repetible (`frontend/rehearsal`) con el programa instalado y un chip FTDI emulado | Los fallos del puerto, de los permisos y del instalador no aparecen con el simulador, que no usa un puerto de verdad |

## El adaptador

| Se pensó en | Se ha hecho | Por qué |
|---|---|---|
| Usar EdiabasLib también con él | Un programa propio y pequeño que le habla (`AdapterBus`) | EdiabasLib solo lee otras marcas con adaptadores que llevan su propio firmware |
| Quitarle el eco, como hacen casi todos los programas | Dejárselo y comprobarlo letra a letra antes de darle paso | Entre el ordenador y el adaptador no hay suma de comprobación. Es lo que impide que una letra estropeada convierta una lectura en otra cosa |
| Que junte él las respuestas largas | Juntarlas en la aplicación | Así se ve si falta, sobra o se repite una trama. Con una sola fuera de sitio no vale nada de la respuesta |
| Que busque él solo el protocolo del coche | Decírselo | Al buscarlo manda peticiones por su cuenta |
| Esperar a que termine de escuchar | Interrumpirlo en cuanto llega la respuesta | Sigue escuchando un segundo por si contesta alguien más: cada valor en vivo tardaría eso |
| Dar por bueno el que se anuncia como ELM327 | Probar todas las órdenes que hacen falta al conectar | Muchas copias dicen ser una versión que no son |
| Nada sobre los OBDLink que fallan | Avisar si el tuyo puede ser uno | El fabricante lo reconoce para una revisión y unos números de serie, y el adaptador dice los dos |

## Tráfico hacia el coche

- **Contacto quitado:** no había límite. La aplicación podía enviar unas 1.900 peticiones por hora e impedir
  que el coche se durmiera. Ahora espacia las preguntas y a los 5 minutos deja de hacerlas.
- **En marcha:** al conectar se buscaban todas las centralitas, también tras un mal contacto del cable. Ahora solo se
  habla con la DDE; lo demás lo pides tú y con el coche parado. El bus de la aplicación (`GuardedBus`) rechaza lo que
  no cumpla esto, venga de donde venga.
- **Solo lo documentado:** a cada módulo se le piden únicamente los servicios que describen sus tablas; en el Škoda, los de la norma
  OBD-II al motor y cinco lecturas de UDS a las demás.

## El programa

- **Abrirlo dos veces:** la segunda lleva a la que ya está abierta. Dos programas no pueden compartir el cable ni los datos. La
  dirección, que lleva la clave de la sesión, queda en un fichero que solo puede leer tu usuario y se borra al cerrar.
- **Cerrarlo:** desde Ajustes, con Ctrl+C o cerrando la terminal; las tres guardan lo que hubiera a medias. Termina siempre,
  también si el cable lo hubiera dejado esperando.
- **Ayuda:** son estos mismos documentos, convertidos al compilar. Así no hay dos versiones que se puedan contradecir.
- **Nombres de los valores en vivo y de los códigos P:** traducidos de las tablas de BMW y guardados con la aplicación; el texto
  alemán no se publica. Donde la tabla solo repite el nombre interno del dato, se muestra ese nombre.

## Datos

- **Origen:** cada base de datos nace como real o como simulada y no cambia. Informes, CSV y copias lo dicen.
- **Hora del ordenador:** si se atrasa (al sincronizarse), lo que se sabía del coche caduca y se vuelve a preguntar.
- **Al actualizar:** antes de cambiar el formato de los datos se guarda una copia de cómo estaban, junto a ellos.
- **Coche:** se reconoce por su bastidor. Sin él, por las piezas de sus centralitas. Si no está claro, es un coche nuevo.
- **Perfil:** se genera siempre desde la misma versión de la base de datos, con sus sumas en el código. Antes se bajaba la
  «última», que podía cambiar sin aviso.
- **Traducciones y fichas:** el plan pedía revisarlas. Siguen **sin revisión humana**, y se dice en pantalla.

## Lo que sigue sin saberse

Solo se resuelve con el coche delante:

- Qué variante de DDE lleva cada uno. En el E90 se espera `d71n47c0`; si es otra, puede no haber valores en vivo. En el F31 se
  esperan tres posibles.
- Si las centralitas del F31 contestan como las del coche de la grabación, que es más moderno.
- Qué centralitas del Škoda contestan, si alguna usa todavía el protocolo antiguo y si el motor da el kilometraje.
- Qué valores da el borne 15 (`T15_stRaw`) del E90 con el contacto puesto: por eso el contacto lo confirmas tú.
- Cuánto difieren las dos tensiones de su DDE, y si los límites elegidos son cómodos en la práctica.
- Si el orden de los datos del detalle de una avería de su DDE es el que se supone.
- La velocidad real de lectura con el cable y con el adaptador.
