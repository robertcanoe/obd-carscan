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
| Probarlo con el cable cuando llegue | Un ensayo repetible (`frontend/rehearsal`) con el programa instalado y un chip FTDI emulado | Los fallos del puerto, de los permisos y del instalador no aparecen con el simulador, que no usa un puerto de verdad |

## Tráfico hacia el coche

- **Contacto quitado:** no había límite. La aplicación podía enviar unas 1.900 peticiones por hora e impedir
  que el coche se durmiera. Ahora espacia las preguntas y a los 5 minutos deja de hacerlas.
- **En marcha:** al conectar se buscaban todas las centralitas, también tras un mal contacto del cable. Ahora solo se
  habla con la DDE; lo demás lo pides tú y con el coche parado. El bus de la aplicación (`GuardedBus`) rechaza lo que
  no cumpla esto, venga de donde venga.
- **Solo lo documentado:** a cada módulo se le piden únicamente los servicios que describen sus tablas.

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

- Qué variante de DDE lleva. Se espera `d71n47c0`; si es otra, puede no haber valores en vivo.
- Qué valores da el borne 15 (`T15_stRaw`) con el contacto puesto: por eso el contacto lo confirmas tú.
- Cuánto difieren las dos tensiones de la DDE, y si los límites elegidos son cómodos en la práctica.
- Si el orden de los datos del detalle de una avería de la DDE es el que se supone.
- La velocidad real de lectura con el cable.
