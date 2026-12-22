# obd-carscan

> **Aviso:** esta versión **no es fiable para diagnosticar**. Puede decir «sin fallos» cuando los hay
> e indicar «Conectado» sin estarlo. El borrado de códigos está desactivado.

Aplicación web de diagnóstico para un **BMW 320d E90 LCI (2009), motor N47**. Se está reconstruyendo:
el objetivo es leer todas las centralitas del coche con un cable K+DCAN, sin depender de ningún
programa de BMW.

## Qué hace la versión actual

Un backend en Python (FastAPI y python-OBD) y un frontend en React. Con un adaptador ELM327 solo
lee códigos genéricos del motor y ocho valores en vivo. No lee las demás centralitas, no guarda nada
y sus descripciones son las genéricas de python-OBD.

## Borrar códigos

Borrar códigos **no es reversible**: elimina los datos ambientales de cada avería (en qué condiciones
ocurrió) y reinicia los monitores de diagnóstico. Está desactivado hasta que la aplicación pueda
comprobar que la centralita lo ha aceptado y volver a leer después.

## Arranque de la versión actual

Requiere Linux, Python 3, Node.js 22 y pnpm.

```bash
cd backend && python3 -m venv .venv && .venv/bin/pip install -r requirements.txt
.venv/bin/uvicorn main:app --host 127.0.0.1 --port 8000
# en otra terminal
cd frontend && corepack enable && pnpm install && pnpm dev
```

## Ficheros de BMW y licencia

El proyecto **no distribuye ningún fichero de BMW** (`.prg`, `.grp`, bases de datos ni textos
originales) ni enlaza descargas de ellos.

Se publica bajo **GPL-3.0-or-later** (ver [LICENSE](LICENSE)); [NOTICE](NOTICE) cita los componentes
de terceros, entre ellos [EdiabasLib](https://github.com/uholeschak/ediabaslib).

## Comprobaciones

`python3 scripts/check_repo.py` impide subir ficheros de BMW, bases de datos, bastidores o código
codificado en base64. La integración continua lo ejecuta en cada push, junto con la compilación.
