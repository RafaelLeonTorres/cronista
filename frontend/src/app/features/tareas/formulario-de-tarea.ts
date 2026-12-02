import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, resource, signal, untracked, viewChild } from '@angular/core';
import { FieldTree, FormField, FormRoot, TreeValidationResult, ValidationError, form } from '@angular/forms/signals';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatCheckbox } from '@angular/material/checkbox';
import { MatOption } from '@angular/material/core';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInput } from '@angular/material/input';
import { MatSelect } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';

import { OPCIONES_DE_CAMPO } from '../../compartido/opciones-de-campo';
import { ApiCronista } from '../../core/api';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { enfocarArriba } from '../../core/foco';
import { describirReintentos, fechaYHora, fechaYHoraEnZona, segundos, tiempoRelativo } from '../../core/formato';
import { DescripcionDeTipo } from '../../core/modelos';
import { Reloj } from '../../core/reloj';
import { conUltimoValor, retrasada } from '../../core/senales';
import { buscarCampo, etiquetaDeRuta, primerMensaje, rutaDeCampo, seccionDeRuta } from './campos';
import {
  ATAJOS_DE_CRON,
  ESTRATEGIAS,
  JITTERS,
  OCURRENCIAS_PERDIDAS,
  TIPOS_DE_PROGRAMACION,
  TRASLAPES,
  TareaEnFormulario,
  UNIDADES,
  ZONAS_COMUNES,
  aSolicitud,
  crearEsquema,
  desdeTarea,
  formularioVacio,
  parametrosDeEjemplo,
  programacionParaVistaPrevia,
  reintentosDelFormulario,
  zonaDelNavegador,
} from './formulario-modelo';

interface ProblemaDeCampo {
  etiqueta: string;
  mensaje: string;
  campo: FieldTree<unknown>;
  seccion: string;
}

/** Dos valores iguales campo por campo: para que una vista previa no se pida de nuevo si lo que cambió no la afecta. */
function iguales<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b);
}

@Component({
  selector: 'app-formulario-de-tarea',
  imports: [FormField, FormRoot, MatAnchor, MatButton, MatCheckbox, MatError, MatFormField, MatHint, MatIcon, MatInput, MatLabel, MatOption, MatSelect, RouterLink],
  providers: [OPCIONES_DE_CAMPO],
  template: `
    <div class="pagina">
      <div class="encabezado-de-pagina">
        <div>
          <h1>{{ editando() ? 'Editar tarea' : 'Nueva tarea' }}</h1>
          @if (editando() && nombreOriginal()) {
            <p>{{ nombreOriginal() }}</p>
          } @else {
            <p>Qué hace, cuándo se ejecuta y qué pasa si falla.</p>
          }
        </div>
      </div>

      @if (cargando()) {
        <p class="vacio" role="status" aria-busy="true">Cargando…</p>
      } @else if (noExiste()) {
        <div class="alerta error" role="alert">
          <mat-icon svgIcon="error" aria-hidden="true" />
          <div>
            <p><strong>No existe esa tarea.</strong></p>
            <p>Puede que ya la hayan borrado. <a routerLink="/tareas">Volver a la lista de tareas</a></p>
          </div>
        </div>
      } @else {
        @if (hayProblemas()) {
          <section class="problemas" role="alert" aria-labelledby="problemas-titulo">
            <h2 id="problemas-titulo" #tituloProblemas tabindex="-1">
              @if (fallo(); as error) {
                {{ error.titulo }}
              } @else {
                Hay datos que corregir
              }
            </h2>
            @if (fallo(); as error) {
              @if (error.detalle) {
                <p>{{ error.detalle }}</p>
              }
            }
            @if (conflicto()) {
              <button matButton="outlined" type="button" (click)="recargar()">
                <mat-icon svgIcon="sincronizar" aria-hidden="true" />Volver a cargar la tarea (se pierden tus cambios)
              </button>
            }
            @if (erroresGenerales().length > 0 || problemas().length > 0) {
              <ul>
                @for (mensaje of erroresGenerales(); track $index) {
                  <li>{{ mensaje }}</li>
                }
                @for (problema of problemas(); track $index) {
                  <li>
                    <button type="button" class="enlace" (click)="irAlCampo(problema)">
                      <strong>{{ problema.etiqueta }}:</strong> {{ problema.mensaje }}
                    </button>
                  </li>
                }
              </ul>
            }
          </section>
        }

        <form [formRoot]="formulario" class="formulario" aria-label="Datos de la tarea">
          <section class="seccion" aria-labelledby="s-datos">
            <h2 id="s-datos" tabindex="-1">Datos generales</h2>
            <div class="rejilla">
              <mat-form-field class="completo">
                <mat-label>Nombre</mat-label>
                <input matInput type="text" autocomplete="off" [formField]="formulario.nombre" />
                <mat-hint>De 3 a 100 caracteres. No puede repetirse.</mat-hint>
                <mat-error>{{ primerMensaje(formulario.nombre) }}</mat-error>
              </mat-form-field>
              <mat-form-field class="completo">
                <mat-label>Descripción (opcional)</mat-label>
                <textarea matInput rows="2" [formField]="formulario.descripcion"></textarea>
                <mat-error>{{ primerMensaje(formulario.descripcion) }}</mat-error>
              </mat-form-field>
              @if (!editando()) {
                <mat-checkbox class="completo" [formField]="formulario.activa">Activa: se programa en cuanto se guarde</mat-checkbox>
              }
            </div>
          </section>

          <section class="seccion" aria-labelledby="s-que">
            <h2 id="s-que" tabindex="-1">Qué hace</h2>
            <div class="rejilla">
              <mat-form-field class="completo">
                <mat-label>Tipo de tarea</mat-label>
                <mat-select [formField]="formulario.tipo" (selectionChange)="alElegirTipo($event.value)">
                  @for (opcion of tipos(); track opcion.tipo) {
                    <mat-option [value]="opcion.tipo">{{ opcion.nombre }}</mat-option>
                  }
                </mat-select>
                <mat-error>{{ primerMensaje(formulario.tipo) }}</mat-error>
              </mat-form-field>
            </div>
            @if (descripcionDelTipo(); as descripcion) {
              <p class="nota">{{ descripcion.resumen }}</p>
              <div class="rejilla">
                @for (campo of descripcion.campos; track campo.nombre) {
                  @let f = campoDeParametro(campo.nombre);
                  @if (f) {
                    @switch (campo.tipo) {
                      @case ('seleccion') {
                        <mat-form-field>
                          <mat-label>{{ campo.etiqueta }}</mat-label>
                          <mat-select [formField]="f">
                            @if (!campo.obligatorio) {
                              <mat-option value="">(por omisión)</mat-option>
                            }
                            @for (opcion of campo.opciones ?? []; track opcion) {
                              <mat-option [value]="opcion">{{ opcion }}</mat-option>
                            }
                          </mat-select>
                          @if (campo.ayuda) {
                            <mat-hint>{{ campo.ayuda }}</mat-hint>
                          }
                          <mat-error>{{ primerMensaje(f) }}</mat-error>
                        </mat-form-field>
                      }
                      @case ('texto_largo') {
                        <mat-form-field class="completo">
                          <mat-label>{{ campo.etiqueta }}</mat-label>
                          <textarea matInput rows="5" class="mono" spellcheck="false" [formField]="f"></textarea>
                          @if (campo.ayuda) {
                            <mat-hint>{{ campo.ayuda }}</mat-hint>
                          }
                          <mat-error>{{ primerMensaje(f) }}</mat-error>
                        </mat-form-field>
                      }
                      @case ('encabezados') {
                        <mat-form-field class="completo">
                          <mat-label>{{ campo.etiqueta }}</mat-label>
                          <textarea matInput rows="3" class="mono" spellcheck="false" [formField]="f"></textarea>
                          <mat-hint>Uno por renglón, como Nombre: valor. {{ campo.ayuda }}</mat-hint>
                          <mat-error>{{ primerMensaje(f) }}</mat-error>
                        </mat-form-field>
                      }
                      @case ('entero') {
                        <mat-form-field>
                          <mat-label>{{ campo.etiqueta }}</mat-label>
                          <input matInput type="text" inputmode="numeric" autocomplete="off" [formField]="f" />
                          @if (campo.ayuda) {
                            <mat-hint>{{ campo.ayuda }}</mat-hint>
                          }
                          <mat-error>{{ primerMensaje(f) }}</mat-error>
                        </mat-form-field>
                      }
                      @default {
                        <mat-form-field [class.completo]="campo.nombre === 'url'">
                          <mat-label>{{ campo.etiqueta }}</mat-label>
                          <input matInput type="text" autocomplete="off" spellcheck="false" [formField]="f" />
                          @if (campo.ayuda) {
                            <mat-hint>{{ campo.ayuda }}</mat-hint>
                          }
                          <mat-error>{{ primerMensaje(f) }}</mat-error>
                        </mat-form-field>
                      }
                    }
                  }
                }
              </div>
              <div class="acciones">
                <button matButton="outlined" type="button" (click)="cargarEjemplo()">
                  <mat-icon svgIcon="reintentar" aria-hidden="true" />Cargar el ejemplo de este tipo
                </button>
              </div>
            }
            <p class="nota" role="status">{{ avisoDeTipo() }}</p>
          </section>

          <section class="seccion" aria-labelledby="s-cuando">
            <h2 id="s-cuando" tabindex="-1">Cuándo se ejecuta</h2>
            <div class="rejilla">
              <mat-form-field class="completo">
                <mat-label>Cómo se programa</mat-label>
                <mat-select [formField]="formulario.programacion.tipo">
                  @for (opcion of tiposDeProgramacion; track opcion.valor) {
                    <mat-option [value]="opcion.valor">{{ opcion.texto }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>

              @switch (modelo().programacion.tipo) {
                @case ('cron') {
                  <mat-form-field class="completo">
                    <mat-label>Expresión cron</mat-label>
                    <input matInput type="text" class="mono" autocomplete="off" spellcheck="false" [formField]="formulario.programacion.expresion" />
                    <mat-hint>Minuto, hora, día del mes, mes y día de la semana. Con 6 campos, los segundos van al principio.</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.programacion.expresion) }}</mat-error>
                  </mat-form-field>
                  <div class="completo atajos" role="group" aria-label="Expresiones de ejemplo">
                    @for (atajo of atajosDeCron; track atajo.expresion) {
                      <button type="button" class="atajo" (click)="usarAtajo(atajo.expresion)">{{ atajo.texto }}</button>
                    }
                  </div>
                  <mat-form-field>
                    <mat-label>Zona horaria</mat-label>
                    <input matInput type="text" list="zonas-horarias" autocomplete="off" spellcheck="false" [formField]="formulario.programacion.zonaHoraria" />
                    <datalist id="zonas-horarias">
                      @for (zona of zonas; track zona) {
                        <option [value]="zona"></option>
                      }
                    </datalist>
                    <mat-hint>Nombre IANA, como America/Mexico_City.</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.programacion.zonaHoraria) }}</mat-error>
                  </mat-form-field>
                }
                @case ('intervalo') {
                  <mat-form-field>
                    <mat-label>Cada</mat-label>
                    <input matInput type="number" inputmode="decimal" step="any" [formField]="formulario.programacion.cantidad" />
                    <mat-error>{{ primerMensaje(formulario.programacion.cantidad) }}</mat-error>
                  </mat-form-field>
                  <mat-form-field>
                    <mat-label>Unidad</mat-label>
                    <mat-select [formField]="formulario.programacion.unidad">
                      @for (unidad of unidades; track unidad.valor) {
                        <mat-option [value]="unidad.valor">{{ unidad.texto }}</mat-option>
                      }
                    </mat-select>
                  </mat-form-field>
                  <mat-form-field class="completo">
                    <mat-label>Contar desde (opcional)</mat-label>
                    <input matInput type="datetime-local" [formField]="formulario.programacion.ancla" />
                    <mat-hint>Sin fecha, las ocurrencias caen en horas redondas: cada 5 minutos es :00, :05, :10…</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.programacion.ancla) }}</mat-error>
                  </mat-form-field>
                }
                @case ('una_vez') {
                  <mat-form-field class="completo">
                    <mat-label>Fecha y hora</mat-label>
                    <input matInput type="datetime-local" [formField]="formulario.programacion.en" />
                    <mat-hint>En la zona horaria de tu navegador ({{ zonaDelNavegador }}).</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.programacion.en) }}</mat-error>
                  </mat-form-field>
                }
                @case ('manual') {
                  <p class="nota completo">Esta tarea no se programa sola: se ejecuta cuando alguien pulsa «Ejecutar ahora».</p>
                }
              }
            </div>

            @if (modelo().programacion.tipo !== 'manual') {
              <div class="vista-previa" aria-live="polite" aria-atomic="false">
                @if (ultimaPreviaDeProgramacion(); as previa) {
                  @if (previa.valida) {
                    <p class="resumen-previa"><strong>{{ previa.descripcion }}</strong></p>
                    @if (previa.proximas.length > 0) {
                      <p class="titulo-previa" id="titulo-proximas">Próximas ocurrencias</p>
                      <ol aria-labelledby="titulo-proximas">
                        @for (fecha of previa.proximas; track fecha) {
                          <li>
                            {{ fechaDeOcurrencia(fecha) }}
                            <span class="secundario">{{ relativo(fecha) }}</span>
                          </li>
                        }
                      </ol>
                    }
                  } @else {
                    <p class="titulo-previa">Todavía no se puede calcular:</p>
                    <ul>
                      @for (error of previa.errores; track $index) {
                        <li>{{ error.mensaje }}</li>
                      }
                    </ul>
                  }
                } @else if (previaDeProgramacion.isLoading()) {
                  <p class="secundario">Calculando…</p>
                } @else if (previaDeProgramacion.error()) {
                  <p class="secundario">No se pudo calcular la vista previa. Puedes guardar la tarea de todos modos: la API la revisa.</p>
                } @else {
                  <p class="secundario">Completa la programación para ver cuándo se ejecutaría.</p>
                }
              </div>
            }
          </section>

          <section class="seccion" aria-labelledby="s-reintentos">
            <h2 id="s-reintentos" tabindex="-1">Si falla</h2>
            <div class="rejilla">
              <mat-form-field>
                <mat-label>Intentos en total</mat-label>
                <input matInput type="number" inputmode="numeric" step="1" [formField]="formulario.reintentos.maximoDeIntentos" />
                <mat-hint>El primero cuenta; 1 es sin reintentos.</mat-hint>
                <mat-error>{{ primerMensaje(formulario.reintentos.maximoDeIntentos) }}</mat-error>
              </mat-form-field>
              @if (conReintentos()) {
                <mat-form-field class="completo">
                  <mat-label>Espera entre intentos</mat-label>
                  <mat-select [formField]="formulario.reintentos.estrategia">
                    @for (estrategia of estrategias; track estrategia.valor) {
                      <mat-option [value]="estrategia.valor">{{ estrategia.texto }}</mat-option>
                    }
                  </mat-select>
                </mat-form-field>
                <mat-form-field>
                  <mat-label>Espera inicial (segundos)</mat-label>
                  <input matInput type="number" inputmode="numeric" step="1" [formField]="formulario.reintentos.esperaInicialSegundos" />
                  <mat-error>{{ primerMensaje(formulario.reintentos.esperaInicialSegundos) }}</mat-error>
                </mat-form-field>
                @if (modelo().reintentos.estrategia === 'exponencial') {
                  <mat-form-field>
                    <mat-label>Factor</mat-label>
                    <input matInput type="number" inputmode="decimal" step="any" [formField]="formulario.reintentos.factor" />
                    <mat-hint>La espera se multiplica por este número en cada fallo.</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.reintentos.factor) }}</mat-error>
                  </mat-form-field>
                }
                @if (modelo().reintentos.estrategia !== 'fija') {
                  <mat-form-field>
                    <mat-label>Espera máxima (segundos)</mat-label>
                    <input matInput type="number" inputmode="numeric" step="1" [formField]="formulario.reintentos.esperaMaximaSegundos" />
                    <mat-hint>Tope: la espera nunca pasa de aquí.</mat-hint>
                    <mat-error>{{ primerMensaje(formulario.reintentos.esperaMaximaSegundos) }}</mat-error>
                  </mat-form-field>
                }
                <mat-form-field class="completo">
                  <mat-label>Jitter</mat-label>
                  <mat-select [formField]="formulario.reintentos.jitter">
                    @for (jitter of jitters; track jitter.valor) {
                      <mat-option [value]="jitter.valor">{{ jitter.texto }}</mat-option>
                    }
                  </mat-select>
                  <mat-hint>Mueve la espera al azar para que muchos reintentos no lleguen todos juntos.</mat-hint>
                </mat-form-field>
              }
            </div>
            <p class="nota" aria-live="polite">{{ resumenDeReintentos() }}</p>
            @if (conReintentos()) {
              @if (ultimaPreviaDeReintentos(); as previa) {
                @if (previa.valida && previa.esperas.length > 0) {
                  <table class="tabla apilada">
                    <caption class="solo-lectores">Espera antes de cada reintento</caption>
                    <thead>
                      <tr>
                        <th scope="col" class="num">Después del fallo</th>
                        <th scope="col" class="num">Espera calculada</th>
                        <th scope="col">Espera real (con jitter)</th>
                      </tr>
                    </thead>
                    <tbody>
                      @for (espera of previa.esperas; track espera.despuesDelFallo) {
                        <tr>
                          <td data-etiqueta="Después del fallo" class="num">{{ espera.despuesDelFallo }}</td>
                          <td data-etiqueta="Espera calculada" class="num">{{ segundosDe(espera.baseSegundos) }}</td>
                          <td data-etiqueta="Espera real (con jitter)">
                            @if (espera.minimaSegundos === espera.maximaSegundos) {
                              {{ segundosDe(espera.maximaSegundos) }}
                            } @else {
                              entre {{ segundosDe(espera.minimaSegundos) }} y {{ segundosDe(espera.maximaSegundos) }}
                            }
                          </td>
                        </tr>
                      }
                    </tbody>
                  </table>
                }
              }
            }
          </section>

          <section class="seccion" aria-labelledby="s-reglas">
            <h2 id="s-reglas" tabindex="-1">Otras reglas</h2>
            <div class="rejilla">
              <mat-form-field class="completo">
                <mat-label>Si la anterior sigue activa</mat-label>
                <mat-select [formField]="formulario.traslape">
                  @for (opcion of traslapes; track opcion.valor) {
                    <mat-option [value]="opcion.valor">{{ opcion.texto }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
              <mat-form-field class="completo">
                <mat-label>Si el servicio estuvo apagado</mat-label>
                <mat-select [formField]="formulario.ocurrenciasPerdidas">
                  @for (opcion of ocurrenciasPerdidas; track opcion.valor) {
                    <mat-option [value]="opcion.valor">{{ opcion.texto }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
              <mat-form-field>
                <mat-label>Tiempo límite por intento (s)</mat-label>
                <input matInput type="number" inputmode="numeric" step="1" [formField]="formulario.tiempoLimiteSegundos" />
                <mat-hint>De 1 segundo a una hora. Al pasarse, el intento se corta y cuenta como fallo.</mat-hint>
                <mat-error>{{ primerMensaje(formulario.tiempoLimiteSegundos) }}</mat-error>
              </mat-form-field>
            </div>
          </section>

          <div class="acciones barra-final">
            <button matButton="filled" type="submit" [disabled]="formulario().submitting()">
              <mat-icon svgIcon="correcto" aria-hidden="true" />{{ editando() ? 'Guardar cambios' : 'Crear tarea' }}
            </button>
            <a matButton="outlined" [routerLink]="editando() ? ['/tareas', id()] : ['/tareas']">Cancelar</a>
            @if (formulario().submitting()) {
              <span class="secundario" role="status">Guardando…</span>
            }
          </div>
        </form>
      }
    </div>
  `,
  styles: `
    h2 {
      outline: none;
    }

    .formulario {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 4px;
    }

    .nota {
      margin: 0 0 12px;
      color: var(--sitio-ink-2);
      font-size: 0.95rem;
    }

    /* El texto que sigue a una rejilla de campos (el resumen de los reintentos) no se pega a la ayuda del último. */
    .rejilla + .nota {
      margin-top: 12px;
    }

    .problemas {
      padding: 16px;
      border: 1px solid currentColor;
      border-radius: var(--mat-sys-corner-medium);
      background-color: var(--estado-fallida-fondo);
      color: var(--estado-fallida);

      h2 {
        margin: 0 0 8px;
        font: var(--mat-sys-title-medium);
      }

      p,
      ul {
        margin: 8px 0 0;
      }

      ul {
        padding-inline-start: 20px;
      }
    }

    .enlace {
      padding: 0;
      border: 0;
      background: none;
      color: inherit;
      font: inherit;
      text-align: start;
      text-decoration: underline;
      cursor: pointer;
    }

    .atajos {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-bottom: 12px;
    }

    .atajo {
      min-height: 2.25rem;
      padding: 4px 14px;
      border: 1px solid var(--mat-sys-outline);
      border-radius: 999px;
      background: transparent;
      color: var(--sitio-ink);
      font: inherit;
      font-size: 0.9rem;
      cursor: pointer;

      &:hover {
        background-color: var(--sitio-accent-soft);
      }

      &:focus-visible {
        outline: 3px solid var(--sitio-accent);
        outline-offset: 2px;
      }
    }

    .vista-previa {
      margin-top: 8px;
      padding: 12px 16px;
      border: 1px dashed var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-medium);
      background-color: var(--sitio-band);

      p,
      ol,
      ul {
        margin: 0;
      }

      ol,
      ul {
        padding-inline-start: 22px;
      }

      li {
        padding: 2px 0;
        font-variant-numeric: tabular-nums;
      }

      .titulo-previa {
        margin-top: 8px;
        color: var(--sitio-ink-2);
        font-size: 0.85rem;
        font-weight: 700;
      }

      .secundario {
        margin-inline-start: 8px;
        color: var(--sitio-ink-2);
        font-size: 0.88rem;
      }
    }

    .tabla {
      max-width: 40rem;
      margin-top: 4px;
    }

    .barra-final {
      margin-top: 8px;
    }
  `,
})
export class FormularioDeTarea {
  private readonly api = inject(ApiCronista);
  private readonly router = inject(Router);
  private readonly avisos = inject(MatSnackBar);
  private readonly injector = inject(Injector);
  private readonly reloj = inject(Reloj);

  /** El id de la tarea que se edita (viene de la ruta); sin él, se crea una. */
  readonly id = input<string>();

  protected readonly editando = computed(() => this.id() !== undefined);

  protected readonly tiposDeProgramacion = TIPOS_DE_PROGRAMACION;
  protected readonly atajosDeCron = ATAJOS_DE_CRON;
  protected readonly zonas = ZONAS_COMUNES;
  protected readonly unidades = UNIDADES;
  protected readonly estrategias = ESTRATEGIAS;
  protected readonly jitters = JITTERS;
  protected readonly traslapes = TRASLAPES;
  protected readonly ocurrenciasPerdidas = OCURRENCIAS_PERDIDAS;
  protected readonly zonaDelNavegador = zonaDelNavegador();
  protected readonly primerMensaje = primerMensaje;

  protected readonly tipos = signal<DescripcionDeTipo[]>([]);
  protected readonly modelo = signal<TareaEnFormulario>(formularioVacio(this.zonaDelNavegador));
  protected readonly descripcionDelTipo = computed(() => this.tipos().find((tipo) => tipo.tipo === this.modelo().tipo));

  protected readonly formulario = form(this.modelo, crearEsquema(() => this.descripcionDelTipo()), {
    submission: {
      action: () => this.enviar(),
      onInvalid: () => this.alIntentarConErrores(),
    },
  });

  protected readonly cargando = signal(true);
  protected readonly noExiste = signal(false);
  protected readonly nombreOriginal = signal('');
  protected readonly avisoDeTipo = signal('');
  protected readonly fallo = signal<ErrorApi | null>(null);
  protected readonly conflicto = signal(false);
  protected readonly erroresGenerales = signal<readonly string[]>([]);
  /** La versión de la tarea que se abrió: con ella la API detecta que alguien más la cambió mientras se editaba. */
  private readonly version = signal<number | undefined>(undefined);
  /** Hasta el primer intento de guardar no se lista lo que falta: un formulario recién abierto no empieza regañando. */
  private readonly intentado = signal(false);
  private readonly pidioFocoEnProblemas = signal(0);
  protected readonly tituloProblemas = viewChild<ElementRef<HTMLElement>>('tituloProblemas');

  // Vistas previas ---------------------------------------------------------------------------------------------------------
  private readonly programacionDeLaVista = retrasada(
    computed(() => programacionParaVistaPrevia(this.modelo().programacion), { equal: iguales }),
    500,
  );
  protected readonly previaDeProgramacion = resource({
    params: () => this.programacionDeLaVista(),
    loader: ({ params }) => this.api.vistaPreviaDeProgramacion(params, 5),
  });
  private readonly previaGuardadaDeProgramacion = conUltimoValor(() => (this.previaDeProgramacion.hasValue() ? this.previaDeProgramacion.value() : undefined));
  /**
   * La vista previa que se muestra: mientras se calcula una nueva se deja la anterior (sin parpadeo), pero si ya no hay con qué
   * calcular (un campo que se vació) o el cálculo falló, no se deja una que ya no corresponde a lo que dice el formulario.
   */
  protected readonly ultimaPreviaDeProgramacion = computed(() => {
    const estado = this.previaDeProgramacion.status();
    return estado === 'idle' || estado === 'error' ? undefined : this.previaGuardadaDeProgramacion();
  });

  protected readonly conReintentos = computed(() => (this.modelo().reintentos.maximoDeIntentos ?? 0) > 1);
  private readonly reintentosDeLaVista = retrasada(
    computed(() => (this.conReintentos() ? reintentosDelFormulario(this.modelo().reintentos) : undefined), { equal: iguales }),
    500,
  );
  protected readonly previaDeReintentos = resource({
    params: () => this.reintentosDeLaVista(),
    loader: ({ params }) => this.api.vistaPreviaDeReintentos(params),
  });
  private readonly previaGuardadaDeReintentos = conUltimoValor(() => (this.previaDeReintentos.hasValue() ? this.previaDeReintentos.value() : undefined));
  protected readonly ultimaPreviaDeReintentos = computed(() => {
    const estado = this.previaDeReintentos.status();
    return estado === 'idle' || estado === 'error' ? undefined : this.previaGuardadaDeReintentos();
  });
  protected readonly resumenDeReintentos = computed(() => describirReintentos(reintentosDelFormulario(this.modelo().reintentos)));

  // Lo que hay que corregir ------------------------------------------------------------------------------------------------
  protected readonly problemas = computed<ProblemaDeCampo[]>(() => {
    if (!this.intentado()) {
      return [];
    }

    return this.formulario()
      .errorSummary()
      .map((error) => {
        const ruta = rutaDeCampo(this.formulario, this.modelo(), error.fieldTree) ?? '';
        return {
          etiqueta: etiquetaDeRuta(ruta, (nombre) => this.descripcionDelTipo()?.campos.find((campo) => campo.nombre === nombre)?.etiqueta),
          mensaje: error.message ?? 'Dato no válido.',
          campo: error.fieldTree as FieldTree<unknown>,
          seccion: seccionDeRuta(ruta),
        };
      });
  });
  protected readonly hayProblemas = computed(() => this.fallo() !== null || this.erroresGenerales().length > 0 || this.problemas().length > 0);

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.iniciar(id));
    });

    // Con un fallo o con datos por corregir, el foco pasa al aviso: lo oye quien usa lector de pantalla y el teclado sigue desde ahí.
    effect(() => {
      if (this.pidioFocoEnProblemas() > 0) {
        afterNextRender(() => enfocarArriba(this.tituloProblemas()?.nativeElement), { injector: this.injector });
      }
    });
  }

  protected campoDeParametro(nombre: string): FieldTree<string> | undefined {
    return (this.formulario.parametros as unknown as Record<string, FieldTree<string> | undefined>)[nombre];
  }

  /** Al cambiar de tipo, los parámetros pasan a ser el ejemplo del tipo nuevo: los del anterior no sirven. */
  protected alElegirTipo(tipo: string): void {
    const descripcion = this.tipos().find((candidato) => candidato.tipo === tipo);
    if (descripcion) {
      // El select ya fijó el tipo con su enlace al formulario; fijarlo aquí también evita depender de cuál de los dos manejadores
      // del mismo evento corre primero.
      this.formulario.tipo().value.set(tipo);
      this.ponerEjemplo(descripcion);
    }
  }

  protected cargarEjemplo(): void {
    const descripcion = this.descripcionDelTipo();
    if (descripcion) {
      this.ponerEjemplo(descripcion);
    }
  }

  private ponerEjemplo(descripcion: DescripcionDeTipo): void {
    this.formulario.parametros().value.set(parametrosDeEjemplo(descripcion));
    this.avisoDeTipo.set(`Se cargó el ejemplo de «${descripcion.nombre}»: cambia los parámetros a lo que necesites.`);
  }

  protected usarAtajo(expresion: string): void {
    this.formulario.programacion.expresion().value.set(expresion);
  }

  protected recargar(): void {
    void this.iniciar(this.id());
  }

  protected irAlCampo(problema: ProblemaDeCampo): void {
    if (problema.campo().formFieldBindings().length > 0) {
      problema.campo().focusBoundControl();
    } else {
      document.getElementById(problema.seccion)?.focus();
    }
  }

  protected fechaDeOcurrencia(fecha: string): string {
    const programacion = this.modelo().programacion;
    return programacion.tipo === 'cron' ? fechaYHoraEnZona(fecha, programacion.zonaHoraria.trim()) : fechaYHora(fecha);
  }

  protected relativo(fecha: string): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
  }

  protected segundosDe(valor: number): string {
    return segundos(valor);
  }

  private alIntentarConErrores(): void {
    this.intentado.set(true);
    this.fallo.set(null);
    this.conflicto.set(false);
    this.erroresGenerales.set([]);
    this.pidioFocoEnProblemas.update((veces) => veces + 1);
  }

  private async iniciar(id: string | undefined): Promise<void> {
    this.cargando.set(true);
    this.noExiste.set(false);
    this.fallo.set(null);
    this.conflicto.set(false);
    this.erroresGenerales.set([]);
    this.intentado.set(false);
    this.avisoDeTipo.set('');

    try {
      const [tipos, tarea] = await Promise.all([this.api.tipos(), id === undefined ? Promise.resolve(undefined) : this.api.tarea(id)]);
      this.tipos.set(tipos);
      const zona = this.zonaDelNavegador;
      if (tarea) {
        this.version.set(tarea.version);
        this.nombreOriginal.set(tarea.nombre);
        this.formulario().reset(desdeTarea(tarea, tipos, zona));
      } else {
        // Una tarea nueva empieza con el primer tipo y su ejemplo: se ve de inmediato qué se llena.
        const primero = tipos[0];
        this.version.set(undefined);
        this.nombreOriginal.set('');
        this.formulario().reset({ ...formularioVacio(zona), tipo: primero?.tipo ?? '', parametros: primero ? parametrosDeEjemplo(primero) : {} });
      }
    } catch (excepcion) {
      const error = aErrorApi(excepcion);
      if (error.estado === 404) {
        this.noExiste.set(true);
      } else {
        this.fallo.set(error);
      }
    } finally {
      this.cargando.set(false);
    }
  }

  /** La acción del formulario: crea o reemplaza la tarea y devuelve los errores de campo que señale la API. */
  private async enviar(): Promise<TreeValidationResult> {
    this.intentado.set(true);
    this.fallo.set(null);
    this.conflicto.set(false);
    this.erroresGenerales.set([]);

    const solicitud = aSolicitud(this.modelo(), this.descripcionDelTipo(), this.version());
    const id = this.id();
    try {
      const guardada = id === undefined ? await this.api.crearTarea(solicitud) : await this.api.reemplazarTarea(id, solicitud);
      this.avisos.open(id === undefined ? `Se creó «${guardada.nombre}».` : `Se guardó «${guardada.nombre}».`, undefined, { duration: 5000 });
      await this.router.navigate(['/tareas', guardada.id]);
      return undefined;
    } catch (excepcion) {
      return this.alFallar(aErrorApi(excepcion));
    }
  }

  /**
   * Un 400 (o el 409 del nombre repetido) trae los errores por campo: se ponen en su campo. Lo que no corresponda a un campo (o
   * cualquier otro fallo: sin conexión, un error del servidor, la tarea que cambió mientras se editaba) sale en el aviso de arriba.
   */
  private alFallar(error: ErrorApi): ValidationError.WithOptionalFieldTree[] {
    const deCampo: ValidationError.WithOptionalFieldTree[] = [];
    const generales: string[] = [];

    if (error.estado === 400 || error.estado === 409) {
      for (const [clave, mensajes] of Object.entries(error.campos)) {
        const campo = clave === '' ? undefined : buscarCampo(this.formulario, clave);
        for (const mensaje of mensajes) {
          if (campo) {
            deCampo.push({ kind: 'servidor', fieldTree: campo, message: mensaje });
          } else {
            generales.push(mensaje);
          }
        }
      }
    }

    if (deCampo.length === 0 && generales.length === 0) {
      this.fallo.set(error);
      this.conflicto.set(error.estado === 409);
    }

    this.erroresGenerales.set(generales);
    this.pidioFocoEnProblemas.update((veces) => veces + 1);
    return deCampo;
  }
}
