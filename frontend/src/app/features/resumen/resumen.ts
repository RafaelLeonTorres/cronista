import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

import { GraficaPorFranja } from '../../compartido/grafica-por-franja';
import { InsigniaDeEstado } from '../../compartido/insignia-de-estado';
import { ApiCronista } from '../../core/api';
import { recargarEnVivo } from '../../core/en-vivo';
import { ErrorApi, aErrorApi } from '../../core/errores-api';
import { cuentaRegresiva, duracion, fechaYHora, numero, porcentaje, tiempoRelativo } from '../../core/formato';
import {
  EjecucionResumen,
  EstadoDeEjecucion,
  ProximaDelPanel,
  ResumenDelPanel,
  SerieDelPanel,
  TrabajadorEnElPanel,
} from '../../core/modelos';
import { Reloj } from '../../core/reloj';

interface Indicador {
  clave: string;
  etiqueta: string;
  valor: string;
  detalle: string;
  icono: string;
  clase: string;
}

const RANGOS = [
  { horas: 6, texto: '6 horas' },
  { horas: 24, texto: '24 horas' },
  { horas: 168, texto: '7 días' },
] as const;

/** Lo que primero se quiere ver de lo que está activo: lo que corre, después lo que espera un reintento y al final lo que está en cola. */
const PRIORIDAD: Readonly<Partial<Record<EstadoDeEjecucion, number>>> = { en_curso: 0, esperando_reintento: 1, pendiente: 2 };

@Component({
  selector: 'app-resumen',
  imports: [GraficaPorFranja, InsigniaDeEstado, MatButton, MatIcon, RouterLink],
  templateUrl: './resumen.html',
  styleUrl: './resumen.scss',
})
export class Resumen {
  private readonly api = inject(ApiCronista);
  protected readonly reloj = inject(Reloj);

  protected readonly rangos = RANGOS;
  protected readonly horas = signal<number>(24);
  protected readonly resumen = signal<ResumenDelPanel | null>(null);
  protected readonly serie = signal<SerieDelPanel | null>(null);
  protected readonly activas = signal<EjecucionResumen[]>([]);
  protected readonly fallidas = signal<EjecucionResumen[]>([]);
  protected readonly proximas = signal<ProximaDelPanel[]>([]);
  protected readonly trabajadores = signal<TrabajadorEnElPanel[]>([]);
  protected readonly error = signal<ErrorApi | null>(null);
  protected readonly cargando = signal(true);

  /** Lo que corre primero, luego lo que espera su reintento y al final lo que está en cola. */
  protected readonly activasOrdenadas = computed(() =>
    [...this.activas()].sort((a, b) => (PRIORIDAD[a.estado] ?? 9) - (PRIORIDAD[b.estado] ?? 9)),
  );

  protected readonly indicadores = computed<Indicador[]>(() => {
    const r = this.resumen();
    if (!r) {
      return [];
    }

    const terminadas = r.exitosas + r.fallidas;
    return [
      { clave: 'en-curso', etiqueta: 'Corriendo ahora', valor: numero(r.enCurso), detalle: `${numero(r.trabajadoresVivos)} ${r.trabajadoresVivos === 1 ? 'trabajador activo' : 'trabajadores activos'}`, icono: 'sincronizar', clase: 'en-curso' },
      { clave: 'en-cola', etiqueta: 'En cola', valor: numero(r.enCola), detalle: 'Esperan a que un trabajador las tome', icono: 'lista', clase: 'pendiente' },
      { clave: 'reintentando', etiqueta: 'Reintentando', valor: numero(r.reintentando), detalle: 'Esperan la hora de su siguiente intento', icono: 'reloj', clase: 'reintento' },
      { clave: 'fallidas', etiqueta: 'Fallidas', valor: numero(r.fallidas), detalle: `En las últimas ${this.textoDeLasHoras(r.horas)}`, icono: 'error', clase: 'fallida' },
      { clave: 'exito', etiqueta: 'Éxito', valor: porcentaje(r.porcentajeDeExito), detalle: terminadas === 0 ? 'Todavía sin ejecuciones terminadas' : `${numero(r.exitosas)} de ${numero(terminadas)} terminadas`, icono: 'correcto', clase: 'exitosa' },
      { clave: 'duracion', etiqueta: 'Duración mediana', valor: duracion(r.duracionMedianaMs), detalle: `El 95 % tarda menos de ${duracion(r.duracionP95Ms)}`, icono: 'reloj', clase: 'neutral' },
    ];
  });

  protected readonly sinTrabajadores = computed(() => this.resumen() !== null && this.resumen()!.trabajadoresVivos === 0);

  private lectura = 0;

  constructor() {
    void this.cargar();
    recargarEnVivo(() => void this.cargar());

    // Por si la conexión de eventos no llega (un intermediario que la corta): una lectura por minuto.
    const temporizador = setInterval(() => void this.cargar(), 60_000);
    inject(DestroyRef).onDestroy(() => clearInterval(temporizador));
  }

  protected cambiarHoras(horas: number): void {
    this.horas.set(horas);
    void this.cargar();
  }

  async cargar(): Promise<void> {
    const lectura = ++this.lectura;
    try {
      const horas = this.horas();
      const [resumen, serie, activas, fallidas, proximas, trabajadores] = await Promise.all([
        this.api.resumen(horas),
        this.api.serie(horas),
        this.api.ejecuciones({ estados: ['en_curso', 'esperando_reintento', 'pendiente'], tamano: 10 }),
        this.api.ejecuciones({ estados: ['fallida'], tamano: 5 }),
        this.api.proximas(6),
        this.api.trabajadores(),
      ]);

      // Si ya salió una lectura más nueva, esta quedó vieja.
      if (lectura !== this.lectura) {
        return;
      }

      this.resumen.set(resumen);
      this.serie.set(serie);
      this.activas.set(activas.elementos);
      this.fallidas.set(fallidas.elementos);
      this.proximas.set(proximas);
      this.trabajadores.set(trabajadores);
      this.error.set(null);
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

  protected textoDeLasHoras(horas: number): string {
    return horas === 168 ? '7 días' : `${horas} horas`;
  }

  protected relativo(fecha: string | null | undefined): string {
    return tiempoRelativo(fecha, this.reloj.ahora());
  }

  protected cuenta(fecha: string | null | undefined): string {
    return cuentaRegresiva(fecha, this.reloj.ahora());
  }

  protected completa(fecha: string | null | undefined): string {
    return fechaYHora(fecha);
  }

  protected estadoDelTrabajador(trabajador: TrabajadorEnElPanel): { texto: string; clase: string; icono: string } {
    if (trabajador.detenidoEn) {
      return { texto: 'Detenido', clase: 'cancelada', icono: 'cancelar' };
    }

    return trabajador.vivo
      ? { texto: 'Activo', clase: 'exitosa', icono: 'correcto' }
      : { texto: 'Sin latir', clase: 'fallida', icono: 'advertencia' };
  }
}
