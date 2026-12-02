import { TestBed } from '@angular/core/testing';

import { ESTADOS_DE_EJECUCION, ESTADOS_DE_INTENTO, TODOS_LOS_ESTADOS } from '../core/estados';
import { EstadoDeEjecucion, EstadoDeIntento } from '../core/modelos';
import { estabilizar, prepararEntorno, texto } from '../testing/configurar';
import { ejecucionResumen, serieDelPanel } from '../testing/datos';
import { GraficaDeDuraciones } from './grafica-de-duraciones';
import { GraficaPorFranja, techoDeLaEscala } from './grafica-por-franja';
import { InsigniaDeEstado } from './insignia-de-estado';
import { Paginacion } from './paginacion';

describe('compartido', () => {
  afterEach(() => vi.unstubAllGlobals());

  describe('InsigniaDeEstado', () => {
    function pintar(estado: EstadoDeEjecucion | EstadoDeIntento, de?: 'ejecucion' | 'intento') {
      prepararEntorno();
      const fixture = TestBed.createComponent(InsigniaDeEstado);
      fixture.componentRef.setInput('estado', estado);
      if (de) {
        fixture.componentRef.setInput('de', de);
      }

      fixture.detectChanges();
      return fixture.nativeElement as HTMLElement;
    }

    it.each(TODOS_LOS_ESTADOS)('el estado %s lleva su texto y su ícono, no solo el color', (estado) => {
      const elemento = pintar(estado);
      const insignia = elemento.querySelector('.estado')!;
      const presentacion = ESTADOS_DE_EJECUCION[estado];

      expect(texto(insignia)).toBe(presentacion.texto);
      expect(insignia.classList.contains(presentacion.clase)).toBe(true);
      expect(insignia.getAttribute('title')).toBe(presentacion.descripcion);
      expect(insignia.querySelector('mat-icon')!.getAttribute('aria-hidden')).toBe('true');
    });

    it('un intento tiene sus propios estados', () => {
      expect(texto(pintar('tiempo_agotado', 'intento'))).toBe(ESTADOS_DE_INTENTO.tiempo_agotado.texto);
      expect(texto(pintar('interrumpido', 'intento'))).toBe('Interrumpido');
    });

    it('un estado que no conoce se muestra tal cual, con un ícono de información', () => {
      const elemento = pintar('inventado' as EstadoDeEjecucion);

      expect(texto(elemento.querySelector('.estado'))).toBe('inventado');
    });

    it('cada estado de ejecución distingue su texto de los demás', () => {
      const textos = TODOS_LOS_ESTADOS.map((estado) => ESTADOS_DE_EJECUCION[estado].texto);

      expect(new Set(textos).size).toBe(TODOS_LOS_ESTADOS.length);
    });
  });

  describe('Paginacion', () => {
    function pintar(pagina: number, tamano: number, total: number) {
      prepararEntorno();
      const fixture = TestBed.createComponent(Paginacion);
      fixture.componentRef.setInput('pagina', pagina);
      fixture.componentRef.setInput('tamano', tamano);
      fixture.componentRef.setInput('total', total);
      const cambios: number[] = [];
      fixture.componentInstance.cambia.subscribe((p) => cambios.push(p));
      fixture.detectChanges();
      const elemento = fixture.nativeElement as HTMLElement;
      const boton = (etiqueta: string) => [...elemento.querySelectorAll<HTMLButtonElement>('button')].find((b) => texto(b) === etiqueta)!;
      return { elemento, cambios, boton };
    }

    it('dice qué registros muestra de cuántos', () => {
      expect(texto(pintar(1, 25, 63).elemento.querySelector('.rango'))).toBe('Mostrando 1 a 25 de 63');
      expect(texto(pintar(2, 25, 63).elemento.querySelector('.rango'))).toBe('Mostrando 26 a 50 de 63');
      expect(texto(pintar(3, 25, 63).elemento.querySelector('.rango'))).toBe('Mostrando 51 a 63 de 63');
      expect(texto(pintar(1, 25, 1234).elemento.querySelector('.rango'))).toBe('Mostrando 1 a 25 de 1,234');
    });

    it('en la primera página no se puede ir atrás, y en la última no se puede ir adelante', () => {
      const primera = pintar(1, 25, 63);
      expect(primera.boton('Anterior').disabled).toBe(true);
      expect(primera.boton('Siguiente').disabled).toBe(false);

      const ultima = pintar(3, 25, 63);
      expect(ultima.boton('Anterior').disabled).toBe(false);
      expect(ultima.boton('Siguiente').disabled).toBe(true);
    });

    it('con exactamente una página llena tampoco hay siguiente', () => {
      expect(pintar(1, 25, 25).boton('Siguiente').disabled).toBe(true);
    });

    it('los botones avisan a qué página ir', () => {
      const { boton, cambios } = pintar(2, 25, 100);

      boton('Anterior').click();
      boton('Siguiente').click();

      expect(cambios).toEqual([1, 3]);
    });

    it('sin registros no muestra nada', () => {
      expect(pintar(1, 25, 0).elemento.querySelector('nav')).toBeNull();
    });
  });

  describe('techoDeLaEscala', () => {
    it.each([
      [0, 4],
      [3, 4],
      [4, 4],
      [5, 5],
      [6, 10],
      [10, 10],
      [11, 20],
      [21, 25],
      [26, 50],
      [51, 100],
      [101, 200],
      [201, 250],
      [999, 1000],
    ])('con un máximo de %d la escala llega a %d', (maximo, techo) => {
      expect(techoDeLaEscala(maximo)).toBe(techo);
    });
  });

  describe('GraficaPorFranja', () => {
    const puntos = [
      { inicio: '2026-12-02T10:00:00Z', exitosas: 4, fallidas: 1, canceladas: 0, omitidas: 0 },
      { inicio: '2026-12-02T11:00:00Z', exitosas: 0, fallidas: 0, canceladas: 0, omitidas: 0 },
      { inicio: '2026-12-02T12:00:00Z', exitosas: 2, fallidas: 0, canceladas: 1, omitidas: 3 },
    ];

    async function pintar(serie = serieDelPanel(puntos)) {
      prepararEntorno();
      const fixture = TestBed.createComponent(GraficaPorFranja);
      fixture.componentRef.setInput('serie', serie);
      fixture.detectChanges();
      await estabilizar(fixture);
      return fixture.nativeElement as HTMLElement;
    }

    it('dibuja una barra por franja, con un segmento por cada estado que tiene ejecuciones', async () => {
      const elemento = await pintar();

      const barras = [...elemento.querySelectorAll('svg g')];
      expect(barras).toHaveLength(3);
      expect(barras[0]!.querySelectorAll('rect')).toHaveLength(2);
      expect(barras[1]!.querySelectorAll('rect')).toHaveLength(0);
      expect(barras[2]!.querySelectorAll('rect')).toHaveLength(3);
      expect([...barras[2]!.querySelectorAll('rect')].map((r) => r.getAttribute('class'))).toEqual(['barra exitosa', 'barra cancelada', 'barra omitida']);
    });

    it('la gráfica se describe a los lectores de pantalla y la leyenda trae los totales', async () => {
      const elemento = await pintar();

      const svg = elemento.querySelector('svg')!;
      expect(svg.getAttribute('role')).toBe('img');
      expect(svg.getAttribute('aria-label')).toContain('11 en total');
      expect(svg.getAttribute('aria-label')).toContain('6 exitosas, 1 fallidas, 1 canceladas, 3 omitidas');
      expect([...elemento.querySelectorAll('.leyenda li')].map((li) => texto(li))).toEqual(['Exitosas: 6', 'Fallidas: 1', 'Canceladas: 1', 'Omitidas: 3']);
    });

    it('tiene una tabla con los mismos datos, solo de las franjas con actividad', async () => {
      const elemento = await pintar();

      const filas = [...elemento.querySelectorAll('.solo-lectores table tbody tr')];
      expect(filas).toHaveLength(2);
      expect([...filas[0]!.querySelectorAll('td')].map((td) => texto(td))).toEqual(['4', '1', '0', '0']);
      expect([...filas[1]!.querySelectorAll('td')].map((td) => texto(td))).toEqual(['2', '0', '1', '3']);
      expect(texto(elemento.querySelector('.solo-lectores table caption'))).toBe('Ejecuciones terminadas por franja de tiempo');
    });

    it('la tabla no es la que lleva la clase de ocultar (una tabla ignora width y overflow y ensancharía la página)', async () => {
      const elemento = await pintar();

      expect(elemento.querySelector('table.solo-lectores')).toBeNull();
      expect(elemento.querySelector('div.solo-lectores > table')).toBeTruthy();
    });

    it('con la escala en un múltiplo cómodo pone tres líneas guía (con un máximo de 6 llega a 10)', async () => {
      const elemento = await pintar();

      expect([...elemento.querySelectorAll('svg text.eje')].map((t) => texto(t)).slice(0, 3)).toEqual(['0', '5', '10']);
    });

    it('sin ejecuciones terminadas lo dice en lugar de dibujar una gráfica vacía', async () => {
      for (const serie of [serieDelPanel([]), serieDelPanel([{ inicio: '2026-12-02T10:00:00Z', exitosas: 0, fallidas: 0, canceladas: 0, omitidas: 0 }]), null]) {
        TestBed.resetTestingModule();
        const elemento = await pintar(serie as ReturnType<typeof serieDelPanel>);

        expect(elemento.querySelector('svg')).toBeNull();
        expect(texto(elemento)).toBe('Todavía no terminó ninguna ejecución en este periodo.');
      }
    });
  });

  describe('GraficaDeDuraciones', () => {
    async function pintar(ejecuciones: ReturnType<typeof ejecucionResumen>[]) {
      prepararEntorno();
      const fixture = TestBed.createComponent(GraficaDeDuraciones);
      fixture.componentRef.setInput('ejecuciones', ejecuciones);
      fixture.detectChanges();
      await estabilizar(fixture);
      return fixture.nativeElement as HTMLElement;
    }

    it('dibuja una barra por ejecución con duración, de la más vieja a la más nueva, con el color de cómo terminó', async () => {
      const elemento = await pintar([
        ejecucionResumen({ id: 'nueva', estado: 'exitosa', duracionMs: 500, programadaPara: '2026-12-02T12:00:00Z' }),
        ejecucionResumen({ id: 'media', estado: 'fallida', duracionMs: 2000, programadaPara: '2026-12-02T11:00:00Z' }),
        ejecucionResumen({ id: 'vieja', estado: 'cancelada', duracionMs: 1000, programadaPara: '2026-12-02T10:00:00Z' }),
        ejecucionResumen({ id: 'sin-duracion', estado: 'pendiente', duracionMs: null }),
      ]);

      const barras = [...elemento.querySelectorAll('rect')];
      expect(barras.map((b) => b.getAttribute('class'))).toEqual(['barra otra', 'barra fallida', 'barra exitosa']);
      expect(texto(elemento.querySelector('.pie'))).toContain('Las últimas 3 con duración conocida. La más larga: 2 s.');
    });

    it('la barra más larga ocupa todo el alto y las demás son proporcionales', async () => {
      // De la más nueva a la más vieja, como las devuelve la API; se dibujan de la más vieja a la más nueva.
      const elemento = await pintar([ejecucionResumen({ duracionMs: 1000 }), ejecucionResumen({ id: 'e2', duracionMs: 500 })]);

      const alturas = [...elemento.querySelectorAll('rect')].map((b) => Number(b.getAttribute('height')));
      expect(alturas[0]! / alturas[1]!).toBeCloseTo(0.5, 1);
    });

    it('sin ninguna duración conocida no dibuja nada', async () => {
      const elemento = await pintar([ejecucionResumen({ duracionMs: null })]);

      expect(elemento.querySelector('svg')).toBeNull();
    });

    it('cada barra lleva su título con la fecha y la duración', async () => {
      const elemento = await pintar([ejecucionResumen({ duracionMs: 12_400, programadaPara: new Date(2026, 11, 2, 9, 30, 0).toISOString() })]);

      expect(texto(elemento.querySelector('rect title'))).toBe('2 dic 2026, 09:30:00: 12.4 s');
    });
  });
});
