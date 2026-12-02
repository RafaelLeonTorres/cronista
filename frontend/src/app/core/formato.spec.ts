import {
  aFechaLocal,
  cuentaRegresiva,
  deFechaLocal,
  describirReintentos,
  dia,
  duracion,
  fechaYHora,
  fechaYHoraEnZona,
  hora,
  numero,
  porcentaje,
  segundos,
  tiempoRelativo,
} from './formato';

describe('formato', () => {
  describe('numero y porcentaje', () => {
    it('agrupa los miles con comas', () => {
      expect(numero(1234567)).toBe('1,234,567');
    });

    it('escribe un decimal como máximo y un guion si no hay dato', () => {
      expect(porcentaje(99.54)).toBe('99.5 %');
      expect(porcentaje(100)).toBe('100 %');
      expect(porcentaje(null)).toBe('—');
      expect(porcentaje(undefined)).toBe('—');
    });
  });

  describe('duracion', () => {
    it.each([
      [0, '0 ms'],
      [850, '850 ms'],
      [999.6, '1 s'],
      [12_400, '12.4 s'],
      [60_000, '1 min'],
      [185_000, '3 min 5 s'],
      [3_600_000, '1 h'],
      [3_725_000, '1 h 2 min'],
    ])('%d ms se lee %s', (ms, esperado) => {
      expect(duracion(ms)).toBe(esperado);
    });

    it('un valor que falta o no es un número se lee como guion, y uno negativo como cero', () => {
      expect(duracion(null)).toBe('—');
      expect(duracion(undefined)).toBe('—');
      expect(duracion(Number.NaN)).toBe('—');
      expect(duracion(-50)).toBe('0 ms');
    });

    it('segundos() cuenta como se diría: 90 son un minuto y medio', () => {
      expect(segundos(5)).toBe('5 s');
      expect(segundos(90)).toBe('1 min 30 s');
      expect(segundos(3600)).toBe('1 h');
    });
  });

  describe('tiempoRelativo', () => {
    const ahora = Date.parse('2026-12-02T12:00:00Z');
    const en = (segundosDespues: number) => new Date(ahora + segundosDespues * 1000).toISOString();

    it('dentro de unos pocos segundos es «ahora», para el pasado y el futuro', () => {
      expect(tiempoRelativo(en(3), ahora)).toBe('ahora');
      expect(tiempoRelativo(en(-4), ahora)).toBe('ahora');
    });

    it('elige la unidad: segundos, minutos, horas y días', () => {
      expect(tiempoRelativo(en(40), ahora)).toBe('dentro de 40 segundos');
      expect(tiempoRelativo(en(-120), ahora)).toBe('hace 2 minutos');
      expect(tiempoRelativo(en(3 * 3600), ahora)).toBe('dentro de 3 horas');
      expect(tiempoRelativo(en(86_400), ahora)).toBe('mañana');
      expect(tiempoRelativo(en(-86_400), ahora)).toBe('ayer');
    });

    it('sin fecha es un guion', () => {
      expect(tiempoRelativo(null, ahora)).toBe('—');
      expect(tiempoRelativo(undefined, ahora)).toBe('—');
    });
  });

  describe('cuentaRegresiva', () => {
    const ahora = Date.parse('2026-12-02T12:00:00Z');
    const en = (segundosDespues: number) => new Date(ahora + segundosDespues * 1000).toISOString();

    it('cuenta en minutos y segundos, y con horas cuando hacen falta', () => {
      expect(cuentaRegresiva(en(12), ahora)).toBe('0:12');
      expect(cuentaRegresiva(en(65), ahora)).toBe('1:05');
      expect(cuentaRegresiva(en(3600 + 5 * 60 + 30), ahora)).toBe('1:05:30');
    });

    it('redondea hacia arriba (con 0.2 s de espera todavía faltan 1 s) y se queda en 0:00 si ya llegó', () => {
      expect(cuentaRegresiva(new Date(ahora + 200).toISOString(), ahora)).toBe('0:01');
      expect(cuentaRegresiva(en(-30), ahora)).toBe('0:00');
    });

    it('sin fecha es un guion', () => {
      expect(cuentaRegresiva(null, ahora)).toBe('—');
    });
  });

  describe('fechas', () => {
    it('la hora va con 24 horas, en la zona del navegador', () => {
      const fecha = new Date(2026, 11, 2, 15, 7, 9).toISOString();

      expect(hora(fecha)).toBe('15:07');
      expect(hora(fecha, true)).toBe('15:07:09');
      expect(fechaYHora(fecha)).toBe('2 dic 2026, 15:07:09');
      expect(dia(fecha)).toBe('2 dic');
    });

    it('sin fecha, la hora y la fecha son un guion', () => {
      expect(hora(null)).toBe('—');
      expect(fechaYHora(undefined)).toBe('—');
      expect(fechaYHoraEnZona(null, 'UTC')).toBe('—');
    });

    it('fechaYHoraEnZona muestra la hora de otra zona', () => {
      expect(fechaYHoraEnZona('2026-12-02T15:00:00Z', 'America/Mexico_City')).toContain('09:00:00');
      expect(fechaYHoraEnZona('2026-12-02T15:00:00Z', 'Europe/Madrid')).toContain('16:00:00');
    });

    it('con una zona que el navegador no conoce cae a la del navegador en lugar de fallar', () => {
      const fecha = new Date(2026, 11, 2, 15, 7, 9).toISOString();

      expect(fechaYHoraEnZona(fecha, 'Marte/Olympus')).toBe('2 dic 2026, 15:07:09');
    });

    it('aFechaLocal y deFechaLocal son inversas, con la zona del navegador', () => {
      const instante = deFechaLocal('2026-12-02T09:30');

      expect(instante).toBe(new Date(2026, 11, 2, 9, 30).toISOString());
      expect(aFechaLocal(instante!)).toBe('2026-12-02T09:30');
    });

    it('un datetime-local vacío o roto no es una fecha', () => {
      expect(deFechaLocal('')).toBeNull();
      expect(deFechaLocal('mañana')).toBeNull();
    });
  });

  describe('describirReintentos', () => {
    const base = { maximoDeIntentos: 5, estrategia: 'exponencial', esperaInicialSegundos: 5, factor: 2, esperaMaximaSegundos: 300, jitter: 'completo' } as const;

    it('un solo intento es sin reintentos', () => {
      expect(describirReintentos({ ...base, maximoDeIntentos: 1 })).toBe('Sin reintentos: un solo intento.');
    });

    it('la espera exponencial dice por cuánto se multiplica y hasta dónde llega', () => {
      expect(describirReintentos(base)).toBe(
        'Hasta 5 intentos. Espera 5 s, multiplicados por 2 después de cada fallo, hasta 5 min, con jitter completo (entre cero y la espera completa).',
      );
    });

    it('la espera fija no tiene tope y la lineal cuenta 1, 2 y 3 veces la espera inicial', () => {
      expect(describirReintentos({ ...base, estrategia: 'fija', jitter: 'ninguno', maximoDeIntentos: 3 })).toBe(
        'Hasta 3 intentos. Espera 5 s entre un intento y el siguiente, sin jitter.',
      );
      expect(describirReintentos({ ...base, estrategia: 'lineal', jitter: 'parcial' })).toContain('5 s, 10 s, 15 s');
    });
  });
});
