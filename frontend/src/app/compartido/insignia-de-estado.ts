import { Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';

import { ESTADOS_DE_EJECUCION, ESTADOS_DE_INTENTO, PresentacionDeEstado } from '../core/estados';
import { EstadoDeEjecucion, EstadoDeIntento } from '../core/modelos';

/** El estado de una ejecución (o de un intento) con su ícono y su texto: el color solo refuerza. */
@Component({
  selector: 'app-estado',
  imports: [MatIcon],
  template: `
    <span [class]="'estado ' + presentacion().clase" [attr.title]="presentacion().descripcion">
      <mat-icon [svgIcon]="presentacion().icono" aria-hidden="true" />{{ presentacion().texto }}
    </span>
  `,
})
export class InsigniaDeEstado {
  readonly estado = input.required<EstadoDeEjecucion | EstadoDeIntento>();

  /** Un intento tiene sus propios estados (exitoso, fallido, tiempo agotado...). */
  readonly de = input<'ejecucion' | 'intento'>('ejecucion');

  protected readonly presentacion = computed<PresentacionDeEstado>(() => {
    const tabla: Readonly<Record<string, PresentacionDeEstado>> = this.de() === 'intento' ? ESTADOS_DE_INTENTO : ESTADOS_DE_EJECUCION;
    return tabla[this.estado()] ?? { texto: this.estado(), icono: 'informacion', clase: 'pendiente', descripcion: '' };
  });
}
