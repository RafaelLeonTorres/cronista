import { Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { MatFormField, MatLabel } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { RouterLink } from '@angular/router';

import { InsigniaDeEstado } from '../../compartido/insignia-de-estado';
import { Paginacion } from '../../compartido/paginacion';
import { ApiCronista } from '../../core/api';
import { valorDe } from '../../core/dom';
import { recargarEnVivo } from '../../core/en-vivo';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { ESTADOS_DE_EJECUCION, ORIGENES, TODOS_LOS_ESTADOS } from '../../core/estados';
import { duracion, fechaYHora, tiempoRelativo } from '../../core/formato';
import { EjecucionResumen, EstadoDeEjecucion, FiltroDeEjecuciones, Pagina, TareaResumen } from '../../core/modelos';
import { Reloj } from '../../core/reloj';

const TAMANO = 25;

@Component({
  selector: 'app-historial',
  imports: [InsigniaDeEstado, MatFormField, MatIcon, MatInput, MatLabel, MatOption, MatSelect, Paginacion, RouterLink],
  template: `
    <div class="pagina">
      <div class="encabezado-de-pagina">
        <div>
          <h1>Historial</h1>
          <p>Todas las ejecuciones, de la más reciente a la más vieja.</p>
        </div>
      </div>

      <form class="filtros" role="search" aria-label="Filtrar ejecuciones" (submit)="$event.preventDefault()">
        <mat-form-field appearance="outline">
          <mat-label>Estado</mat-label>
          <mat-select multiple [value]="estados()" (selectionChange)="cambiarEstados($event.value)">
            @for (estado of todosLosEstados; track estado) {
              <mat-option [value]="estado">{{ textoDe(estado) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Tarea</mat-label>
          <mat-select [value]="tareaId()" (selectionChange)="cambiarTarea($event.value)">
            <mat-option value="">Todas</mat-option>
            @for (tarea of tareas(); track tarea.id) {
              <mat-option [value]="tarea.id">{{ tarea.nombre }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Desde</mat-label>
          <input matInput type="date" [value]="desde()" (input)="cambiarDesde($event)" />
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Hasta</mat-label>
          <input matInput type="date" [value]="hasta()" (input)="cambiarHasta($event)" />
        </mat-form-field>
      </form>

      @if (error(); as fallo) {
        <div class="alerta error" role="alert">
          <mat-icon svgIcon="error" aria-hidden="true" />
          <div>
            <p><strong>{{ fallo.titulo }}</strong></p>
            @if (fallo.detalle) {
              <p>{{ fallo.detalle }}</p>
            }
          </div>
        </div>
      }

      @if (datos(); as pagina) {
        @if (pagina.elementos.length === 0) {
          <p class="tarjeta vacio">No hay ejecuciones con esos filtros.</p>
        } @else {
          <div class="tarjeta tabla-contenedora">
            <table class="tabla apilada">
              <caption class="solo-lectores">Ejecuciones</caption>
              <thead>
                <tr>
                  <th scope="col">Estado</th>
                  <th scope="col">Tarea</th>
                  <th scope="col">Origen</th>
                  <th scope="col">Programada para</th>
                  <th scope="col" class="num">Duración</th>
                  <th scope="col" class="num">Intentos</th>
                  <th scope="col">Detalle</th>
                </tr>
              </thead>
              <tbody>
                @for (ejecucion of pagina.elementos; track ejecucion.id) {
                  <tr>
                    <td data-etiqueta="Estado">
                      <a class="enlace-de-estado" [routerLink]="['/ejecuciones', ejecucion.id]">
                        <app-estado [estado]="ejecucion.estado" />
                        <span class="solo-lectores">: ver la ejecución de {{ ejecucion.tareaNombre }}</span>
                      </a>
                    </td>
                    <td data-etiqueta="Tarea">
                      <a class="nombre" [routerLink]="['/tareas', ejecucion.tareaId]">{{ ejecucion.tareaNombre }}</a>
                    </td>
                    <td data-etiqueta="Origen">{{ origenDe(ejecucion.origen) }}</td>
                    <td data-etiqueta="Programada para">
                      <span [attr.title]="completa(ejecucion.programadaPara)">{{ completa(ejecucion.programadaPara) }}</span>
                      <span class="secundario">{{ relativo(ejecucion.programadaPara) }}</span>
                    </td>
                    <td data-etiqueta="Duración" class="num">{{ duracionDe(ejecucion.duracionMs) }}</td>
                    <td data-etiqueta="Intentos" class="num">{{ ejecucion.intentosHechos }} de {{ ejecucion.intentosMaximos }}</td>
                    <td data-etiqueta="Detalle" class="detalle">
                      @if (ejecucion.mensaje ?? ejecucion.nota; as mensaje) {
                        <span class="recortado" [attr.title]="mensaje">{{ mensaje }}</span>
                      } @else {
                        <span class="secundario">—</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <app-paginacion [pagina]="pagina.numeroDePagina" [tamano]="pagina.tamano" [total]="pagina.total" (cambia)="irALaPagina($event)" />
        }
      } @else if (cargando()) {
        <p class="vacio" role="status" aria-busy="true">Cargando…</p>
      }
    </div>
  `,
  styles: `
    .filtros {
      display: flex;
      flex-wrap: wrap;
      gap: 0 16px;
    }

    .enlace-de-estado {
      text-decoration: none;
    }

    .detalle {
      max-width: 42ch;
      overflow-wrap: anywhere;
    }

    /* El mensaje completo está en la página de la ejecución; en la lista bastan tres renglones. */
    .recortado {
      display: -webkit-box;
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 3;
      line-clamp: 3;
      overflow: hidden;
    }
  `,
})
export class Historial {
  private readonly api = inject(ApiCronista);
  protected readonly reloj = inject(Reloj);

  protected readonly todosLosEstados = TODOS_LOS_ESTADOS;
  protected readonly estados = signal<EstadoDeEjecucion[]>([]);
  protected readonly tareaId = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly pagina = signal(1);

  protected readonly tareas = signal<TareaResumen[]>([]);
  protected readonly datos = signal<Pagina<EjecucionResumen> | null>(null);
  protected readonly error = signal<ErrorApi | null>(null);
  protected readonly cargando = signal(true);

  private lectura = 0;

  constructor() {
    // Para el filtro por tarea: hasta cien, por nombre.
    this.api.tareas({ tamano: 100 }).then(
      (pagina) => this.tareas.set(pagina.elementos),
      () => undefined,
    );

    effect(() => {
      const filtro = this.filtroActual();
      untracked(() => void this.cargar(filtro));
    });

    recargarEnVivo(() => void this.cargar(this.filtroActual()), (cambio) => cambio.tipo === 'ejecuciones');
    const temporizador = setInterval(() => void this.cargar(this.filtroActual()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }

  protected cambiarEstados(estados: EstadoDeEjecucion[]): void {
    this.pagina.set(1);
    this.estados.set(estados);
  }

  protected cambiarTarea(id: string): void {
    this.pagina.set(1);
    this.tareaId.set(id);
  }

  protected cambiarDesde(evento: Event): void {
    this.pagina.set(1);
    this.desde.set(valorDe(evento));
  }

  protected cambiarHasta(evento: Event): void {
    this.pagina.set(1);
    this.hasta.set(valorDe(evento));
  }

  protected irALaPagina(pagina: number): void {
    this.pagina.set(pagina);
  }

  private filtroActual(): FiltroDeEjecuciones {
    return {
      tareaId: this.tareaId() || undefined,
      estados: this.estados().length > 0 ? this.estados() : undefined,
      // Las fechas se escriben en la zona del navegador: "desde" es el comienzo de ese día y "hasta", el comienzo del día siguiente.
      desde: this.desde() ? new Date(`${this.desde()}T00:00:00`).toISOString() : undefined,
      hasta: this.hasta() ? this.finDelDia(this.hasta()) : undefined,
      pagina: this.pagina(),
      tamano: TAMANO,
    };
  }

  private finDelDia(fecha: string): string {
    const dia = new Date(`${fecha}T00:00:00`);
    dia.setDate(dia.getDate() + 1);
    return dia.toISOString();
  }

  private async cargar(filtro: FiltroDeEjecuciones): Promise<void> {
    const lectura = ++this.lectura;
    try {
      const pagina = await this.api.ejecuciones(filtro);
      if (lectura === this.lectura) {
        this.datos.set(pagina);
        this.error.set(null);
      }
    } catch (excepcion) {
      if (lectura === this.lectura) {
        this.error.set(aErrorApi(excepcion));
      }
    } finally {
      if (lectura === this.lectura) {
        this.cargando.set(false);
      }
    }
  }

  protected textoDe(estado: EstadoDeEjecucion): string {
    return ESTADOS_DE_EJECUCION[estado].texto;
  }

  protected origenDe(origen: string): string {
    return ORIGENES[origen] ?? origen;
  }

  protected relativo(fecha: string): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
  }

  protected completa(fecha: string): string {
    return fechaYHora(fecha);
  }

  protected duracionDe(ms: number | null | undefined): string {
    return duracion(ms);
  }
}
