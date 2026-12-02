import { inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { debounceTime, filter } from 'rxjs';

import { ServicioDeEventos } from './eventos';
import { CambioEnVivo } from './modelos';

/**
 * Vuelve a pedir lo que muestra una pantalla cuando llega un aviso de cambio. Una pausa junta los avisos que llegan casi a la vez
 * (una ejecución que empieza y termina manda varios) en una sola lectura. Un <c>reconectado</c> siempre recarga: los avisos que
 * cayeron mientras no había conexión se perdieron. Se llama en el constructor o en un campo del componente.
 */
export function recargarEnVivo(
  recargar: () => void,
  filtroDeAvisos: (cambio: CambioEnVivo) => boolean = () => true,
  pausaMs = 400,
): void {
  inject(ServicioDeEventos)
    .cambios.pipe(
      filter((cambio) => cambio.tipo === 'reconectado' || filtroDeAvisos(cambio)),
      debounceTime(pausaMs),
      takeUntilDestroyed(),
    )
    .subscribe(() => recargar());
}
