/** Lo que comparten las capturas y la portada: el navegador, los marcos y el paso a WebP. */
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { createRequire } from 'node:module'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const HERRAMIENTAS = join(tmpdir(), 'capturas-documentacion')

/** Playwright y la tipografía de la portada. Se instalan aparte: el proyecto no los necesita para nada más. */
function herramienta(paquete) {
  for (const base of [import.meta.url, join(HERRAMIENTAS, 'x.js')]) {
    try {
      return createRequire(base).resolve(paquete)
    } catch {
      // Se prueba en el siguiente sitio.
    }
  }
  mkdirSync(HERRAMIENTAS, { recursive: true })
  const nombre = paquete.startsWith('@') ? paquete.split('/').slice(0, 2).join('/') : paquete
  execFileSync('npm', ['install', '--silent', '--no-fund', '--no-audit', '--prefix', HERRAMIENTAS, nombre], { stdio: 'inherit' })
  if (nombre === 'playwright') execFileSync('npx', ['--prefix', HERRAMIENTAS, 'playwright', 'install', 'chromium'], { stdio: 'inherit' })
  return createRequire(join(HERRAMIENTAS, 'x.js')).resolve(paquete)
}

const datos = (ruta, tipo) => `data:${tipo};base64,${readFileSync(ruta).toString('base64')}`
const TIPOS = { svg: 'image/svg+xml', png: 'image/png', webp: 'image/webp', jpg: 'image/jpeg' }
/** Una imagen del repositorio, lista para meterla en la página. */
export const imagen = (ruta) => datos(ruta, TIPOS[ruta.split('.').pop()])

const ESTILOS = `
  * { box-sizing: border-box; margin: 0 }
  body { font-family: Outfit, sans-serif; background: transparent }
  .marco { display: inline-block; overflow: hidden; background: var(--barra, #1b1f24); border: 1px solid var(--borde, #3a4149) }
  .marco img { display: block; width: 100% }
  .ventana { border-radius: 12px }
  .ventana .barra { display: flex; align-items: center; gap: 7px; height: 34px; padding: 0 13px; color: var(--texto, #aab2bd); font: 500 13px Outfit, sans-serif }
  .ventana .barra i { width: 11px; height: 11px; border-radius: 50%; background: var(--punto, #4b535d) }
  .ventana .barra span { margin: 0 auto; padding: 3px 26px; border-radius: 7px; background: var(--hueco, #0003) }
  .movil { padding: 9px; border: 1.5px solid #4a586f; border-radius: 46px; background: #080a10 }
  .movil img { border-radius: 36px }
  .claro { --barra: #eceff3; --borde: #cfd6de; --texto: #59636e; --punto: #c3cad3; --hueco: #fff }
`

/** Marcos de una captura: una ventana con su dirección, una ventana sin barra o un móvil. */
export function marco({ tipo = 'ventana', titulo, claro = false }, src, ancho) {
  const barra = tipo === 'ventana' && titulo !== undefined ? `<div class="barra"><i></i><i></i><i></i><span>${titulo}</span></div>` : ''
  return `<div class="marco ${tipo} ${claro ? 'claro' : ''}" style="width:${ancho}px">${barra}<img src="${src}"></div>`
}

export async function estudio(carpeta) {
  const { chromium } = createRequire(import.meta.url)(herramienta('playwright'))
  const outfit = datos(herramienta('@fontsource-variable/outfit/files/outfit-latin-wght-normal.woff2'), 'font/woff2')
  const letra = `@font-face { font-family: Outfit; src: url(${outfit}) format('woff2'); font-weight: 100 900 }`
  // En español, para que los campos de fecha salgan como aquí.
  const navegador = await chromium.launch({ args: ['--lang=es-ES'], env: { ...process.env, LANGUAGE: 'es' } })
  mkdirSync(carpeta, { recursive: true })

  /** Pinta un trozo de HTML y lo guarda en WebP, con las esquinas transparentes. */
  async function pintar(nombre, html, { ancho = 1600, alto = 900, escala = 1, calidad = 0.88 } = {}) {
    const pagina = await navegador.newPage({ viewport: { width: ancho, height: alto }, deviceScaleFactor: escala })
    await pagina.setContent(`<style>${letra}${ESTILOS}</style>${html}`)
    await pagina.evaluate(() => Promise.all([document.fonts.load('700 80px Outfit'), document.fonts.load('400 38px Outfit'), ...[...document.images].map((i) => i.decode())]))
    const png = await pagina.locator('body > :not(style)').first().screenshot({ omitBackground: true })
    // El propio navegador lo pasa a WebP: no hace falta ninguna herramienta más.
    const webp = await pagina.evaluate(async ({ src, calidad }) => {
      const img = new Image()
      img.src = src
      await img.decode()
      const lienzo = Object.assign(document.createElement('canvas'), { width: img.width, height: img.height })
      lienzo.getContext('2d').drawImage(img, 0, 0)
      return lienzo.toDataURL('image/webp', calidad).split(',')[1]
    }, { src: `data:image/png;base64,${png.toString('base64')}`, calidad })
    const destino = join(carpeta, `${nombre}.webp`)
    writeFileSync(destino, Buffer.from(webp, 'base64'))
    await pagina.close()
    console.log(`${nombre}.webp · ${Math.round(Buffer.from(webp, 'base64').length / 1024)} KB`)
  }

  return { navegador, pintar, cerrar: () => navegador.close(), existe: (n) => existsSync(join(carpeta, `${n}.webp`)) }
}

export const png = (buffer) => `data:image/png;base64,${buffer.toString('base64')}`
