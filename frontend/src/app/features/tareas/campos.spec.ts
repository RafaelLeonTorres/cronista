import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { form } from '@angular/forms/signals';

import { buscarCampo, etiquetaDeRuta, primerMensaje, rutaDeCampo, rutaDelFormulario, seccionDeRuta } from './campos';
import { TareaEnFormulario, crearEsquema, formularioVacio } from './formulario-modelo';

describe('campos del formulario de tarea', () => {
  function crear(cambios: Partial<TareaEnFormulario> = {}) {
    const modelo = signal<TareaEnFormulario>({ ...formularioVacio('UTC'), parametros: { url: 'https://a', encabezados: '' }, ...cambios });
    const formulario = TestBed.runInInjectionContext(() => form(modelo, crearEsquema(() => undefined)));
    return { modelo, formulario };
  }

  describe('buscarCampo', () => {
    it('encuentra el campo de una ruta con puntos', () => {
      const { formulario } = crear();

      expect(buscarCampo(formulario, 'nombre')).toBe(formulario.nombre);
      expect(buscarCampo(formulario, 'programacion.expresion')).toBe(formulario.programacion.expresion);
      expect(buscarCampo(formulario, 'reintentos.maximoDeIntentos')).toBe(formulario.reintentos.maximoDeIntentos);
      expect(buscarCampo(formulario, 'parametros.url')).toBe(formulario.parametros['url']);
    });

    it('el intervalo de la API (segundos) es el campo «cantidad» del formulario', () => {
      const { formulario } = crear();

      expect(rutaDelFormulario('programacion.segundos')).toBe('programacion.cantidad');
      expect(rutaDelFormulario('nombre')).toBe('nombre');
      expect(buscarCampo(formulario, 'programacion.segundos')).toBe(formulario.programacion.cantidad);
    });

    it('si no hay un campo con ese nombre exacto usa el de arriba: el error de un encabezado va al campo de encabezados', () => {
      const { formulario } = crear();

      expect(buscarCampo(formulario, 'parametros.encabezados.Authorization')).toBe(formulario.parametros['encabezados']);
      expect(buscarCampo(formulario, 'nombre.algo')).toBe(formulario.nombre);
    });

    it('un grupo de campos sin control también es un campo (la programación entera)', () => {
      const { formulario } = crear();

      expect(buscarCampo(formulario, 'programacion')).toBe(formulario.programacion);
    });

    it('una clave que no corresponde a ningún campo da undefined', () => {
      const { formulario } = crear();

      expect(buscarCampo(formulario, 'desconocido')).toBeUndefined();
      expect(buscarCampo(formulario, 'parametros.inexistente')).toBe(formulario.parametros);
      expect(buscarCampo(formulario, '')).toBeUndefined();
    });
  });

  describe('rutaDeCampo', () => {
    it('es lo contrario de buscarCampo', () => {
      const { formulario, modelo } = crear();

      for (const ruta of ['nombre', 'tipo', 'programacion.expresion', 'reintentos.factor', 'parametros.url', 'tiempoLimiteSegundos']) {
        const campo = buscarCampo(formulario, ruta);
        expect(rutaDeCampo(formulario, modelo(), campo)).toBe(ruta);
      }
    });

    it('un campo de otro formulario no está', () => {
      const uno = crear();
      const otro = crear();

      expect(rutaDeCampo(uno.formulario, uno.modelo(), otro.formulario.nombre)).toBeUndefined();
    });
  });

  describe('etiquetaDeRuta', () => {
    it('nombra el campo como lo ve el usuario', () => {
      expect(etiquetaDeRuta('nombre')).toBe('Nombre');
      expect(etiquetaDeRuta('tiempoLimiteSegundos')).toBe('Tiempo límite');
      expect(etiquetaDeRuta('programacion')).toBe('Programación');
      expect(etiquetaDeRuta('programacion.expresion')).toBe('Programación › Expresión cron');
      expect(etiquetaDeRuta('reintentos.esperaMaximaSegundos')).toBe('Reintentos › Espera máxima');
    });

    it('un parámetro lleva la etiqueta que le da su tipo, y su nombre si el tipo no la tiene', () => {
      const etiquetas: Record<string, string> = { url: 'URL' };

      expect(etiquetaDeRuta('parametros.url', (nombre) => etiquetas[nombre])).toBe('Parámetros › URL');
      expect(etiquetaDeRuta('parametros.cuerpo', (nombre) => etiquetas[nombre])).toBe('Parámetros › cuerpo');
      expect(etiquetaDeRuta('parametros.url')).toBe('Parámetros › url');
    });

    it('una ruta que no conoce queda como viene', () => {
      expect(etiquetaDeRuta('otro.campo')).toBe('otro › campo');
    });
  });

  describe('seccionDeRuta', () => {
    it.each([
      ['nombre', 's-datos'],
      ['descripcion', 's-datos'],
      ['tipo', 's-que'],
      ['parametros.url', 's-que'],
      ['programacion.en', 's-cuando'],
      ['reintentos.factor', 's-reintentos'],
      ['traslape', 's-reglas'],
      ['ocurrenciasPerdidas', 's-reglas'],
      ['tiempoLimiteSegundos', 's-reglas'],
      ['version', 's-datos'],
    ])('%s está en la sección %s', (ruta, seccion) => {
      expect(seccionDeRuta(ruta)).toBe(seccion);
    });
  });

  describe('primerMensaje', () => {
    it('es el primer error del campo, o nada si no tiene', () => {
      const { formulario } = crear({ nombre: '' });

      expect(primerMensaje(formulario.nombre)).toBe('Escribe el nombre de la tarea.');
      expect(primerMensaje(formulario.descripcion)).toBe('');
      expect(primerMensaje(undefined)).toBe('');
    });
  });
});
