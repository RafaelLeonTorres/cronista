import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { form } from '@angular/forms/signals';

import { DescripcionDeTipo, Tarea } from '../../core/modelos';
import {
  TareaEnFormulario,
  aSolicitud,
  crearEsquema,
  desdeTarea,
  encabezadosATexto,
  erroresLocalesDeParametros,
  formularioVacio,
  parametrosAFormulario,
  parametrosDeEjemplo,
  parametrosDelFormulario,
  parametrosVacios,
  programacionAFormulario,
  programacionDelFormulario,
  programacionParaVistaPrevia,
  reintentosDelFormulario,
  segundosDelIntervalo,
  textoAEncabezados,
} from './formulario-modelo';

const TIPO_HTTP: DescripcionDeTipo = {
  tipo: 'http',
  nombre: 'Solicitud HTTP',
  resumen: 'Hace una solicitud HTTP.',
  campos: [
    { nombre: 'metodo', etiqueta: 'Método', tipo: 'seleccion', obligatorio: false, opciones: ['GET', 'POST'] },
    { nombre: 'url', etiqueta: 'URL', tipo: 'texto', obligatorio: true },
    { nombre: 'encabezados', etiqueta: 'Encabezados', tipo: 'encabezados', obligatorio: false },
    { nombre: 'cuerpo', etiqueta: 'Cuerpo', tipo: 'texto_largo', obligatorio: false, maximo: 20 },
    { nombre: 'reintentos', etiqueta: 'Veces', tipo: 'entero', obligatorio: false, minimo: 1, maximo: 5 },
  ],
  parametrosDeEjemplo: { metodo: 'GET', url: 'https://example.com/salud', encabezados: { 'X-Tarea': 'uno' }, reintentos: 3 },
};

const TAREA: Tarea = {
  id: 't1',
  nombre: 'Latido',
  descripcion: 'Pregunta si responde',
  tipo: 'http',
  parametros: { metodo: 'POST', url: 'https://example.com/a', encabezados: { 'X-Tarea': 'uno', Authorization: 'Bearer {{secreto:TOKEN}}' }, cuerpo: '{"a":1}' },
  programacion: { tipo: 'cron', expresion: '0 9 * * 1-5', zonaHoraria: 'America/Mexico_City' },
  programacionEnPalabras: 'De lunes a viernes a las 9:00',
  reintentos: { maximoDeIntentos: 4, estrategia: 'lineal', esperaInicialSegundos: 10, factor: 2, esperaMaximaSegundos: 120, jitter: 'parcial' },
  traslape: 'permitir',
  ocurrenciasPerdidas: 'omitir',
  tiempoLimiteSegundos: 30,
  activa: false,
  esDelSistema: false,
  creadaEn: '2026-12-02T12:00:00Z',
  actualizadaEn: '2026-12-02T12:00:00Z',
  version: 7,
};

describe('formulario de tarea: parámetros', () => {
  it('parametrosVacios deja un texto vacío por cada campo del tipo, y nada sin tipo', () => {
    expect(parametrosVacios(TIPO_HTTP)).toEqual({ metodo: '', url: '', encabezados: '', cuerpo: '', reintentos: '' });
    expect(parametrosVacios(undefined)).toEqual({});
  });

  it('los encabezados se escriben uno por renglón y se leen de vuelta', () => {
    const texto = encabezadosATexto({ 'X-Tarea': 'uno', Authorization: 'Bearer {{secreto:TOKEN}}' });

    expect(texto).toBe('X-Tarea: uno\nAuthorization: Bearer {{secreto:TOKEN}}');
    expect(textoAEncabezados(texto)).toEqual({ 'X-Tarea': 'uno', Authorization: 'Bearer {{secreto:TOKEN}}' });
  });

  it('al leer encabezados se ignoran los renglones vacíos y un renglón sin dos puntos queda con valor vacío', () => {
    expect(textoAEncabezados('\n  A:  1  \r\n\nB\n')).toEqual({ A: '1', B: '' });
    expect(encabezadosATexto(null)).toBe('');
  });

  it('parametrosAFormulario pasa a texto los números y los encabezados, y deja vacío lo que falta', () => {
    expect(parametrosAFormulario({ url: 'https://a', reintentos: 3, encabezados: { A: '1' }, extra: 'se ignora' }, TIPO_HTTP)).toEqual({
      metodo: '',
      url: 'https://a',
      encabezados: 'A: 1',
      cuerpo: '',
      reintentos: '3',
    });
  });

  it('parametrosDeEjemplo es el ejemplo del tipo como lo edita el formulario', () => {
    expect(parametrosDeEjemplo(TIPO_HTTP)).toEqual({
      metodo: 'GET',
      url: 'https://example.com/salud',
      encabezados: 'X-Tarea: uno',
      cuerpo: '',
      reintentos: '3',
    });
  });

  it('parametrosDelFormulario omite lo vacío, manda el entero como número y los encabezados como objeto', () => {
    const resultado = parametrosDelFormulario(
      { metodo: 'POST', url: '  https://a  ', encabezados: 'A: 1\nB: 2', cuerpo: '  {"a":1}\n', reintentos: ' 4 ' },
      TIPO_HTTP,
    );

    expect(resultado).toEqual({ metodo: 'POST', url: 'https://a', encabezados: { A: '1', B: '2' }, cuerpo: '  {"a":1}\n', reintentos: 4 });
    expect(parametrosDelFormulario({ metodo: '', url: 'https://a', encabezados: '  ', cuerpo: '', reintentos: '' }, TIPO_HTTP)).toEqual({ url: 'https://a' });
  });

  it('un entero mal escrito se manda como texto para que la API lo rechace con su mensaje', () => {
    expect(parametrosDelFormulario({ url: 'https://a', reintentos: 'tres' }, TIPO_HTTP)['reintentos']).toBe('tres');
  });

  describe('erroresLocalesDeParametros', () => {
    const errores = (valores: Record<string, string>) => erroresLocalesDeParametros({ ...parametrosVacios(TIPO_HTTP), ...valores }, TIPO_HTTP);

    it('lo obligatorio que falta', () => {
      expect(errores({})).toEqual([{ campo: 'url', mensaje: 'Este dato es obligatorio.' }]);
    });

    it('un entero que no es entero, o que se sale del rango', () => {
      expect(errores({ url: 'https://a', reintentos: '2.5' })).toEqual([{ campo: 'reintentos', mensaje: 'Escribe un número entero.' }]);
      expect(errores({ url: 'https://a', reintentos: '9' })).toEqual([{ campo: 'reintentos', mensaje: 'Va de 1 a 5.' }]);
      expect(errores({ url: 'https://a', reintentos: '0' })).toEqual([{ campo: 'reintentos', mensaje: 'Va de 1 a 5.' }]);
      expect(errores({ url: 'https://a', reintentos: '5' })).toEqual([]);
    });

    it('una opción que no existe y un texto que se pasa del máximo', () => {
      expect(errores({ url: 'https://a', metodo: 'TRACE' })).toEqual([{ campo: 'metodo', mensaje: 'Elige una de las opciones.' }]);
      expect(errores({ url: 'https://a', cuerpo: 'x'.repeat(21) })).toEqual([{ campo: 'cuerpo', mensaje: 'Admite hasta 20 caracteres.' }]);
    });

    it('un solo tope se dice con «o más» o «o menos»', () => {
      const tipo: DescripcionDeTipo = {
        ...TIPO_HTTP,
        campos: [
          { nombre: 'a', etiqueta: 'A', tipo: 'entero', obligatorio: false, minimo: 1 },
          { nombre: 'b', etiqueta: 'B', tipo: 'entero', obligatorio: false, maximo: 9 },
        ],
      };

      expect(erroresLocalesDeParametros({ a: '0', b: '10' }, tipo).map((e) => e.mensaje)).toEqual(['Debe ser 1 o más.', 'Debe ser 9 o menos.']);
    });

    it('sin tipo no hay nada que comprobar', () => {
      expect(erroresLocalesDeParametros({ x: '' }, undefined)).toEqual([]);
    });
  });
});

describe('formulario de tarea: programación', () => {
  const base = formularioVacio('America/Mexico_City').programacion;

  it('el intervalo se cuenta en la unidad elegida', () => {
    expect(segundosDelIntervalo(5, 'minutos')).toBe(300);
    expect(segundosDelIntervalo(1.5, 'horas')).toBe(5400);
    expect(segundosDelIntervalo(2, 'dias')).toBe(172_800);
    expect(segundosDelIntervalo(null, 'segundos')).toBe(0);
  });

  it('cada tipo de programación se manda con sus campos', () => {
    expect(programacionDelFormulario({ ...base, tipo: 'cron', expresion: ' 0 9 * * * ', zonaHoraria: ' UTC ' })).toEqual({
      tipo: 'cron',
      expresion: '0 9 * * *',
      zonaHoraria: 'UTC',
    });
    expect(programacionDelFormulario({ ...base, tipo: 'intervalo', cantidad: 2, unidad: 'horas', ancla: '' })).toEqual({
      tipo: 'intervalo',
      segundos: 7200,
      ancla: null,
    });
    expect(programacionDelFormulario({ ...base, tipo: 'una_vez', en: '2026-12-25T09:00' })).toEqual({
      tipo: 'una_vez',
      en: new Date(2026, 11, 25, 9, 0).toISOString(),
    });
    expect(programacionDelFormulario({ ...base, tipo: 'manual' })).toEqual({ tipo: 'manual' });
  });

  it('el ancla del intervalo se manda como instante', () => {
    const programacion = programacionDelFormulario({ ...base, tipo: 'intervalo', cantidad: 5, unidad: 'minutos', ancla: '2026-12-02T09:30' });

    expect(programacion).toEqual({ tipo: 'intervalo', segundos: 300, ancla: new Date(2026, 11, 2, 9, 30).toISOString() });
  });

  it('al abrir una tarea el intervalo se escribe en la unidad más grande que lo deja exacto', () => {
    const cantidad = (segundos: number) => {
      const formulario = programacionAFormulario({ tipo: 'intervalo', segundos }, base);
      return `${formulario.cantidad} ${formulario.unidad}`;
    };

    expect(cantidad(172_800)).toBe('2 dias');
    expect(cantidad(7200)).toBe('2 horas');
    expect(cantidad(300)).toBe('5 minutos');
    expect(cantidad(90)).toBe('90 segundos');
    expect(cantidad(45)).toBe('45 segundos');
  });

  it('programacionAFormulario conserva los campos de los otros tipos', () => {
    const cron = programacionAFormulario({ tipo: 'cron', expresion: '0 9 * * *', zonaHoraria: 'UTC' }, base);
    const unaVez = programacionAFormulario({ tipo: 'una_vez', en: new Date(2026, 11, 25, 9, 0).toISOString() }, base);

    expect(cron).toMatchObject({ tipo: 'cron', expresion: '0 9 * * *', zonaHoraria: 'UTC', cantidad: 5, unidad: 'minutos' });
    expect(unaVez).toMatchObject({ tipo: 'una_vez', en: '2026-12-25T09:00' });
    expect(programacionAFormulario({ tipo: 'manual' }, base).tipo).toBe('manual');
  });

  it('la vista previa espera a tener datos y no existe para «solo a pedido»', () => {
    expect(programacionParaVistaPrevia({ ...base, tipo: 'manual' })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'cron', expresion: '  ' })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'cron', zonaHoraria: '' })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'intervalo', cantidad: null })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'intervalo', cantidad: 0 })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'una_vez', en: '' })).toBeUndefined();
    expect(programacionParaVistaPrevia({ ...base, tipo: 'cron' })).toEqual({ tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: 'America/Mexico_City' });
  });
});

describe('formulario de tarea: reintentos', () => {
  const base = formularioVacio().reintentos;

  it('manda la política tal cual cuando todos los campos se ven', () => {
    expect(reintentosDelFormulario(base)).toEqual({
      maximoDeIntentos: 3,
      estrategia: 'exponencial',
      esperaInicialSegundos: 5,
      factor: 2,
      esperaMaximaSegundos: 300,
      jitter: 'completo',
    });
  });

  it('con espera fija la espera máxima no puede quedar por debajo de la inicial', () => {
    const politica = reintentosDelFormulario({ ...base, estrategia: 'fija', esperaInicialSegundos: 600, esperaMaximaSegundos: 300 });

    expect(politica.esperaMaximaSegundos).toBe(600);
  });

  it('un factor escondido que quedó fuera de rango se corrige: no debe fallar por algo que no se ve', () => {
    expect(reintentosDelFormulario({ ...base, estrategia: 'lineal', factor: 50 }).factor).toBe(10);
    expect(reintentosDelFormulario({ ...base, estrategia: 'fija', factor: null }).factor).toBe(2);
    expect(reintentosDelFormulario({ ...base, estrategia: 'exponencial', factor: 50 }).factor).toBe(50);
  });

  it('con un solo intento los campos escondidos se dejan en valores válidos', () => {
    const politica = reintentosDelFormulario({ ...base, maximoDeIntentos: 1, esperaInicialSegundos: null, esperaMaximaSegundos: 0, factor: 99 });

    expect(politica).toMatchObject({ maximoDeIntentos: 1, esperaInicialSegundos: 5, esperaMaximaSegundos: 5, factor: 10 });
  });

  it('un intento que falta se manda como cero para que la API (y el formulario) lo rechacen', () => {
    expect(reintentosDelFormulario({ ...base, maximoDeIntentos: null }).maximoDeIntentos).toBe(0);
  });
});

describe('formulario de tarea: de la tarea al formulario y a la solicitud', () => {
  it('abrir una tarea y guardarla sin cambios manda lo mismo que tenía', () => {
    const formulario = desdeTarea(TAREA, [TIPO_HTTP]);
    const solicitud = aSolicitud(formulario, TIPO_HTTP, TAREA.version);

    expect(solicitud).toEqual({
      nombre: 'Latido',
      descripcion: 'Pregunta si responde',
      tipo: 'http',
      parametros: TAREA.parametros,
      programacion: TAREA.programacion,
      reintentos: TAREA.reintentos,
      traslape: 'permitir',
      ocurrenciasPerdidas: 'omitir',
      tiempoLimiteSegundos: 30,
      activa: undefined,
      version: 7,
    });
  });

  it('al crear va «activa» y sin versión; al editar, la versión y no «activa»', () => {
    const formulario = { ...formularioVacio(), nombre: '  Nueva  ', descripcion: '   ', tipo: 'http', activa: false };

    expect(aSolicitud(formulario, TIPO_HTTP)).toMatchObject({ nombre: 'Nueva', descripcion: null, activa: false, version: undefined });
    expect(aSolicitud(formulario, TIPO_HTTP, 2)).toMatchObject({ activa: undefined, version: 2 });
  });

  it('una tarea de un tipo que el catálogo ya no tiene se abre sin parámetros', () => {
    expect(desdeTarea({ ...TAREA, tipo: 'viejo' }, [TIPO_HTTP]).parametros).toEqual({});
  });
});

describe('formulario de tarea: validación', () => {
  function validar(cambios: (formulario: TareaEnFormulario) => TareaEnFormulario = (f) => f, tipo: DescripcionDeTipo | undefined = TIPO_HTTP) {
    const modelo = signal(cambios({ ...formularioVacio(), nombre: 'Latido', tipo: 'http', parametros: { ...parametrosVacios(TIPO_HTTP), url: 'https://example.com' } }));
    const formulario = TestBed.runInInjectionContext(() => form(modelo, crearEsquema(() => tipo)));
    const mensajes = () => formulario().errorSummary().map((error) => error.message);
    return { modelo, formulario, mensajes };
  }

  it('un formulario completo es válido', () => {
    const { formulario } = validar();

    expect(formulario().valid()).toBe(true);
  });

  it('el nombre es obligatorio y va de 3 a 100 caracteres', () => {
    expect(validar((f) => ({ ...f, nombre: '' })).mensajes()).toEqual(['Escribe el nombre de la tarea.']);
    expect(validar((f) => ({ ...f, nombre: 'ab' })).mensajes()).toEqual(['El nombre debe tener de 3 a 100 caracteres.']);
    expect(validar((f) => ({ ...f, nombre: 'x'.repeat(101) })).mensajes()).toEqual(['El nombre debe tener de 3 a 100 caracteres.']);
  });

  it('la descripción admite hasta 500 caracteres', () => {
    expect(validar((f) => ({ ...f, descripcion: 'x'.repeat(501) })).mensajes()).toEqual(['La descripción admite hasta 500 caracteres.']);
  });

  it('con cron hace falta la expresión y la zona; con otro tipo ya no', () => {
    expect(validar((f) => ({ ...f, programacion: { ...f.programacion, expresion: '', zonaHoraria: '' } })).mensajes()).toEqual([
      'Escribe la expresión cron.',
      'Escribe la zona horaria, como America/Mexico_City.',
    ]);
    expect(validar((f) => ({ ...f, programacion: { ...f.programacion, tipo: 'manual', expresion: '', zonaHoraria: '' } })).formulario().valid()).toBe(true);
  });

  it('el intervalo va de 10 segundos a un año, contando la unidad', () => {
    const conIntervalo = (cantidad: number | null, unidad: 'segundos' | 'minutos' | 'dias') => (f: TareaEnFormulario) => ({
      ...f,
      programacion: { ...f.programacion, tipo: 'intervalo' as const, cantidad, unidad },
    });

    expect(validar(conIntervalo(5, 'segundos')).mensajes()).toEqual(['El intervalo más corto es de 10 segundos.']);
    expect(validar(conIntervalo(10, 'segundos')).formulario().valid()).toBe(true);
    expect(validar(conIntervalo(0.1, 'minutos')).mensajes()).toEqual(['El intervalo más corto es de 10 segundos.']);
    expect(validar(conIntervalo(400, 'dias')).mensajes()).toEqual(['El intervalo más largo es de un año.']);
    expect(validar(conIntervalo(null, 'minutos')).mensajes()).toEqual(['Escribe cada cuánto se repite.']);
  });

  it('«una sola vez» pide la fecha', () => {
    expect(validar((f) => ({ ...f, programacion: { ...f.programacion, tipo: 'una_vez', en: '' } })).mensajes()).toEqual(['Elige la fecha y la hora.']);
  });

  it('los intentos van de 1 a 10 y la espera máxima no puede ser menor que la inicial', () => {
    const conReintentos = (cambios: Partial<TareaEnFormulario['reintentos']>) => (f: TareaEnFormulario) => ({ ...f, reintentos: { ...f.reintentos, ...cambios } });

    expect(validar(conReintentos({ maximoDeIntentos: 11 })).mensajes()).toEqual(['Los intentos van de 1 (sin reintentos) a 10.']);
    expect(validar(conReintentos({ maximoDeIntentos: 0 })).mensajes()).toEqual(['Los intentos van de 1 (sin reintentos) a 10.']);
    expect(validar(conReintentos({ esperaInicialSegundos: 60, esperaMaximaSegundos: 30 })).mensajes()).toEqual(['La espera máxima no puede ser menor que la inicial.']);
    expect(validar(conReintentos({ factor: 11 })).mensajes()).toEqual(['El factor va de 1.1 a 10.']);
  });

  it('con un solo intento, o con otra estrategia, los campos que no se ven no se validan', () => {
    const conReintentos = (cambios: Partial<TareaEnFormulario['reintentos']>) => (f: TareaEnFormulario) => ({ ...f, reintentos: { ...f.reintentos, ...cambios } });

    expect(validar(conReintentos({ maximoDeIntentos: 1, esperaInicialSegundos: null, esperaMaximaSegundos: null, factor: null })).formulario().valid()).toBe(true);
    expect(validar(conReintentos({ estrategia: 'lineal', factor: null })).formulario().valid()).toBe(true);
    expect(validar(conReintentos({ estrategia: 'fija', esperaMaximaSegundos: null })).formulario().valid()).toBe(true);
  });

  it('el tiempo límite va de 1 segundo a una hora', () => {
    expect(validar((f) => ({ ...f, tiempoLimiteSegundos: 0 })).mensajes()).toEqual(['El tiempo límite va de 1 segundo a una hora (3,600 segundos).']);
    expect(validar((f) => ({ ...f, tiempoLimiteSegundos: 3601 })).mensajes()).toEqual(['El tiempo límite va de 1 segundo a una hora (3,600 segundos).']);
    expect(validar((f) => ({ ...f, tiempoLimiteSegundos: null })).mensajes()).toEqual(['Escribe el tiempo límite de cada intento, en segundos.']);
  });

  it('los parámetros se validan contra el tipo elegido, y cada error queda en su campo', () => {
    const { formulario, mensajes } = validar((f) => ({ ...f, parametros: { ...f.parametros, url: '', reintentos: '9' } }));

    expect(mensajes()).toEqual(['Este dato es obligatorio.', 'Va de 1 a 5.']);
    expect(formulario.parametros['url']().errors()[0]?.message).toBe('Este dato es obligatorio.');
    expect(formulario.parametros['reintentos']().errors()[0]?.message).toBe('Va de 1 a 5.');
    expect(formulario.parametros['metodo']().errors()).toEqual([]);
  });

  it('sin tipo elegido hay que elegirlo', () => {
    expect(validar((f) => ({ ...f, tipo: '' }), undefined).mensajes()).toEqual(['Elige qué hace la tarea.']);
  });
});
