import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';

import { ServicioDeEventos } from '../../core/eventos';
import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { pagina, tareaResumen } from '../../testing/datos';
import { ListaDeTareas } from './lista-de-tareas';

describe('ListaDeTareas', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function pintar(tareas = [tareaResumen()], cambios: Parameters<typeof apiFalsa>[0] = {}) {
    const api = apiFalsa({ tareas: vi.fn().mockResolvedValue(pagina(tareas)), ...cambios });
    const entorno = prepararEntorno(api);
    const fixture = TestBed.createComponent(ListaDeTareas);
    fixture.detectChanges();
    await estabilizar(fixture);
    const elemento = fixture.nativeElement as HTMLElement;
    const boton = (etiqueta: string) => [...elemento.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.getAttribute('aria-label')?.startsWith(etiqueta));
    return { ...entorno, fixture, elemento, boton };
  }

  it('pinta una fila por tarea con su nombre, su tipo, su programación y cuándo toca', async () => {
    const { elemento } = await pintar([
      tareaResumen(),
      tareaResumen({ id: 't2', nombre: 'Cobro rechazado', tipo: 'falla', programacionEnPalabras: 'Cada 7 minutos', proximaEjecucion: null, activa: false }),
    ]);

    const filas = [...elemento.querySelectorAll('tbody tr')];
    expect(filas).toHaveLength(2);
    expect(texto(filas[0]!.querySelector('a.nombre'))).toBe('Latido del servicio');
    expect(filas[0]!.querySelector('a.nombre')!.getAttribute('href')).toBe('/tareas/t1');
    expect(texto(filas[0]!.querySelector('.chip'))).toBe('http');
    expect(texto(filas[0])).toContain('Cada minuto (America/Mexico_City)');
    expect(texto(filas[0])).toContain('dentro de 28 segundos');
    expect(texto(filas[1])).toContain('Pausada');
    expect(texto(filas[1])).toContain('En pausa');
  });

  it('muestra cómo le ha ido: la última ejecución y el éxito de los últimos siete días', async () => {
    const { elemento } = await pintar([
      tareaResumen({
        ultima: { id: 'e1', estado: 'exitosa', programadaPara: '2026-12-02T11:59:00Z', terminadaEn: '2026-12-02T11:59:01Z', duracionMs: 1000 },
        exitosas7Dias: 9,
        terminadas7Dias: 10,
      }),
      tareaResumen({ id: 't2', nombre: 'Nueva' }),
    ]);

    const filas = [...elemento.querySelectorAll('tbody tr')];
    expect(texto(filas[0])).toContain('Exitosa');
    expect(texto(filas[0])).toContain('hace 59 segundos');
    expect(texto(filas[0])).toContain('90 %');
    expect(texto(filas[0])).toContain('9 de 10');
    expect(filas[0]!.querySelector('a.enlace-de-estado')!.getAttribute('href')).toBe('/ejecuciones/e1');
    expect(texto(filas[1])).toContain('Todavía ninguna');
  });

  it('sin tareas lo dice y ofrece crear una', async () => {
    const { elemento } = await pintar([]);

    expect(texto(elemento.querySelector('.vacio'))).toContain('No hay tareas con esos filtros.');
    expect(elemento.querySelector('.vacio a')!.getAttribute('href')).toBe('/tareas/nueva');
  });

  it('pide la primera página de 25 sin filtros', async () => {
    const { api } = await pintar();

    expect(api.tareas).toHaveBeenCalledWith({ texto: '', tipo: '', estado: '', pagina: 1, tamano: 25 });
  });

  it('«Ejecutar ahora» pide la ejecución de esa tarea y avisa', async () => {
    const { api, boton, fixture } = await pintar();

    boton('Ejecutar ahora')!.click();
    await estabilizar(fixture);

    expect(api.ejecutarAhora).toHaveBeenCalledWith('t1');
    expect(document.body.textContent).toContain('Se pidió ejecutar «Latido del servicio».');
  });

  it('una tarea activa se pausa y una pausada se reanuda, y la lista se vuelve a leer', async () => {
    const { api, boton, fixture } = await pintar([tareaResumen(), tareaResumen({ id: 't2', nombre: 'Otra', activa: false })]);
    const lecturas = api.tareas.mock.calls.length;

    expect(boton('Pausar «Latido del servicio»')).toBeTruthy();
    expect(boton('Reanudar «Otra»')).toBeTruthy();

    boton('Pausar «Latido del servicio»')!.click();
    await estabilizar(fixture);
    boton('Reanudar «Otra»')!.click();
    await estabilizar(fixture);

    expect(api.pausar).toHaveBeenCalledWith('t1');
    expect(api.reanudar).toHaveBeenCalledWith('t2');
    expect(api.tareas.mock.calls.length).toBeGreaterThan(lecturas);
  });

  it('si la acción falla muestra el error y deja el botón disponible otra vez', async () => {
    const falla = new HttpErrorResponse({ status: 422, error: { title: 'No se puede hacer eso', detail: 'Ya tiene 10 ejecuciones activas.' } });
    const { boton, elemento, fixture } = await pintar([tareaResumen()], { ejecutarAhora: vi.fn().mockRejectedValue(falla) });

    boton('Ejecutar ahora')!.click();
    await estabilizar(fixture);

    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('No se puede hacer eso');
    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('Ya tiene 10 ejecuciones activas.');
    expect(boton('Ejecutar ahora')!.disabled).toBe(false);
  });

  it('si la API falla al leer la lista muestra el aviso', async () => {
    const { elemento } = await pintar([], {
      tareas: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500, error: { title: 'Ocurrió un error al procesar la solicitud' } })),
    });

    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('Ocurrió un error al procesar la solicitud');
  });

  it('el texto de la búsqueda se manda a la API cuando se deja de escribir, y vuelve a la primera página', async () => {
    vi.useFakeTimers();
    const { api, elemento, fixture } = await pintar();
    const buscador = elemento.querySelector<HTMLInputElement>('input[type="search"]')!;

    buscador.value = 'late';
    buscador.dispatchEvent(new Event('input'));
    await estabilizar(fixture);
    vi.advanceTimersByTime(299);
    await estabilizar(fixture);
    expect(api.tareas).not.toHaveBeenCalledWith(expect.objectContaining({ texto: 'late' }));

    vi.advanceTimersByTime(1);
    await estabilizar(fixture);
    expect(api.tareas).toHaveBeenLastCalledWith({ texto: 'late', tipo: '', estado: '', pagina: 1, tamano: 25 });
  });

  it('un aviso de cambio en vivo vuelve a leer la lista, juntando los que llegan casi a la vez', async () => {
    vi.useFakeTimers();
    const { api, fuentes, fixture } = await pintar();
    TestBed.inject(ServicioDeEventos).iniciar();
    const lecturas = api.tareas.mock.calls.length;

    fuentes[0]!.emitir('ejecuciones', '{"j":"t1"}');
    fuentes[0]!.emitir('tareas', '{}');
    vi.advanceTimersByTime(399);
    expect(api.tareas.mock.calls.length).toBe(lecturas);
    vi.advanceTimersByTime(1);
    await estabilizar(fixture);

    expect(api.tareas.mock.calls.length).toBe(lecturas + 1);
  });

  it('la lista se pagina de 25 en 25', async () => {
    const { api, elemento, fixture } = await pintar([tareaResumen()], { tareas: vi.fn().mockResolvedValue(pagina([tareaResumen()], { total: 60 })) });

    expect(texto(elemento.querySelector('.rango'))).toBe('Mostrando 1 a 25 de 60');
    const siguiente = [...elemento.querySelectorAll<HTMLButtonElement>('nav button')].find((b) => b.textContent!.includes('Siguiente'))!;
    siguiente.click();
    await estabilizar(fixture);

    expect(api.tareas).toHaveBeenLastCalledWith(expect.objectContaining({ pagina: 2 }));
  });
});
