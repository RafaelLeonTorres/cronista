// Toma las capturas del README con Edge o Chrome sin interfaz. La app tiene que estar corriendo (docker compose up -d --wait) y,
// como trae su historial de ejemplo, las capturas salen casi siempre iguales: lo único que cambia entre corridas son las horas
// relativas ("hace 2 minutos") y lo que esté corriendo en ese momento.
//
//   node docs/capturas/tomar-capturas.mjs [url] [carpeta] [formato]
//   por omisión: http://localhost:8083, la carpeta de este script y png (también acepta webp)
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { iniciarNavegador } from './navegador.mjs';

const base = (process.argv[2] ?? 'http://localhost:8083').replace(/\/$/, '');
const carpeta = resolve(process.argv[3] ?? dirname(fileURLToPath(import.meta.url)));
const formato = process.argv[4] === 'webp' ? 'webp' : 'png';
const ANCHO = 1200; // píxeles CSS: el ancho de un escritorio
const ANCHO_MOVIL = 390;
const ALTO_MAXIMO = 1500; // una página más larga se corta aquí: la captura es para verla, no para leerla toda

async function api(ruta) {
  const respuesta = await fetch(base + ruta);
  if (!respuesta.ok) throw new Error(`${ruta}: ${respuesta.status}. ¿Está corriendo la app? docker compose up -d --wait`);
  return respuesta.json();
}

/** La ejecución más reciente de la tarea que tenga (o no) fallos: así las capturas muestran reintentos de verdad. */
async function ejecucionDe(nombre, estado) {
  const tareas = await api(`/api/tareas?q=${encodeURIComponent(nombre)}`);
  const tarea = tareas.elementos[0];
  if (!tarea) throw new Error(`No encontré la tarea «${nombre}». ¿Se borró de la base?`);
  const ejecuciones = await api(`/api/ejecuciones?tareaId=${tarea.id}&estado=${estado}&tamano=10`);
  const buena = ejecuciones.elementos.find((e) => e.intentosHechos > 1) ?? ejecuciones.elementos[0];
  if (!buena) throw new Error(`«${nombre}» todavía no tiene ejecuciones ${estado}: espera unos minutos o carga el historial de ejemplo.`);
  return buena.id;
}

const conReintentos = await ejecucionDe('Servicio inestable', 'exitosa');
const fallida = await ejecucionDe('Sincronización lenta', 'fallida');

mkdirSync(carpeta, { recursive: true });
const navegador = await iniciarNavegador();
const { evaluar, esperar, pausa, ventana, tema, navegar, capturar } = navegador;

try {
  const resultados = [];
  const guardar = async (nombre, opciones) => {
    await evaluar('document.activeElement?.blur?.()');
    await pausa(700);
    const bytes = await capturar({ formato, ...opciones });
    const archivo = `${nombre}.${formato}`;
    writeFileSync(join(carpeta, archivo), bytes);
    resultados.push({ archivo, kb: Math.round(bytes.length / 1024) });
  };

  /** Abre una ruta con el tema indicado y espera a que la pantalla traiga sus datos. */
  const abrir = async (ruta, colores, listo, ancho = ANCHO) => {
    // Se pasa por una página en blanco: así el navegador cierra la conexión de eventos de la pantalla anterior. Con seis o más
    // abiertas se acaban las conexiones por servidor (HTTP/1.1) y la pantalla nueva se queda en «Cargando…».
    await navegar('about:blank');
    await pausa(300);
    await tema(colores);
    await ventana(ancho, 900);
    await navegar(base + ruta);
    await esperar("document.querySelector('main h1')", 'el título de la página');
    await esperar(listo, `los datos de ${ruta}`);
    await evaluar('document.fonts.ready.then(() => true)');
  };

  /** Ajusta la ventana a lo que mide la página (hasta ALTO_MAXIMO) y la fotografía. */
  const paginaEntera = async (nombre, ancho = ANCHO) => {
    const alto = Math.min(await evaluar('document.documentElement.scrollHeight'), ALTO_MAXIMO);
    await ventana(ancho, alto);
    await guardar(nombre);
  };

  // --- El resumen, en claro y en oscuro: indicadores, gráfica por franjas y lo que corre, lo que viene y lo que falló ---
  await abrir('/', 'light', "document.querySelector('.indicador') && document.querySelector('svg.grafica')");
  await paginaEntera('resumen');
  await abrir('/', 'dark', "document.querySelector('.indicador') && document.querySelector('svg.grafica')");
  await paginaEntera('resumen-oscuro');

  // --- Las tareas, con su próxima hora y cómo les ha ido ---
  await abrir('/tareas', 'light', "document.querySelectorAll('tbody tr').length >= 8");
  await paginaEntera('tareas');

  // --- El formulario: la programación con su vista previa y los reintentos con la espera de cada uno ---
  await abrir('/tareas/nueva', 'light', "document.querySelector('.vista-previa ol li') && document.querySelector('#s-reintentos')");
  await evaluar(`(() => {
    const nombre = [...document.querySelectorAll('mat-form-field')].find((f) => f.textContent.includes('Nombre')).querySelector('input');
    nombre.value = 'Revisar el inventario';
    nombre.dispatchEvent(new Event('input'));
    return true;
  })()`);
  await esperar("document.querySelector('#s-reintentos').closest('section').querySelector('tbody tr')", 'la espera de cada reintento');
  const caja = await evaluar(`(() => {
    const desde = document.querySelector('#s-cuando').closest('section').getBoundingClientRect();
    const hasta = document.querySelector('#s-reintentos').closest('section').getBoundingClientRect();
    return { x: 0, y: desde.top + window.scrollY - 16, width: window.innerWidth, height: hasta.bottom - desde.top + 32 };
  })()`);
  await guardar('formulario', { clip: caja });

  // --- Una ejecución que se reintentó: la línea de tiempo de los intentos, con lo que esperó entre uno y otro ---
  await abrir(`/ejecuciones/${conReintentos}`, 'light', "document.querySelectorAll('li.intento').length >= 3");
  await paginaEntera('ejecucion');

  // --- Una que se agotó: cada intento cortado por el tiempo límite, en oscuro ---
  await abrir(`/ejecuciones/${fallida}`, 'dark', "document.querySelectorAll('li.intento').length >= 3");
  await paginaEntera('ejecucion-fallida');

  // --- El historial, con sus filtros ---
  await abrir('/historial', 'light', "document.querySelectorAll('tbody tr').length >= 10");
  await paginaEntera('historial');

  // --- En el celular: cada fila de la tabla pasa a ser una tarjeta ---
  await abrir('/tareas', 'dark', "document.querySelectorAll('tbody tr').length >= 8", ANCHO_MOVIL);
  const altoMovil = Math.min(await evaluar('document.documentElement.scrollHeight'), 1700);
  await ventana(ANCHO_MOVIL, altoMovil);
  await guardar('movil');

  console.table(resultados);
} finally {
  await navegador.cerrar();
}
