// Un navegador (Edge o Chrome) sin interfaz, manejado por el protocolo DevTools. No instala nada: usa el WebSocket que trae
// Node 22 o más reciente. Lo usan tomar-capturas.mjs y banner.mjs.
//
// Si no encuentra el navegador, dile cuál con la variable NAVEGADOR (la ruta del ejecutable).
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

export const pausa = (ms) => new Promise((resolver) => setTimeout(resolver, ms));

function buscarNavegador() {
  const archivos = process.env['ProgramFiles(x86)'];
  const programas = process.env.ProgramFiles;
  const candidatos = [
    process.env.NAVEGADOR,
    archivos && join(archivos, 'Microsoft/Edge/Application/msedge.exe'),
    programas && join(programas, 'Microsoft/Edge/Application/msedge.exe'),
    archivos && join(archivos, 'Google/Chrome/Application/chrome.exe'),
    programas && join(programas, 'Google/Chrome/Application/chrome.exe'),
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
    '/usr/bin/google-chrome',
    '/usr/bin/chromium',
    '/usr/bin/chromium-browser',
    '/usr/bin/microsoft-edge',
  ];
  return candidatos.find((ruta) => ruta && existsSync(ruta));
}

/**
 * Abre el navegador y devuelve lo que hace falta para fotografiar páginas. `escala` son los píxeles reales por píxel CSS: con 2
 * las imágenes se ven nítidas también en pantallas de alta densidad.
 */
export async function iniciarNavegador({ escala = 2 } = {}) {
  const navegador = buscarNavegador();
  if (!navegador) {
    throw new Error('No encontré Edge ni Chrome. Pon la ruta del ejecutable en la variable NAVEGADOR.');
  }

  const perfil = mkdtempSync(join(tmpdir(), 'cronista-navegador-'));
  const proceso = spawn(
    navegador,
    [
      '--headless=new',
      '--remote-debugging-port=0',
      `--user-data-dir=${perfil}`,
      '--no-first-run',
      '--no-default-browser-check',
      '--hide-scrollbars',
      '--disable-extensions',
      // Sin la caché de páginas anteriores: si no, cada pantalla visitada deja abierta su conexión de eventos en vivo y, con seis
      // (el tope de conexiones por servidor en HTTP/1.1), las peticiones de la pantalla nueva se quedan esperando.
      '--disable-features=BackForwardCache',
      '--lang=es-MX',
      'about:blank',
    ],
    { stdio: 'ignore' },
  );

  // Con el puerto 0 el navegador elige uno libre y lo anota en este archivo.
  const archivoPuerto = join(perfil, 'DevToolsActivePort');
  let direccion;
  for (let i = 0; i < 200 && !direccion; i++) {
    if (existsSync(archivoPuerto)) {
      const [puerto, ruta] = readFileSync(archivoPuerto, 'utf8').trim().split(/\r?\n/);
      if (puerto && ruta) direccion = `ws://127.0.0.1:${puerto}${ruta}`;
    }
    if (!direccion) await pausa(100);
  }
  if (!direccion) {
    proceso.kill();
    throw new Error('El navegador no abrió el puerto de depuración.');
  }

  const ws = new WebSocket(direccion);
  await new Promise((resolver, rechazar) => {
    ws.addEventListener('open', resolver, { once: true });
    ws.addEventListener('error', () => rechazar(new Error('No pude conectar con el navegador.')), { once: true });
  });

  let contador = 0;
  const pendientes = new Map();
  const oyentes = new Set();
  ws.addEventListener('message', (evento) => {
    const mensaje = JSON.parse(evento.data);
    if (mensaje.id) {
      const espera = pendientes.get(mensaje.id);
      pendientes.delete(mensaje.id);
      if (mensaje.error) espera?.rechazar(new Error(`${espera.metodo}: ${mensaje.error.message}`));
      else espera?.resolver(mensaje.result);
    } else {
      for (const oyente of oyentes) oyente(mensaje);
    }
  });

  let sesion;
  const enviar = (metodo, params = {}, conSesion = true) =>
    new Promise((resolver, rechazar) => {
      const id = ++contador;
      pendientes.set(id, { resolver, rechazar, metodo });
      ws.send(JSON.stringify({ id, method: metodo, params, ...(conSesion && sesion ? { sessionId: sesion } : {}) }));
    });
  const esperarEvento = (metodo) =>
    new Promise((resolver) => {
      const oyente = (mensaje) => {
        if (mensaje.method === metodo && mensaje.sessionId === sesion) {
          oyentes.delete(oyente);
          resolver(mensaje.params);
        }
      };
      oyentes.add(oyente);
    });

  const { targetId } = await enviar('Target.createTarget', { url: 'about:blank' }, false);
  ({ sessionId: sesion } = await enviar('Target.attachToTarget', { targetId, flatten: true }, false));
  await enviar('Page.enable');
  await enviar('Runtime.enable');

  const evaluar = async (expresion) => {
    const { result, exceptionDetails } = await enviar('Runtime.evaluate', { expression: expresion, awaitPromise: true, returnByValue: true });
    if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
    return result.value;
  };

  return {
    enviar,
    evaluar,
    pausa,

    /** Llama a <c>oyente</c> con cada evento del protocolo (Network.responseReceived, Log.entryAdded...) hasta que se cierre. */
    escuchar(oyente) {
      oyentes.add((mensaje) => mensaje.method && oyente(mensaje));
    },

    /** Espera a que una expresión de JavaScript sea verdadera en la página. */
    async esperar(expresion, descripcion, limiteMs = 20_000) {
      const limite = Date.now() + limiteMs;
      while (Date.now() < limite) {
        if (await evaluar(`Boolean(${expresion})`)) return;
        await pausa(100);
      }
      const visto = await evaluar("document.body.innerText.replace(/\\s+/g, ' ').slice(0, 300)").catch(() => '(la página no respondió)');
      throw new Error(`Se acabó el tiempo esperando: ${descripcion}. La página decía: ${visto}`);
    },

    /** El tamaño de la ventana en píxeles CSS. */
    ventana: (ancho, alto) =>
      enviar('Emulation.setDeviceMetricsOverride', { width: ancho, height: Math.round(alto), deviceScaleFactor: escala, mobile: false }),

    /** Claro u oscuro, y sin animaciones (las capturas salen siempre igual). */
    tema: (valor) =>
      enviar('Emulation.setEmulatedMedia', {
        features: [
          { name: 'prefers-color-scheme', value: valor },
          { name: 'prefers-reduced-motion', value: 'reduce' },
        ],
      }),

    async navegar(url) {
      const cargada = esperarEvento('Page.loadEventFired');
      const { errorText } = await enviar('Page.navigate', { url });
      if (errorText) throw new Error(`No pude abrir ${url} (${errorText}).`);
      await cargada;
      await evaluar('document.fonts.ready.then(() => true)');
    },

    /** Una imagen de lo que se ve (o de un rectángulo, `clip`, en píxeles CSS de la página). Devuelve los bytes. */
    async capturar({ formato = 'png', clip } = {}) {
      const { data } = await enviar('Page.captureScreenshot', {
        format: formato,
        fromSurface: true,
        ...(clip ? { clip: { ...clip, scale: 1 }, captureBeyondViewport: true } : {}),
        ...(formato === 'webp' ? { quality: 88 } : {}),
      });
      return Buffer.from(data, 'base64');
    },

    async cerrar() {
      ws.close();
      proceso.kill();
      await pausa(500);
      try {
        rmSync(perfil, { recursive: true, force: true });
      } catch {
        // En Windows el navegador puede tardar en soltar su perfil temporal; se borra con los temporales.
      }
    },
  };
}
