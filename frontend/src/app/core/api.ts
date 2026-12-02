import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import {
  DescripcionDeTipo,
  EjecucionCreada,
  EjecucionDetalle,
  EjecucionResumen,
  FiltroDeEjecuciones,
  FiltroDeTareas,
  Pagina,
  PoliticaDeReintentos,
  PreviaDeProgramacion,
  PreviaDeReintentos,
  ProximaDelPanel,
  Programacion,
  ResumenDelPanel,
  SerieDelPanel,
  SolicitudDeTarea,
  Tarea,
  TareaResumen,
  TrabajadorEnElPanel,
} from './modelos';

/** Un objeto de parámetros de consulta sin los valores vacíos. */
function parametros(valores: Record<string, string | number | undefined | null>): HttpParams {
  let params = new HttpParams();
  for (const [nombre, valor] of Object.entries(valores)) {
    if (valor !== undefined && valor !== null && valor !== '') {
      params = params.set(nombre, String(valor));
    }
  }

  return params;
}

/** Todo lo que el panel le pide a la API. Cada método devuelve una promesa; un fallo se explica con <c>aErrorApi</c>. */
@Injectable({ providedIn: 'root' })
export class ApiCronista {
  private readonly http = inject(HttpClient);

  // ---- Tipos y vistas previas -------------------------------------------------------------------------------------

  tipos(): Promise<DescripcionDeTipo[]> {
    return firstValueFrom(this.http.get<DescripcionDeTipo[]>('/api/tipos'));
  }

  vistaPreviaDeProgramacion(programacion: Programacion | null, cantidad = 5): Promise<PreviaDeProgramacion> {
    return firstValueFrom(
      this.http.post<PreviaDeProgramacion>('/api/programaciones/vista-previa', { programacion, cantidad }),
    );
  }

  vistaPreviaDeReintentos(reintentos: PoliticaDeReintentos): Promise<PreviaDeReintentos> {
    return firstValueFrom(this.http.post<PreviaDeReintentos>('/api/reintentos/vista-previa', { reintentos }));
  }

  // ---- Tareas -----------------------------------------------------------------------------------------------------

  tareas(filtro: FiltroDeTareas = {}): Promise<Pagina<TareaResumen>> {
    return firstValueFrom(
      this.http.get<Pagina<TareaResumen>>('/api/tareas', {
        params: parametros({
          q: filtro.texto?.trim(),
          tipo: filtro.tipo,
          estado: filtro.estado,
          pagina: filtro.pagina,
          tamano: filtro.tamano,
        }),
      }),
    );
  }

  tarea(id: string): Promise<Tarea> {
    return firstValueFrom(this.http.get<Tarea>(`/api/tareas/${id}`));
  }

  crearTarea(solicitud: SolicitudDeTarea): Promise<Tarea> {
    return firstValueFrom(this.http.post<Tarea>('/api/tareas', solicitud));
  }

  reemplazarTarea(id: string, solicitud: SolicitudDeTarea): Promise<Tarea> {
    return firstValueFrom(this.http.put<Tarea>(`/api/tareas/${id}`, solicitud));
  }

  borrarTarea(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`/api/tareas/${id}`));
  }

  pausar(id: string): Promise<Tarea> {
    return firstValueFrom(this.http.post<Tarea>(`/api/tareas/${id}/pausar`, null));
  }

  reanudar(id: string): Promise<Tarea> {
    return firstValueFrom(this.http.post<Tarea>(`/api/tareas/${id}/reanudar`, null));
  }

  ejecutarAhora(id: string): Promise<EjecucionCreada> {
    return firstValueFrom(this.http.post<EjecucionCreada>(`/api/tareas/${id}/ejecutar`, null));
  }

  // ---- Ejecuciones ------------------------------------------------------------------------------------------------

  ejecuciones(filtro: FiltroDeEjecuciones = {}): Promise<Pagina<EjecucionResumen>> {
    return firstValueFrom(
      this.http.get<Pagina<EjecucionResumen>>('/api/ejecuciones', {
        params: parametros({
          tareaId: filtro.tareaId,
          estado: filtro.estados?.join(','),
          desde: filtro.desde,
          hasta: filtro.hasta,
          pagina: filtro.pagina,
          tamano: filtro.tamano,
        }),
      }),
    );
  }

  ejecucion(id: string): Promise<EjecucionDetalle> {
    return firstValueFrom(this.http.get<EjecucionDetalle>(`/api/ejecuciones/${id}`));
  }

  reintentar(id: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`/api/ejecuciones/${id}/reintentar`, null));
  }

  adelantar(id: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`/api/ejecuciones/${id}/adelantar`, null));
  }

  cancelar(id: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`/api/ejecuciones/${id}/cancelar`, null));
  }

  // ---- Panel ------------------------------------------------------------------------------------------------------

  resumen(horas: number): Promise<ResumenDelPanel> {
    return firstValueFrom(this.http.get<ResumenDelPanel>('/api/panel/resumen', { params: parametros({ horas }) }));
  }

  serie(horas: number): Promise<SerieDelPanel> {
    return firstValueFrom(this.http.get<SerieDelPanel>('/api/panel/serie', { params: parametros({ horas }) }));
  }

  trabajadores(): Promise<TrabajadorEnElPanel[]> {
    return firstValueFrom(this.http.get<TrabajadorEnElPanel[]>('/api/panel/trabajadores'));
  }

  proximas(cantidad: number): Promise<ProximaDelPanel[]> {
    return firstValueFrom(this.http.get<ProximaDelPanel[]>('/api/panel/proximas', { params: parametros({ cantidad }) }));
  }
}
