import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { ApiCronista } from './api';
import { SolicitudDeTarea } from './modelos';

describe('ApiCronista', () => {
  let api: ApiCronista;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(ApiCronista);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const solicitud: SolicitudDeTarea = {
    nombre: 'Latido',
    tipo: 'espera',
    parametros: { segundos: 1 },
    programacion: { tipo: 'manual' },
    reintentos: { maximoDeIntentos: 1, estrategia: 'fija', esperaInicialSegundos: 5, factor: 2, esperaMaximaSegundos: 300, jitter: 'ninguno' },
    traslape: 'omitir',
    ocurrenciasPerdidas: 'omitir',
    tiempoLimiteSegundos: 60,
  };

  it('la lista de tareas manda solo los filtros que tienen valor, con el texto recortado', async () => {
    const respuesta = api.tareas({ texto: '  latido ', tipo: '', estado: 'activa', pagina: 2, tamano: 25 });

    const peticion = http.expectOne((p) => p.url === '/api/tareas');
    expect(peticion.request.method).toBe('GET');
    expect(peticion.request.params.get('q')).toBe('latido');
    expect(peticion.request.params.has('tipo')).toBe(false);
    expect(peticion.request.params.get('estado')).toBe('activa');
    expect(peticion.request.params.get('pagina')).toBe('2');
    expect(peticion.request.params.get('tamano')).toBe('25');
    peticion.flush({ total: 0, numeroDePagina: 2, tamano: 25, elementos: [] });

    expect((await respuesta).total).toBe(0);
  });

  it('sin filtros no manda parámetros', async () => {
    const respuesta = api.tareas();

    const peticion = http.expectOne('/api/tareas');
    expect(peticion.request.params.keys()).toEqual([]);
    peticion.flush({ total: 0, numeroDePagina: 1, tamano: 25, elementos: [] });
    await respuesta;
  });

  it('las ejecuciones juntan los estados con comas y mandan el rango de fechas', async () => {
    const respuesta = api.ejecuciones({
      tareaId: 'abc',
      estados: ['fallida', 'esperando_reintento'],
      desde: '2026-12-01T06:00:00.000Z',
      hasta: '2026-12-02T06:00:00.000Z',
    });

    const peticion = http.expectOne((p) => p.url === '/api/ejecuciones');
    expect(peticion.request.params.get('tareaId')).toBe('abc');
    expect(peticion.request.params.get('estado')).toBe('fallida,esperando_reintento');
    expect(peticion.request.params.get('desde')).toBe('2026-12-01T06:00:00.000Z');
    expect(peticion.request.params.get('hasta')).toBe('2026-12-02T06:00:00.000Z');
    peticion.flush({ total: 0, numeroDePagina: 1, tamano: 25, elementos: [] });
    await respuesta;
  });

  it('crea con POST, reemplaza con PUT y borra con DELETE', async () => {
    const creada = api.crearTarea(solicitud);
    const post = http.expectOne('/api/tareas');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(solicitud);
    post.flush({ id: 't1' });
    await creada;

    const reemplazada = api.reemplazarTarea('t1', { ...solicitud, version: 3 });
    const put = http.expectOne('/api/tareas/t1');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body.version).toBe(3);
    put.flush({ id: 't1' });
    await reemplazada;

    const borrada = api.borrarTarea('t1');
    const borrar = http.expectOne('/api/tareas/t1');
    expect(borrar.request.method).toBe('DELETE');
    borrar.flush(null);
    await borrada;
  });

  it.each([
    ['pausar', '/api/tareas/t1/pausar'],
    ['reanudar', '/api/tareas/t1/reanudar'],
    ['ejecutarAhora', '/api/tareas/t1/ejecutar'],
  ] as const)('%s hace un POST sin cuerpo a %s', async (metodo, url) => {
    const respuesta = api[metodo]('t1');

    const peticion = http.expectOne(url);
    expect(peticion.request.method).toBe('POST');
    expect(peticion.request.body).toBeNull();
    peticion.flush({});
    await respuesta;
  });

  it.each([
    ['reintentar', '/api/ejecuciones/e1/reintentar'],
    ['adelantar', '/api/ejecuciones/e1/adelantar'],
    ['cancelar', '/api/ejecuciones/e1/cancelar'],
  ] as const)('%s una ejecución es un POST a %s', async (metodo, url) => {
    const respuesta = api[metodo]('e1');

    const peticion = http.expectOne(url);
    expect(peticion.request.method).toBe('POST');
    peticion.flush(null);
    await respuesta;
  });

  it('las vistas previas mandan la programación y la política tal cual', async () => {
    const programacion = api.vistaPreviaDeProgramacion({ tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: 'UTC' }, 3);
    const a = http.expectOne('/api/programaciones/vista-previa');
    expect(a.request.body).toEqual({ programacion: { tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: 'UTC' }, cantidad: 3 });
    a.flush({ valida: true, errores: [], proximas: [] });
    await programacion;

    const reintentos = api.vistaPreviaDeReintentos(solicitud.reintentos);
    const b = http.expectOne('/api/reintentos/vista-previa');
    expect(b.request.body).toEqual({ reintentos: solicitud.reintentos });
    b.flush({ valida: true, errores: [], esperas: [] });
    await reintentos;
  });

  it('el panel pide el resumen y la serie del periodo, los trabajadores y lo que viene', async () => {
    const resumen = api.resumen(24);
    http.expectOne((p) => p.url === '/api/panel/resumen' && p.params.get('horas') === '24').flush({});
    await resumen;

    const serie = api.serie(168);
    http.expectOne((p) => p.url === '/api/panel/serie' && p.params.get('horas') === '168').flush({});
    await serie;

    const trabajadores = api.trabajadores();
    http.expectOne('/api/panel/trabajadores').flush([]);
    await trabajadores;

    const proximas = api.proximas(5);
    http.expectOne((p) => p.url === '/api/panel/proximas' && p.params.get('cantidad') === '5').flush([]);
    await proximas;
  });
});
