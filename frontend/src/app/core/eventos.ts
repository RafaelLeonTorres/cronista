import { DOCUMENT, DestroyRef, Injectable, InjectionToken, inject, signal } from '@angular/core';
import { Observable, Subject } from 'rxjs';

import { CambioEnVivo } from './modelos';

export type EstadoDeLaConexion = 'conectando' | 'conectado' | 'reconectando';

/** Cómo se abre la conexión de eventos; las pruebas ponen una falsa. */
export const NUEVA_FUENTE_DE_EVENTOS = new InjectionToken<(url: string) => EventSource>('nueva-fuente-de-eventos', {
  providedIn: 'root',
  factory: () => (url: string) => new EventSource(url),
});

const TIPOS: readonly CambioEnVivo['tipo'][] = ['ejecuciones', 'tareas', 'trabajadores', 'reconectado'];
const ESPERA_INICIAL_MS = 1_000;
const ESPERA_MAXIMA_MS = 30_000;
/** Cuánto puede estar oculta la pestaña antes de soltar su conexión. */
const OCULTA_MS = 60_000;

/**
 * La conexión de eventos del servidor (SSE, <c>/api/eventos</c>). Los avisos solo dicen "algo cambió" (ejecuciones, tareas o
 * trabajadores, y a veces de qué tarea): las pantallas vuelven a pedir lo que muestran. El navegador reabre la conexión solo
 * cuando se cae; si la API la rechaza (un 503 por exceso de conexiones) la reabre este servicio, con espera creciente. Al
 * volver, emite un cambio <c>reconectado</c>: los avisos que cayeron mientras tanto se perdieron y hay que leer todo de nuevo.
 *
 * Una pestaña que lleva un minuto oculta suelta su conexión y la reabre al volver a verse (también con <c>reconectado</c>). Sin esto,
 * con HTTP/1.1, siete pestañas abiertas del panel agotan las seis conexiones que el navegador permite por servidor y la séptima
 * se queda en «Cargando…».
 */
@Injectable({ providedIn: 'root' })
export class ServicioDeEventos {
  private readonly crear = inject(NUEVA_FUENTE_DE_EVENTOS);
  private readonly documento = inject(DOCUMENT);
  private readonly cambios$ = new Subject<CambioEnVivo>();

  private fuente: EventSource | null = null;
  private temporizador: ReturnType<typeof setTimeout> | null = null;
  private espera = ESPERA_INICIAL_MS;
  private yaSeConecto = false;
  private detenido = false;
  private temporizadorDeOculta: ReturnType<typeof setTimeout> | null = null;
  private enPausa = false;

  readonly estado = signal<EstadoDeLaConexion>('conectando');

  /** Cada aviso de cambio que manda la API. */
  readonly cambios: Observable<CambioEnVivo> = this.cambios$.asObservable();

  constructor() {
    const alCambiarLaVisibilidad = () => this.alCambiarLaVisibilidad();
    this.documento.addEventListener('visibilitychange', alCambiarLaVisibilidad);
    inject(DestroyRef).onDestroy(() => {
      this.documento.removeEventListener('visibilitychange', alCambiarLaVisibilidad);
      this.detener();
    });
  }

  /** Abre la conexión. Se puede llamar varias veces: solo la primera hace algo. */
  iniciar(): void {
    if (this.fuente || this.temporizador) {
      return;
    }

    this.detenido = false;
    this.abrir();
  }

  detener(): void {
    this.detenido = true;
    this.cerrar();
  }

  private cerrar(): void {
    if (this.temporizador) {
      clearTimeout(this.temporizador);
      this.temporizador = null;
    }

    this.fuente?.close();
    this.fuente = null;
  }

  private alCambiarLaVisibilidad(): void {
    if (this.documento.hidden) {
      if (this.fuente && !this.temporizadorDeOculta) {
        this.temporizadorDeOculta = setTimeout(() => {
          this.temporizadorDeOculta = null;
          this.enPausa = true;
          this.cerrar();
        }, OCULTA_MS);
      }

      return;
    }

    if (this.temporizadorDeOculta) {
      clearTimeout(this.temporizadorDeOculta);
      this.temporizadorDeOculta = null;
    }

    if (this.enPausa && !this.detenido) {
      // Vuelve a verse: se reabre la conexión, y al estar lista las pantallas leen todo de nuevo.
      this.enPausa = false;
      this.espera = ESPERA_INICIAL_MS;
      this.estado.set('reconectando');
      this.abrir();
    }
  }

  private abrir(): void {
    const fuente = this.crear('/api/eventos');
    this.fuente = fuente;

    fuente.addEventListener('listo', () => {
      this.estado.set('conectado');
      this.espera = ESPERA_INICIAL_MS;
      if (this.yaSeConecto) {
        // Se perdió la conexión y volvió: lo que cambió mientras tanto no avisó.
        this.cambios$.next({ tipo: 'reconectado' });
      }

      this.yaSeConecto = true;
    });

    for (const tipo of TIPOS) {
      fuente.addEventListener(tipo, (evento) => this.cambios$.next(this.leer(tipo, evento)));
    }

    fuente.addEventListener('error', () => {
      this.estado.set('reconectando');
      // Con la conexión cerrada para siempre (la API respondió con un error) el navegador no reintenta: lo hacemos nosotros.
      if (fuente.readyState === EventSource.CLOSED && !this.detenido) {
        fuente.close();
        this.fuente = null;
        this.temporizador = setTimeout(() => {
          this.temporizador = null;
          if (!this.detenido) {
            this.abrir();
          }
        }, this.espera);
        this.espera = Math.min(ESPERA_MAXIMA_MS, this.espera * 2);
      }
    });
  }

  private leer(tipo: CambioEnVivo['tipo'], evento: Event): CambioEnVivo {
    try {
      const datos = JSON.parse((evento as MessageEvent<string>).data) as { j?: string };
      return datos.j ? { tipo, tarea: datos.j } : { tipo };
    } catch {
      return { tipo };
    }
  }
}
