// Lo que habla la API de Cronista (backend/src/Cronista.Api). Las fechas llegan en UTC (ISO 8601) y se muestran en la zona del
// navegador; los enums, en snake_case.

export type EstadoDeEjecucion =
  | 'pendiente'
  | 'en_curso'
  | 'esperando_reintento'
  | 'exitosa'
  | 'fallida'
  | 'cancelada'
  | 'omitida';

export type EstadoDeIntento = 'en_curso' | 'exitoso' | 'fallido' | 'tiempo_agotado' | 'interrumpido' | 'cancelado';

export type OrigenDeEjecucion = 'programada' | 'manual' | 'ejemplo';

export type Programacion =
  | { tipo: 'cron'; expresion: string; zonaHoraria: string }
  | { tipo: 'intervalo'; segundos: number; ancla?: string | null }
  | { tipo: 'una_vez'; en: string }
  | { tipo: 'manual' };

export type TipoDeProgramacion = Programacion['tipo'];

export type EstrategiaDeEspera = 'fija' | 'lineal' | 'exponencial';
export type TipoDeJitter = 'ninguno' | 'parcial' | 'completo';
export type PoliticaDeTraslape = 'omitir' | 'permitir';
export type PoliticaDeOcurrenciasPerdidas = 'ejecutar_una' | 'omitir';

export interface PoliticaDeReintentos {
  maximoDeIntentos: number;
  estrategia: EstrategiaDeEspera;
  esperaInicialSegundos: number;
  factor: number;
  esperaMaximaSegundos: number;
  jitter: TipoDeJitter;
}

/** Una tarea completa (GET /api/tareas/{id}). */
export interface Tarea {
  id: string;
  nombre: string;
  descripcion?: string | null;
  tipo: string;
  parametros: Record<string, unknown>;
  programacion: Programacion;
  programacionEnPalabras: string;
  reintentos: PoliticaDeReintentos;
  traslape: PoliticaDeTraslape;
  ocurrenciasPerdidas: PoliticaDeOcurrenciasPerdidas;
  tiempoLimiteSegundos: number;
  activa: boolean;
  esDelSistema: boolean;
  proximaEjecucion?: string | null;
  creadaEn: string;
  actualizadaEn: string;
  version: number;
}

export interface UltimaEjecucion {
  id: string;
  estado: EstadoDeEjecucion;
  programadaPara: string;
  terminadaEn?: string | null;
  duracionMs?: number | null;
}

/** Una tarea en la lista. */
export interface TareaResumen {
  id: string;
  nombre: string;
  descripcion?: string | null;
  tipo: string;
  programacion: Programacion;
  programacionEnPalabras: string;
  activa: boolean;
  esDelSistema: boolean;
  proximaEjecucion?: string | null;
  version: number;
  ultima?: UltimaEjecucion | null;
  exitosas7Dias: number;
  terminadas7Dias: number;
}

export interface Pagina<T> {
  total: number;
  numeroDePagina: number;
  tamano: number;
  elementos: T[];
}

/** Lo que se envía para crear o reemplazar una tarea. */
export interface SolicitudDeTarea {
  nombre: string;
  descripcion?: string | null;
  tipo: string;
  parametros: Record<string, unknown>;
  programacion: Programacion;
  reintentos: PoliticaDeReintentos;
  traslape: PoliticaDeTraslape;
  ocurrenciasPerdidas: PoliticaDeOcurrenciasPerdidas;
  tiempoLimiteSegundos: number;
  activa?: boolean;
  version?: number;
}

export interface EjecucionCreada {
  id: string;
  tareaId: string;
  estado: EstadoDeEjecucion;
  origen: OrigenDeEjecucion;
}

export interface EjecucionResumen {
  id: string;
  tareaId: string;
  tareaNombre: string;
  tipo: string;
  estado: EstadoDeEjecucion;
  origen: OrigenDeEjecucion;
  programadaPara: string;
  creadaEn: string;
  iniciadaEn?: string | null;
  terminadaEn?: string | null;
  intentosHechos: number;
  intentosMaximos: number;
  fallos: number;
  disponibleDesde: string;
  mensaje?: string | null;
  nota?: string | null;
  trabajadorId?: string | null;
  duracionMs?: number | null;
}

export interface IntentoDetalle {
  numero: number;
  iniciadoEn: string;
  terminadoEn?: string | null;
  estado: EstadoDeIntento;
  trabajadorId: string;
  error?: string | null;
  salida: string;
  duracionMs?: number | null;
}

export interface EjecucionDetalle {
  ejecucion: EjecucionResumen;
  reintentos: PoliticaDeReintentos;
  tiempoLimiteSegundos: number;
  cancelacionSolicitada: boolean;
  intentos: IntentoDetalle[];
  siguienteIntentoEn?: string | null;
  puedeReintentar: boolean;
  puedeAdelantar: boolean;
  puedeCancelar: boolean;
}

export interface ResumenDelPanel {
  horas: number;
  enCurso: number;
  enCola: number;
  reintentando: number;
  exitosas: number;
  fallidas: number;
  canceladas: number;
  omitidas: number;
  porcentajeDeExito?: number | null;
  intentos: number;
  intentosFallidos: number;
  duracionMedianaMs?: number | null;
  duracionP95Ms?: number | null;
  tareasActivas: number;
  tareasPausadas: number;
  trabajadoresVivos: number;
}

export interface PuntoDeLaSerie {
  inicio: string;
  exitosas: number;
  fallidas: number;
  canceladas: number;
  omitidas: number;
}

export interface SerieDelPanel {
  desde: string;
  hasta: string;
  cubetaSegundos: number;
  puntos: PuntoDeLaSerie[];
}

export interface TrabajadorEnElPanel {
  id: string;
  host: string;
  version: string;
  capacidad: number;
  enCurso: number;
  iniciadoEn: string;
  ultimoLatido: string;
  detenidoEn?: string | null;
  vivo: boolean;
}

export interface ProximaDelPanel {
  tareaId: string;
  nombre: string;
  tipo: string;
  proximaEjecucion: string;
}

export type TipoDeCampo = 'texto' | 'texto_largo' | 'entero' | 'seleccion' | 'encabezados';

export interface CampoDeTipo {
  nombre: string;
  etiqueta: string;
  tipo: TipoDeCampo;
  obligatorio: boolean;
  ayuda?: string | null;
  opciones?: string[] | null;
  minimo?: number | null;
  maximo?: number | null;
}

export interface DescripcionDeTipo {
  tipo: string;
  nombre: string;
  resumen: string;
  campos: CampoDeTipo[];
  parametrosDeEjemplo: Record<string, unknown>;
}

export interface ErrorDeCampo {
  campo: string;
  mensaje: string;
}

export interface PreviaDeProgramacion {
  valida: boolean;
  errores: ErrorDeCampo[];
  descripcion?: string | null;
  proximas: string[];
}

export interface EsperaDeReintento {
  despuesDelFallo: number;
  baseSegundos: number;
  minimaSegundos: number;
  maximaSegundos: number;
}

export interface PreviaDeReintentos {
  valida: boolean;
  errores: ErrorDeCampo[];
  esperas: EsperaDeReintento[];
}

export interface FiltroDeTareas {
  texto?: string;
  tipo?: string;
  estado?: 'activa' | 'pausada' | '';
  pagina?: number;
  tamano?: number;
}

export interface FiltroDeEjecuciones {
  tareaId?: string;
  estados?: EstadoDeEjecucion[];
  desde?: string;
  hasta?: string;
  pagina?: number;
  tamano?: number;
}

/** El aviso de un cambio, tal como llega por la conexión de eventos. */
export interface CambioEnVivo {
  tipo: 'ejecuciones' | 'tareas' | 'trabajadores' | 'reconectado';
  /** El id de la tarea afectada, si el aviso la nombra. */
  tarea?: string;
}
