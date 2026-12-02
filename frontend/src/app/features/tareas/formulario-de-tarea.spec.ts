import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';

import { apiFalsa, estabilizar, prepararEntorno, texto } from '../../testing/configurar';
import { tarea } from '../../testing/datos';
import { FormularioDeTarea } from './formulario-de-tarea';

interface Campo {
  value: { set(valor: unknown): void; (): unknown };
}

describe('FormularioDeTarea', () => {
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  async function pintar(opciones: { id?: string } & { api?: Parameters<typeof apiFalsa>[0] } = {}) {
    const api = apiFalsa(opciones.api);
    const entorno = prepararEntorno(api);
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(FormularioDeTarea);
    if (opciones.id) {
      fixture.componentRef.setInput('id', opciones.id);
    }

    fixture.detectChanges();
    await estabilizar(fixture);

    const elemento = fixture.nativeElement as HTMLElement;
    const componente = fixture.componentInstance as unknown as {
      formulario: Record<string, unknown>;
      alElegirTipo(tipo: string): void;
    };
    const campo = (etiqueta: string) =>
      [...elemento.querySelectorAll('mat-form-field')]
        .find((f) => texto(f.querySelector('mat-label')).startsWith(etiqueta))
        ?.querySelector<HTMLInputElement | HTMLTextAreaElement>('input, textarea');
    const mensajeDe = (etiqueta: string) =>
      texto([...elemento.querySelectorAll('mat-form-field')].find((f) => texto(f.querySelector('mat-label')).startsWith(etiqueta))?.querySelector('mat-error'));
    const escribir = async (etiqueta: string, valor: string) => {
      const entrada = campo(etiqueta)!;
      entrada.value = valor;
      entrada.dispatchEvent(new Event('input'));
      await estabilizar(fixture);
    };
    /** Fija el valor de un campo del formulario por su ruta («programacion.tipo», «reintentos.maximoDeIntentos»). */
    const fijar = async (ruta: string, valor: unknown) => {
      const hoja = ruta.split('.').reduce<unknown>((actual, parte) => (actual as Record<string, unknown>)[parte], componente.formulario) as () => Campo;
      hoja().value.set(valor);
      await estabilizar(fixture);
    };
    const boton = (etiqueta: string) => [...elemento.querySelectorAll<HTMLButtonElement>('button')].find((b) => texto(b) === etiqueta);
    const enviar = async () => {
      elemento.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
      await estabilizar(fixture);
    };
    return { ...entorno, fixture, elemento, componente, campo, mensajeDe, escribir, fijar, boton, enviar, navegar };
  }

  describe('una tarea nueva', () => {
    it('empieza con el primer tipo y su ejemplo, para que se vea qué se llena', async () => {
      const { api, campo, elemento } = await pintar();

      expect(api.tipos).toHaveBeenCalled();
      expect(texto(elemento.querySelector('h1'))).toBe('Nueva tarea');
      expect(campo('Segundos')!.value).toBe('10');
      expect(texto(elemento.querySelector('#s-que'))).toBe('Qué hace');
      expect(texto(elemento.querySelector('.nota'))).toContain('Espera unos segundos y termina bien.');
    });

    it('ofrece «Activa» solo al crear', async () => {
      const { elemento } = await pintar();

      expect(texto(elemento.querySelector('mat-checkbox'))).toContain('Activa: se programa en cuanto se guarde');
    });

    it('sin nombre no manda nada: lista lo que falta con su etiqueta y pone el error en el campo', async () => {
      const { api, elemento, enviar, mensajeDe } = await pintar();

      await enviar();

      expect(api.crearTarea).not.toHaveBeenCalled();
      const aviso = elemento.querySelector('section.problemas')!;
      expect(texto(aviso.querySelector('h2'))).toBe('Hay datos que corregir');
      expect(texto(aviso.querySelector('li'))).toBe('Nombre: Escribe el nombre de la tarea.');
      expect(mensajeDe('Nombre')).toBe('Escribe el nombre de la tarea.');
    });

    it('un enlace del aviso lleva el foco al campo con el problema', async () => {
      const { campo, elemento, enviar, fixture } = await pintar();
      await enviar();

      elemento.querySelector<HTMLButtonElement>('section.problemas li button')!.click();
      await estabilizar(fixture);

      expect(document.activeElement).toBe(campo('Nombre'));
    });

    it('crea la tarea con lo escrito y abre su página', async () => {
      const { api, escribir, enviar, navegar } = await pintar();
      await escribir('Nombre', '  Mi tarea  ');

      await enviar();

      expect(api.crearTarea).toHaveBeenCalledTimes(1);
      expect(api.crearTarea).toHaveBeenCalledWith({
        nombre: 'Mi tarea',
        descripcion: null,
        tipo: 'espera',
        parametros: { segundos: 10 },
        programacion: { tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: expect.any(String) },
        reintentos: { maximoDeIntentos: 3, estrategia: 'exponencial', esperaInicialSegundos: 5, factor: 2, esperaMaximaSegundos: 300, jitter: 'completo' },
        traslape: 'omitir',
        ocurrenciasPerdidas: 'ejecutar_una',
        tiempoLimiteSegundos: 60,
        activa: true,
        version: undefined,
      });
      expect(navegar).toHaveBeenCalledWith(['/tareas', 't1']);
      expect(document.body.textContent).toContain('Se creó «Latido del servicio».');
    });

    it('un parámetro obligatorio vacío o fuera de rango se señala en su campo, antes de preguntarle a la API', async () => {
      const { api, escribir, enviar, mensajeDe } = await pintar();
      await escribir('Nombre', 'Mi tarea');
      await escribir('Segundos', '500');

      await enviar();

      expect(api.crearTarea).not.toHaveBeenCalled();
      expect(mensajeDe('Segundos')).toBe('Va de 1 a 120.');
    });

    it('con «solo a pedido» no hay vista previa ni campos de cron, y se manda la programación manual', async () => {
      const { api, elemento, escribir, fijar, enviar } = await pintar();
      await escribir('Nombre', 'Mi tarea');

      await fijar('programacion.tipo', 'manual');

      expect(elemento.querySelector('.vista-previa')).toBeNull();
      expect(texto(elemento.querySelector('#s-cuando')!.parentElement)).toContain('Esta tarea no se programa sola');
      await enviar();
      expect(api.crearTarea.mock.calls[0]![0].programacion).toEqual({ tipo: 'manual' });
    });

    it('con un intervalo manda los segundos de la unidad elegida y valida el mínimo de 10 segundos', async () => {
      const { api, escribir, fijar, enviar, elemento } = await pintar();
      await escribir('Nombre', 'Mi tarea');
      await fijar('programacion.tipo', 'intervalo');
      await fijar('programacion.cantidad', 5);
      await fijar('programacion.unidad', 'segundos');

      await enviar();
      expect(api.crearTarea).not.toHaveBeenCalled();
      expect(texto(elemento.querySelector('section.problemas'))).toContain('Programación › Intervalo: El intervalo más corto es de 10 segundos.');

      await fijar('programacion.cantidad', 30);
      await enviar();
      expect(api.crearTarea.mock.calls[0]![0].programacion).toEqual({ tipo: 'intervalo', segundos: 30, ancla: null });
    });

    it('con un solo intento esconde el resto de los campos de reintentos', async () => {
      const { campo, elemento, fijar } = await pintar();
      expect(campo('Espera inicial')).toBeTruthy();
      expect(campo('Factor')).toBeTruthy();

      await fijar('reintentos.maximoDeIntentos', 1);

      expect(campo('Espera inicial')).toBeUndefined();
      expect(campo('Factor')).toBeUndefined();
      expect(texto(elemento.querySelector('#s-reintentos')!.parentElement)).toContain('Sin reintentos: un solo intento.');
    });

    it('con espera fija no hay factor ni espera máxima; con lineal sí hay máxima pero no factor', async () => {
      const { campo, fijar } = await pintar();

      await fijar('reintentos.estrategia', 'fija');
      expect(campo('Factor')).toBeUndefined();
      expect(campo('Espera máxima')).toBeUndefined();

      await fijar('reintentos.estrategia', 'lineal');
      expect(campo('Factor')).toBeUndefined();
      expect(campo('Espera máxima')).toBeTruthy();
    });
  });

  describe('el tipo de tarea', () => {
    it('al cambiar de tipo, los campos y el ejemplo son los del tipo nuevo', async () => {
      const { campo, componente, elemento, fixture } = await pintar();

      componente.alElegirTipo('http');
      await estabilizar(fixture);

      expect(campo('Segundos')).toBeUndefined();
      expect(campo('URL')!.value).toBe('https://example.com/salud');
      expect(campo('Encabezados')).toBeTruthy();
      expect(campo('Cuerpo')).toBeTruthy();
      expect(texto(elemento.querySelector('[role="status"].nota'))).toBe('Se cargó el ejemplo de «Solicitud HTTP»: cambia los parámetros a lo que necesites.');
    });

    it('«Cargar el ejemplo de este tipo» deshace lo escrito en los parámetros', async () => {
      const { boton, campo, escribir, fixture } = await pintar();
      await escribir('Segundos', '99');
      expect(campo('Segundos')!.value).toBe('99');

      boton('Cargar el ejemplo de este tipo')!.click();
      await estabilizar(fixture);

      expect(campo('Segundos')!.value).toBe('10');
    });

    it('manda los parámetros del tipo elegido: encabezados como objeto y campos vacíos omitidos', async () => {
      const { api, componente, escribir, enviar, fixture } = await pintar();
      await escribir('Nombre', 'Mi tarea');
      componente.alElegirTipo('http');
      await estabilizar(fixture);
      await escribir('Encabezados', 'X-Tarea: uno\nAuthorization: Bearer {{secreto:TOKEN}}');

      await enviar();

      expect(api.crearTarea.mock.calls[0]![0].parametros).toEqual({
        metodo: 'GET',
        url: 'https://example.com/salud',
        encabezados: { 'X-Tarea': 'uno', Authorization: 'Bearer {{secreto:TOKEN}}' },
      });
    });
  });

  describe('los errores que devuelve la API', () => {
    const rechazo = (estado: number, cuerpo: object) => vi.fn().mockRejectedValue(new HttpErrorResponse({ status: estado, error: cuerpo }));

    it('un 400 con errores por campo los pone en cada campo y los lista, y lo que no es de un campo va aparte', async () => {
      const { elemento, escribir, enviar, mensajeDe, navegar } = await pintar({
        api: {
          crearTarea: rechazo(400, {
            title: 'La solicitud no es válida',
            errors: {
              'programacion.expresion': ['La expresión cron no es válida.'],
              'parametros.segundos': ['Va de 1 a 120 en la API.'],
              '': ['El cuerpo debe ser un objeto JSON.'],
            },
          }),
        },
      });
      await escribir('Nombre', 'Mi tarea');

      await enviar();

      expect(mensajeDe('Expresión cron')).toBe('La expresión cron no es válida.');
      expect(mensajeDe('Segundos')).toBe('Va de 1 a 120 en la API.');
      const lista = [...elemento.querySelectorAll('section.problemas li')].map((li) => texto(li));
      expect(lista).toContain('El cuerpo debe ser un objeto JSON.');
      expect(lista).toContain('Programación › Expresión cron: La expresión cron no es válida.');
      expect(lista).toContain('Parámetros › Segundos: Va de 1 a 120 en la API.');
      expect(navegar).not.toHaveBeenCalled();
    });

    it('el error de un intervalo se pone en el campo «Intervalo», que es como se captura', async () => {
      const { escribir, fijar, enviar, mensajeDe } = await pintar({
        api: { crearTarea: rechazo(400, { errors: { 'programacion.segundos': ['El intervalo va de 10 segundos a un año.'] } }) },
      });
      await escribir('Nombre', 'Mi tarea');
      await fijar('programacion.tipo', 'intervalo');
      await fijar('programacion.cantidad', 20);

      await enviar();

      expect(mensajeDe('Cada')).toBe('El intervalo va de 10 segundos a un año.');
    });

    it('el error de un encabezado se pone en el campo de encabezados', async () => {
      const { componente, escribir, enviar, mensajeDe, fixture } = await pintar({
        api: { crearTarea: rechazo(400, { errors: { 'parametros.encabezados.Authorization': ['Este encabezado solo acepta {{secreto:NOMBRE}}.'] } }) },
      });
      await escribir('Nombre', 'Mi tarea');
      componente.alElegirTipo('http');
      await estabilizar(fixture);

      await enviar();

      expect(mensajeDe('Encabezados')).toBe('Este encabezado solo acepta {{secreto:NOMBRE}}.');
    });

    it('un nombre repetido (409) se señala en el campo del nombre', async () => {
      const { escribir, enviar, mensajeDe, elemento } = await pintar({
        api: { crearTarea: rechazo(409, { title: 'Hay un conflicto con lo que ya existe', detail: 'Ya existe una tarea con ese nombre.', errors: { nombre: ['Ya existe una tarea con ese nombre.'] } }) },
      });
      await escribir('Nombre', 'Latido del servicio');

      await enviar();

      expect(mensajeDe('Nombre')).toBe('Ya existe una tarea con ese nombre.');
      expect(texto(elemento.querySelector('section.problemas li'))).toBe('Nombre: Ya existe una tarea con ese nombre.');
    });

    it('un fallo del servidor sale en el aviso, sin errores de campo', async () => {
      const { escribir, enviar, elemento } = await pintar({ api: { crearTarea: rechazo(500, { title: 'Ocurrió un error al procesar la solicitud' }) } });
      await escribir('Nombre', 'Mi tarea');

      await enviar();

      const aviso = elemento.querySelector('section.problemas')!;
      expect(texto(aviso.querySelector('h2'))).toBe('Ocurrió un error al procesar la solicitud');
      expect(aviso.querySelectorAll('li')).toHaveLength(0);
    });

    it('al corregir el campo y volver a enviar, la tarea se crea', async () => {
      const crear = vi
        .fn()
        .mockRejectedValueOnce(new HttpErrorResponse({ status: 409, error: { errors: { nombre: ['Ya existe una tarea con ese nombre.'] } } }))
        .mockResolvedValueOnce(tarea({ id: 't9' }));
      const { escribir, enviar, navegar, mensajeDe } = await pintar({ api: { crearTarea: crear } });
      await escribir('Nombre', 'Latido del servicio');
      await enviar();
      expect(mensajeDe('Nombre')).toBe('Ya existe una tarea con ese nombre.');

      await escribir('Nombre', 'Latido 2');
      await enviar();

      expect(crear).toHaveBeenCalledTimes(2);
      expect(navegar).toHaveBeenCalledWith(['/tareas', 't9']);
    });
  });

  describe('vistas previas', () => {
    it('muestra cuándo se ejecutaría la tarea, con lo que dice la API, desde que se abre el formulario', async () => {
      const { api, elemento } = await pintar();

      // La primera vez no se espera: es el valor con el que arranca el formulario.
      expect(api.vistaPreviaDeProgramacion).toHaveBeenCalledWith({ tipo: 'cron', expresion: '*/5 * * * *', zonaHoraria: expect.any(String) }, 5);
      const previa = elemento.querySelector('.vista-previa')!;
      expect(texto(previa.querySelector('.resumen-previa'))).toBe('Cada minuto');
      expect(previa.querySelectorAll('ol li')).toHaveLength(2);
    });

    it('si se vacía la expresión ya no deja la vista previa anterior: pide completar la programación', async () => {
      vi.useFakeTimers();
      const { elemento, escribir, fixture } = await pintar();
      expect(elemento.querySelector('.vista-previa ol')).toBeTruthy();

      await escribir('Expresión cron', '');
      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);

      const previa = elemento.querySelector('.vista-previa')!;
      expect(previa.querySelector('ol')).toBeNull();
      expect(texto(previa)).toBe('Completa la programación para ver cuándo se ejecutaría.');
    });

    it('si la vista previa falla lo dice y deja guardar de todos modos', async () => {
      const { elemento } = await pintar({ api: { vistaPreviaDeProgramacion: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500 })) } });

      expect(texto(elemento.querySelector('.vista-previa'))).toContain('No se pudo calcular la vista previa.');
      expect(elemento.querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
    });

    it('no pide la vista previa en cada tecla: espera medio segundo', async () => {
      vi.useFakeTimers();
      const { api, escribir, fixture } = await pintar();
      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);
      const llamadas = api.vistaPreviaDeProgramacion.mock.calls.length;

      await escribir('Expresión cron', '0 9 * * *');
      await vi.advanceTimersByTimeAsync(499);
      expect(api.vistaPreviaDeProgramacion.mock.calls.length).toBe(llamadas);
      await vi.advanceTimersByTimeAsync(1);
      await estabilizar(fixture);

      expect(api.vistaPreviaDeProgramacion.mock.calls.length).toBe(llamadas + 1);
      expect(api.vistaPreviaDeProgramacion).toHaveBeenLastCalledWith({ tipo: 'cron', expresion: '0 9 * * *', zonaHoraria: expect.any(String) }, 5);
    });

    it('escribir en otro campo no vuelve a pedir la vista previa', async () => {
      vi.useFakeTimers();
      const { api, escribir, fixture } = await pintar();
      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);
      const llamadas = api.vistaPreviaDeProgramacion.mock.calls.length;

      await escribir('Nombre', 'Mi tarea');
      await vi.advanceTimersByTimeAsync(1000);
      await estabilizar(fixture);

      expect(api.vistaPreviaDeProgramacion.mock.calls.length).toBe(llamadas);
    });

    it('si la programación no es válida lo dice con los mensajes de la API', async () => {
      vi.useFakeTimers();
      const invalida = { valida: false, errores: [{ campo: 'programacion.expresion', mensaje: 'La expresión cron no es válida.' }], proximas: [] };
      const { elemento, fixture } = await pintar({ api: { vistaPreviaDeProgramacion: vi.fn().mockResolvedValue(invalida) } });

      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);

      const previa = elemento.querySelector('.vista-previa')!;
      expect(texto(previa)).toContain('Todavía no se puede calcular:');
      expect(texto(previa)).toContain('La expresión cron no es válida.');
    });

    it('con una expresión cron muestra las próximas ocurrencias en la zona de la expresión', async () => {
      vi.useFakeTimers();
      const { elemento, fijar, fixture } = await pintar();
      await fijar('programacion.zonaHoraria', 'Europe/Madrid');

      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);

      // 12:01 UTC son las 13:01 en Madrid en diciembre.
      expect(texto(elemento.querySelector('.vista-previa ol li'))).toContain('13:01:00');
    });

    it('muestra la espera de cada reintento, con el rango del jitter', async () => {
      vi.useFakeTimers();
      const { api, elemento, fixture } = await pintar();

      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);

      expect(api.vistaPreviaDeReintentos).toHaveBeenCalledWith({ maximoDeIntentos: 3, estrategia: 'exponencial', esperaInicialSegundos: 5, factor: 2, esperaMaximaSegundos: 300, jitter: 'completo' });
      const fila = elemento.querySelector('#s-reintentos')!.parentElement!.querySelector('tbody tr')!;
      expect(texto(fila)).toContain('1');
      expect(texto(fila)).toContain('5 s');
      expect(texto(fila)).toContain('entre 0 ms y 5 s');
    });

    it('con un solo intento no pide la vista previa de reintentos', async () => {
      vi.useFakeTimers();
      const { api, fijar, fixture } = await pintar();
      await vi.advanceTimersByTimeAsync(500);
      await estabilizar(fixture);
      const llamadas = api.vistaPreviaDeReintentos.mock.calls.length;

      await fijar('reintentos.maximoDeIntentos', 1);
      await vi.advanceTimersByTimeAsync(1000);
      await estabilizar(fixture);

      expect(api.vistaPreviaDeReintentos.mock.calls.length).toBe(llamadas);
    });
  });

  describe('editar una tarea', () => {
    it('abre la tarea con sus datos y sin la casilla «Activa»', async () => {
      const { api, campo, elemento } = await pintar({ id: 't1' });

      expect(api.tarea).toHaveBeenCalledWith('t1');
      expect(texto(elemento.querySelector('h1'))).toBe('Editar tarea');
      expect(texto(elemento.querySelector('.encabezado-de-pagina p'))).toBe('Latido del servicio');
      expect(campo('Nombre')!.value).toBe('Latido del servicio');
      expect(campo('Expresión cron')!.value).toBe('* * * * *');
      expect(campo('Zona horaria')!.value).toBe('America/Mexico_City');
      expect(elemento.querySelector('mat-checkbox')).toBeNull();
    });

    it('al abrir una tarea no cambia sus parámetros por el ejemplo del tipo', async () => {
      const { campo } = await pintar({ id: 't1', api: { tarea: vi.fn().mockResolvedValue(tarea({ tipo: 'espera', parametros: { segundos: 45 } })) } });

      expect(campo('Segundos')!.value).toBe('45');
    });

    it('guarda con la versión que abrió y vuelve a la página de la tarea', async () => {
      const { api, escribir, enviar, navegar } = await pintar({ id: 't1' });
      await escribir('Nombre', 'Latido 2');

      await enviar();

      expect(api.reemplazarTarea).toHaveBeenCalledTimes(1);
      const [id, solicitud] = api.reemplazarTarea.mock.calls[0]!;
      expect(id).toBe('t1');
      expect(solicitud).toMatchObject({ nombre: 'Latido 2', version: 3, activa: undefined, tipo: 'http' });
      expect(navegar).toHaveBeenCalledWith(['/tareas', 't1']);
      expect(api.crearTarea).not.toHaveBeenCalled();
    });

    it('«Cancelar» regresa a la página de la tarea', async () => {
      const { elemento } = await pintar({ id: 't1' });

      const cancelar = [...elemento.querySelectorAll('a')].find((a) => texto(a) === 'Cancelar')!;
      expect(cancelar.getAttribute('href')).toBe('/tareas/t1');
    });

    it('si alguien más cambió la tarea (409 sin campo) lo dice y ofrece volver a cargarla', async () => {
      const conflicto = vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 409, error: { title: 'Hay un conflicto con lo que ya existe', detail: 'La tarea cambió mientras la editabas.' } }));
      const { api, boton, elemento, enviar, fixture } = await pintar({ id: 't1', api: { reemplazarTarea: conflicto } });

      await enviar();

      const aviso = elemento.querySelector('section.problemas')!;
      expect(texto(aviso.querySelector('h2'))).toBe('Hay un conflicto con lo que ya existe');
      expect(texto(aviso)).toContain('La tarea cambió mientras la editabas.');
      expect(api.tarea).toHaveBeenCalledTimes(1);

      boton('Volver a cargar la tarea (se pierden tus cambios)')!.click();
      await estabilizar(fixture);

      expect(api.tarea).toHaveBeenCalledTimes(2);
      expect(elemento.querySelector('section.problemas')).toBeNull();
    });

    it('si la tarea ya no existe lo dice', async () => {
      const { elemento } = await pintar({ id: 'x', api: { tarea: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 404 })) } });

      expect(texto(elemento)).toContain('No existe esa tarea.');
      expect(elemento.querySelector('form')).toBeNull();
    });

    it('si falla la lectura muestra el aviso en lugar del formulario', async () => {
      const { elemento } = await pintar({ id: 't1', api: { tarea: vi.fn().mockRejectedValue(new HttpErrorResponse({ status: 500, error: { title: 'Ocurrió un error al procesar la solicitud' } })) } });

      expect(texto(elemento.querySelector('section.problemas h2'))).toBe('Ocurrió un error al procesar la solicitud');
    });
  });
});
