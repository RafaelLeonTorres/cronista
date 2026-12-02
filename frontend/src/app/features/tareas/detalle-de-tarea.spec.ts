import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';

import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { ejecucionResumen, pagina, tarea } from '../../testing/datos';
import { DetalleDeTarea } from './detalle-de-tarea';

describe('DetalleDeTarea', () => {
  afterEach(() => vi.unstubAllGlobals());

  async function pintar(cambios: Parameters<typeof apiFalsa>[0] = {}) {
    const api = apiFalsa({
      tarea: vi.fn().mockResolvedValue(tarea({ parametros: { metodo: 'GET', url: 'http://localhost/ok' } })),
      ejecuciones: vi.fn().mockResolvedValue(pagina([ejecucionResumen(), ejecucionResumen({ id: 'e2', estado: 'fallida', mensaje: 'El destino respondió 503.' })])),
      ...cambios,
    });
    const entorno = prepararEntorno(api);
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(DetalleDeTarea);
    fixture.componentRef.setInput('id', 't1');
    fixture.detectChanges();
    await estabilizar(fixture);
    const elemento = fixture.nativeElement as HTMLElement;
    const boton = (etiqueta: string) => [...elemento.querySelectorAll<HTMLElement>('button, a')].find((b) => texto(b) === etiqueta) as HTMLButtonElement | undefined;
    return { ...entorno, fixture, elemento, boton, navegar };
  }

  it('titula la página con el nombre de la tarea y dice de qué tipo es y si está activa', async () => {
    const { elemento } = await pintar();

    expect(texto(elemento.querySelector('h1'))).toBe('Latido del servicio');
    expect([...elemento.querySelectorAll('.chips .chip')].map((chip) => texto(chip))).toEqual(['Solicitud HTTP', 'Activa']);
  });

  it('cuenta cuándo se ejecuta, qué pasa si falla y qué hace', async () => {
    const { elemento } = await pintar();
    const todo = texto(elemento);

    expect(todo).toContain('Cada minuto (America/Mexico_City)');
    expect(todo).toContain('Expresión cron');
    expect(texto(elemento.querySelector('dd code'))).toBe('* * * * *');
    expect(todo).toContain('dentro de 28 segundos');
    expect(todo).toContain('Omitir la ocurrencia nueva si la anterior sigue activa');
    expect(todo).toContain('Ejecutar una sola vez al volver');
    expect(todo).toContain('Hasta 3 intentos. Espera 5 s, multiplicados por 2 después de cada fallo, hasta 5 min');
    expect(todo).toContain('1 min');
    expect(texto(elemento.querySelector('pre.salida'))).toContain('"url": "http://localhost/ok"');
  });

  it('lista las ejecuciones de la tarea con su detalle, y pide solo las de esta tarea', async () => {
    const { api, elemento } = await pintar();

    expect(api.ejecuciones).toHaveBeenCalledWith({ tareaId: 't1', pagina: 1, tamano: 25 });
    const filas = [...elemento.querySelectorAll('tbody tr')];
    expect(filas).toHaveLength(2);
    expect(texto(filas[1])).toContain('Fallida');
    expect(texto(filas[1])).toContain('El destino respondió 503.');
    expect(filas[0]!.querySelector('a.enlace-de-estado')!.getAttribute('href')).toBe('/ejecuciones/e1');
  });

  it('sin ejecuciones invita a probarla', async () => {
    const { elemento } = await pintar({ ejecuciones: vi.fn().mockResolvedValue(pagina([])) });

    expect(texto(elemento.querySelector('#h-historial')!.parentElement)).toContain('Todavía no se ha ejecutado');
  });

  it('«Ejecutar ahora» crea la ejecución y avisa', async () => {
    const { api, boton, fixture } = await pintar();

    boton('Ejecutar ahora')!.click();
    await estabilizar(fixture);

    expect(api.ejecutarAhora).toHaveBeenCalledWith('t1');
    expect(document.body.textContent).toContain('Se pidió ejecutar «Latido del servicio».');
  });

  it('una tarea activa se pausa; una pausada se reanuda', async () => {
    const { api, boton, elemento, fixture } = await pintar();

    boton('Pausar')!.click();
    await estabilizar(fixture);
    expect(api.pausar).toHaveBeenCalledWith('t1');
    expect(texto(elemento.querySelector('.chips'))).toContain('Pausada');
    expect(boton('Reanudar')).toBeTruthy();

    boton('Reanudar')!.click();
    await estabilizar(fixture);
    expect(api.reanudar).toHaveBeenCalledWith('t1');
    expect(texto(elemento.querySelector('.chips'))).toContain('Activa');
  });

  it('«Editar» lleva al formulario de la tarea', async () => {
    const { boton } = await pintar();

    expect(boton('Editar')!.getAttribute('href')).toBe('/tareas/t1/editar');
  });

  describe('borrar', () => {
    it('pide confirmación antes de borrar, con el foco en el botón seguro', async () => {
      const { api, boton, elemento, fixture } = await pintar();

      boton('Borrar')!.click();
      await estabilizar(fixture);

      const aviso = elemento.querySelector('[role="alertdialog"]')!;
      expect(texto(aviso)).toContain('¿Borrar «Latido del servicio»?');
      expect(texto(aviso)).toContain('no se puede deshacer');
      expect(api.borrarTarea).not.toHaveBeenCalled();
      expect(document.activeElement!.textContent!.trim()).toBe('Cancelar');
    });

    it('«Cancelar» la cierra sin borrar', async () => {
      const { api, boton, elemento, fixture } = await pintar();
      boton('Borrar')!.click();
      await estabilizar(fixture);

      boton('Cancelar')!.click();
      await estabilizar(fixture);

      expect(elemento.querySelector('[role="alertdialog"]')).toBeNull();
      expect(api.borrarTarea).not.toHaveBeenCalled();
    });

    it('«Sí, borrar» la borra y vuelve a la lista', async () => {
      const { api, boton, fixture, navegar } = await pintar();
      boton('Borrar')!.click();
      await estabilizar(fixture);

      boton('Sí, borrar')!.click();
      await estabilizar(fixture);

      expect(api.borrarTarea).toHaveBeenCalledWith('t1');
      expect(navegar).toHaveBeenCalledWith(['/tareas']);
    });

    it('si la API no deja borrarla muestra por qué y no navega', async () => {
      const rechazo = new HttpErrorResponse({ status: 422, error: { title: 'No se puede hacer eso', detail: 'Es una tarea del sistema.' } });
      const { boton, elemento, fixture, navegar } = await pintar({ borrarTarea: vi.fn().mockRejectedValue(rechazo) });
      boton('Borrar')!.click();
      await estabilizar(fixture);

      boton('Sí, borrar')!.click();
      await estabilizar(fixture);

      expect(texto(elemento.querySelector('.alerta.error'))).toContain('Es una tarea del sistema.');
      expect(navegar).not.toHaveBeenCalled();
    });
  });

  it('una tarea del sistema se puede ejecutar y pausar, pero no editar ni borrar', async () => {
    const { boton, elemento } = await pintar({ tarea: vi.fn().mockResolvedValue(tarea({ esDelSistema: true, nombre: 'Purga del historial' })) });

    expect(boton('Ejecutar ahora')).toBeTruthy();
    expect(boton('Pausar')).toBeTruthy();
    expect(boton('Editar')).toBeUndefined();
    expect(boton('Borrar')).toBeUndefined();
    expect(texto(elemento)).toContain('Del sistema');
    expect(texto(elemento)).toContain('no editar ni borrar');
  });

  it('si la tarea ya no existe lo dice', async () => {
    const { elemento } = await pintar({ tarea: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })), ejecuciones: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })) });

    expect(texto(elemento)).toContain('No existe esa tarea.');
    expect(elemento.querySelector('h1')).toBeNull();
  });

  it('con un fallo del servidor muestra el aviso', async () => {
    const { elemento } = await pintar({ tarea: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500, error: { title: 'Ocurrió un error al procesar la solicitud' } })) });

    expect(texto(elemento.querySelector('[role="alert"]'))).toContain('Ocurrió un error al procesar la solicitud');
  });
});
