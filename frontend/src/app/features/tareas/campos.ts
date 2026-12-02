import { FieldTree, isFieldTree } from '@angular/forms/signals';

/** El primer mensaje de error de un campo, o cadena vacía si no tiene. */
export function primerMensaje<T>(campo: FieldTree<T> | undefined): string {
  return campo?.().errors()[0]?.message ?? '';
}

/**
 * La clave de un error de la API como la nombra el formulario: la API cuenta el intervalo en <c>programacion.segundos</c> y el
 * formulario lo captura como cantidad y unidad en <c>programacion.cantidad</c>.
 */
export function rutaDelFormulario(claveDeLaApi: string): string {
  return claveDeLaApi === 'programacion.segundos' ? 'programacion.cantidad' : claveDeLaApi;
}

function buscarExacto(raiz: unknown, ruta: string): FieldTree<unknown> | undefined {
  let actual: unknown = raiz;
  for (const parte of ruta.split('.')) {
    if (!isFieldTree(actual)) {
      return undefined;
    }

    actual = (actual as unknown as Record<string, unknown>)[parte];
    if (!isFieldTree(actual)) {
      return undefined;
    }
  }

  return actual as FieldTree<unknown>;
}

/**
 * El campo del formulario al que se refiere la clave de un error de la API: <c>nombre</c>, <c>programacion.expresion</c>,
 * <c>parametros.url</c>. Si no hay un campo con ese nombre exacto se prueba con el de arriba (<c>parametros.encabezados.Authorization</c>
 * va al campo <c>parametros.encabezados</c>). Devuelve undefined si la clave no corresponde a ningún campo.
 */
export function buscarCampo(raiz: unknown, clave: string): FieldTree<unknown> | undefined {
  const partes = rutaDelFormulario(clave).split('.');
  while (partes.length > 0) {
    const encontrado = buscarExacto(raiz, partes.join('.'));
    if (encontrado) {
      return encontrado;
    }

    partes.pop();
  }

  return undefined;
}

/**
 * La ruta de un campo (<c>programacion.expresion</c>), buscándolo entre los hijos de <c>raiz</c> según la forma de <c>valor</c>,
 * el valor del modelo en ese nivel. Es la operación inversa de <c>buscarCampo</c>. Devuelve undefined si no está.
 */
export function rutaDeCampo(raiz: unknown, valor: unknown, objetivo: unknown, prefijo = ''): string | undefined {
  if (raiz === objetivo) {
    return prefijo;
  }

  if (!isFieldTree(raiz) || valor === null || typeof valor !== 'object') {
    return undefined;
  }

  const hijos = raiz as unknown as Record<string | number, unknown>;
  const claves: (string | number)[] = Array.isArray(valor) ? valor.map((_, indice) => indice) : Object.keys(valor);
  for (const clave of claves) {
    const subruta = typeof clave === 'number' ? `${prefijo}[${clave}]` : prefijo ? `${prefijo}.${clave}` : clave;
    const encontrada = rutaDeCampo(hijos[clave], (valor as Record<string | number, unknown>)[clave], objetivo, subruta);
    if (encontrada !== undefined) {
      return encontrada;
    }
  }

  return undefined;
}

const NOMBRES: Readonly<Record<string, string>> = {
  nombre: 'Nombre',
  descripcion: 'Descripción',
  activa: 'Activa',
  tipo: 'Tipo',
  parametros: 'Parámetros',
  programacion: 'Programación',
  expresion: 'Expresión cron',
  zonaHoraria: 'Zona horaria',
  cantidad: 'Intervalo',
  unidad: 'Unidad del intervalo',
  ancla: 'Ancla',
  en: 'Fecha y hora',
  reintentos: 'Reintentos',
  maximoDeIntentos: 'Intentos',
  estrategia: 'Estrategia',
  esperaInicialSegundos: 'Espera inicial',
  factor: 'Factor',
  esperaMaximaSegundos: 'Espera máxima',
  jitter: 'Jitter',
  traslape: 'Traslape',
  ocurrenciasPerdidas: 'Ocurrencias perdidas',
  tiempoLimiteSegundos: 'Tiempo límite',
};

/**
 * El nombre que ve el usuario de un campo: <c>programacion.expresion</c> es "Programación › Expresión cron". Un parámetro lleva
 * la etiqueta que le da su tipo (<c>etiquetaDeParametro</c>), no su nombre técnico.
 */
export function etiquetaDeRuta(ruta: string, etiquetaDeParametro: (nombre: string) => string | undefined = () => undefined): string {
  const partes = ruta.split('.');
  if (partes[0] === 'parametros' && partes.length > 1) {
    return `Parámetros › ${etiquetaDeParametro(partes[1] ?? '') ?? partes[1]}`;
  }

  // «Tipo de programación» y «Programación › Fecha y hora» dicen lo mismo con el grupo y sin él: se deja el nombre solo.
  if (partes.length === 2 && (partes[0] === 'programacion' || partes[0] === 'reintentos')) {
    return `${NOMBRES[partes[0]]} › ${NOMBRES[partes[1] ?? ''] ?? partes[1]}`;
  }

  return partes.map((parte) => NOMBRES[parte] ?? parte).join(' › ');
}

/** El id de la sección del formulario donde está un campo, para llevar ahí el foco cuando el campo no es un control. */
export function seccionDeRuta(ruta: string): string {
  const raiz = ruta.split('.')[0];
  switch (raiz) {
    case 'programacion':
      return 's-cuando';
    case 'reintentos':
      return 's-reintentos';
    case 'tipo':
    case 'parametros':
      return 's-que';
    case 'traslape':
    case 'ocurrenciasPerdidas':
    case 'tiempoLimiteSegundos':
      return 's-reglas';
    default:
      return 's-datos';
  }
}
