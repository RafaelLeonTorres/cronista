import { Component, computed, input } from '@angular/core';

import { duracion, fechaYHora } from '../core/formato';
import { EjecucionResumen } from '../core/modelos';

const ANCHO = 360;
const ALTO = 80;

interface Barra {
  x: number;
  y: number;
  ancho: number;
  alto: number;
  clase: string;
  titulo: string;
}

/**
 * Cuánto tardó cada una de las últimas ejecuciones de una tarea, de la más vieja a la más nueva, con el color de cómo terminó.
 * Es un complemento visual: la tabla del historial, justo debajo, tiene los mismos datos para los lectores de pantalla.
 */
@Component({
  selector: 'app-grafica-de-duraciones',
  template: `
    @if (barras().length > 0) {
      <svg class="grafica" [attr.viewBox]="'0 0 ' + ancho + ' ' + alto" aria-hidden="true" focusable="false" preserveAspectRatio="none">
        @for (barra of barras(); track barra.x) {
          <rect [class]="'barra ' + barra.clase" [attr.x]="barra.x" [attr.y]="barra.y" [attr.width]="barra.ancho" [attr.height]="barra.alto">
            <title>{{ barra.titulo }}</title>
          </rect>
        }
      </svg>
      <p class="pie">
        Las últimas {{ barras().length }} con duración conocida. La más larga: <strong>{{ masLarga() }}</strong>.
      </p>
    }
  `,
  styles: `
    :host {
      display: block;
    }

    .grafica {
      display: block;
      width: 100%;
      height: 5rem;
    }

    .barra {
      &.exitosa {
        fill: var(--barra-exitosa);
      }

      &.fallida {
        fill: var(--barra-fallida);
      }

      &.otra {
        fill: var(--barra-cancelada);
      }
    }

    .pie {
      margin: 4px 0 0;
      color: var(--sitio-ink-2);
      font-size: 0.85rem;
    }
  `,
})
export class GraficaDeDuraciones {
  /** De la más reciente a la más vieja, como las devuelve la API. */
  readonly ejecuciones = input.required<EjecucionResumen[]>();

  protected readonly ancho = ANCHO;
  protected readonly alto = ALTO;

  private readonly conDuracion = computed(() =>
    this.ejecuciones()
      .filter((e) => e.duracionMs !== null && e.duracionMs !== undefined)
      .slice(0, 30)
      .reverse(),
  );

  protected readonly masLarga = computed(() => duracion(Math.max(0, ...this.conDuracion().map((e) => e.duracionMs ?? 0))));

  protected readonly barras = computed<Barra[]>(() => {
    const lista = this.conDuracion();
    if (lista.length === 0) {
      return [];
    }

    const maximo = Math.max(1, ...lista.map((e) => e.duracionMs ?? 0));
    const paso = ANCHO / lista.length;
    const ancho = Math.max(2, paso * 0.7);
    return lista.map((ejecucion, i) => {
      const alto = Math.max(2, ((ejecucion.duracionMs ?? 0) / maximo) * (ALTO - 4));
      return {
        x: paso * i + (paso - ancho) / 2,
        y: ALTO - alto,
        ancho,
        alto,
        clase: ejecucion.estado === 'exitosa' ? 'exitosa' : ejecucion.estado === 'fallida' ? 'fallida' : 'otra',
        titulo: `${fechaYHora(ejecucion.programadaPara)}: ${duracion(ejecucion.duracionMs)}`,
      };
    });
  });
}
