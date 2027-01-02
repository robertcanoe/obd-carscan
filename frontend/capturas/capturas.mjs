// Renueva las capturas y la portada de la documentación, en claro y en oscuro.
//
//   dotnet run --project service/src/Service -c Release -- --simulate --no-browser --data /tmp/capturas
//   node frontend/capturas/capturas.mjs 'http://127.0.0.1:8720/#k=…'
//
// La dirección es la que imprime el servicio. Con una carpeta de datos nueva salen siempre los mismos coches inventados.
// Los nombres de las averías necesitan el perfil: genéralo en «Conexión» o pásalo con --profile.
import { join } from 'node:path'
import { estudio, imagen, marco, png } from './estudio.mjs'

const RAIZ = join(import.meta.dirname, '../..')
const TEMAS = [['dark', false], ['light', true]]
const url = process.argv[2]
if (!url?.includes('#k=')) throw new Error('Falta la dirección que imprime el servicio, con su clave (#k=…).')

const { navegador, pintar, cerrar } = await estudio(join(RAIZ, 'docs/capturas'))
const contexto = await navegador.newContext({
  viewport: { width: 1440, height: 940 }, deviceScaleFactor: 2, locale: 'es-ES', timezoneId: 'Europe/Madrid', acceptDownloads: true,
})
const pagina = await contexto.newPage()
await pagina.goto(url)
await pagina.getByText(/Conectado ·/).first().waitFor({ timeout: 30_000 })
const control = pagina.getByRole('button', { name: 'Tomar el control' })
if (await control.isVisible()) await control.click()

const ir = async (seccion) => {
  await pagina.getByRole('navigation', { name: 'Secciones' }).getByRole('link', { name: seccion, exact: true }).click()
  await pagina.waitForTimeout(600)
}
const elegir = async (coche) => {
  await pagina.getByRole('group', { name: 'Coche' }).getByRole('button', { name: coche }).click()
  await pagina.waitForTimeout(1500)
  await pagina.getByText(/Conectado ·/).first().waitFor({ timeout: 30_000 })
}
const escanear = async () => {
  await pagina.getByRole('button', { name: 'Escanear' }).click()
  await pagina.getByText('Escaneo terminado.').first().waitFor({ timeout: 60_000 })
}
const sinAvisos = () => pagina.waitForFunction(() => !/Escaneo terminado|Conectado con el coche|Desconectado del coche/.test(document.body.innerText.replace(/Avisos de esta sesión[\s\S]*/, '')), null, { timeout: 20_000 })

const hechas = {}
/** Una pantalla en los dos temas. `recorte` da la zona que interesa, en puntos de la página entera. */
async function captura(nombre, recorte) {
  await sinAvisos()
  for (const [tema, claro] of TEMAS) {
    await pagina.evaluate((t) => { localStorage.setItem('obdcs.theme', t); document.documentElement.dataset.theme = t }, tema)
    await pagina.waitForTimeout(900)
    const foto = png(await pagina.screenshot(recorte ? { fullPage: true, clip: await recorte() } : {}))
    hechas[`${nombre}-${tema}`] = foto
    await pintar(`${nombre}-${tema}`, marco({ tipo: 'ventana', claro }, foto, 1000), { ancho: 1040, alto: 800, escala: 1.7 })
  }
}

// El primer coche, con dos escaneos, tres entradas en el libro y dos recordatorios.
await elegir('320d E90')
await escanear()
await sinAvisos()
await escanear()
await ir('Mantenimiento')
const entrada = pagina.getByRole('form', { name: 'Nueva entrada' })
for (const [fecha, km, titulo, piezas, coste] of [
  ['2026-03-14', '176200', 'Cambio de aceite y filtro', 'Aceite 5W-30 LL-04, 5,2 l', '92,40'],
  ['2026-06-20', '180950', 'Pastillas de freno traseras', 'Juego de pastillas y testigo', '64,90'],
  ['2026-10-03', '184800', 'Correa auxiliar y tensor', 'Kit de correa', '118,00'],
]) {
  for (const [campo, valor] of [['Fecha', fecha], ['Kilómetros', km], ['Qué se hizo', titulo], ['Piezas', piezas], ['Coste (€)', coste]]) await entrada.getByLabel(campo).fill(valor)
  await entrada.getByRole('button', { name: 'Añadir' }).click()
  await pagina.getByRole('region', { name: 'Libro de mantenimiento' }).getByText(titulo).waitFor()
}
const recordatorio = pagina.getByRole('form', { name: 'Nuevo recordatorio' })
for (const [titulo, km] of [['Filtro de gasóleo', '188000'], ['Líquido refrigerante', '195000']]) {
  await recordatorio.getByLabel('Qué recordar').fill(titulo)
  await recordatorio.getByLabel('A los km').fill(km)
  await recordatorio.getByRole('button', { name: 'Añadir' }).click()
  await pagina.getByRole('region', { name: 'Recordatorios' }).getByText(titulo).waitFor()
}

await ir('Inicio')
await captura('inicio')
await ir('Averías')
await captura('averias')

// La ficha de causas. Se deja fuera la línea con el texto original de BMW, que no se publica.
const ficha = pagina.locator('details.card').filter({ hasText: '4CE0' }).first()
await ficha.locator('summary').first().click()
await captura('causas', async () => {
  const c = await ficha.boundingBox()
  const y = c.y + (await pagina.evaluate(() => window.scrollY))
  return { x: c.x - 12, y: y + c.height - 640, width: c.width + 24, height: 652 }
})

await ir('Centralitas')
await captura('centralitas')
await ir('Mantenimiento')
await captura('mantenimiento')
await captura('libro', async () => {
  const libro = pagina.getByRole('region', { name: 'Libro de mantenimiento' })
  const [a, b] = [await pagina.getByRole('region', { name: 'Recordatorios' }).boundingBox(), await libro.getByRole('list').boundingBox()]
  const y = await pagina.evaluate(() => window.scrollY)
  return { x: a.x - 14, y: a.y + y - 14, width: a.width + 28, height: b.y + b.height - a.y + 20 }
})

// En vivo, con la gráfica de un minuto llena.
await ir('En vivo')
await pagina.getByRole('button', { name: 'Turbo', exact: true }).click()
await pagina.waitForTimeout(62_000)
await captura('en-vivo')
await captura('graficas', async () => {
  const lista = pagina.locator('.uplot')
  const [a, b] = [await lista.first().boundingBox(), await lista.last().boundingBox()]
  const y = await pagina.evaluate(() => window.scrollY)
  return { x: a.x - 26, y: a.y + y - 50, width: a.width + 52, height: b.y + b.height - a.y + 72 }
})
await pagina.getByRole('button', { name: 'Modo conducción' }).click()
await pagina.waitForTimeout(1500)
await captura('conduccion')
await pagina.getByRole('button', { name: 'Salir del modo conducción' }).click()

await ir('Conexión')
await captura('conexion')

// El coche de otra marca, y una avería de la que solo se sabe el número.
await ir('Inicio')
await elegir('Rapid 1.2 TSI')
await escanear()
await captura('otro-coche')
await ir('Averías')
const numero = pagina.locator('details.card').filter({ hasText: '10099221' }).first()
await numero.locator('summary').first().click()
await captura('numero', async () => {
  const c = await numero.boundingBox()
  return { x: c.x - 12, y: c.y + (await pagina.evaluate(() => window.scrollY)) - 12, width: c.width + 24, height: c.height + 24 }
})

const icono = imagen(join(RAIZ, 'frontend/public/favicon.svg'))
for (const [tema, claro] of TEMAS) {
  const [tinta, fondo, aro] = claro
    ? ['#1c1a17', 'radial-gradient(900px 700px at 92% 105%, #ffd9a4 0%, #fff0 70%), linear-gradient(120deg, #fbf8f2, #efe8dc)', '#e08a1e59']
    : ['#f3efe8', 'radial-gradient(1000px 760px at 95% 108%, #7a4306 0%, #0000 68%), linear-gradient(120deg, #0e1114, #191d22)', '#ffa03347']
  await pintar(`portada-${tema}`, `
    <div style="position:relative;width:1600px;height:900px;border-radius:36px;overflow:hidden;color:${tinta};background:${fondo}">
      <svg style="position:absolute;right:-260px;bottom:-560px" width="1300" height="1300" viewBox="0 0 100 100" fill="none" stroke="${aro}">
        <circle cx="50" cy="50" r="46" stroke-width="1.2"/><circle cx="50" cy="50" r="40" stroke-width=".35" stroke-dasharray=".4 2.1"/>
      </svg>
      <div style="position:absolute;left:110px;top:214px">
        <img src="${icono}" width="132" style="display:block;filter:drop-shadow(0 18px 30px #0007)">
        <h1 style="font-size:104px;font-weight:700;line-height:.98;margin:38px 0 26px;letter-spacing:-.01em">OBD<br>CarScan</h1>
        <p style="font-size:38px;line-height:1.32;opacity:.86">El diagnóstico de mi coche,<br>y el de los míos</p>
      </div>
      <div style="position:absolute;left:690px;top:120px;filter:drop-shadow(0 30px 40px #0009)">${marco({ titulo: 'OBD CarScan', claro }, hechas[`inicio-${tema}`], 1010)}</div>
    </div>`)
}
await cerrar()
