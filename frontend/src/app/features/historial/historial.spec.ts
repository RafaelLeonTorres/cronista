import { TestBed } from '@angular/core/testing';

import { ServicioDeEventos } from '../../core/eventos';
import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { ejecucionResumen, pagina, tareaResumen } from '../../testing/datos';
import { Historial } from './historial';

describe('Historial', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function pintar(ejecuciones = [ejecucionResumen()], cambios: Parameters<typeof apiFalsa>[0] = {}) {
    const api = apiFalsa({
      ejecuciones: vi.fn().mockResolvedValue(pagina(ejecuciones)),
      tareas: vi.fn().mockResolvedValue(pagina([tareaResumen(), tareaResumen({ id: 't2', nombre: 'Otra' })])),
      ...cambios,
    });
    const entorno = prepararEntorno(api);
    const fixture = TestBed.createComponent(Historial);
    fixture.detectChanges();
    await estabilizar(fixture);
    const elemento = fixture.nativeElement as HTMLElement;
    const campo = (etiqueta: string) =>
      [...elemento.querySelectorAll('mat-form-field')].find((f) => texto(f.querySelector('mat-label')) === etiqueta)!.querySelector<HTMLInputElement>('input')!;
    return { ...entorno, fixture, elemento, campo, componente: fixture.componentInstance as unknown as { cambiarEstados(e: string[]): void; cambiarTarea(id: string): void } };
  }

  it('pinta una fila por ejecución con su estado, su tarea, su origen, su duración y sus intentos', async () => {
    const { elemento } = await pintar([
      ejecucionResumen(),
      ejecucionResumen({ id: 'e2', estado: 'fallida', origen: 'manual', intentosHechos: 3, fallos: 3, duracionMs: 12_400, mensaje: 'El destino respondió 503.' }),
    ]);

    const filas = [...elemento.querySelectorAll('tbody tr')];
    expect(filas).toHaveLength(2);
    expect(texto(filas[0])).toContain('Exitosa');
    expect(texto(filas[0])).toContain('Latido del servicio');
    expect(texto(filas[0])).toContain('Programada');
    expect(texto(filas[0])).toContain('1 s');
    expect(texto(filas[0])).toContain('1 de 3');
    expect(filas[0]!.querySelector('a.enlace-de-estado')!.getAttribute('href')).toBe('/ejecuciones/e1');
    expect(filas[0]!.querySelector('a.nombre')!.getAttribute('href')).toBe('/tareas/t1');
    expect(texto(filas[1])).toContain('Fallida');
    expect(texto(filas[1])).toContain('A pedido');
    expect(texto(filas[1])).toContain('12.4 s');
    expect(texto(filas[1])).toContain('3 de 3');
    expect(texto(filas[1])).toContain('El destino respondió 503.');
  });

  it('el enlace del estado dice a qué ejecución lleva, también para quien usa lector de pantalla', async () => {
    const { elemento } = await pintar();

    expect(texto(elemento.querySelector('a.enlace-de-estado'))).toContain('ver la ejecución de Latido del servicio');
  });

  it('un mensaje largo lleva el texto completo en el título y se recorta en la lista', async () => {
    const largo = 'x'.repeat(300);
    const { elemento } = await pintar([ejecucionResumen({ estado: 'fallida', mensaje: largo })]);

    const detalle = elemento.querySelector('.recortado')!;
    expect(detalle.getAttribute('title')).toBe(largo);
    expect(texto(detalle)).toBe(largo);
  });

  it('sin ejecuciones lo dice', async () => {
    const { elemento } = await pintar([]);

    expect(texto(elemento.querySelector('.vacio'))).toBe('No hay ejecuciones con esos filtros.');
  });

  it('pide la primera página de 25 sin filtros, y la lista de tareas para el filtro', async () => {
    const { api } = await pintar();

    expect(api.ejecuciones).toHaveBeenCalledWith({ tareaId: undefined, estados: undefined, desde: undefined, hasta: undefined, pagina: 1, tamano: 25 });
    expect(api.tareas).toHaveBeenCalledWith({ tamano: 100 });
  });

  it('las fechas se escriben en la zona del navegador: «desde» es el comienzo del día y «hasta», el comienzo del día siguiente', async () => {
    const { api, campo, fixture } = await pintar();

    campo('Desde').value = '2026-12-01';
    campo('Desde').dispatchEvent(new Event('input'));
    campo('Hasta').value = '2026-12-02';
    campo('Hasta').dispatchEvent(new Event('input'));
    await estabilizar(fixture);

    expect(api.ejecuciones).toHaveBeenLastCalledWith(
      expect.objectContaining({
        desde: new Date(2026, 11, 1, 0, 0, 0).toISOString(),
        hasta: new Date(2026, 11, 3, 0, 0, 0).toISOString(),
        pagina: 1,
      }),
    );
  });

  it('los filtros de estado y de tarea se mandan a la API y regresan a la primera página', async () => {
    const { api, componente, fixture } = await pintar([ejecucionResumen()], { ejecuciones: vi.fn().mockResolvedValue(pagina([ejecucionResumen()], { total: 80 })) });

    componente.cambiarEstados(['fallida', 'esperando_reintento']);
    componente.cambiarTarea('t2');
    await estabilizar(fixture);

    expect(api.ejecuciones).toHaveBeenLastCalledWith(expect.objectContaining({ tareaId: 't2', estados: ['fallida', 'esperando_reintento'], pagina: 1 }));
  });

  it('un cambio de filtro estando en otra página vuelve a la primera', async () => {
    const { api, componente, elemento, fixture } = await pintar([ejecucionResumen()], { ejecuciones: vi.fn().mockResolvedValue(pagina([ejecucionResumen()], { total: 80 })) });

    [...elemento.querySelectorAll<HTMLButtonElement>('nav button')].find((b) => b.textContent!.includes('Siguiente'))!.click();
    await estabilizar(fixture);
    expect(api.ejecuciones).toHaveBeenLastCalledWith(expect.objectContaining({ pagina: 2 }));

    componente.cambiarEstados(['fallida']);
    await estabilizar(fixture);
    expect(api.ejecuciones).toHaveBeenLastCalledWith(expect.objectContaining({ estados: ['fallida'], pagina: 1 }));
  });

  it('solo los avisos de ejecuciones (y la reconexión) vuelven a leer el historial', async () => {
    vi.useFakeTimers();
    const { api, fuentes, fixture } = await pintar();
    TestBed.inject(ServicioDeEventos).iniciar();
    const lecturas = api.ejecuciones.mock.calls.length;

    fuentes[0]!.emitir('tareas', '{}');
    fuentes[0]!.emitir('trabajadores', '{}');
    vi.advanceTimersByTime(500);
    await estabilizar(fixture);
    expect(api.ejecuciones.mock.calls.length).toBe(lecturas);

    fuentes[0]!.emitir('ejecuciones', '{"j":"t1"}');
    vi.advanceTimersByTime(400);
    await estabilizar(fixture);
    expect(api.ejecuciones.mock.calls.length).toBe(lecturas + 1);
  });
});
