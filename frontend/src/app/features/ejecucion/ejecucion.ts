import { Component, DestroyRef, ElementRef, Injector, afterNextRender, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';

import { InsigniaDeEstado } from '../../compartido/insignia-de-estado';
import { ApiCronista } from '../../core/api';
import { recargarEnVivo } from '../../core/en-vivo';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { ORIGENES } from '../../core/estados';
import { cuentaRegresiva, describirReintentos, duracion, fechaYHora, hora, segundos, tiempoRelativo } from '../../core/formato';
import { EjecucionDetalle, IntentoDetalle } from '../../core/modelos';
import { Reloj } from '../../core/reloj';

@Component({
  selector: 'app-ejecucion',
  imports: [InsigniaDeEstado, MatAnchor, MatButton, MatIcon, RouterLink],
  template: `
    <div class="pagina">
      <nav aria-label="Ruta de navegación" class="migas">
        @if (detalle(); as d) {
          <a [routerLink]="['/tareas', d.ejecucion.tareaId]"><mat-icon svgIcon="atras" aria-hidden="true" />{{ d.ejecucion.tareaNombre }}</a>
        } @else {
          <a routerLink="/historial"><mat-icon svgIcon="atras" aria-hidden="true" />Historial</a>
        }
      </nav>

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

      @if (noExiste()) {
        <div class="tarjeta vacio">
          <p>No existe esa ejecución. Puede que el historial ya la haya purgado.</p>
          <a matButton="outlined" routerLink="/historial">Ir al historial</a>
        </div>
      } @else if (detalle(); as d) {
        <div class="encabezado-de-pagina">
          <div>
            <h1>Ejecución de «{{ d.ejecucion.tareaNombre }}»</h1>
            <p class="estado-y-fecha">
              <app-estado [estado]="d.ejecucion.estado" />
              <span>{{ fecha(d.ejecucion.programadaPara) }}</span>
            </p>
          </div>
          <div class="acciones">
            @if (d.puedeReintentar) {
              <button matButton="filled" type="button" [disabled]="ocupada()" (click)="reintentar()">
                <mat-icon svgIcon="reintentar" aria-hidden="true" />Reintentar
              </button>
            }
            @if (d.puedeAdelantar) {
              <button matButton="outlined" type="button" [disabled]="ocupada()" (click)="adelantar()">
                <mat-icon svgIcon="rayo" aria-hidden="true" />Reintentar ya
              </button>
            }
            @if (d.puedeCancelar) {
              <button matButton="outlined" type="button" class="peligro" [disabled]="ocupada()" (click)="pedirCancelar()">
                <mat-icon svgIcon="cancelar" aria-hidden="true" />Cancelar
              </button>
            }
          </div>
        </div>

        @if (confirmandoCancelacion()) {
          <div class="alerta aviso" role="alertdialog" aria-labelledby="titulo-cancelar" aria-describedby="texto-cancelar">
            <mat-icon svgIcon="advertencia" aria-hidden="true" />
            <div>
              <p id="titulo-cancelar"><strong>¿Cancelar esta ejecución?</strong></p>
              <p id="texto-cancelar">
                Si un trabajador la está corriendo, corta el intento en cuanto pueda; si espera su turno o un reintento, se descarta.
              </p>
              <div class="acciones">
                <button matButton="filled" type="button" class="peligro-relleno" [disabled]="ocupada()" (click)="confirmarCancelacion()">
                  Sí, cancelar
                </button>
                <button matButton="outlined" type="button" #conservar (click)="descartarCancelacion()">No, dejarla</button>
              </div>
            </div>
          </div>
        }

        @if (d.cancelacionSolicitada && d.ejecucion.estado === 'en_curso') {
          <p class="alerta info" role="status">
            <mat-icon svgIcon="informacion" aria-hidden="true" />
            <span>Ya se pidió cancelarla: el trabajador corta el intento en cuanto pueda.</span>
          </p>
        }

        @if (d.ejecucion.estado === 'esperando_reintento' && d.siguienteIntentoEn; as siguiente) {
          <div class="alerta aviso" role="status">
            <mat-icon svgIcon="reloj" aria-hidden="true" />
            <div>
              <p>
                <strong>El intento {{ d.ejecucion.intentosHechos + 1 }} de {{ d.ejecucion.intentosMaximos }} empieza en
                  <span class="cuenta">{{ cuenta(siguiente) }}</span></strong>
              </p>
              <p>{{ fecha(siguiente) }} ({{ relativo(siguiente) }}).</p>
            </div>
          </div>
        }

        <div class="columnas">
          <section class="tarjeta" aria-labelledby="h-resumen">
            <h2 id="h-resumen">Resumen</h2>
            <dl class="datos">
              <div>
                <dt>Origen</dt>
                <dd>{{ origenDe(d.ejecucion.origen) }}</dd>
              </div>
              <div>
                <dt>Programada para</dt>
                <dd>{{ fecha(d.ejecucion.programadaPara) }}</dd>
              </div>
              <div>
                <dt>Empezó</dt>
                <dd>{{ d.ejecucion.iniciadaEn ? fecha(d.ejecucion.iniciadaEn) : 'Todavía no' }}</dd>
              </div>
              <div>
                <dt>Terminó</dt>
                <dd>{{ d.ejecucion.terminadaEn ? fecha(d.ejecucion.terminadaEn) : 'Todavía no' }}</dd>
              </div>
              <div>
                <dt>Duración</dt>
                <dd>{{ duracionDe(d.ejecucion.duracionMs) }}</dd>
              </div>
              <div>
                <dt>Intentos</dt>
                <dd>{{ d.ejecucion.intentosHechos }} de {{ d.ejecucion.intentosMaximos }} ({{ d.ejecucion.fallos }} {{ d.ejecucion.fallos === 1 ? 'fallo' : 'fallos' }})</dd>
              </div>
              @if (d.ejecucion.trabajadorId) {
                <div>
                  <dt>Trabajador</dt>
                  <dd><code>{{ d.ejecucion.trabajadorId }}</code></dd>
                </div>
              }
              @if (d.ejecucion.mensaje ?? d.ejecucion.nota; as mensaje) {
                <div class="ancho">
                  <dt>{{ d.ejecucion.mensaje ? 'Resultado' : 'Nota' }}</dt>
                  <dd>{{ mensaje }}</dd>
                </div>
              }
            </dl>
          </section>

          <section class="tarjeta" aria-labelledby="h-politica">
            <h2 id="h-politica">Cómo se reintenta</h2>
            <p>{{ politica(d) }}</p>
            <p class="secundario">Tiempo límite de cada intento: {{ segundosDe(d.tiempoLimiteSegundos) }}.</p>
          </section>
        </div>

        <section class="tarjeta" aria-labelledby="h-intentos">
          <h2 id="h-intentos">Intentos</h2>
          @if (d.intentos.length === 0) {
            <p class="vacio">Todavía no hay intentos: {{ d.ejecucion.estado === 'omitida' ? 'esta ejecución se omitió a propósito.' : 'ningún trabajador la ha tomado.' }}</p>
          } @else {
            <ol class="linea">
              @for (intento of d.intentos; track intento.numero; let i = $index) {
                @if (esperaAntesDe(d.intentos, i); as espera) {
                  <li class="espera" aria-label="Espera antes del intento {{ intento.numero }}">
                    <mat-icon svgIcon="reloj" aria-hidden="true" />Esperó {{ duracionDe(espera) }} para reintentar
                  </li>
                }
                <li class="intento">
                  <div class="intento-encabezado">
                    <h3>Intento {{ intento.numero }}</h3>
                    <app-estado [estado]="intento.estado" de="intento" />
                    <span class="tiempos">
                      {{ horaDe(intento.iniciadoEn) }}
                      @if (intento.terminadoEn) {
                        a {{ horaDe(intento.terminadoEn) }} ({{ duracionDe(intento.duracionMs) }})
                      } @else {
                        en curso
                      }
                    </span>
                  </div>
                  @if (intento.error) {
                    <p class="alerta error">
                      <mat-icon svgIcon="error" aria-hidden="true" />
                      <span>{{ intento.error }}</span>
                    </p>
                  }
                  @if (intento.salida) {
                    <pre class="salida" tabindex="0" [attr.aria-label]="'Salida del intento ' + intento.numero">{{ intento.salida }}</pre>
                  } @else if (intento.terminadoEn) {
                    <p class="secundario">Sin salida.</p>
                  }
                </li>
              }
            </ol>
          }
        </section>
      } @else if (cargando()) {
        <p class="vacio" role="status" aria-busy="true">Cargando…</p>
      }
    </div>
  `,
  styles: `
    .migas a {
      display: inline-flex;
      gap: 2px;
      align-items: center;
      min-height: 2rem;
      font-weight: 700;
      text-decoration: none;
    }

    .estado-y-fecha {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 12px;
      align-items: center;
      margin: 6px 0 0;
    }

    .columnas {
      display: grid;
      gap: 20px;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 24rem), 1fr));
    }

    .datos {
      display: grid;
      gap: 10px 16px;
      grid-template-columns: repeat(auto-fit, minmax(11rem, 1fr));
      margin: 0;

      dt {
        color: var(--sitio-ink-2);
        font-size: 0.82rem;
        font-weight: 700;
      }

      dd {
        margin: 0;
        overflow-wrap: anywhere;
      }

      .ancho {
        grid-column: 1 / -1;
      }
    }

    .secundario {
      margin: 0;
      color: var(--sitio-ink-2);
      font-size: 0.9rem;
    }

    .cuenta {
      font-variant-numeric: tabular-nums;
    }

    .peligro {
      --mat-button-outlined-outline-color: var(--estado-fallida);
      --mat-button-outlined-label-text-color: var(--estado-fallida);
    }

    .peligro-relleno {
      --mat-button-filled-container-color: var(--estado-fallida);
      --mat-button-filled-label-text-color: var(--sitio-paper);
    }

    .linea {
      display: grid;
      gap: 12px;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .intento {
      display: grid;
      gap: 8px;
      padding: 12px 14px;
      border: 1px solid var(--sitio-line);
      border-radius: var(--mat-sys-corner-medium);
    }

    .intento-encabezado {
      display: flex;
      flex-wrap: wrap;
      gap: 6px 12px;
      align-items: center;

      h3 {
        margin: 0;
        font: var(--mat-sys-title-medium);
      }
    }

    .tiempos {
      color: var(--sitio-ink-2);
      font-size: 0.9rem;
      font-variant-numeric: tabular-nums;
    }

    .espera {
      display: flex;
      gap: 6px;
      align-items: center;
      padding-inline-start: 14px;
      color: var(--estado-reintento);
      font-size: 0.9rem;
      font-weight: 700;

      mat-icon {
        width: 1.1rem;
        height: 1.1rem;
      }
    }
  `,
})
export class Ejecucion {
  private readonly api = inject(ApiCronista);
  private readonly avisos = inject(MatSnackBar);
  private readonly injector = inject(Injector);
  protected readonly reloj = inject(Reloj);

  /** El id de la ejecución (viene de la ruta). */
  readonly id = input.required<string>();

  protected readonly detalle = signal<EjecucionDetalle | null>(null);
  protected readonly error = signal<ErrorApi | null>(null);
  protected readonly noExiste = signal(false);
  protected readonly cargando = signal(true);
  protected readonly ocupada = signal(false);
  protected readonly confirmandoCancelacion = signal(false);

  private readonly conservar = viewChild('conservar', { read: ElementRef<HTMLButtonElement> });
  private lectura = 0;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.cargar(id));
    });

    // Al abrir la confirmación, el foco pasa al botón seguro: quien teclea sin mirar no cancela por accidente.
    effect(() => {
      if (this.confirmandoCancelacion()) {
        afterNextRender(() => this.conservar()?.nativeElement.focus(), { injector: this.injector });
      }
    });

    recargarEnVivo(
      () => void this.cargar(this.id()),
      (cambio) => cambio.tipo === 'ejecuciones' && (cambio.tarea === undefined || cambio.tarea === this.detalle()?.ejecucion.tareaId),
    );
    const temporizador = setInterval(() => void this.cargar(this.id()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }

  protected async reintentar(): Promise<void> {
    await this.accion('Se volvió a poner en cola.', () => this.api.reintentar(this.id()));
  }

  protected async adelantar(): Promise<void> {
    await this.accion('El siguiente intento empieza ya.', () => this.api.adelantar(this.id()));
  }

  protected pedirCancelar(): void {
    this.confirmandoCancelacion.set(true);
  }

  protected descartarCancelacion(): void {
    this.confirmandoCancelacion.set(false);
  }

  protected async confirmarCancelacion(): Promise<void> {
    await this.accion('Se pidió cancelar la ejecución.', () => this.api.cancelar(this.id()));
    this.confirmandoCancelacion.set(false);
  }

  private async accion(aviso: string, hacer: () => Promise<void>): Promise<void> {
    this.ocupada.set(true);
    try {
      await hacer();
      this.avisos.open(aviso, undefined, { duration: 4000 });
      this.error.set(null);
      await this.cargar(this.id());
    } catch (excepcion) {
      this.error.set(aErrorApi(excepcion));
    } finally {
      this.ocupada.set(false);
    }
  }

  private async cargar(id: string): Promise<void> {
    const lectura = ++this.lectura;
    try {
      const detalle = await this.api.ejecucion(id);
      if (lectura === this.lectura) {
        this.detalle.set(detalle);
        this.noExiste.set(false);
        this.error.set(null);
      }
    } catch (excepcion) {
      if (lectura === this.lectura) {
        const error = aErrorApi(excepcion);
        if (error.estado === 404) {
          this.noExiste.set(true);
          this.detalle.set(null);
        } else {
          this.error.set(error);
        }
      }
    } finally {
      if (lectura === this.lectura) {
        this.cargando.set(false);
      }
    }
  }

  /** Cuánto esperó el intento <c>indice</c> desde que terminó el anterior, o null si es el primero. */
  protected esperaAntesDe(intentos: readonly IntentoDetalle[], indice: number): number | null {
    const anterior = intentos[indice - 1];
    if (!anterior?.terminadoEn) {
      return null;
    }

    const espera = new Date(intentos[indice]!.iniciadoEn).getTime() - new Date(anterior.terminadoEn).getTime();
    return espera > 0 ? espera : null;
  }

  protected politica(detalle: EjecucionDetalle): string {
    return describirReintentos(detalle.reintentos);
  }

  protected cuenta(fecha: string): string {
    return cuentaRegresiva(fecha, this.reloj.ahora());
  }

  protected relativo(fecha: string): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
  }

  protected fecha(fecha: string): string {
    return fechaYHora(fecha);
  }

  protected horaDe(fecha: string): string {
    return hora(fecha, true);
  }

  protected segundosDe(valor: number): string {
    return segundos(valor);
  }

  protected duracionDe(ms: number | null | undefined): string {
    return duracion(ms);
  }

  protected origenDe(origen: string): string {
    return ORIGENES[origen] ?? origen;
  }
}
