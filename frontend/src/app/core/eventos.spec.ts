import { TestBed } from '@angular/core/testing';

import { NUEVA_FUENTE_DE_EVENTOS, ServicioDeEventos } from './eventos';
import { CambioEnVivo } from './modelos';
import { FuenteFalsa } from '../testing/fuente-falsa';

describe('ServicioDeEventos', () => {
  let fuentes: FuenteFalsa[];
  let servicio: ServicioDeEventos;
  let recibidos: CambioEnVivo[];

  beforeEach(() => {
    vi.useFakeTimers();
    // jsdom no trae EventSource; el servicio solo necesita sus constantes.
    vi.stubGlobal('EventSource', { CONNECTING: 0, OPEN: 1, CLOSED: 2 });
    fuentes = [];
    TestBed.configureTestingModule({
      providers: [
        {
          provide: NUEVA_FUENTE_DE_EVENTOS,
          useValue: (url: string) => {
            const fuente = new FuenteFalsa(url);
            fuentes.push(fuente);
            return fuente as unknown as EventSource;
          },
        },
      ],
    });
    servicio = TestBed.inject(ServicioDeEventos);
    recibidos = [];
    servicio.cambios.subscribe((cambio) => recibidos.push(cambio));
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('iniciar abre una sola conexión a /api/eventos aunque se llame varias veces', () => {
    servicio.iniciar();
    servicio.iniciar();

    expect(fuentes.map((f) => f.url)).toEqual(['/api/eventos']);
    expect(servicio.estado()).toBe('conectando');
  });

  it('con el aviso «listo» está conectado, y la primera conexión no cuenta como reconexión', () => {
    servicio.iniciar();

    fuentes[0]!.emitir('listo');

    expect(servicio.estado()).toBe('conectado');
    expect(recibidos).toEqual([]);
  });

  it('cada aviso llega como un cambio, con la tarea si la nombra', () => {
    servicio.iniciar();

    fuentes[0]!.emitir('ejecuciones', '{"j":"tarea-1"}');
    fuentes[0]!.emitir('tareas', '{}');
    fuentes[0]!.emitir('trabajadores');
    fuentes[0]!.emitir('ejecuciones', 'esto no es JSON');

    expect(recibidos).toEqual([
      { tipo: 'ejecuciones', tarea: 'tarea-1' },
      { tipo: 'tareas' },
      { tipo: 'trabajadores' },
      { tipo: 'ejecuciones' },
    ]);
  });

  it('si el navegador reintenta solo (la conexión sigue abierta) el servicio no abre otra', () => {
    servicio.iniciar();
    fuentes[0]!.emitir('listo');

    fuentes[0]!.readyState = 0; // CONNECTING: el navegador la vuelve a abrir
    fuentes[0]!.emitir('error');
    vi.advanceTimersByTime(60_000);

    expect(servicio.estado()).toBe('reconectando');
    expect(fuentes).toHaveLength(1);
  });

  it('si la API cierra la conexión la reabre con una espera que crece, y al volver avisa «reconectado»', () => {
    servicio.iniciar();
    fuentes[0]!.emitir('listo');

    fuentes[0]!.readyState = 2;
    fuentes[0]!.emitir('error');
    expect(fuentes[0]!.cerrada).toBe(true);
    expect(fuentes).toHaveLength(1);

    vi.advanceTimersByTime(999);
    expect(fuentes).toHaveLength(1);
    vi.advanceTimersByTime(1);
    expect(fuentes).toHaveLength(2);

    // La segunda también falla: la espera pasa de 1 s a 2 s.
    fuentes[1]!.readyState = 2;
    fuentes[1]!.emitir('error');
    vi.advanceTimersByTime(1_999);
    expect(fuentes).toHaveLength(2);
    vi.advanceTimersByTime(1);
    expect(fuentes).toHaveLength(3);

    fuentes[2]!.emitir('listo');
    expect(servicio.estado()).toBe('conectado');
    expect(recibidos).toEqual([{ tipo: 'reconectado' }]);
  });

  it('la espera para reabrir no pasa de 30 segundos', () => {
    servicio.iniciar();

    for (let intento = 0; intento < 8; intento++) {
      fuentes[fuentes.length - 1]!.readyState = 2;
      fuentes[fuentes.length - 1]!.emitir('error');
      vi.advanceTimersByTime(30_000);
    }

    // Con 8 fallos seguidos la espera ya está en el tope: la novena apertura llega a los 30 s justos.
    const antes = fuentes.length;
    fuentes[fuentes.length - 1]!.readyState = 2;
    fuentes[fuentes.length - 1]!.emitir('error');
    vi.advanceTimersByTime(29_999);
    expect(fuentes).toHaveLength(antes);
    vi.advanceTimersByTime(1);
    expect(fuentes).toHaveLength(antes + 1);
  });

  it('detener cierra la conexión y cancela la reapertura pendiente', () => {
    servicio.iniciar();
    fuentes[0]!.readyState = 2;
    fuentes[0]!.emitir('error');

    servicio.detener();
    vi.advanceTimersByTime(60_000);

    expect(fuentes).toHaveLength(1);

    servicio.iniciar();
    expect(fuentes).toHaveLength(2);
    servicio.detener();
    expect(fuentes[1]!.cerrada).toBe(true);
  });

  describe('con la pestaña oculta', () => {
    const ocultar = (oculta: boolean) => {
      Object.defineProperty(document, 'hidden', { configurable: true, get: () => oculta });
      document.dispatchEvent(new Event('visibilitychange'));
    };

    // Quita lo que se definió en el documento y deja la propiedad «hidden» de jsdom.
    afterEach(() => delete (document as unknown as Record<string, unknown>)['hidden']);

    it('suelta la conexión cuando lleva un minuto oculta, para no gastar una de las seis que el navegador permite por servidor', () => {
      servicio.iniciar();
      fuentes[0]!.emitir('listo');

      ocultar(true);
      vi.advanceTimersByTime(59_999);
      expect(fuentes[0]!.cerrada).toBe(false);
      vi.advanceTimersByTime(1);

      expect(fuentes[0]!.cerrada).toBe(true);
      expect(fuentes).toHaveLength(1);
    });

    it('si vuelve a verse antes del minuto no pasa nada', () => {
      servicio.iniciar();
      fuentes[0]!.emitir('listo');

      ocultar(true);
      vi.advanceTimersByTime(30_000);
      ocultar(false);
      vi.advanceTimersByTime(120_000);

      expect(fuentes[0]!.cerrada).toBe(false);
      expect(fuentes).toHaveLength(1);
      expect(recibidos).toEqual([]);
    });

    it('al volver a verse reabre la conexión y avisa «reconectado»: las pantallas leen todo, porque se perdieron los avisos', () => {
      servicio.iniciar();
      fuentes[0]!.emitir('listo');
      ocultar(true);
      vi.advanceTimersByTime(60_000);

      ocultar(false);
      expect(fuentes).toHaveLength(2);
      expect(servicio.estado()).toBe('reconectando');
      fuentes[1]!.emitir('listo');

      expect(servicio.estado()).toBe('conectado');
      expect(recibidos).toEqual([{ tipo: 'reconectado' }]);
    });

    it('las veces que se oculta y se ve sin pasar el minuto no acumulan temporizadores', () => {
      servicio.iniciar();
      fuentes[0]!.emitir('listo');

      for (let i = 0; i < 5; i++) {
        ocultar(true);
        vi.advanceTimersByTime(20_000);
        ocultar(false);
      }

      vi.advanceTimersByTime(120_000);
      expect(fuentes[0]!.cerrada).toBe(false);
    });

    it('sin conexión abierta (no se inició) ocultar la pestaña no hace nada', () => {
      ocultar(true);
      vi.advanceTimersByTime(120_000);
      ocultar(false);

      expect(fuentes).toHaveLength(0);
    });

    it('si se detuvo el servicio, volver a ver la pestaña no lo reabre', () => {
      servicio.iniciar();
      fuentes[0]!.emitir('listo');
      ocultar(true);
      vi.advanceTimersByTime(60_000);
      servicio.detener();

      ocultar(false);

      expect(fuentes).toHaveLength(1);
    });
  });
});
