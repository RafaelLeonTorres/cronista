# Capturas y banner del README

Salen de la app corriendo, no de un montaje. Con `docker compose up -d --build --wait` (la app en `http://localhost:8083`):

```bash
node docs/capturas/tomar-capturas.mjs     # resumen, resumen-oscuro, tareas, formulario, ejecucion, ejecucion-fallida, historial y movil
node docs/banner.mjs                      # docs/banner-claro.png y docs/banner-oscuro.png
```

- Los dos scripts usan Edge o Chrome sin interfaz y le hablan por el protocolo DevTools (`navegador.mjs`); solo necesitan Node 22 o
  más reciente. Si no encuentra el navegador, dile cuál con la variable `NAVEGADOR`.
- `tomar-capturas.mjs` acepta otra dirección, otra carpeta y el formato: `node docs/capturas/tomar-capturas.mjs http://localhost:4200 salida webp`.
  Busca por la API una ejecución que se reintentó (de «Servicio inestable») y una que se agotó (de «Sincronización lenta»), así que
  necesita el historial de ejemplo que trae la base nueva.
- Lo único que cambia entre corridas son las horas relativas («hace 2 minutos») y lo que esté corriendo en ese momento.
- El banner usa las fuentes de `frontend/node_modules` (corre `npm ci` en `frontend/`) y los colores de `frontend/src/styles.scss`.
