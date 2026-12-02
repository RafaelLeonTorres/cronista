import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';

import { ServicioDeEventos } from '../../core/eventos';
import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { detalleDeEjecucion } from '../../testing/datos';
import { Ejecucion } from './ejecucion';

describe('Ejecucion', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function pintar(detalle = detalleDeEjecucion(), cambios: Parameters<typeof apiFalsa>[0] = {}) {
    const api = apiFalsa({ ejecucion: vi.fn().mockResolvedValue(detalle), ...cambios });
    const entorno = prepararEntorno(api);
    const fixture = TestBed.createComponent(Ejecucion);
    fixture.componentRef.setInput('id', 'e1');
    fixture.detectChanges();
    await estabilizar(fixture);
    const elemento = fixture.nativeElement as HTMLElement;
    const boton = (etiqueta: string) => [...elemento.querySelectorAll<HTMLButtonElement>('button')].find((b) => texto(b) === etiqueta);
    return { ...entorno, fixture, elemento, boton };
  }

  const intentoFallido = {
    numero: 1,
    iniciadoEn: '2026-12-02T12:00:01Z',
    terminadoEn: '2026-12-02T12:00:02Z',
    estado: 'fallido' as const,
    trabajadorId: 'w1',
    error: 'El destino respondió 503.',
    salida: '12:00:02.000Z Respuesta 503',
    duracionMs: 1000,
  };

  it('titula la página con la tarea y muestra cómo terminó', async () => {
    const { api, elemento } = await pintar();

    expect(api.ejecucion).toHaveBeenCalledWith('e1');
    expect(texto(elemento.querySelector('h1'))).toBe('Ejecución de «Latido del servicio»');
    expect(texto(elemento.querySelector('.estado-y-fecha'))).toContain('Exitosa');
    expect(elemento.querySelector('nav a')!.getAttribute('href')).toBe('/tareas/t1');
  });

  it('resume el origen, los tiempos, la duración y los intentos', async () => {
    const { elemento } = await pintar(detalleDeEjecucion({}, { origen: 'manual', intentosHechos: 2, fallos: 1, trabajadorId: 'w1', mensaje: 'Respuesta 200 OK' }));
    const datos = Object.fromEntries([...elemento.querySelectorAll('#h-resumen ~ dl > div')].map((d) => [texto(d.querySelector('dt')), texto(d.querySelector('dd'))]));

    expect(datos['Origen']).toBe('A pedido');
    expect(datos['Duración']).toBe('1 s');
    expect(datos['Intentos']).toBe('2 de 3 (1 fallo)');
    expect(datos['Trabajador']).toBe('w1');
    expect(datos['Resultado']).toBe('Respuesta 200 OK');
  });

  it('cuenta los reintentos y el tiempo límite de la tarea', async () => {
    const { elemento } = await pintar();

    expect(texto(elemento.querySelector('#h-politica')!.parentElement)).toContain('Hasta 3 intentos. Espera 5 s');
    expect(texto(elemento.querySelector('#h-politica')!.parentElement)).toContain('Tiempo límite de cada intento: 1 min.');
  });

  it('cada intento lleva su estado, su hora, su error y su salida', async () => {
    const { elemento } = await pintar(detalleDeEjecucion({ intentos: [intentoFallido] }, { estado: 'fallida' }));

    const intento = elemento.querySelector('li.intento')!;
    expect(texto(intento.querySelector('h3'))).toBe('Intento 1');
    expect(texto(intento)).toContain('Fallido');
    expect(texto(intento.querySelector('.alerta.error'))).toBe('El destino respondió 503.');
    expect(texto(intento.querySelector('pre.salida'))).toBe('12:00:02.000Z Respuesta 503');
    expect(intento.querySelector('pre.salida')!.getAttribute('aria-label')).toBe('Salida del intento 1');
  });

  it('entre un intento y el siguiente dice cuánto se esperó', async () => {
    const segundo = { ...intentoFallido, numero: 2, iniciadoEn: '2026-12-02T12:00:05Z', terminadoEn: '2026-12-02T12:00:06Z', estado: 'exitoso' as const, error: null };
    const { elemento } = await pintar(detalleDeEjecucion({ intentos: [intentoFallido, segundo] }, { intentosHechos: 2 }));

    expect(texto(elemento.querySelector('li.espera'))).toBe('Esperó 3 s para reintentar');
    expect(elemento.querySelectorAll('li.intento')).toHaveLength(2);
  });

  it('un intento que sigue en curso no tiene hora de fin ni salida', async () => {
    const { elemento } = await pintar(
      detalleDeEjecucion({ intentos: [{ ...intentoFallido, estado: 'en_curso', terminadoEn: null, duracionMs: null, error: null, salida: '' }], puedeCancelar: true }, { estado: 'en_curso', terminadaEn: null }),
    );

    expect(texto(elemento.querySelector('li.intento .tiempos'))).toContain('en curso');
    expect(elemento.querySelector('li.intento pre.salida')).toBeNull();
    expect(texto(elemento.querySelector('li.intento'))).not.toContain('Sin salida.');
  });

  it('sin intentos explica por qué: nadie la tomó, o se omitió a propósito', async () => {
    const pendiente = await pintar(detalleDeEjecucion({ intentos: [] }, { estado: 'pendiente', iniciadaEn: null, terminadaEn: null, duracionMs: null }));
    expect(texto(pendiente.elemento.querySelector('#h-intentos')!.parentElement)).toContain('ningún trabajador la ha tomado.');

    TestBed.resetTestingModule();
    const omitida = await pintar(detalleDeEjecucion({ intentos: [] }, { estado: 'omitida' }));
    expect(texto(omitida.elemento.querySelector('#h-intentos')!.parentElement)).toContain('esta ejecución se omitió a propósito.');
  });

  describe('esperando un reintento', () => {
    const esperando = () =>
      detalleDeEjecucion(
        { intentos: [intentoFallido], siguienteIntentoEn: '2026-12-02T12:00:12Z', puedeAdelantar: true, puedeCancelar: true },
        { estado: 'esperando_reintento', intentosHechos: 1, fallos: 1, terminadaEn: null, duracionMs: null },
      );

    it('cuenta hacia atrás hasta el siguiente intento, con el reloj de la pantalla', async () => {
      const { ahora, elemento, fixture } = await pintar(esperando());

      expect(texto(elemento.querySelector('.alerta.aviso'))).toContain('El intento 2 de 3 empieza en 0:12');

      ahora.set(Date.parse('2026-12-02T12:00:05Z'));
      await estabilizar(fixture);
      expect(texto(elemento.querySelector('.cuenta'))).toBe('0:07');
    });

    it('«Reintentar ya» adelanta el siguiente intento', async () => {
      const { api, boton, fixture } = await pintar(esperando());

      boton('Reintentar ya')!.click();
      await estabilizar(fixture);

      expect(api.adelantar).toHaveBeenCalledWith('e1');
      expect(api.ejecucion.mock.calls.length).toBeGreaterThan(1);
    });
  });

  it('una ejecución fallida se puede reintentar', async () => {
    const { api, boton, fixture } = await pintar(detalleDeEjecucion({ intentos: [intentoFallido], puedeReintentar: true }, { estado: 'fallida' }));

    boton('Reintentar')!.click();
    await estabilizar(fixture);

    expect(api.reintentar).toHaveBeenCalledWith('e1');
    expect(document.body.textContent).toContain('Se volvió a poner en cola.');
  });

  it('sin permiso para reintentar, adelantar o cancelar no hay botones', async () => {
    const { boton } = await pintar();

    expect(boton('Reintentar')).toBeUndefined();
    expect(boton('Reintentar ya')).toBeUndefined();
    expect(boton('Cancelar')).toBeUndefined();
  });

  describe('cancelar', () => {
    const cancelable = () => detalleDeEjecucion({ puedeCancelar: true }, { estado: 'en_curso', terminadaEn: null });

    it('pide confirmación, con el foco en el botón que la deja como está', async () => {
      const { api, boton, elemento, fixture } = await pintar(cancelable());

      boton('Cancelar')!.click();
      await estabilizar(fixture);

      expect(texto(elemento.querySelector('[role="alertdialog"]'))).toContain('¿Cancelar esta ejecución?');
      expect(document.activeElement!.textContent!.trim()).toBe('No, dejarla');
      expect(api.cancelar).not.toHaveBeenCalled();
    });

    it('«No, dejarla» cierra la confirmación sin cancelar', async () => {
      const { api, boton, elemento, fixture } = await pintar(cancelable());
      boton('Cancelar')!.click();
      await estabilizar(fixture);

      boton('No, dejarla')!.click();
      await estabilizar(fixture);

      expect(elemento.querySelector('[role="alertdialog"]')).toBeNull();
      expect(api.cancelar).not.toHaveBeenCalled();
    });

    it('«Sí, cancelar» cancela y vuelve a leer la ejecución', async () => {
      const { api, boton, elemento, fixture } = await pintar(cancelable());
      boton('Cancelar')!.click();
      await estabilizar(fixture);

      boton('Sí, cancelar')!.click();
      await estabilizar(fixture);

      expect(api.cancelar).toHaveBeenCalledWith('e1');
      expect(elemento.querySelector('[role="alertdialog"]')).toBeNull();
      expect(api.ejecucion.mock.calls.length).toBeGreaterThan(1);
    });

    it('con la cancelación ya pedida avisa que el trabajador la corta en cuanto pueda', async () => {
      const { elemento } = await pintar(detalleDeEjecucion({ cancelacionSolicitada: true, puedeCancelar: true }, { estado: 'en_curso', terminadaEn: null }));

      expect(texto(elemento.querySelector('.alerta.info'))).toContain('Ya se pidió cancelarla');
    });
  });

  it('si la acción falla muestra el error de la API', async () => {
    const rechazo = new HttpErrorResponse({ status: 422, error: { title: 'No se puede hacer eso', detail: 'La ejecución ya terminó.' } });
    const { boton, elemento, fixture } = await pintar(detalleDeEjecucion({ puedeReintentar: true }, { estado: 'fallida' }), { reintentar: vi.fn().mockRejectedValue(rechazo) });

    boton('Reintentar')!.click();
    await estabilizar(fixture);

    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('La ejecución ya terminó.');
  });

  it('si la ejecución ya no existe lo dice', async () => {
    const { elemento } = await pintar(undefined, { ejecucion: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })) });

    expect(texto(elemento)).toContain('No existe esa ejecución.');
    expect(elemento.querySelector('h1')).toBeNull();
  });

  it('se actualiza cuando llega un aviso de la misma tarea y no con el de otra', async () => {
    vi.useFakeTimers();
    const { api, fuentes, fixture } = await pintar();
    TestBed.inject(ServicioDeEventos).iniciar();
    const lecturas = api.ejecucion.mock.calls.length;

    fuentes[0]!.emitir('ejecuciones', '{"j":"otra-tarea"}');
    vi.advanceTimersByTime(500);
    await estabilizar(fixture);
    expect(api.ejecucion.mock.calls.length).toBe(lecturas);

    fuentes[0]!.emitir('ejecuciones', '{"j":"t1"}');
    vi.advanceTimersByTime(400);
    await estabilizar(fixture);
    expect(api.ejecucion.mock.calls.length).toBe(lecturas + 1);
  });
});
