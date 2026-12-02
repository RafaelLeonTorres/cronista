import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatIconRegistry } from '@angular/material/icon';
import { DomSanitizer } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';

import { ApiCronista } from '../core/api';
import { NUEVA_FUENTE_DE_EVENTOS } from '../core/eventos';
import { registrarIconos } from '../core/iconos';
import { provideIdioma } from '../core/idioma';
import { Reloj } from '../core/reloj';
import { FuenteFalsa } from './fuente-falsa';
import { TIPO_ESPERA, TIPO_HTTP, pagina, tarea } from './datos';

function metodosFalsos() {
  return {
    tipos: vi.fn().mockResolvedValue([TIPO_ESPERA, TIPO_HTTP]),
    vistaPreviaDeProgramacion: vi.fn().mockResolvedValue({ valida: true, errores: [], descripcion: 'Cada minuto', proximas: ['2026-12-02T12:01:00Z', '2026-12-02T12:02:00Z'] }),
    vistaPreviaDeReintentos: vi.fn().mockResolvedValue({ valida: true, errores: [], esperas: [{ despuesDelFallo: 1, baseSegundos: 5, minimaSegundos: 0, maximaSegundos: 5 }] }),
    tareas: vi.fn().mockResolvedValue(pagina([])),
    tarea: vi.fn().mockResolvedValue(tarea()),
    crearTarea: vi.fn().mockResolvedValue(tarea()),
    reemplazarTarea: vi.fn().mockResolvedValue(tarea()),
    borrarTarea: vi.fn().mockResolvedValue(undefined),
    pausar: vi.fn().mockResolvedValue(tarea({ activa: false })),
    reanudar: vi.fn().mockResolvedValue(tarea({ activa: true })),
    ejecutarAhora: vi.fn().mockResolvedValue({ id: 'e9', tareaId: 't1', estado: 'pendiente', origen: 'manual' }),
    ejecuciones: vi.fn().mockResolvedValue(pagina([])),
    ejecucion: vi.fn(),
    reintentar: vi.fn().mockResolvedValue(undefined),
    adelantar: vi.fn().mockResolvedValue(undefined),
    cancelar: vi.fn().mockResolvedValue(undefined),
    resumen: vi.fn(),
    serie: vi.fn(),
    trabajadores: vi.fn().mockResolvedValue([]),
    proximas: vi.fn().mockResolvedValue([]),
  };
}

/** La API que usan las pantallas, con una función de prueba por método y respuestas vacías por omisión; <c>cambios</c> reemplaza las que se quiera. */
export function apiFalsa(cambios: Partial<Record<keyof ApiCronista, unknown>> = {}) {
  return Object.assign(metodosFalsos(), cambios) as ReturnType<typeof metodosFalsos> & ApiCronista;
}

export interface EntornoDePrueba {
  api: ReturnType<typeof apiFalsa>;
  /** Las conexiones de eventos que abrió la app; la última es la vigente. */
  fuentes: FuenteFalsa[];
  /** La hora de la prueba: se mueve con <c>ahora.set(...)</c>. */
  ahora: ReturnType<typeof signal<number>>;
}

/**
 * Prepara TestBed para pintar una pantalla: la API falsa, el enrutador (para los enlaces), los íconos, el idioma, una conexión de
 * eventos falsa y un reloj que la prueba controla.
 */
export function prepararEntorno(api = apiFalsa(), horaInicial = Date.parse('2026-12-02T12:00:00Z')): EntornoDePrueba {
  // Varias pinturas en la misma prueba: cada una con su propio módulo.
  TestBed.resetTestingModule();
  const fuentes: FuenteFalsa[] = [];
  const ahora = signal(horaInicial);
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideIdioma(),
      { provide: ApiCronista, useValue: api },
      { provide: Reloj, useValue: { ahora } },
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
  // jsdom no trae estas dos; las pantallas las usan al llevar el foco a un aviso.
  HTMLElement.prototype.scrollIntoView = vi.fn();
  vi.stubGlobal('EventSource', { CONNECTING: 0, OPEN: 1, CLOSED: 2 });
  return { api, fuentes, ahora };
}

/** Deja que terminen las promesas pendientes y vuelve a pintar (la pantalla lee la API al crearse). */
export async function estabilizar(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }): Promise<void> {
  // Solo microtareas: así sirve también con los temporizadores falsos, donde un setTimeout no avanza solo.
  for (let vuelta = 0; vuelta < 5; vuelta++) {
    for (let microtarea = 0; microtarea < 5; microtarea++) {
      await Promise.resolve();
    }

    // Con temporizadores falsos Angular no termina de agendar su ciclo de detección y whenStable() no vuelve.
    if (!vi.isFakeTimers()) {
      await fixture.whenStable();
    }

    TestBed.tick();
    fixture.detectChanges();
  }
}

/** El texto de un elemento sin los espacios de la plantilla. */
export function texto(elemento: Element | null | undefined): string {
  return (elemento?.textContent ?? '').replace(/\s+/g, ' ').trim();
}
