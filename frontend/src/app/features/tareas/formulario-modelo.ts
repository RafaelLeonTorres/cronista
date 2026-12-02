import { FieldTree, ValidationError, hidden, max, maxLength, min, minLength, required, schema, validate, validateTree } from '@angular/forms/signals';

import { aFechaLocal, deFechaLocal, numero } from '../../core/formato';
import {
  DescripcionDeTipo,
  EstrategiaDeEspera,
  PoliticaDeOcurrenciasPerdidas,
  PoliticaDeReintentos,
  PoliticaDeTraslape,
  Programacion,
  SolicitudDeTarea,
  Tarea,
  TipoDeJitter,
  TipoDeProgramacion,
} from '../../core/modelos';

/**
 * El formulario de una tarea: la misma tarea que acepta la API, con los números como <c>number | null</c> (un campo vacío es
 * null, no cero), los parámetros como texto (cada tipo de tarea trae sus campos) y las fechas como un <c>datetime-local</c>.
 * <c>aSolicitud</c> lo convierte a lo que se manda.
 */

/** Los topes que pone la API (Cronista.Core.Tareas.LimitesDeTarea y PoliticaDeReintentos): aquí avisan antes de mandar. */
export const LIMITES = {
  nombreMinimo: 3,
  nombreMaximo: 100,
  descripcionMaxima: 500,
  expresionMaxima: 120,
  intervaloMinimoSegundos: 10,
  intervaloMaximoSegundos: 365 * 24 * 3600,
  tiempoLimiteMinimoSegundos: 1,
  tiempoLimiteMaximoSegundos: 3600,
  intentosMaximos: 10,
  esperaMaximaPermitidaSegundos: 86_400,
  factorMinimo: 1.1,
  factorMaximo: 10,
} as const;

export const ZONA_POR_OMISION = 'America/Mexico_City';

export type UnidadDeIntervalo = 'segundos' | 'minutos' | 'horas' | 'dias';

export const UNIDADES: readonly { valor: UnidadDeIntervalo; texto: string; segundos: number }[] = [
  { valor: 'segundos', texto: 'segundos', segundos: 1 },
  { valor: 'minutos', texto: 'minutos', segundos: 60 },
  { valor: 'horas', texto: 'horas', segundos: 3_600 },
  { valor: 'dias', texto: 'días', segundos: 86_400 },
];

export const TIPOS_DE_PROGRAMACION: readonly { valor: TipoDeProgramacion; texto: string }[] = [
  { valor: 'cron', texto: 'Con una expresión cron' },
  { valor: 'intervalo', texto: 'Cada cierto tiempo' },
  { valor: 'una_vez', texto: 'Una sola vez' },
  { valor: 'manual', texto: 'Solo cuando alguien la pida' },
];

export const ATAJOS_DE_CRON: readonly { texto: string; expresion: string }[] = [
  { texto: 'Cada minuto', expresion: '* * * * *' },
  { texto: 'Cada 5 minutos', expresion: '*/5 * * * *' },
  { texto: 'Cada hora', expresion: '0 * * * *' },
  { texto: 'Todos los días a las 9:00', expresion: '0 9 * * *' },
  { texto: 'De lunes a viernes a las 8:00', expresion: '0 8 * * 1-5' },
  { texto: 'El día 1 de cada mes', expresion: '0 0 1 * *' },
];

export const ZONAS_COMUNES: readonly string[] = [
  'America/Mexico_City',
  'America/Monterrey',
  'America/Tijuana',
  'America/Cancun',
  'America/Bogota',
  'America/Lima',
  'America/Santiago',
  'America/Argentina/Buenos_Aires',
  'America/New_York',
  'America/Chicago',
  'America/Los_Angeles',
  'Europe/Madrid',
  'Europe/London',
  'UTC',
];

export const ESTRATEGIAS: readonly { valor: EstrategiaDeEspera; texto: string }[] = [
  { valor: 'fija', texto: 'Fija: siempre la misma espera' },
  { valor: 'lineal', texto: 'Lineal: crece con cada fallo (5, 10, 15 s…)' },
  { valor: 'exponencial', texto: 'Exponencial: se multiplica por un factor (5, 10, 20 s…)' },
];

export const JITTERS: readonly { valor: TipoDeJitter; texto: string }[] = [
  { valor: 'ninguno', texto: 'Ninguno: la espera exacta' },
  { valor: 'parcial', texto: 'Parcial: entre la mitad de la espera y la espera completa' },
  { valor: 'completo', texto: 'Completo: entre cero y la espera completa' },
];

export const TRASLAPES: readonly { valor: PoliticaDeTraslape; texto: string }[] = [
  { valor: 'omitir', texto: 'Omitir la ocurrencia nueva si la anterior sigue activa' },
  { valor: 'permitir', texto: 'Permitir que corran las dos a la vez' },
];

export const OCURRENCIAS_PERDIDAS: readonly { valor: PoliticaDeOcurrenciasPerdidas; texto: string }[] = [
  { valor: 'ejecutar_una', texto: 'Ejecutar una sola vez al volver' },
  { valor: 'omitir', texto: 'Omitirlas y esperar a la próxima' },
];

export interface ProgramacionFormulario {
  tipo: TipoDeProgramacion;
  expresion: string;
  zonaHoraria: string;
  cantidad: number | null;
  unidad: UnidadDeIntervalo;
  /** Valor de un <c>datetime-local</c> (<c>2026-12-02T09:30</c>) o vacío para contar desde 1970 (cae en :00, :05...). */
  ancla: string;
  /** Valor de un <c>datetime-local</c> en la zona del navegador. */
  en: string;
}

export interface ReintentosFormulario {
  maximoDeIntentos: number | null;
  estrategia: EstrategiaDeEspera;
  esperaInicialSegundos: number | null;
  factor: number | null;
  esperaMaximaSegundos: number | null;
  jitter: TipoDeJitter;
}

export interface TareaEnFormulario {
  nombre: string;
  descripcion: string;
  /** Solo al crear: al editar, pausar y reanudar son sus propios botones. */
  activa: boolean;
  tipo: string;
  /** Un texto por cada campo del tipo (los enteros y los encabezados también se escriben como texto). */
  parametros: Record<string, string>;
  programacion: ProgramacionFormulario;
  reintentos: ReintentosFormulario;
  traslape: PoliticaDeTraslape;
  ocurrenciasPerdidas: PoliticaDeOcurrenciasPerdidas;
  tiempoLimiteSegundos: number | null;
}

// ---------------------------------------------------------------------------------------------------------------------
// Valores iniciales
// ---------------------------------------------------------------------------------------------------------------------

/** La zona del navegador, para que "todos los días a las 9" sea a las 9 de quien lo escribe. */
export function zonaDelNavegador(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || ZONA_POR_OMISION;
  } catch {
    return ZONA_POR_OMISION;
  }
}

export function formularioVacio(zona: string = ZONA_POR_OMISION): TareaEnFormulario {
  return {
    nombre: '',
    descripcion: '',
    activa: true,
    tipo: '',
    parametros: {},
    programacion: { tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: zona, cantidad: 5, unidad: 'minutos', ancla: '', en: '' },
    reintentos: { maximoDeIntentos: 3, estrategia: 'exponencial', esperaInicialSegundos: 5, factor: 2, esperaMaximaSegundos: 300, jitter: 'completo' },
    traslape: 'omitir',
    ocurrenciasPerdidas: 'ejecutar_una',
    tiempoLimiteSegundos: 60,
  };
}

// ---------------------------------------------------------------------------------------------------------------------
// Parámetros: cada tipo de tarea trae sus campos
// ---------------------------------------------------------------------------------------------------------------------

/** Un texto vacío por cada campo del tipo: el formulario solo tiene los campos que existen en su modelo. */
export function parametrosVacios(tipo: DescripcionDeTipo | undefined): Record<string, string> {
  return Object.fromEntries((tipo?.campos ?? []).map((campo) => [campo.nombre, '']));
}

/** <c>{ "X-Tarea": "uno" }</c> como renglones: <c>X-Tarea: uno</c>. */
export function encabezadosATexto(valor: unknown): string {
  if (valor === null || typeof valor !== 'object') {
    return '';
  }

  return Object.entries(valor as Record<string, unknown>)
    .map(([nombre, contenido]) => `${nombre}: ${String(contenido)}`)
    .join('\n');
}

/** Lo contrario: un renglón por encabezado, con el nombre antes de los primeros dos puntos. Los renglones vacíos se ignoran. */
export function textoAEncabezados(texto: string): Record<string, string> {
  const encabezados: Record<string, string> = {};
  for (const renglon of texto.split(/\r?\n/)) {
    const limpio = renglon.trim();
    if (limpio === '') {
      continue;
    }

    const separador = limpio.indexOf(':');
    const nombre = (separador < 0 ? limpio : limpio.slice(0, separador)).trim();
    encabezados[nombre] = separador < 0 ? '' : limpio.slice(separador + 1).trim();
  }

  return encabezados;
}

/** Los parámetros que guarda la API, como los edita el formulario (texto en cada campo del tipo). */
export function parametrosAFormulario(valores: Record<string, unknown>, tipo: DescripcionDeTipo): Record<string, string> {
  const resultado = parametrosVacios(tipo);
  for (const campo of tipo.campos) {
    const valor = valores[campo.nombre];
    if (valor === undefined || valor === null) {
      continue;
    }

    resultado[campo.nombre] = campo.tipo === 'encabezados' ? encabezadosATexto(valor) : typeof valor === 'string' ? valor : String(valor);
  }

  return resultado;
}

/** El ejemplo del tipo, listo para ponerlo en el formulario. */
export function parametrosDeEjemplo(tipo: DescripcionDeTipo): Record<string, string> {
  return parametrosAFormulario(tipo.parametrosDeEjemplo, tipo);
}

/**
 * Los parámetros que se mandan: sin los campos vacíos, los enteros como número y los encabezados como objeto. Un entero mal
 * escrito se manda tal cual: la validación del formulario ya lo señaló, y la API lo rechazaría con su propio mensaje.
 */
export function parametrosDelFormulario(valores: Record<string, string>, tipo: DescripcionDeTipo | undefined): Record<string, unknown> {
  const resultado: Record<string, unknown> = {};
  for (const campo of tipo?.campos ?? []) {
    const texto = valores[campo.nombre] ?? '';
    if (texto.trim() === '') {
      continue;
    }

    switch (campo.tipo) {
      case 'encabezados':
        resultado[campo.nombre] = textoAEncabezados(texto);
        break;
      case 'entero':
        resultado[campo.nombre] = /^-?\d+$/.test(texto.trim()) ? Number(texto.trim()) : texto.trim();
        break;
      case 'texto_largo':
        resultado[campo.nombre] = texto;
        break;
      default:
        resultado[campo.nombre] = texto.trim();
    }
  }

  return resultado;
}

export interface ErrorLocalDeParametro {
  campo: string;
  mensaje: string;
}

/** Lo que se puede comprobar sin preguntarle a la API: lo obligatorio, los enteros, los rangos y las opciones. */
export function erroresLocalesDeParametros(valores: Record<string, string>, tipo: DescripcionDeTipo | undefined): ErrorLocalDeParametro[] {
  const errores: ErrorLocalDeParametro[] = [];
  for (const campo of tipo?.campos ?? []) {
    const texto = valores[campo.nombre] ?? '';
    const limpio = texto.trim();
    if (limpio === '') {
      if (campo.obligatorio) {
        errores.push({ campo: campo.nombre, mensaje: 'Este dato es obligatorio.' });
      }

      continue;
    }

    if (campo.tipo === 'entero') {
      if (!/^-?\d+$/.test(limpio)) {
        errores.push({ campo: campo.nombre, mensaje: 'Escribe un número entero.' });
        continue;
      }

      const valor = Number(limpio);
      const desde = campo.minimo ?? undefined;
      const hasta = campo.maximo ?? undefined;
      if ((desde !== undefined && valor < desde) || (hasta !== undefined && valor > hasta)) {
        errores.push({
          campo: campo.nombre,
          mensaje:
            desde !== undefined && hasta !== undefined
              ? `Va de ${numero(desde)} a ${numero(hasta)}.`
              : desde !== undefined
                ? `Debe ser ${numero(desde)} o más.`
                : `Debe ser ${numero(hasta ?? 0)} o menos.`,
        });
      }
    } else if (campo.tipo === 'seleccion') {
      if (campo.opciones && !campo.opciones.includes(limpio)) {
        errores.push({ campo: campo.nombre, mensaje: 'Elige una de las opciones.' });
      }
    } else if (campo.tipo !== 'encabezados' && campo.maximo !== null && campo.maximo !== undefined && texto.length > campo.maximo) {
      errores.push({ campo: campo.nombre, mensaje: `Admite hasta ${numero(campo.maximo)} caracteres.` });
    }
  }

  return errores;
}

// ---------------------------------------------------------------------------------------------------------------------
// Programación
// ---------------------------------------------------------------------------------------------------------------------

export function segundosDelIntervalo(cantidad: number | null, unidad: UnidadDeIntervalo): number {
  const factor = UNIDADES.find((u) => u.valor === unidad)?.segundos ?? 1;
  return Math.round((cantidad ?? 0) * factor);
}

/** La unidad más grande en la que el intervalo cae exacto: 7,200 s son 2 horas; 90 s, 90 segundos. */
function unidadDe(segundos: number): { valor: UnidadDeIntervalo; segundos: number } {
  return [...UNIDADES].reverse().find((unidad) => segundos > 0 && segundos % unidad.segundos === 0) ?? { valor: 'segundos', segundos: 1 };
}

/** La programación como se manda. Con datos que faltan queda con valores que la API rechaza con su mensaje. */
export function programacionDelFormulario(formulario: ProgramacionFormulario): Programacion {
  switch (formulario.tipo) {
    case 'cron':
      return { tipo: 'cron', expresion: formulario.expresion.trim(), zonaHoraria: formulario.zonaHoraria.trim() };
    case 'intervalo':
      return { tipo: 'intervalo', segundos: segundosDelIntervalo(formulario.cantidad, formulario.unidad), ancla: deFechaLocal(formulario.ancla) };
    case 'una_vez':
      return { tipo: 'una_vez', en: deFechaLocal(formulario.en) ?? '' };
    case 'manual':
      return { tipo: 'manual' };
  }
}

/** La programación para la vista previa, o <c>undefined</c> mientras faltan datos para calcular algo (o si es solo a pedido). */
export function programacionParaVistaPrevia(formulario: ProgramacionFormulario): Programacion | undefined {
  switch (formulario.tipo) {
    case 'manual':
      return undefined;
    case 'cron':
      return formulario.expresion.trim() !== '' && formulario.zonaHoraria.trim() !== '' ? programacionDelFormulario(formulario) : undefined;
    case 'intervalo':
      return formulario.cantidad !== null && formulario.cantidad > 0 ? programacionDelFormulario(formulario) : undefined;
    case 'una_vez':
      return deFechaLocal(formulario.en) !== null ? programacionDelFormulario(formulario) : undefined;
  }
}

export function programacionAFormulario(programacion: Programacion, base: ProgramacionFormulario): ProgramacionFormulario {
  switch (programacion.tipo) {
    case 'cron':
      return { ...base, tipo: 'cron', expresion: programacion.expresion, zonaHoraria: programacion.zonaHoraria };
    case 'intervalo': {
      const unidad = unidadDe(programacion.segundos);
      return {
        ...base,
        tipo: 'intervalo',
        cantidad: programacion.segundos / unidad.segundos,
        unidad: unidad.valor,
        ancla: programacion.ancla ? aFechaLocal(programacion.ancla) : '',
      };
    }
    case 'una_vez':
      return { ...base, tipo: 'una_vez', en: aFechaLocal(programacion.en) };
    case 'manual':
      return { ...base, tipo: 'manual' };
  }
}

// ---------------------------------------------------------------------------------------------------------------------
// Reintentos
// ---------------------------------------------------------------------------------------------------------------------

function entre(valor: number, minimo: number, maximo: number): number {
  return Math.min(maximo, Math.max(minimo, valor));
}

/**
 * La política que se manda. Los campos que el formulario esconde (la espera con un solo intento, el factor si la espera no es
 * exponencial) se dejan en valores que la API acepta: no deben fallar por algo que no se ve.
 */
export function reintentosDelFormulario(formulario: ReintentosFormulario): PoliticaDeReintentos {
  const intentos = formulario.maximoDeIntentos ?? 0;
  const escondidos = intentos <= 1;
  let inicial = formulario.esperaInicialSegundos ?? 5;
  let maxima = formulario.esperaMaximaSegundos ?? 300;
  let factor = formulario.factor ?? 2;

  if (escondidos) {
    inicial = entre(inicial, 1, LIMITES.esperaMaximaPermitidaSegundos);
    maxima = entre(maxima, 1, LIMITES.esperaMaximaPermitidaSegundos);
  }

  if (escondidos || formulario.estrategia !== 'exponencial') {
    factor = entre(factor, LIMITES.factorMinimo, LIMITES.factorMaximo);
  }

  if (escondidos || formulario.estrategia === 'fija') {
    // La API pide que la espera máxima no sea menor que la inicial, aunque con espera fija no se use.
    maxima = Math.max(maxima, inicial);
  }

  return {
    maximoDeIntentos: intentos,
    estrategia: formulario.estrategia,
    esperaInicialSegundos: inicial,
    factor,
    esperaMaximaSegundos: maxima,
    jitter: formulario.jitter,
  };
}

export function reintentosAFormulario(politica: PoliticaDeReintentos): ReintentosFormulario {
  return {
    maximoDeIntentos: politica.maximoDeIntentos,
    estrategia: politica.estrategia,
    esperaInicialSegundos: politica.esperaInicialSegundos,
    factor: politica.factor,
    esperaMaximaSegundos: politica.esperaMaximaSegundos,
    jitter: politica.jitter,
  };
}

// ---------------------------------------------------------------------------------------------------------------------
// De tarea a formulario y de formulario a solicitud
// ---------------------------------------------------------------------------------------------------------------------

export function desdeTarea(tarea: Tarea, tipos: readonly DescripcionDeTipo[], zona: string = ZONA_POR_OMISION): TareaEnFormulario {
  const base = formularioVacio(zona);
  const tipo = tipos.find((candidato) => candidato.tipo === tarea.tipo);
  return {
    ...base,
    nombre: tarea.nombre,
    descripcion: tarea.descripcion ?? '',
    activa: tarea.activa,
    tipo: tarea.tipo,
    parametros: tipo ? parametrosAFormulario(tarea.parametros, tipo) : {},
    programacion: programacionAFormulario(tarea.programacion, base.programacion),
    reintentos: reintentosAFormulario(tarea.reintentos),
    traslape: tarea.traslape,
    ocurrenciasPerdidas: tarea.ocurrenciasPerdidas,
    tiempoLimiteSegundos: tarea.tiempoLimiteSegundos,
  };
}

/**
 * Lo que se manda a la API. <c>version</c> es la de la tarea que se editó (con ella la API detecta que alguien más la cambió);
 * al crear no hay.
 */
export function aSolicitud(formulario: TareaEnFormulario, tipo: DescripcionDeTipo | undefined, version?: number): SolicitudDeTarea {
  const descripcion = formulario.descripcion.trim();
  return {
    nombre: formulario.nombre.trim(),
    descripcion: descripcion === '' ? null : descripcion,
    tipo: formulario.tipo,
    parametros: parametrosDelFormulario(formulario.parametros, tipo),
    programacion: programacionDelFormulario(formulario.programacion),
    reintentos: reintentosDelFormulario(formulario.reintentos),
    traslape: formulario.traslape,
    ocurrenciasPerdidas: formulario.ocurrenciasPerdidas,
    tiempoLimiteSegundos: formulario.tiempoLimiteSegundos ?? 0,
    activa: version === undefined ? formulario.activa : undefined,
    version,
  };
}

// ---------------------------------------------------------------------------------------------------------------------
// Validación en el formulario
// ---------------------------------------------------------------------------------------------------------------------

const sinReintentos = (intentos: number | null): boolean => (intentos ?? 0) <= 1;

/**
 * Las reglas del formulario: lo que falta o está fuera de rango. Lo demás (que la expresión cron exista, que el nombre no esté
 * repetido, lo que pida cada tipo) lo dice la API, y sus mensajes se ponen en el campo. <c>tipoActual</c> es el tipo elegido:
 * las reglas de los parámetros cambian con él.
 */
export function crearEsquema(tipoActual: () => DescripcionDeTipo | undefined) {
  return schema<TareaEnFormulario>((ruta) => {
    required(ruta.nombre, { message: 'Escribe el nombre de la tarea.' });
    minLength(ruta.nombre, LIMITES.nombreMinimo, { message: `El nombre debe tener de ${LIMITES.nombreMinimo} a ${LIMITES.nombreMaximo} caracteres.` });
    maxLength(ruta.nombre, LIMITES.nombreMaximo, { message: `El nombre debe tener de ${LIMITES.nombreMinimo} a ${LIMITES.nombreMaximo} caracteres.` });
    maxLength(ruta.descripcion, LIMITES.descripcionMaxima, { message: `La descripción admite hasta ${LIMITES.descripcionMaxima} caracteres.` });
    required(ruta.tipo, { message: 'Elige qué hace la tarea.' });

    validateTree(ruta.parametros, ({ value, fieldTree }) =>
      erroresLocalesDeParametros(value(), tipoActual()).map(
        (error): ValidationError.WithOptionalFieldTree => ({
          kind: 'parametro',
          fieldTree: (fieldTree as unknown as Record<string, FieldTree<unknown>>)[error.campo],
          message: error.mensaje,
        }),
      ),
    );

    const programacion = ruta.programacion;
    hidden(programacion.expresion, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'cron' });
    hidden(programacion.zonaHoraria, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'cron' });
    hidden(programacion.cantidad, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'intervalo' });
    hidden(programacion.unidad, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'intervalo' });
    hidden(programacion.ancla, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'intervalo' });
    hidden(programacion.en, { when: ({ valueOf }) => valueOf(programacion.tipo) !== 'una_vez' });
    required(programacion.expresion, { message: 'Escribe la expresión cron.' });
    maxLength(programacion.expresion, LIMITES.expresionMaxima, { message: `La expresión admite hasta ${LIMITES.expresionMaxima} caracteres.` });
    required(programacion.zonaHoraria, { message: 'Escribe la zona horaria, como America/Mexico_City.' });
    required(programacion.cantidad, { message: 'Escribe cada cuánto se repite.' });
    validate(programacion.cantidad, ({ value, valueOf }) => {
      if (value() === null) {
        return undefined;
      }

      const segundos = segundosDelIntervalo(value(), valueOf(programacion.unidad));
      if (segundos < LIMITES.intervaloMinimoSegundos) {
        return { kind: 'intervalo', message: `El intervalo más corto es de ${LIMITES.intervaloMinimoSegundos} segundos.` };
      }

      return segundos > LIMITES.intervaloMaximoSegundos ? { kind: 'intervalo', message: 'El intervalo más largo es de un año.' } : undefined;
    });
    required(programacion.en, { message: 'Elige la fecha y la hora.' });

    const reintentos = ruta.reintentos;
    required(reintentos.maximoDeIntentos, { message: 'Escribe cuántos intentos hay en total (1 es sin reintentos).' });
    min(reintentos.maximoDeIntentos, 1, { message: `Los intentos van de 1 (sin reintentos) a ${LIMITES.intentosMaximos}.` });
    max(reintentos.maximoDeIntentos, LIMITES.intentosMaximos, { message: `Los intentos van de 1 (sin reintentos) a ${LIMITES.intentosMaximos}.` });
    hidden(reintentos.estrategia, { when: ({ valueOf }) => sinReintentos(valueOf(reintentos.maximoDeIntentos)) });
    hidden(reintentos.jitter, { when: ({ valueOf }) => sinReintentos(valueOf(reintentos.maximoDeIntentos)) });
    hidden(reintentos.esperaInicialSegundos, { when: ({ valueOf }) => sinReintentos(valueOf(reintentos.maximoDeIntentos)) });
    hidden(reintentos.factor, {
      when: ({ valueOf }) => sinReintentos(valueOf(reintentos.maximoDeIntentos)) || valueOf(reintentos.estrategia) !== 'exponencial',
    });
    hidden(reintentos.esperaMaximaSegundos, {
      when: ({ valueOf }) => sinReintentos(valueOf(reintentos.maximoDeIntentos)) || valueOf(reintentos.estrategia) === 'fija',
    });
    required(reintentos.esperaInicialSegundos, { message: 'Escribe la espera inicial en segundos.' });
    min(reintentos.esperaInicialSegundos, 1, { message: 'La espera inicial va de 1 segundo a un día (86,400 segundos).' });
    max(reintentos.esperaInicialSegundos, LIMITES.esperaMaximaPermitidaSegundos, { message: 'La espera inicial va de 1 segundo a un día (86,400 segundos).' });
    required(reintentos.factor, { message: 'Escribe el factor.' });
    min(reintentos.factor, LIMITES.factorMinimo, { message: `El factor va de ${LIMITES.factorMinimo} a ${LIMITES.factorMaximo}.` });
    max(reintentos.factor, LIMITES.factorMaximo, { message: `El factor va de ${LIMITES.factorMinimo} a ${LIMITES.factorMaximo}.` });
    required(reintentos.esperaMaximaSegundos, { message: 'Escribe la espera máxima en segundos.' });
    min(reintentos.esperaMaximaSegundos, 1, { message: 'La espera máxima va de 1 segundo a un día (86,400 segundos).' });
    max(reintentos.esperaMaximaSegundos, LIMITES.esperaMaximaPermitidaSegundos, { message: 'La espera máxima va de 1 segundo a un día (86,400 segundos).' });
    validate(reintentos.esperaMaximaSegundos, ({ value, valueOf }) => {
      const inicial = valueOf(reintentos.esperaInicialSegundos);
      return value() !== null && inicial !== null && value()! < inicial
        ? { kind: 'espera-maxima', message: 'La espera máxima no puede ser menor que la inicial.' }
        : undefined;
    });

    required(ruta.tiempoLimiteSegundos, { message: 'Escribe el tiempo límite de cada intento, en segundos.' });
    min(ruta.tiempoLimiteSegundos, LIMITES.tiempoLimiteMinimoSegundos, {
      message: `El tiempo límite va de ${LIMITES.tiempoLimiteMinimoSegundos} segundo a una hora (${numero(LIMITES.tiempoLimiteMaximoSegundos)} segundos).`,
    });
    max(ruta.tiempoLimiteSegundos, LIMITES.tiempoLimiteMaximoSegundos, {
      message: `El tiempo límite va de ${LIMITES.tiempoLimiteMinimoSegundos} segundo a una hora (${numero(LIMITES.tiempoLimiteMaximoSegundos)} segundos).`,
    });
  });
}
