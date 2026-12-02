/** Cómo se escriben las duraciones, las fechas y los tiempos relativos en la pantalla: en español de México, en la zona del navegador. */

const LOCALE = 'es-MX';

const relativo = new Intl.RelativeTimeFormat(LOCALE, { numeric: 'auto' });
const entero = new Intl.NumberFormat(LOCALE);
const decimal = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 1 });

export function numero(valor: number): string {
  return entero.format(valor);
}

export function porcentaje(valor: number | null | undefined): string {
  return valor === null || valor === undefined ? '—' : `${decimal.format(valor)} %`;
}

/** 850 → "850 ms"; 12,400 → "12.4 s"; 185,000 → "3 min 5 s"; 3,725,000 → "1 h 2 min". */
export function duracion(milisegundos: number | null | undefined): string {
  if (milisegundos === null || milisegundos === undefined || !Number.isFinite(milisegundos)) {
    return '—';
  }

  const ms = Math.max(0, Math.round(milisegundos));
  if (ms < 1000) {
    return `${ms} ms`;
  }

  if (ms < 60_000) {
    return `${decimal.format(ms / 1000)} s`;
  }

  const segundos = Math.round(ms / 1000);
  if (segundos < 3600) {
    const minutos = Math.floor(segundos / 60);
    const resto = segundos % 60;
    return resto === 0 ? `${minutos} min` : `${minutos} min ${resto} s`;
  }

  const horas = Math.floor(segundos / 3600);
  const minutos = Math.floor((segundos % 3600) / 60);
  return minutos === 0 ? `${horas} h` : `${horas} h ${minutos} min`;
}

/** Una cantidad de segundos como se diría: 5 → "5 s"; 90 → "1 min 30 s"; 3600 → "1 h". */
export function segundos(valor: number): string {
  return duracion(valor * 1000);
}

/** "en 5 minutos" o "hace 2 horas" respecto de <c>ahora</c> (milisegundos desde 1970). */
export function tiempoRelativo(fecha: string | null | undefined, ahora: number): string {
  if (!fecha) {
    return '—';
  }

  const diferencia = (new Date(fecha).getTime() - ahora) / 1000;
  const magnitud = Math.abs(diferencia);
  if (magnitud < 5) {
    return 'ahora';
  }

  if (magnitud < 60) {
    return relativo.format(Math.round(diferencia), 'second');
  }

  if (magnitud < 3600) {
    return relativo.format(Math.round(diferencia / 60), 'minute');
  }

  if (magnitud < 86_400) {
    return relativo.format(Math.round(diferencia / 3600), 'hour');
  }

  return relativo.format(Math.round(diferencia / 86_400), 'day');
}

/** La cuenta regresiva hasta <c>fecha</c>: "0:12", "1:05:30"; "0:00" si ya llegó. */
export function cuentaRegresiva(fecha: string | null | undefined, ahora: number): string {
  if (!fecha) {
    return '—';
  }

  const total = Math.max(0, Math.ceil((new Date(fecha).getTime() - ahora) / 1000));
  const horas = Math.floor(total / 3600);
  const minutos = Math.floor((total % 3600) / 60);
  const resto = String(total % 60).padStart(2, '0');
  return horas > 0 ? `${horas}:${String(minutos).padStart(2, '0')}:${resto}` : `${minutos}:${resto}`;
}

// Con 24 horas, como la hora de los intentos y de las franjas: con "a.m." y "p.m." una lista mezclaría los dos estilos.
const fechaYHoraCompleta = new Intl.DateTimeFormat(LOCALE, {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hour12: false,
});
const fechaCorta = new Intl.DateTimeFormat(LOCALE, { day: 'numeric', month: 'short' });
const horaCorta = new Intl.DateTimeFormat(LOCALE, { hour: '2-digit', minute: '2-digit', hour12: false });
const horaConSegundos = new Intl.DateTimeFormat(LOCALE, { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false });

/** "2 dic 2026, 12:00:00" en la zona del navegador. */
export function fechaYHora(fecha: string | null | undefined): string {
  return fecha ? fechaYHoraCompleta.format(new Date(fecha)) : '—';
}

/**
 * La fecha y la hora en otra zona (la de una expresión cron: "mié 2 dic 2026, 9:00:00"). Si la zona no la conoce el navegador,
 * cae a la zona del navegador en lugar de fallar.
 */
export function fechaYHoraEnZona(fecha: string | null | undefined, zona: string): string {
  if (!fecha) {
    return '—';
  }

  try {
    // weekday no se puede mezclar con dateStyle/timeStyle: se piden las partes sueltas.
    return new Intl.DateTimeFormat(LOCALE, {
      weekday: 'short',
      day: 'numeric',
      month: 'short',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hour12: false,
      timeZone: zona,
    }).format(new Date(fecha));
  } catch {
    return fechaYHora(fecha);
  }
}

/** "12:00" o, con <c>conSegundos</c>, "12:00:05". */
export function hora(fecha: string | null | undefined, conSegundos = false): string {
  if (!fecha) {
    return '—';
  }

  return (conSegundos ? horaConSegundos : horaCorta).format(new Date(fecha));
}

/** "2 dic". */
export function dia(fecha: string): string {
  return fechaCorta.format(new Date(fecha));
}

/** Una política de reintentos contada como se diría: "Hasta 5 intentos. Espera 5 s, multiplicada por 2 después de cada fallo, hasta 5 min, con jitter completo." */
export function describirReintentos(politica: {
  maximoDeIntentos: number;
  estrategia: 'fija' | 'lineal' | 'exponencial';
  esperaInicialSegundos: number;
  factor: number;
  esperaMaximaSegundos: number;
  jitter: 'ninguno' | 'parcial' | 'completo';
}): string {
  if (politica.maximoDeIntentos <= 1) {
    return 'Sin reintentos: un solo intento.';
  }

  const espera = {
    fija: `Espera ${segundos(politica.esperaInicialSegundos)} entre un intento y el siguiente`,
    lineal: `Espera ${segundos(politica.esperaInicialSegundos)} multiplicados por el número de fallo (${segundos(politica.esperaInicialSegundos)}, ${segundos(politica.esperaInicialSegundos * 2)}, ${segundos(politica.esperaInicialSegundos * 3)}...)`,
    exponencial: `Espera ${segundos(politica.esperaInicialSegundos)}, multiplicados por ${decimal.format(politica.factor)} después de cada fallo`,
  }[politica.estrategia];
  const jitter = {
    ninguno: 'sin jitter',
    parcial: 'con jitter parcial (entre la mitad de la espera y la espera completa)',
    completo: 'con jitter completo (entre cero y la espera completa)',
  }[politica.jitter];
  const tope = politica.estrategia === 'fija' ? '' : `, hasta ${segundos(politica.esperaMaximaSegundos)}`;
  return `Hasta ${politica.maximoDeIntentos} intentos. ${espera}${tope}, ${jitter}.`;
}

/** Para un <c>datetime-local</c>: "2026-12-02T12:00" en la zona del navegador. */
export function aFechaLocal(fecha: string | Date): string {
  const f = new Date(fecha);
  const dos = (n: number) => String(n).padStart(2, '0');
  return `${f.getFullYear()}-${dos(f.getMonth() + 1)}-${dos(f.getDate())}T${dos(f.getHours())}:${dos(f.getMinutes())}`;
}

/** Lo contrario: lo que escribe un <c>datetime-local</c> (en la zona del navegador) como un instante en UTC. */
export function deFechaLocal(texto: string): string | null {
  if (!texto) {
    return null;
  }

  const fecha = new Date(texto);
  return Number.isNaN(fecha.getTime()) ? null : fecha.toISOString();
}
