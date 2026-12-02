import {
  DescripcionDeTipo,
  EjecucionDetalle,
  EjecucionResumen,
  Pagina,
  PoliticaDeReintentos,
  ResumenDelPanel,
  SerieDelPanel,
  Tarea,
  TareaResumen,
  TrabajadorEnElPanel,
} from '../core/modelos';

export function resumenDelPanel(cambios: Partial<ResumenDelPanel> = {}): ResumenDelPanel {
  return {
    horas: 24,
    enCurso: 2,
    enCola: 3,
    reintentando: 1,
    exitosas: 199,
    fallidas: 1,
    canceladas: 0,
    omitidas: 0,
    porcentajeDeExito: 99.5,
    intentos: 210,
    intentosFallidos: 10,
    duracionMedianaMs: 7,
    duracionP95Ms: 56,
    tareasActivas: 8,
    tareasPausadas: 0,
    trabajadoresVivos: 1,
    ...cambios,
  };
}

export function serieDelPanel(puntos: SerieDelPanel['puntos'] = []): SerieDelPanel {
  return { desde: '2026-12-01T12:00:00Z', hasta: '2026-12-02T12:00:00Z', cubetaSegundos: 3600, puntos };
}

export function trabajadorEnElPanel(cambios: Partial<TrabajadorEnElPanel> = {}): TrabajadorEnElPanel {
  return {
    id: 'cronista-trabajador-1',
    host: 'trabajador-1',
    version: '1.0.0',
    capacidad: 4,
    enCurso: 1,
    iniciadoEn: '2026-12-02T10:00:00Z',
    ultimoLatido: '2026-12-02T11:59:55Z',
    vivo: true,
    ...cambios,
  };
}

/** Datos de ejemplo para las pruebas de las pantallas. Cada función acepta lo que se quiera cambiar. */

export const REINTENTOS: PoliticaDeReintentos = {
  maximoDeIntentos: 3,
  estrategia: 'exponencial',
  esperaInicialSegundos: 5,
  factor: 2,
  esperaMaximaSegundos: 300,
  jitter: 'completo',
};

export function pagina<T>(elementos: T[], extra: Partial<Pagina<T>> = {}): Pagina<T> {
  return { total: elementos.length, numeroDePagina: 1, tamano: 25, elementos, ...extra };
}

export function tareaResumen(cambios: Partial<TareaResumen> = {}): TareaResumen {
  return {
    id: 't1',
    nombre: 'Latido del servicio',
    descripcion: 'Cada minuto pregunta si responde.',
    tipo: 'http',
    programacion: { tipo: 'cron', expresion: '* * * * *', zonaHoraria: 'America/Mexico_City' },
    programacionEnPalabras: 'Cada minuto (America/Mexico_City)',
    activa: true,
    esDelSistema: false,
    proximaEjecucion: '2026-12-02T12:00:28Z',
    version: 1,
    ultima: null,
    exitosas7Dias: 0,
    terminadas7Dias: 0,
    ...cambios,
  };
}

export function tarea(cambios: Partial<Tarea> = {}): Tarea {
  return {
    id: 't1',
    nombre: 'Latido del servicio',
    descripcion: 'Cada minuto pregunta si responde.',
    tipo: 'http',
    parametros: { metodo: 'GET', url: 'http://localhost:5083/api/practica/ok' },
    programacion: { tipo: 'cron', expresion: '* * * * *', zonaHoraria: 'America/Mexico_City' },
    programacionEnPalabras: 'Cada minuto (America/Mexico_City)',
    reintentos: REINTENTOS,
    traslape: 'omitir',
    ocurrenciasPerdidas: 'ejecutar_una',
    tiempoLimiteSegundos: 60,
    activa: true,
    esDelSistema: false,
    proximaEjecucion: '2026-12-02T12:00:28Z',
    creadaEn: '2026-12-02T12:00:00Z',
    actualizadaEn: '2026-12-02T12:05:00Z',
    version: 3,
    ...cambios,
  };
}

export function ejecucionResumen(cambios: Partial<EjecucionResumen> = {}): EjecucionResumen {
  return {
    id: 'e1',
    tareaId: 't1',
    tareaNombre: 'Latido del servicio',
    tipo: 'http',
    estado: 'exitosa',
    origen: 'programada',
    programadaPara: '2026-12-02T12:00:00Z',
    creadaEn: '2026-12-02T12:00:00Z',
    iniciadaEn: '2026-12-02T12:00:01Z',
    terminadaEn: '2026-12-02T12:00:02Z',
    intentosHechos: 1,
    intentosMaximos: 3,
    fallos: 0,
    disponibleDesde: '2026-12-02T12:00:00Z',
    duracionMs: 1000,
    ...cambios,
  };
}

export function detalleDeEjecucion(cambios: Partial<EjecucionDetalle> = {}, ejecucion: Partial<EjecucionResumen> = {}): EjecucionDetalle {
  return {
    ejecucion: ejecucionResumen(ejecucion),
    reintentos: REINTENTOS,
    tiempoLimiteSegundos: 60,
    cancelacionSolicitada: false,
    intentos: [
      {
        numero: 1,
        iniciadoEn: '2026-12-02T12:00:01Z',
        terminadoEn: '2026-12-02T12:00:02Z',
        estado: 'exitoso',
        trabajadorId: 'w1',
        salida: '12:00:02.000Z Respuesta 200 OK',
        duracionMs: 1000,
      },
    ],
    puedeReintentar: false,
    puedeAdelantar: false,
    puedeCancelar: false,
    ...cambios,
  };
}

export const TIPO_ESPERA: DescripcionDeTipo = {
  tipo: 'espera',
  nombre: 'Espera',
  resumen: 'Espera unos segundos y termina bien.',
  campos: [{ nombre: 'segundos', etiqueta: 'Segundos', tipo: 'entero', obligatorio: true, minimo: 1, maximo: 120, ayuda: 'Cuánto dura.' }],
  parametrosDeEjemplo: { segundos: 10 },
};

export const TIPO_HTTP: DescripcionDeTipo = {
  tipo: 'http',
  nombre: 'Solicitud HTTP',
  resumen: 'Hace una solicitud HTTP.',
  campos: [
    { nombre: 'metodo', etiqueta: 'Método', tipo: 'seleccion', obligatorio: false, opciones: ['GET', 'POST'] },
    { nombre: 'url', etiqueta: 'URL', tipo: 'texto', obligatorio: true, ayuda: 'La dirección.' },
    { nombre: 'encabezados', etiqueta: 'Encabezados', tipo: 'encabezados', obligatorio: false },
    { nombre: 'cuerpo', etiqueta: 'Cuerpo', tipo: 'texto_largo', obligatorio: false },
  ],
  parametrosDeEjemplo: { metodo: 'GET', url: 'https://example.com/salud' },
};
