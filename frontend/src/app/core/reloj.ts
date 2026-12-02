import { DestroyRef, Injectable, inject, signal } from '@angular/core';

/**
 * La hora de ahora, que avanza cada segundo. Lo que cuenta hacia atrás (la espera de un reintento, "en 5 minutos") lee
 * <c>ahora()</c> y se actualiza solo. Las pruebas la reemplazan por una que controlan.
 */
@Injectable({ providedIn: 'root' })
export class Reloj {
  /** Milisegundos desde 1970. */
  readonly ahora = signal(Date.now());

  constructor() {
    const temporizador = setInterval(() => this.ahora.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }
}
