import { EstadoDeEjecucion, EstadoDeIntento } from './modelos';

export interface PresentacionDeEstado {
  /** Cómo se llama en pantalla. */
  texto: string;
  /** El nombre del ícono registrado en iconos.ts. */
  icono: string;
  /** La clase CSS con los colores del estado (estilos globales). */
  clase: string;
  /** Qué significa, para el tooltip y los lectores de pantalla. */
  descripcion: string;
}

/** El estado de una ejecución no se comunica solo con el color: lleva texto e ícono. */
export const ESTADOS_DE_EJECUCION: Readonly<Record<EstadoDeEjecucion, PresentacionDeEstado>> = {
  pendiente: { texto: 'En cola', icono: 'lista', clase: 'pendiente', descripcion: 'Espera a que un trabajador la tome.' },
  en_curso: { texto: 'En curso', icono: 'sincronizar', clase: 'en-curso', descripcion: 'Un trabajador la está corriendo.' },
  esperando_reintento: {
    texto: 'Reintentando',
    icono: 'reloj',
    clase: 'reintento',
    descripcion: 'Un intento falló y el siguiente está anotado para más tarde.',
  },
  exitosa: { texto: 'Exitosa', icono: 'correcto', clase: 'exitosa', descripcion: 'Terminó bien.' },
  fallida: { texto: 'Fallida', icono: 'error', clase: 'fallida', descripcion: 'Se agotaron los intentos o el error era permanente.' },
  cancelada: { texto: 'Cancelada', icono: 'cancelar', clase: 'cancelada', descripcion: 'Alguien la canceló.' },
  omitida: { texto: 'Omitida', icono: 'omitir', clase: 'omitida', descripcion: 'No se ejecutó a propósito: la anterior seguía activa o el servicio estuvo apagado.' },
};

export const ESTADOS_DE_INTENTO: Readonly<Record<EstadoDeIntento, PresentacionDeEstado>> = {
  en_curso: { texto: 'En curso', icono: 'sincronizar', clase: 'en-curso', descripcion: 'Se está corriendo.' },
  exitoso: { texto: 'Exitoso', icono: 'correcto', clase: 'exitosa', descripcion: 'Salió bien.' },
  fallido: { texto: 'Fallido', icono: 'error', clase: 'fallida', descripcion: 'El manejador falló.' },
  tiempo_agotado: { texto: 'Tiempo agotado', icono: 'reloj', clase: 'fallida', descripcion: 'Se pasó del tiempo límite y se cortó.' },
  interrumpido: { texto: 'Interrumpido', icono: 'omitir', clase: 'cancelada', descripcion: 'El trabajador se apagó o dejó de responder a media ejecución.' },
  cancelado: { texto: 'Cancelado', icono: 'cancelar', clase: 'cancelada', descripcion: 'Alguien lo canceló.' },
};

/** Los estados en el orden en que se ofrecen en los filtros. */
export const TODOS_LOS_ESTADOS: readonly EstadoDeEjecucion[] = [
  'pendiente',
  'en_curso',
  'esperando_reintento',
  'exitosa',
  'fallida',
  'cancelada',
  'omitida',
];

export const ESTADOS_ACTIVOS: readonly EstadoDeEjecucion[] = ['pendiente', 'en_curso', 'esperando_reintento'];

export const ORIGENES: Readonly<Record<string, string>> = {
  programada: 'Programada',
  manual: 'A pedido',
  ejemplo: 'De ejemplo',
};
