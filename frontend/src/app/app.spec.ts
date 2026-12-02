import { TestBed } from '@angular/core/testing';
import { MatIconRegistry } from '@angular/material/icon';
import { DomSanitizer } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';

import { App } from './app';
import { NUEVA_FUENTE_DE_EVENTOS } from './core/eventos';
import { registrarIconos } from './core/iconos';
import { FuenteFalsa } from './testing/fuente-falsa';
import { texto } from './testing/configurar';

describe('App', () => {
  let fuentes: FuenteFalsa[];

  beforeEach(() => {
    fuentes = [];
    vi.stubGlobal('EventSource', { CONNECTING: 0, OPEN: 1, CLOSED: 2 });
    vi.stubGlobal(
      'matchMedia',
      vi.fn().mockReturnValue({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn() }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: NUEVA_FUENTE_DE_EVENTOS,
          useValue: (url: string) => {
            const fuente = new FuenteFalsa(url);
            fuentes.push(fuente);
            return fuente as unknown as EventSource;
          },
        },
      ],
    });
    registrarIconos(TestBed.inject(MatIconRegistry), TestBed.inject(DomSanitizer));
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.clear();
    delete document.documentElement.dataset['tema'];
  });

  function pintar() {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    return { fixture, elemento: fixture.nativeElement as HTMLElement };
  }

  it('abre la conexión de eventos al arrancar', () => {
    pintar();

    expect(fuentes.map((f) => f.url)).toEqual(['/api/eventos']);
  });

  it('tiene la navegación principal con las tres pantallas', () => {
    const { elemento } = pintar();

    const enlaces = [...elemento.querySelectorAll('nav[aria-label="Principal"] a')];
    expect(enlaces.map((a) => texto(a))).toEqual(['Resumen', 'Tareas', 'Historial']);
    expect(enlaces.map((a) => a.getAttribute('href'))).toEqual(['/', '/tareas', '/historial']);
  });

  it('el enlace de la marca vuelve al resumen y dice a dónde lleva', () => {
    const { elemento } = pintar();

    const marca = elemento.querySelector('a.marca')!;
    expect(marca.getAttribute('href')).toBe('/');
    expect(marca.getAttribute('aria-label')).toBe('Cronista, ir al resumen');
  });

  it('el indicador de conexión cambia con la conexión y lo dice con texto', () => {
    const { fixture, elemento } = pintar();
    const indicador = () => elemento.querySelector('.conexion')!;
    expect(texto(indicador())).toBe('Conectando…');

    fuentes[0]!.emitir('listo');
    fixture.detectChanges();
    expect(texto(indicador())).toBe('En vivo');
    expect(indicador().getAttribute('data-estado')).toBe('conectado');

    fuentes[0]!.emitir('error');
    fixture.detectChanges();
    expect(texto(indicador())).toBe('Reconectando…');
    expect(indicador().getAttribute('data-estado')).toBe('reconectando');
  });

  it('el botón del tema dice a cuál se cambia, y lo cambia y lo recuerda', () => {
    const { fixture, elemento } = pintar();
    const boton = () => elemento.querySelector<HTMLButtonElement>('button.tema')!;
    expect(boton().getAttribute('aria-label')).toBe('Cambiar al tema oscuro');

    boton().click();
    fixture.detectChanges();

    expect(document.documentElement.dataset['tema']).toBe('oscuro');
    expect(boton().getAttribute('aria-label')).toBe('Cambiar al tema claro');
    expect(localStorage.getItem('cronista.tema')).toBe('oscuro');

    boton().click();
    fixture.detectChanges();
    expect(document.documentElement.dataset['tema']).toBe('claro');
  });

  it('el enlace de «saltar al contenido» lleva el foco al contenido principal sin cambiar de ruta', () => {
    const { elemento } = pintar();

    elemento.querySelector<HTMLAnchorElement>('a.saltar')!.click();

    expect(document.activeElement).toBe(elemento.querySelector('main'));
    expect(elemento.querySelector('main')!.getAttribute('id')).toBe('contenido');
  });

  it('el pie enlaza al código y avisa que se abre en otra pestaña', () => {
    const { elemento } = pintar();

    const enlace = elemento.querySelector<HTMLAnchorElement>('footer a')!;
    expect(enlace.getAttribute('href')).toBe('https://github.com/RafaelLeonTorres/cronista');
    expect(enlace.getAttribute('target')).toBe('_blank');
    expect(enlace.getAttribute('rel')).toBe('noopener noreferrer');
    expect(enlace.getAttribute('aria-label')).toContain('se abre en otra pestaña');
  });
});
