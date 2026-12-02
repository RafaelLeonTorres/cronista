import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    title: 'Resumen · Cronista',
    loadComponent: () => import('./features/resumen/resumen').then((m) => m.Resumen),
  },
  {
    path: 'tareas',
    title: 'Tareas · Cronista',
    loadComponent: () => import('./features/tareas/lista-de-tareas').then((m) => m.ListaDeTareas),
  },
  {
    path: 'tareas/nueva',
    title: 'Nueva tarea · Cronista',
    loadComponent: () => import('./features/tareas/formulario-de-tarea').then((m) => m.FormularioDeTarea),
  },
  {
    path: 'tareas/:id/editar',
    title: 'Editar tarea · Cronista',
    loadComponent: () => import('./features/tareas/formulario-de-tarea').then((m) => m.FormularioDeTarea),
  },
  {
    path: 'tareas/:id',
    title: 'Tarea · Cronista',
    loadComponent: () => import('./features/tareas/detalle-de-tarea').then((m) => m.DetalleDeTarea),
  },
  {
    path: 'historial',
    title: 'Historial · Cronista',
    loadComponent: () => import('./features/historial/historial').then((m) => m.Historial),
  },
  {
    path: 'ejecuciones/:id',
    title: 'Ejecución · Cronista',
    loadComponent: () => import('./features/ejecucion/ejecucion').then((m) => m.Ejecucion),
  },
  { path: '**', redirectTo: '' },
];
