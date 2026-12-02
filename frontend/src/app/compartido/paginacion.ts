import { Component, computed, input, output } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';

import { numero } from '../core/formato';

/** Anterior y siguiente, con "Mostrando 26 a 50 de 63". */
@Component({
  selector: 'app-paginacion',
  imports: [MatButton, MatIcon],
  template: `
    @if (total() > 0) {
      <nav class="paginacion" aria-label="Páginas">
        <p class="rango" role="status">Mostrando {{ desde() }} a {{ hasta() }} de {{ numeroDe(total()) }}</p>
        <div class="botones">
          <button matButton="outlined" type="button" [disabled]="pagina() <= 1" (click)="cambia.emit(pagina() - 1)">
            <mat-icon svgIcon="atras" aria-hidden="true" />Anterior
          </button>
          <button matButton="outlined" type="button" [disabled]="hasta() >= total()" (click)="cambia.emit(pagina() + 1)">
            Siguiente<mat-icon svgIcon="siguiente" iconPositionEnd aria-hidden="true" />
          </button>
        </div>
      </nav>
    }
  `,
  styles: `
    .paginacion {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 16px;
      align-items: center;
      justify-content: space-between;
      margin-top: 12px;
    }

    .rango {
      margin: 0;
      color: var(--sitio-ink-2);
      font-variant-numeric: tabular-nums;
    }

    .botones {
      display: flex;
      gap: 8px;
    }
  `,
})
export class Paginacion {
  readonly pagina = input.required<number>();
  readonly tamano = input.required<number>();
  readonly total = input.required<number>();
  readonly cambia = output<number>();

  protected readonly desde = computed(() => (this.pagina() - 1) * this.tamano() + 1);
  protected readonly hasta = computed(() => Math.min(this.total(), this.pagina() * this.tamano()));

  protected numeroDe(valor: number): string {
    return numero(valor);
  }
}
