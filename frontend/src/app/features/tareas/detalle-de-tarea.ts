import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';

import { GraficaDeDuraciones } from '../../compartido/grafica-de-duraciones';
import { InsigniaDeEstado } from '../../compartido/insignia-de-estado';
import { Paginacion } from '../../compartido/paginacion';
import { ApiCronista } from '../../core/api';
import { recargarEnVivo } from '../../core/en-vivo';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { ORIGENES } from '../../core/estados';
import { describirReintentos, duracion, fechaYHora, fechaYHoraEnZona, segundos, tiempoRelativo } from '../../core/formato';
import { DescripcionDeTipo, EjecucionResumen, Pagina, Tarea } from '../../core/modelos';
import { Reloj } from '../../core/reloj';
import { OCURRENCIAS_PERDIDAS, TRASLAPES } from './formulario-modelo';

const TAMANO = 25;

@Component({
  selector: 'app-detalle-de-tarea',
  imports: [GraficaDeDuraciones, InsigniaDeEstado, MatAnchor, MatButton, MatIcon, Paginacion, RouterLink],
  template: `
    <div class="pagina">
      <nav aria-label="Ruta de navegación" class="migas">
        <a routerLink="/tareas"><mat-icon svgIcon="atras" aria-hidden="true" />Tareas</a>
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
          <p>No existe esa tarea. Puede que ya la hayan borrado.</p>
          <a matButton="outlined" routerLink="/tareas">Volver a la lista de tareas</a>
        </div>
      } @else if (tarea(); as tarea) {
        <div class="encabezado-de-pagina">
          <div>
            <h1>{{ tarea.nombre }}</h1>
            <p class="chips">
              <span class="chip">{{ nombreDelTipo() }}</span>
              @if (tarea.activa) {
                <span class="chip activa-chip">Activa</span>
              } @else {
                <span class="chip pausada-chip">Pausada</span>
              }
              @if (tarea.esDelSistema) {
                <span class="chip">Del sistema</span>
              }
            </p>
            @if (tarea.descripcion) {
              <p>{{ tarea.descripcion }}</p>
            }
          </div>
          <div class="acciones">
            <button matButton="filled" type="button" [disabled]="ocupada()" (click)="ejecutarAhora()">
              <mat-icon svgIcon="rayo" aria-hidden="true" />Ejecutar ahora
            </button>
            <button matButton="outlined" type="button" [disabled]="ocupada()" (click)="alternarActiva()">
              <mat-icon [svgIcon]="tarea.activa ? 'pausar' : 'reanudar'" aria-hidden="true" />{{ tarea.activa ? 'Pausar' : 'Reanudar' }}
            </button>
            @if (!tarea.esDelSistema) {
              <a matButton="outlined" [routerLink]="['/tareas', tarea.id, 'editar']"><mat-icon svgIcon="editar" aria-hidden="true" />Editar</a>
              <button matButton="outlined" type="button" class="peligro" [disabled]="ocupada()" (click)="pedirBorrar()">
                <mat-icon svgIcon="borrar" aria-hidden="true" />Borrar
              </button>
            }
          </div>
        </div>

        @if (confirmandoBorrado()) {
          <div class="alerta aviso" role="alertdialog" aria-labelledby="titulo-borrar" aria-describedby="texto-borrar">
            <mat-icon svgIcon="advertencia" aria-hidden="true" />
            <div>
              <p id="titulo-borrar"><strong>¿Borrar «{{ tarea.nombre }}»?</strong></p>
              <p id="texto-borrar">Se borra con todo su historial y no se puede deshacer. Si solo quieres que deje de ejecutarse, mejor pausa la tarea.</p>
              <div class="acciones">
                <button matButton="filled" type="button" class="peligro-relleno" [disabled]="ocupada()" (click)="confirmarBorrado()">Sí, borrar</button>
                <button matButton="outlined" type="button" #cancelar (click)="cancelarBorrado()">Cancelar</button>
              </div>
            </div>
          </div>
        }

        @if (tarea.esDelSistema) {
          <p class="alerta info">
            <mat-icon svgIcon="informacion" aria-hidden="true" />
            <span>Esta tarea la crea el propio servicio (por ejemplo, la purga del historial): se puede ejecutar y pausar, pero no editar ni borrar.</span>
          </p>
        }

        <div class="columnas">
          <section class="tarjeta" aria-labelledby="h-cuando">
            <h2 id="h-cuando">Cuándo se ejecuta</h2>
            <dl class="datos">
              <div>
                <dt>Programación</dt>
                <dd>{{ tarea.programacionEnPalabras }}</dd>
              </div>
              @if (tarea.programacion.tipo === 'cron') {
                <div>
                  <dt>Expresión cron</dt>
                  <dd>
                    <code>{{ tarea.programacion.expresion }}</code>
                    <span class="secundario">{{ tarea.programacion.zonaHoraria }}</span>
                  </dd>
                </div>
              }
              <div>
                <dt>Próxima ejecución</dt>
                <dd>
                  @if (tarea.proximaEjecucion; as proxima) {
                    {{ fechaDe(tarea, proxima) }}
                    <span class="secundario">{{ relativo(proxima) }}</span>
                  } @else {
                    {{ tarea.activa ? 'No tiene (se ejecuta solo cuando alguien lo pide)' : 'En pausa: no se programa' }}
                  }
                </dd>
              </div>
              <div>
                <dt>Si la anterior sigue activa</dt>
                <dd>{{ textoDe(traslapes, tarea.traslape) }}</dd>
              </div>
              <div>
                <dt>Si el servicio estuvo apagado</dt>
                <dd>{{ textoDe(perdidas, tarea.ocurrenciasPerdidas) }}</dd>
              </div>
            </dl>
          </section>

          <section class="tarjeta" aria-labelledby="h-falla">
            <h2 id="h-falla">Si falla</h2>
            <dl class="datos">
              <div>
                <dt>Reintentos</dt>
                <dd>{{ reintentos(tarea) }}</dd>
              </div>
              <div>
                <dt>Tiempo límite de cada intento</dt>
                <dd>{{ segundosDe(tarea.tiempoLimiteSegundos) }}</dd>
              </div>
              <div>
                <dt>Creada</dt>
                <dd>{{ fecha(tarea.creadaEn) }}</dd>
              </div>
              <div>
                <dt>Última modificación</dt>
                <dd>{{ fecha(tarea.actualizadaEn) }}</dd>
              </div>
            </dl>
          </section>
        </div>

        <section class="tarjeta" aria-labelledby="h-parametros">
          <h2 id="h-parametros">Qué hace</h2>
          @if (descripcionDelTipo(); as descripcion) {
            <p class="secundario">{{ descripcion.resumen }}</p>
          }
          <pre class="salida" tabindex="0" aria-label="Parámetros de la tarea">{{ parametros() }}</pre>
        </section>

        <section class="tarjeta" aria-labelledby="h-historial">
          <h2 id="h-historial">Ejecuciones</h2>
          @if (historial(); as pagina) {
            @if (pagina.elementos.length === 0) {
              <p class="vacio">Todavía no se ha ejecutado. Pulsa «Ejecutar ahora» para probarla.</p>
            } @else {
              <app-grafica-de-duraciones [ejecuciones]="pagina.elementos" />
              <div class="tabla-contenedora">
              <table class="tabla apilada">
                <caption class="solo-lectores">Ejecuciones de {{ tarea.nombre }}</caption>
                <thead>
                  <tr>
                    <th scope="col">Estado</th>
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
                          <span class="solo-lectores">: ver la ejecución del {{ fecha(ejecucion.programadaPara) }}</span>
                        </a>
                      </td>
                      <td data-etiqueta="Origen">{{ origenDe(ejecucion.origen) }}</td>
                      <td data-etiqueta="Programada para">
                        {{ fecha(ejecucion.programadaPara) }}
                        <span class="secundario">{{ relativo(ejecucion.programadaPara) }}</span>
                      </td>
                      <td data-etiqueta="Duración" class="num">{{ duracionDe(ejecucion.duracionMs) }}</td>
                      <td data-etiqueta="Intentos" class="num">{{ ejecucion.intentosHechos }} de {{ ejecucion.intentosMaximos }}</td>
                      <td data-etiqueta="Detalle" class="detalle">
                        <span class="recortado" [attr.title]="ejecucion.mensaje ?? ejecucion.nota">{{ ejecucion.mensaje ?? ejecucion.nota ?? '—' }}</span>
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
              </div>
              <app-paginacion [pagina]="pagina.numeroDePagina" [tamano]="pagina.tamano" [total]="pagina.total" (cambia)="irALaPagina($event)" />
            }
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

    .chips {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
      margin: 6px 0 0;
    }

    .activa-chip {
      background-color: var(--estado-exitosa-fondo);
      color: var(--estado-exitosa);
    }

    .pausada-chip {
      background-color: var(--estado-reintento-fondo);
      color: var(--estado-reintento);
    }

    .columnas {
      display: grid;
      gap: 20px;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 24rem), 1fr));
    }

    .datos {
      display: grid;
      gap: 10px;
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

      .secundario {
        display: block;
        color: var(--sitio-ink-2);
        font-size: 0.88rem;
      }
    }

    .peligro {
      --mat-button-outlined-outline-color: var(--estado-fallida);
      --mat-button-outlined-label-text-color: var(--estado-fallida);
    }

    .peligro-relleno {
      --mat-button-filled-container-color: var(--estado-fallida);
      --mat-button-filled-label-text-color: var(--sitio-paper);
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

    .tarjeta .secundario {
      margin: 0 0 8px;
      color: var(--sitio-ink-2);
    }
  `,
})
export class DetalleDeTarea {
  private readonly api = inject(ApiCronista);
  private readonly router = inject(Router);
  private readonly avisos = inject(MatSnackBar);
  private readonly injector = inject(Injector);
  protected readonly reloj = inject(Reloj);

  /** El id de la tarea (viene de la ruta). */
  readonly id = input.required<string>();

  protected readonly traslapes = TRASLAPES;
  protected readonly perdidas = OCURRENCIAS_PERDIDAS;

  protected readonly tarea = signal<Tarea | null>(null);
  protected readonly historial = signal<Pagina<EjecucionResumen> | null>(null);
  protected readonly tipos = signal<DescripcionDeTipo[]>([]);
  protected readonly pagina = signal(1);
  protected readonly error = signal<ErrorApi | null>(null);
  protected readonly noExiste = signal(false);
  protected readonly cargando = signal(true);
  protected readonly ocupada = signal(false);
  protected readonly confirmandoBorrado = signal(false);

  protected readonly descripcionDelTipo = computed(() => this.tipos().find((tipo) => tipo.tipo === this.tarea()?.tipo));
  protected readonly nombreDelTipo = computed(() => this.descripcionDelTipo()?.nombre ?? this.tarea()?.tipo ?? '');
  protected readonly parametros = computed(() => JSON.stringify(this.tarea()?.parametros ?? {}, null, 2));

  private readonly cancelar = viewChild('cancelar', { read: ElementRef<HTMLButtonElement> });
  private lectura = 0;

  constructor() {
    this.api.tipos().then(
      (tipos) => this.tipos.set(tipos),
      () => undefined,
    );

    effect(() => {
      const id = this.id();
      const pagina = this.pagina();
      untracked(() => void this.cargar(id, pagina));
    });

    // Al abrir la confirmación, el foco pasa al botón seguro: quien teclea sin mirar no borra por accidente.
    effect(() => {
      if (this.confirmandoBorrado()) {
        afterNextRender(() => this.cancelar()?.nativeElement.focus(), { injector: this.injector });
      }
    });

    // Lo que cambia esta tarea o sus ejecuciones: el aviso nombra la tarea (o no, y entonces se vuelve a leer por si acaso).
    recargarEnVivo(
      () => void this.cargar(this.id(), this.pagina()),
      (cambio) => cambio.tipo !== 'trabajadores' && (cambio.tarea === undefined || cambio.tarea === this.id()),
    );
    const temporizador = setInterval(() => void this.cargar(this.id(), this.pagina()), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }

  protected irALaPagina(pagina: number): void {
    this.pagina.set(pagina);
  }

  protected async ejecutarAhora(): Promise<void> {
    const tarea = this.tarea();
    if (!tarea) {
      return;
    }

    await this.accion(async () => {
      const creada = await this.api.ejecutarAhora(tarea.id);
      this.avisos
        .open(`Se pidió ejecutar «${tarea.nombre}».`, 'Ver', { duration: 8000 })
        .onAction()
        .subscribe(() => void this.router.navigate(['/ejecuciones', creada.id]));
      await this.cargar(this.id(), this.pagina());
    });
  }

  protected async alternarActiva(): Promise<void> {
    const tarea = this.tarea();
    if (!tarea) {
      return;
    }

    await this.accion(async () => {
      this.tarea.set(await (tarea.activa ? this.api.pausar(tarea.id) : this.api.reanudar(tarea.id)));
      this.avisos.open(tarea.activa ? `«${tarea.nombre}» quedó en pausa.` : `«${tarea.nombre}» se reanudó.`, undefined, { duration: 4000 });
    });
  }

  protected pedirBorrar(): void {
    this.confirmandoBorrado.set(true);
  }

  protected cancelarBorrado(): void {
    this.confirmandoBorrado.set(false);
  }

  protected async confirmarBorrado(): Promise<void> {
    const tarea = this.tarea();
    if (!tarea) {
      return;
    }

    await this.accion(async () => {
      await this.api.borrarTarea(tarea.id);
      this.avisos.open(`Se borró «${tarea.nombre}».`, undefined, { duration: 5000 });
      await this.router.navigate(['/tareas']);
    });
    this.confirmandoBorrado.set(false);
  }

  private async accion(hacer: () => Promise<void>): Promise<void> {
    this.ocupada.set(true);
    try {
      await hacer();
      this.error.set(null);
    } catch (excepcion) {
      this.error.set(aErrorApi(excepcion));
    } finally {
      this.ocupada.set(false);
    }
  }

  private async cargar(id: string, pagina: number): Promise<void> {
    const lectura = ++this.lectura;
    try {
      const [tarea, historial] = await Promise.all([this.api.tarea(id), this.api.ejecuciones({ tareaId: id, pagina, tamano: TAMANO })]);
      if (lectura === this.lectura) {
        this.tarea.set(tarea);
        this.historial.set(historial);
        this.noExiste.set(false);
        this.error.set(null);
      }
    } catch (excepcion) {
      if (lectura === this.lectura) {
        const error = aErrorApi(excepcion);
        if (error.estado === 404) {
          this.noExiste.set(true);
          this.tarea.set(null);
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

  protected textoDe(opciones: readonly { valor: string; texto: string }[], valor: string): string {
    return opciones.find((opcion) => opcion.valor === valor)?.texto ?? valor;
  }

  protected reintentos(tarea: Tarea): string {
    return describirReintentos(tarea.reintentos);
  }

  /** La próxima ejecución en la zona de la expresión cron, si la tiene; si no, en la del navegador. */
  protected fechaDe(tarea: Tarea, fecha: string): string {
    return tarea.programacion.tipo === 'cron' ? fechaYHoraEnZona(fecha, tarea.programacion.zonaHoraria) : fechaYHora(fecha);
  }

  protected fecha(fecha: string): string {
    return fechaYHora(fecha);
  }

  protected relativo(fecha: string): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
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
