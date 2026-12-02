import { Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { MatAnchor, MatButton, MatIconButton } from '@angular/material/button';
import { MatFormField, MatLabel } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';

import { InsigniaDeEstado } from '../../compartido/insignia-de-estado';
import { Paginacion } from '../../compartido/paginacion';
import { ApiCronista } from '../../core/api';
import { valorDe } from '../../core/dom';
import { recargarEnVivo } from '../../core/en-vivo';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { fechaYHora, numero, tiempoRelativo } from '../../core/formato';
import { DescripcionDeTipo, FiltroDeTareas, Pagina, TareaResumen } from '../../core/modelos';
import { Reloj } from '../../core/reloj';
import { retrasada } from '../../core/senales';

const TAMANO = 25;

@Component({
  selector: 'app-lista-de-tareas',
  imports: [InsigniaDeEstado, MatAnchor, MatButton, MatFormField, MatIcon, MatIconButton, MatInput, MatLabel, MatOption, MatSelect, Paginacion, RouterLink],
  template: `
    <div class="pagina">
      <div class="encabezado-de-pagina">
        <div>
          <h1>Tareas</h1>
          <p>Lo que se programa, con su próxima hora y cómo le ha ido.</p>
        </div>
        <a matButton="filled" routerLink="/tareas/nueva"><mat-icon svgIcon="agregar" aria-hidden="true" />Nueva tarea</a>
      </div>

      <form class="filtros" role="search" aria-label="Filtrar tareas" (submit)="$event.preventDefault()">
        <mat-form-field appearance="outline" class="buscar">
          <mat-label>Buscar por nombre o descripción</mat-label>
          <input matInput type="search" [value]="texto()" (input)="cambiarTexto($event)" autocomplete="off" />
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Tipo</mat-label>
          <mat-select [value]="tipo()" (selectionChange)="cambiarTipo($event.value)">
            <mat-option value="">Todos</mat-option>
            @for (tipoDeTarea of tipos(); track tipoDeTarea.tipo) {
              <mat-option [value]="tipoDeTarea.tipo">{{ tipoDeTarea.nombre }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Estado</mat-label>
          <mat-select [value]="estado()" (selectionChange)="cambiarEstado($event.value)">
            <mat-option value="">Todas</mat-option>
            <mat-option value="activa">Activas</mat-option>
            <mat-option value="pausada">Pausadas</mat-option>
          </mat-select>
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
          <div class="tarjeta vacio">
            <p>No hay tareas con esos filtros.</p>
            <a matButton="outlined" routerLink="/tareas/nueva">Crear una tarea</a>
          </div>
        } @else {
          <div class="tarjeta tabla-contenedora">
            <table class="tabla apilada">
              <caption class="solo-lectores">Tareas</caption>
              <thead>
                <tr>
                  <th scope="col">Tarea</th>
                  <th scope="col">Tipo</th>
                  <th scope="col">Programación</th>
                  <th scope="col">Próxima</th>
                  <th scope="col">Última ejecución</th>
                  <th scope="col" class="num">Éxito (7 días)</th>
                  <th scope="col"><span class="solo-lectores">Acciones</span></th>
                </tr>
              </thead>
              <tbody>
                @for (tarea of pagina.elementos; track tarea.id) {
                  <tr [class.pausada]="!tarea.activa">
                    <td data-etiqueta="Tarea">
                      <a class="nombre" [routerLink]="['/tareas', tarea.id]">{{ tarea.nombre }}</a>
                      @if (!tarea.activa) {
                        <span class="chip pausada-chip">Pausada</span>
                      }
                      @if (tarea.esDelSistema) {
                        <span class="chip">Sistema</span>
                      }
                      @if (tarea.descripcion) {
                        <span class="secundario descripcion">{{ tarea.descripcion }}</span>
                      }
                    </td>
                    <td data-etiqueta="Tipo"><span class="chip">{{ tarea.tipo }}</span></td>
                    <td data-etiqueta="Programación">{{ tarea.programacionEnPalabras }}</td>
                    <td data-etiqueta="Próxima">
                      @if (tarea.proximaEjecucion) {
                        <span [attr.title]="completa(tarea.proximaEjecucion)">{{ relativo(tarea.proximaEjecucion) }}</span>
                      } @else {
                        <span class="secundario">{{ tarea.activa ? 'Sin próxima ejecución' : 'En pausa' }}</span>
                      }
                    </td>
                    <td data-etiqueta="Última ejecución">
                      @if (tarea.ultima; as ultima) {
                        <a [routerLink]="['/ejecuciones', ultima.id]" class="enlace-de-estado">
                          <app-estado [estado]="ultima.estado" />
                        </a>
                        <span class="secundario" [attr.title]="completa(ultima.terminadaEn ?? ultima.programadaPara)">
                          {{ relativo(ultima.terminadaEn ?? ultima.programadaPara) }}
                        </span>
                      } @else {
                        <span class="secundario">Todavía ninguna</span>
                      }
                    </td>
                    <td data-etiqueta="Éxito (7 días)" class="num">
                      @if (tarea.terminadas7Dias > 0) {
                        {{ porcentajeDe(tarea) }}
                        <span class="secundario">{{ numero(tarea.exitosas7Dias) }} de {{ numero(tarea.terminadas7Dias) }}</span>
                      } @else {
                        <span class="secundario">—</span>
                      }
                    </td>
                    <td data-etiqueta="" class="acciones-de-fila">
                      <div class="acciones">
                        <button
                          matIconButton
                          type="button"
                          [disabled]="ocupadas().has(tarea.id)"
                          [attr.aria-label]="'Ejecutar ahora «' + tarea.nombre + '»'"
                          title="Ejecutar ahora"
                          (click)="ejecutarAhora(tarea)"
                        >
                          <mat-icon svgIcon="rayo" aria-hidden="true" />
                        </button>
                        <button
                          matIconButton
                          type="button"
                          [disabled]="ocupadas().has(tarea.id)"
                          [attr.aria-label]="(tarea.activa ? 'Pausar «' : 'Reanudar «') + tarea.nombre + '»'"
                          [attr.title]="tarea.activa ? 'Pausar' : 'Reanudar'"
                          (click)="alternarActiva(tarea)"
                        >
                          <mat-icon [svgIcon]="tarea.activa ? 'pausar' : 'reanudar'" aria-hidden="true" />
                        </button>
                      </div>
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

    .buscar {
      flex: 1 1 18rem;
    }

    .tabla-contenedora {
      padding: 4px 8px;
    }

    tr.pausada td:not(.acciones-de-fila) {
      opacity: 0.8;
    }

    .descripcion {
      max-width: 38ch;
    }

    .chip {
      margin-left: 6px;
    }

    .enlace-de-estado {
      display: inline-block;
      text-decoration: none;
    }

    .acciones-de-fila {
      white-space: nowrap;
    }

    .acciones {
      gap: 0;
    }
  `,
})
export class ListaDeTareas {
  private readonly api = inject(ApiCronista);
  private readonly router = inject(Router);
  private readonly avisos = inject(MatSnackBar);
  protected readonly reloj = inject(Reloj);

  protected readonly texto = signal('');
  protected readonly tipo = signal('');
  protected readonly estado = signal<'activa' | 'pausada' | ''>('');
  protected readonly pagina = signal(1);

  protected readonly tipos = signal<DescripcionDeTipo[]>([]);
  protected readonly datos = signal<Pagina<TareaResumen> | null>(null);
  protected readonly error = signal<ErrorApi | null>(null);
  protected readonly cargando = signal(true);
  protected readonly ocupadas = signal<ReadonlySet<string>>(new Set());

  /** El texto del buscador solo se manda a la API cuando se deja de escribir. */
  private readonly textoRetrasado = retrasada(this.texto, 300);
  private lectura = 0;

  constructor() {
    this.api.tipos().then(
      (tipos) => this.tipos.set(tipos),
      () => undefined,
    );

    effect(() => {
      const filtro: FiltroDeTareas = {
        texto: this.textoRetrasado(),
        tipo: this.tipo(),
        estado: this.estado(),
        pagina: this.pagina(),
        tamano: TAMANO,
      };
      untracked(() => void this.cargar(filtro));
    });

    recargarEnVivo(() => void this.cargar(this.filtroActual()));
    const temporizador = setInterval(() => void this.cargar(this.filtroActual()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }

  protected cambiarTexto(evento: Event): void {
    this.pagina.set(1);
    this.texto.set(valorDe(evento));
  }

  protected cambiarTipo(tipo: string): void {
    this.pagina.set(1);
    this.tipo.set(tipo);
  }

  protected cambiarEstado(estado: 'activa' | 'pausada' | ''): void {
    this.pagina.set(1);
    this.estado.set(estado);
  }

  protected irALaPagina(pagina: number): void {
    this.pagina.set(pagina);
  }

  protected async ejecutarAhora(tarea: TareaResumen): Promise<void> {
    await this.accion(tarea, async () => {
      const creada = await this.api.ejecutarAhora(tarea.id);
      this.avisos
        .open(`Se pidió ejecutar «${tarea.nombre}».`, 'Ver', { duration: 8000 })
        .onAction()
        .subscribe(() => void this.router.navigate(['/ejecuciones', creada.id]));
    });
  }

  protected async alternarActiva(tarea: TareaResumen): Promise<void> {
    await this.accion(tarea, async () => {
      await (tarea.activa ? this.api.pausar(tarea.id) : this.api.reanudar(tarea.id));
      this.avisos.open(tarea.activa ? `«${tarea.nombre}» quedó en pausa.` : `«${tarea.nombre}» se reanudó.`, undefined, { duration: 4000 });
      await this.cargar(this.filtroActual());
    });
  }

  private async accion(tarea: TareaResumen, hacer: () => Promise<void>): Promise<void> {
    this.ocupadas.update((ids) => new Set(ids).add(tarea.id));
    try {
      await hacer();
      this.error.set(null);
    } catch (excepcion) {
      this.error.set(aErrorApi(excepcion));
    } finally {
      this.ocupadas.update((ids) => {
        const otras = new Set(ids);
        otras.delete(tarea.id);
        return otras;
      });
    }
  }

  private filtroActual(): FiltroDeTareas {
    return { texto: this.textoRetrasado(), tipo: this.tipo(), estado: this.estado(), pagina: this.pagina(), tamano: TAMANO };
  }

  private async cargar(filtro: FiltroDeTareas): Promise<void> {
    const lectura = ++this.lectura;
    try {
      const pagina = await this.api.tareas(filtro);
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

  protected relativo(fecha: string | null | undefined): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
  }

  protected completa(fecha: string | null | undefined): string {
    return fechaYHora(fecha);
  }

  protected numero(valor: number): string {
    return numero(valor);
  }

  protected porcentajeDe(tarea: TareaResumen): string {
    return `${Math.round((100 * tarea.exitosas7Dias) / tarea.terminadas7Dias)} %`;
  }
}
