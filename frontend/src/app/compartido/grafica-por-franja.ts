import { Component, computed, input } from '@angular/core';

import { dia, hora, numero } from '../core/formato';
import { PuntoDeLaSerie, SerieDelPanel } from '../core/modelos';

const ANCHO = 720;
const ALTO = 240;
const MARGEN = { izquierda: 40, derecha: 8, arriba: 10, abajo: 26 };

interface Segmento {
  clase: 'exitosa' | 'fallida' | 'cancelada' | 'omitida';
  y: number;
  altura: number;
}

interface Barra {
  x: number;
  ancho: number;
  segmentos: Segmento[];
  titulo: string;
}

interface Marca {
  x: number;
  texto: string;
}

interface Linea {
  y: number;
  valor: number;
}

const ESTADOS = [
  { clase: 'exitosa', campo: 'exitosas', etiqueta: 'Exitosas' },
  { clase: 'fallida', campo: 'fallidas', etiqueta: 'Fallidas' },
  { clase: 'cancelada', campo: 'canceladas', etiqueta: 'Canceladas' },
  { clase: 'omitida', campo: 'omitidas', etiqueta: 'Omitidas' },
] as const;

/** Un valor "redondo" por encima del máximo, para que las líneas guía caigan en números cómodos (4, 5, 10, 20, 50...). */
export function techoDeLaEscala(maximo: number): number {
  if (maximo <= 4) {
    return 4;
  }

  const potencia = 10 ** Math.floor(Math.log10(maximo));
  for (const multiplo of [1, 2, 2.5, 5, 10]) {
    if (maximo <= multiplo * potencia) {
      return multiplo * potencia;
    }
  }

  return 10 * potencia;
}

/**
 * Las ejecuciones que terminaron en cada franja de tiempo, en barras apiladas por estado: SVG propio, sin librerías. Va con su
 * tabla de datos para los lectores de pantalla (y para quien prefiera los números) y cada barra, con su título.
 */
@Component({
  selector: 'app-grafica-por-franja',
  template: `
    @if (hayDatos()) {
      <svg
        class="grafica"
        [attr.viewBox]="'0 0 ' + ancho + ' ' + alto"
        role="img"
        [attr.aria-label]="resumen()"
        preserveAspectRatio="xMidYMid meet"
      >
        @for (linea of lineas(); track linea.valor) {
          <line class="guia" [attr.x1]="margen.izquierda" [attr.x2]="ancho - margen.derecha" [attr.y1]="linea.y" [attr.y2]="linea.y" />
          <text class="eje" [attr.x]="margen.izquierda - 6" [attr.y]="linea.y + 4" text-anchor="end">{{ linea.valor }}</text>
        }
        @for (barra of barras(); track barra.x) {
          <g>
            <title>{{ barra.titulo }}</title>
            @for (segmento of barra.segmentos; track segmento.clase) {
              <rect [class]="'barra ' + segmento.clase" [attr.x]="barra.x" [attr.y]="segmento.y" [attr.width]="barra.ancho" [attr.height]="segmento.altura" />
            }
          </g>
        }
        @for (marca of marcas(); track marca.x) {
          <text class="eje" [attr.x]="marca.x" [attr.y]="alto - 6" text-anchor="middle">{{ marca.texto }}</text>
        }
      </svg>
      <ul class="leyenda" aria-label="Leyenda">
        @for (estado of estados; track estado.clase) {
          <li>
            <span [class]="'muestra ' + estado.clase" aria-hidden="true"></span>{{ estado.etiqueta }}: <strong>{{ totalDe(estado.campo) }}</strong>
          </li>
        }
      </ul>
      <!-- La clase va en un div: una tabla ignora width y overflow, y con la clase en la tabla ensanchaba el documento. -->
      <div class="solo-lectores">
        <table>
          <caption>Ejecuciones terminadas por franja de tiempo</caption>
          <thead>
            <tr>
              <th scope="col">Franja</th>
              <th scope="col">Exitosas</th>
              <th scope="col">Fallidas</th>
              <th scope="col">Canceladas</th>
              <th scope="col">Omitidas</th>
            </tr>
          </thead>
          <tbody>
            @for (punto of conActividad(); track punto.inicio) {
              <tr>
                <th scope="row">{{ etiquetaCompleta(punto) }}</th>
                <td>{{ punto.exitosas }}</td>
                <td>{{ punto.fallidas }}</td>
                <td>{{ punto.canceladas }}</td>
                <td>{{ punto.omitidas }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    } @else {
      <p class="vacio">Todavía no terminó ninguna ejecución en este periodo.</p>
    }
  `,
  styles: `
    :host {
      display: block;
    }

    .grafica {
      display: block;
      width: 100%;
      height: auto;
    }

    .guia {
      stroke: var(--sitio-line);
      stroke-width: 1;
    }

    .eje {
      fill: var(--sitio-ink-2);
      font-size: 12px;
    }

    .barra {
      &.exitosa {
        fill: var(--barra-exitosa);
      }

      &.fallida {
        fill: var(--barra-fallida);
      }

      &.cancelada {
        fill: var(--barra-cancelada);
      }

      &.omitida {
        fill: var(--barra-omitida);
      }
    }

    .leyenda {
      display: flex;
      flex-wrap: wrap;
      gap: 6px 20px;
      margin: 8px 0 0;
      padding: 0;
      list-style: none;
      color: var(--sitio-ink-2);
      font-size: 0.9rem;

      strong {
        color: var(--sitio-ink);
        font-variant-numeric: tabular-nums;
      }
    }

    .muestra {
      display: inline-block;
      width: 0.8rem;
      height: 0.8rem;
      margin-right: 6px;
      border-radius: 2px;
      vertical-align: -1px;

      &.exitosa {
        background-color: var(--barra-exitosa);
      }

      &.fallida {
        background-color: var(--barra-fallida);
      }

      &.cancelada {
        background-color: var(--barra-cancelada);
      }

      &.omitida {
        background-color: var(--barra-omitida);
      }
    }
  `,
})
export class GraficaPorFranja {
  readonly serie = input.required<SerieDelPanel | null>();

  protected readonly ancho = ANCHO;
  protected readonly alto = ALTO;
  protected readonly margen = MARGEN;
  protected readonly estados = ESTADOS;

  private readonly puntos = computed(() => this.serie()?.puntos ?? []);

  protected readonly hayDatos = computed(() => this.puntos().some((p) => this.total(p) > 0));

  protected readonly conActividad = computed(() => this.puntos().filter((p) => this.total(p) > 0));

  private readonly techo = computed(() => techoDeLaEscala(Math.max(0, ...this.puntos().map((p) => this.total(p)))));

  private readonly altoUtil = ALTO - MARGEN.arriba - MARGEN.abajo;

  protected readonly lineas = computed<Linea[]>(() => {
    const techo = this.techo();
    return [0, 0.5, 1].map((fraccion) => ({
      valor: Math.round(techo * fraccion),
      y: MARGEN.arriba + this.altoUtil * (1 - fraccion),
    }));
  });

  protected readonly barras = computed<Barra[]>(() => {
    const puntos = this.puntos();
    if (puntos.length === 0) {
      return [];
    }

    const paso = (ANCHO - MARGEN.izquierda - MARGEN.derecha) / puntos.length;
    const ancho = Math.max(2, paso * 0.72);
    const techo = this.techo();

    return puntos.map((punto, i) => {
      let acumulado = 0;
      const segmentos: Segmento[] = [];
      for (const estado of ESTADOS) {
        const valor = punto[estado.campo];
        if (valor > 0) {
          const altura = (valor / techo) * this.altoUtil;
          acumulado += altura;
          segmentos.push({ clase: estado.clase, y: MARGEN.arriba + this.altoUtil - acumulado, altura });
        }
      }

      return {
        x: MARGEN.izquierda + paso * i + (paso - ancho) / 2,
        ancho,
        segmentos,
        titulo: `${this.etiquetaCompleta(punto)}: ${this.descripcion(punto)}`,
      };
    });
  });

  protected readonly marcas = computed<Marca[]>(() => {
    const puntos = this.puntos();
    const paso = (ANCHO - MARGEN.izquierda - MARGEN.derecha) / Math.max(1, puntos.length);
    const cada = Math.max(1, Math.ceil(puntos.length / 8));
    const larga = (this.serie()?.cubetaSegundos ?? 0) > 3_600;
    return puntos.flatMap((punto, i) =>
      i % cada === 0
        ? [{ x: MARGEN.izquierda + paso * i + paso / 2, texto: larga ? `${dia(punto.inicio)} ${hora(punto.inicio)}` : hora(punto.inicio) }]
        : [],
    );
  });

  protected readonly resumen = computed(() => {
    const total = this.puntos().reduce((suma, p) => suma + this.total(p), 0);
    return `Ejecuciones terminadas por franja de tiempo: ${numero(total)} en total (${ESTADOS.map((e) => `${this.totalDe(e.campo)} ${e.etiqueta.toLowerCase()}`).join(', ')}).`;
  });

  protected totalDe(campo: (typeof ESTADOS)[number]['campo']): string {
    return numero(this.puntos().reduce((suma, p) => suma + p[campo], 0));
  }

  protected etiquetaCompleta(punto: PuntoDeLaSerie): string {
    return `${dia(punto.inicio)}, ${hora(punto.inicio)}`;
  }

  private total(punto: PuntoDeLaSerie): number {
    return punto.exitosas + punto.fallidas + punto.canceladas + punto.omitidas;
  }

  private descripcion(punto: PuntoDeLaSerie): string {
    const partes = ESTADOS.filter((e) => punto[e.campo] > 0).map((e) => `${punto[e.campo]} ${e.etiqueta.toLowerCase()}`);
    return partes.length > 0 ? partes.join(', ') : 'ninguna';
  }
}
