// Dibuja los banners del README (claro y oscuro) con las fuentes del proyecto y los colores del panel:
//   node docs/banner.mjs
// Necesita haber corrido `npm ci` en frontend/ (de ahí salen las fuentes) y Edge o Chrome (ver capturas/navegador.mjs).
import { readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { iniciarNavegador } from './capturas/navegador.mjs';

const aqui = dirname(fileURLToPath(import.meta.url));
const fuentes = join(aqui, '..', 'frontend', 'node_modules', '@fontsource');

const fuente = (familia, paquete, peso) => {
  const archivo = join(fuentes, paquete, 'files', `${paquete}-latin-${peso}-normal.woff2`);
  const base64 = readFileSync(archivo).toString('base64');
  return `@font-face{font-family:'${familia}';font-weight:${peso};src:url(data:font/woff2;base64,${base64}) format('woff2')}`;
};
const hojaDeFuentes = [
  fuente('Atkinson Hyperlegible Next', 'atkinson-hyperlegible-next', 400),
  fuente('Atkinson Hyperlegible Next', 'atkinson-hyperlegible-next', 700),
  fuente('Atkinson Hyperlegible Next', 'atkinson-hyperlegible-next', 800),
  fuente('Atkinson Hyperlegible Mono', 'atkinson-hyperlegible-mono', 400),
].join('\n');

// Los colores de frontend/src/styles.scss, en claro y en oscuro.
const temas = {
  'banner-claro': {
    fondo: '#fbfbfd', tinta: '#1b1733', segunda: '#5d5875', acento: '#512bd4', hoja: '#ffffff', linea: '#e4e0ef', suave: '#ede7ff',
    ok: '#0b6b52', okFondo: '#e1f5ee', mal: '#a8201a', malFondo: '#fdecea', barraOk: '#0f8a68', barraMal: '#d03a30',
  },
  'banner-oscuro': {
    fondo: '#14131f', tinta: '#ecebf6', segunda: '#aaa6c3', acento: '#a794ff', hoja: '#1d1b2c', linea: '#2e2c44', suave: '#2a2450',
    ok: '#6fe0b8', okFondo: '#12332a', mal: '#ffb3ad', malFondo: '#3d1714', barraOk: '#5fd3a9', barraMal: '#ff8c82',
  },
};

// La gráfica pequeña: por franja, las ejecuciones que salieron bien y las que fallaron (siempre las mismas).
const franjas = [
  [7, 0], [5, 1], [7, 0], [5, 0], [7, 2], [5, 0], [7, 0], [5, 1], [7, 0], [5, 0],
  [7, 2], [5, 0], [8, 0], [5, 0], [7, 1], [5, 0], [7, 0], [5, 1], [7, 0], [5, 0],
];

function banner(t) {
  const barras = franjas
    .map(([bien, mal], i) => {
      const x = 858 + i * 13.4;
      const alto = bien * 6;
      const altoMal = mal * 6;
      return (
        `<rect x="${x}" y="${316 - alto}" width="9" height="${alto}" rx="1.5" fill="${t.barraOk}"/>` +
        (mal ? `<rect x="${x}" y="${316 - alto - altoMal}" width="9" height="${altoMal}" rx="1.5" fill="${t.barraMal}"/>` : '')
      );
    })
    .join('');

  const intento = (y, texto, bien, ancho, detalle) => `
    <rect x="712" y="${y}" width="86" height="26" rx="13" fill="${bien ? t.okFondo : t.malFondo}"/>
    <text x="755" y="${y + 18}" text-anchor="middle" font-family="Atkinson Hyperlegible Next" font-weight="700" font-size="14" fill="${bien ? t.ok : t.mal}">${texto}</text>
    <rect x="814" y="${y + 8}" width="${ancho}" height="10" rx="3" fill="${bien ? t.barraOk : t.barraMal}"/>
    <text x="${814 + ancho + 12}" y="${y + 18}" font-family="Atkinson Hyperlegible Next" font-size="14" fill="${t.segunda}">${detalle}</text>`;

  return `
<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="360" viewBox="0 0 1200 360">
  <rect width="1200" height="360" fill="${t.fondo}"/>

  <rect x="72" y="84" width="84" height="84" rx="19" fill="${t.acento}"/>
  <circle cx="114" cy="126" r="26" fill="none" stroke="${t.fondo}" stroke-width="6"/>
  <path d="M114 110v16l11 8" fill="none" stroke="${t.fondo}" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>
  <text x="180" y="151" font-family="Atkinson Hyperlegible Next" font-weight="800" font-size="76" fill="${t.tinta}">Cronista</text>
  <text x="72" y="222" font-family="Atkinson Hyperlegible Next" font-size="29" fill="${t.tinta}">Tareas programadas con reintentos</text>
  <text x="72" y="260" font-family="Atkinson Hyperlegible Next" font-size="29" fill="${t.tinta}">y un panel de monitoreo en vivo</text>
  <text x="72" y="310" font-family="Atkinson Hyperlegible Next" font-size="22" fill="${t.segunda}">.NET 11 · Angular 22 · PostgreSQL 18 · Docker</text>

  <rect x="690" y="40" width="450" height="184" rx="12" fill="${t.hoja}" stroke="${t.linea}" stroke-width="1.5"/>
  <text x="712" y="72" font-family="Atkinson Hyperlegible Next" font-weight="700" font-size="18" fill="${t.tinta}">Servicio inestable</text>
  <rect x="992" y="54" width="126" height="26" rx="13" fill="${t.suave}"/>
  <text x="1055" y="72" text-anchor="middle" font-family="Atkinson Hyperlegible Mono" font-size="14" fill="${t.acento}">*/2 * * * *</text>
  <rect x="712" y="90" width="406" height="1.5" fill="${t.linea}"/>
  ${intento(102, 'Fallido', false, 44, '503 · se reintenta en 3.4 s')}
  ${intento(138, 'Fallido', false, 58, '503 · se reintenta en 8.8 s')}
  ${intento(174, 'Exitoso', true, 40, '200 OK')}

  <rect x="842" y="206" width="298" height="124" rx="12" fill="${t.hoja}" stroke="${t.linea}" stroke-width="1.5"/>
  <text x="858" y="232" font-family="Atkinson Hyperlegible Next" font-weight="700" font-size="14" fill="${t.tinta}">Ejecuciones por franja</text>
  <rect x="858" y="316" width="266" height="1.5" fill="${t.linea}"/>
  ${barras}
</svg>`;
}

const navegador = await iniciarNavegador();
try {
  await navegador.ventana(1200, 360);
  for (const [nombre, tema] of Object.entries(temas)) {
    const html = `<!doctype html><meta charset="utf-8"><style>${hojaDeFuentes}\nhtml,body{margin:0}svg{display:block}</style>${banner(tema)}`;
    await navegador.navegar(`data:text/html;base64,${Buffer.from(html).toString('base64')}`);
    await navegador.pausa(300);
    const bytes = await navegador.capturar({ clip: { x: 0, y: 0, width: 1200, height: 360 } });
    writeFileSync(join(aqui, `${nombre}.png`), bytes);
    console.log(`${nombre}.png (${Math.round(bytes.length / 1024)} kB)`);
  }
} finally {
  await navegador.cerrar();
}
