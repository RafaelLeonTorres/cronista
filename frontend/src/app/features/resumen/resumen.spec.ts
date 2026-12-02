import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';

import { ServicioDeEventos } from '../../core/eventos';
import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { ejecucionResumen, pagina, resumenDelPanel, serieDelPanel, trabajadorEnElPanel } from '../../testing/datos';
import { Resumen } from './resumen';

describe('Resumen', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  const activas = [
    ejecucionResumen({ id: 'p1', tareaNombre: 'En cola', estado: 'pendiente', creadaEn: '2026-12-02T11:59:00Z' }),
    ejecucionResumen({ id: 'r1', tareaNombre: 'Reintentando', estado: 'esperando_reintento', intentosHechos: 1, disponibleDesde: '2026-12-02T12:00:12Z' }),
    ejecucionResumen({ id: 'c1', tareaNombre: 'Corriendo', estado: 'en_curso', iniciadaEn: '2026-12-02T11:59:50Z' }),
  ];

  async function pintar(cambios: Parameters<typeof apiFalsa>[0] = {}) {
    const api = apiFalsa({
      resumen: vi.fn().mockResolvedValue(resumenDelPanel()),
      serie: vi.fn().mockResolvedValue(serieDelPanel([{ inicio: '2026-12-02T10:00:00Z', exitosas: 4, fallidas: 1, canceladas: 0, omitidas: 0 }])),
      ejecuciones: vi.fn().mockImplementation(async (filtro: { estados?: string[] }) =>
        filtro.estados?.includes('fallida')
          ? pagina([ejecucionResumen({ id: 'f1', tareaNombre: 'Cobro rechazado', estado: 'fallida', terminadaEn: '2026-12-02T11:58:00Z', mensaje: 'El servicio contestó 422.' })])
          : pagina(activas),
      ),
      proximas: vi.fn().mockResolvedValue([{ tareaId: 't1', nombre: 'Latido del servicio', tipo: 'http', proximaEjecucion: '2026-12-02T12:00:28Z' }]),
      trabajadores: vi.fn().mockResolvedValue([trabajadorEnElPanel()]),
      ...cambios,
    });
    const entorno = prepararEntorno(api);
    const fixture = TestBed.createComponent(Resumen);
    fixture.detectChanges();
    await estabilizar(fixture);
    const elemento = fixture.nativeElement as HTMLElement;
    const seccion = (titulo: string) => [...elemento.querySelectorAll('section')].find((s) => texto(s.querySelector('h2')) === titulo)!;
    const rango = (etiqueta: string) => [...elemento.querySelectorAll<HTMLButtonElement>('.segmentado button')].find((b) => texto(b) === etiqueta)!;
    return { ...entorno, fixture, elemento, seccion, rango };
  }

  it('lee de la API todo lo que muestra, con las últimas 24 horas', async () => {
    const { api } = await pintar();

    expect(api.resumen).toHaveBeenCalledWith(24);
    expect(api.serie).toHaveBeenCalledWith(24);
    expect(api.ejecuciones).toHaveBeenCalledWith({ estados: ['en_curso', 'esperando_reintento', 'pendiente'], tamano: 10 });
    expect(api.ejecuciones).toHaveBeenCalledWith({ estados: ['fallida'], tamano: 5 });
    expect(api.proximas).toHaveBeenCalledWith(6);
    expect(api.trabajadores).toHaveBeenCalled();
  });

  it('los indicadores dicen lo que corre, lo que espera, lo que falló y cómo le va', async () => {
    const { elemento } = await pintar();

    const indicadores = Object.fromEntries(
      [...elemento.querySelectorAll('.indicador')].map((i) => [texto(i.querySelector('h2')), [texto(i.querySelector('.valor')), texto(i.querySelector('.detalle'))]]),
    );
    expect(indicadores).toEqual({
      'Corriendo ahora': ['2', '1 trabajador activo'],
      'En cola': ['3', 'Esperan a que un trabajador las tome'],
      Reintentando: ['1', 'Esperan la hora de su siguiente intento'],
      Fallidas: ['1', 'En las últimas 24 horas'],
      Éxito: ['99.5 %', '199 de 200 terminadas'],
      'Duración mediana': ['7 ms', 'El 95 % tarda menos de 56 ms'],
    });
  });

  it('sin ejecuciones terminadas el éxito es un guion y lo dice', async () => {
    const { elemento } = await pintar({ resumen: vi.fn().mockResolvedValue(resumenDelPanel({ exitosas: 0, fallidas: 0, porcentajeDeExito: null, duracionMedianaMs: null, duracionP95Ms: null, trabajadoresVivos: 2 })) });

    const exito = [...elemento.querySelectorAll('.indicador')].find((i) => texto(i.querySelector('h2')) === 'Éxito')!;
    expect(texto(exito.querySelector('.valor'))).toBe('—');
    expect(texto(exito.querySelector('.detalle'))).toBe('Todavía sin ejecuciones terminadas');
    expect(texto(elemento.querySelector('.indicador .detalle'))).toBe('2 trabajadores activos');
  });

  it('cambiar el periodo vuelve a leer con las horas elegidas y marca el botón', async () => {
    const { api, rango, fixture } = await pintar();
    expect(rango('24 horas').getAttribute('aria-pressed')).toBe('true');
    expect(rango('7 días').getAttribute('aria-pressed')).toBe('false');

    rango('7 días').click();
    await estabilizar(fixture);

    expect(api.resumen).toHaveBeenLastCalledWith(168);
    expect(api.serie).toHaveBeenLastCalledWith(168);
    expect(rango('7 días').getAttribute('aria-pressed')).toBe('true');
    expect(rango('24 horas').getAttribute('aria-pressed')).toBe('false');
  });

  it('«Ahora» pone primero lo que corre, luego lo que espera un reintento y al final lo que está en cola', async () => {
    const { seccion } = await pintar();

    const filas = [...seccion('Ahora').querySelectorAll('li')].map((li) => texto(li));
    expect(filas).toHaveLength(3);
    expect(filas[0]).toContain('Corriendo');
    expect(filas[0]).toContain('En curso');
    expect(filas[0]).toContain('empezó hace 10 segundos');
    expect(filas[1]).toContain('Reintentando');
    expect(filas[1]).toContain('siguiente en 0:12');
    expect(filas[2]).toContain('En cola');
    expect(filas[2]).toContain('en cola desde hace 1 minuto');
  });

  it('la cuenta regresiva del reintento avanza con el reloj', async () => {
    const { ahora, seccion, fixture } = await pintar();

    ahora.set(Date.parse('2026-12-02T12:00:05Z'));
    await estabilizar(fixture);

    expect(texto(seccion('Ahora').querySelector('li:nth-child(2) .mono'))).toBe('0:07');
  });

  it('«Lo que viene», «Lo último que falló» y «Trabajadores» cuentan lo suyo, con enlaces a cada cosa', async () => {
    const { seccion } = await pintar();

    const proxima = seccion('Lo que viene').querySelector('li')!;
    expect(texto(proxima)).toContain('Latido del servicio');
    expect(texto(proxima)).toContain('dentro de 28 segundos');
    expect(proxima.querySelector('a')!.getAttribute('href')).toBe('/tareas/t1');

    const fallida = seccion('Lo último que falló').querySelector('li')!;
    expect(texto(fallida)).toContain('Cobro rechazado');
    expect(texto(fallida)).toContain('hace 2 minutos');
    expect(texto(fallida.querySelector('.mensaje'))).toBe('El servicio contestó 422.');
    expect(fallida.querySelector('a')!.getAttribute('href')).toBe('/ejecuciones/f1');

    const trabajador = seccion('Trabajadores').querySelector('li')!;
    expect(texto(trabajador)).toContain('Activo');
    expect(texto(trabajador)).toContain('cronista-trabajador-1');
    expect(texto(trabajador)).toContain('1 de 4 en curso · último latido hace 5 segundos');
  });

  it('un trabajador detenido y uno que dejó de latir se distinguen por su texto, no solo por el color', async () => {
    const { seccion } = await pintar({
      trabajadores: vi.fn().mockResolvedValue([
        trabajadorEnElPanel({ id: 'a', detenidoEn: '2026-12-02T11:00:00Z', vivo: false }),
        trabajadorEnElPanel({ id: 'b', vivo: false }),
      ]),
    });

    const filas = [...seccion('Trabajadores').querySelectorAll('li')].map((li) => texto(li));
    expect(filas[0]).toContain('Detenido');
    expect(filas[1]).toContain('Sin latir');
  });

  it('las secciones vacías lo dicen', async () => {
    const { seccion } = await pintar({
      ejecuciones: vi.fn().mockResolvedValue(pagina([])),
      proximas: vi.fn().mockResolvedValue([]),
      trabajadores: vi.fn().mockResolvedValue([]),
    });

    expect(texto(seccion('Ahora'))).toContain('No hay ejecuciones activas.');
    expect(texto(seccion('Lo que viene'))).toContain('Ninguna tarea tiene una próxima ejecución.');
    expect(texto(seccion('Lo último que falló'))).toContain('Nada ha fallado.');
    expect(texto(seccion('Trabajadores'))).toContain('Ningún trabajador ha latido en las últimas 24 horas.');
  });

  it('avisa cuando no hay ningún trabajador activo: la cola se acumula', async () => {
    const { elemento } = await pintar({ resumen: vi.fn().mockResolvedValue(resumenDelPanel({ trabajadoresVivos: 0 })) });

    expect(texto(elemento.querySelector('.alerta.aviso'))).toContain('No hay ningún trabajador activo.');
  });

  it('con un trabajador activo no hay ese aviso', async () => {
    const { elemento } = await pintar();

    expect(elemento.querySelector('.alerta.aviso')).toBeNull();
  });

  it('si la API falla muestra el error y «Reintentar» vuelve a leer', async () => {
    const resumen = vi
      .fn()
      .mockRejectedValueOnce(new HttpErrorResponse({ status: 503, error: { title: 'El servicio no está disponible', detail: 'Intenta en un momento.' } }))
      .mockResolvedValue(resumenDelPanel());
    const { elemento, fixture } = await pintar({ resumen });
    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('El servicio no está disponible');
    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('Intenta en un momento.');
    expect(elemento.querySelector('.indicadores')).toBeNull();

    [...elemento.querySelectorAll<HTMLButtonElement>('[role="alert"] button')].find((b) => texto(b) === 'Reintentar')!.click();
    await estabilizar(fixture);

    expect(elemento.querySelector('[role="alert"]')).toBeNull();
    expect(elemento.querySelectorAll('.indicador')).toHaveLength(6);
  });

  it('un aviso de cambio en vivo (o la reconexión) vuelve a leer todo', async () => {
    vi.useFakeTimers();
    const { api, fuentes, fixture } = await pintar();
    TestBed.inject(ServicioDeEventos).iniciar();
    const lecturas = api.resumen.mock.calls.length;

    fuentes[0]!.emitir('trabajadores', '{}');
    vi.advanceTimersByTime(400);
    await estabilizar(fixture);

    expect(api.resumen.mock.calls.length).toBe(lecturas + 1);
  });

  it('una lectura lenta que llega después de una más nueva no pisa lo que ya se ve', async () => {
    let soltarLaVieja!: (valor: unknown) => void;
    const resumen = vi
      .fn()
      .mockImplementationOnce(() => new Promise((resolver) => (soltarLaVieja = resolver)))
      .mockResolvedValue(resumenDelPanel({ enCurso: 7 }));
    const { elemento, rango, fixture } = await pintar({ resumen });

    rango('6 horas').click();
    await estabilizar(fixture);
    expect(texto(elemento.querySelector('.indicador .valor'))).toBe('7');

    soltarLaVieja(resumenDelPanel({ enCurso: 1 }));
    await estabilizar(fixture);

    expect(texto(elemento.querySelector('.indicador .valor'))).toBe('7');
  });
});
