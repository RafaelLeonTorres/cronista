#!/usr/bin/env bash
# Prueba de humo de Cronista contra los contenedores ya levantados (docker compose up -d --build --wait).
# Comprueba, a través de nginx y como lo vería el navegador, que todo está conectado:
#   - la API responde, trae los tipos de tarea y las tareas de ejemplo, y hay dos trabajadores latiendo;
#   - una tarea que falla dos veces y a la tercera sale bien se reintenta de verdad (tres intentos);
#   - un error permanente no se reintenta, y la guardia contra SSRF corta una llamada a una dirección de metadatos;
#   - los avisos en vivo (SSE) atraviesan nginx sin búfer: un trabajador avisa por la base, la API por SSE y llega al cliente;
#   - nginx pone las cabeceras de seguridad y la CSP, corta lo demasiado grande (413) y frena las ráfagas (429).
# Hace falta curl y jq. Uso:  bash scripts/prueba-de-humo.sh [URL_BASE]     (por omisión, http://localhost:8083)
set -euo pipefail

BASE="${1:-${BASE_URL:-http://localhost:8083}}"
TRABAJO="$(mktemp -d)"
# Los ids de las tareas que crea la prueba van a un archivo: crear_tarea corre en un subshell y una variable no sobreviviría.
TAREAS="$TRABAJO/tareas.txt"
: > "$TAREAS"

# Borra una tarea de la prueba. La ráfaga del final deja a esta IP sin cupo en nginx unos segundos: se reintenta hasta que pase.
borrar_tarea() {
  local estado
  for _ in 1 2 3 4 5 6; do
    estado=$(curl -s -o /dev/null -w '%{http_code}' -X DELETE "$BASE/api/tareas/$1" || true)
    [[ "$estado" == 204 || "$estado" == 404 ]] && return 0
    sleep 1
  done
  echo "No se pudo borrar la tarea $1 de la prueba (último estado: $estado)." >&2
}

limpiar() {
  # Las tareas de la prueba se borran con su historial: la base queda como estaba.
  while read -r id; do
    [[ -n "$id" ]] && borrar_tarea "$id"
  done < "$TAREAS"
  rm -rf "$TRABAJO"
}
trap limpiar EXIT
cd "$TRABAJO"

paso() { echo "▸ $*"; }
falla() { echo "✗ $*" >&2; exit 1; }
json() { curl -fsS -H 'Content-Type: application/json' "$@"; }

# Crea una tarea «solo a pedido» y devuelve su id. $1 nombre, $2 tipo, $3 parámetros (JSON), $4 intentos, $5 estrategia.
crear_tarea() {
  local cuerpo id
  cuerpo=$(jq -n --arg nombre "Prueba de humo: $1 ${RANDOM}${RANDOM}" --arg tipo "$2" --argjson parametros "$3" --argjson intentos "$4" \
    '{nombre: $nombre, tipo: $tipo, parametros: $parametros, programacion: {tipo: "manual"},
      reintentos: {maximoDeIntentos: $intentos, estrategia: "fija", esperaInicialSegundos: 1, factor: 2, esperaMaximaSegundos: 1, jitter: "ninguno"},
      traslape: "omitir", ocurrenciasPerdidas: "omitir", tiempoLimiteSegundos: 30}')
  id=$(json -d "$cuerpo" "$BASE/api/tareas" | jq -r '.id')
  [[ -n "$id" && "$id" != "null" ]] || falla "No se pudo crear la tarea «$1»."
  echo "$id" >> "$TAREAS"
  echo "$id"
}

# Pide «ejecutar ahora» y devuelve el id de la ejecución.
ejecutar() { json -X POST "$BASE/api/tareas/$1/ejecutar" | jq -r '.id'; }

# Espera (hasta $3 segundos) a que la ejecución $1 llegue al estado $2.
esperar_estado() {
  local fin=$((SECONDS + $3)) estado=""
  while ((SECONDS < fin)); do
    estado=$(curl -fsS "$BASE/api/ejecuciones/$1" | jq -r '.ejecucion.estado')
    [[ "$estado" == "$2" ]] && return 0
    sleep 1
  done
  falla "La ejecución $1 no llegó a «$2»: está en «$estado»."
}

paso "La API responde a través de nginx"
[[ "$(json "$BASE/api/health" | jq -r '.estado')" == "ok" ]] || falla "/api/health no dice ok."

paso "Trae los cuatro tipos de tarea y las tareas de ejemplo"
json "$BASE/api/tipos" | jq -e '[.[].tipo] | contains(["http","espera","falla","purga"])' >/dev/null || falla "Faltan tipos de tarea."
json "$BASE/api/tareas?tamano=100" | jq -e '.total >= 8' >/dev/null || falla "Faltan las tareas de ejemplo."

paso "Hay dos trabajadores latiendo"
fin=$((SECONDS + 40))
vivos=0
while ((SECONDS < fin)); do
  vivos=$(json "$BASE/api/panel/trabajadores" | jq '[.[] | select(.vivo)] | length')
  ((vivos >= 2)) && break
  sleep 2
done
((vivos >= 2)) || falla "Solo hay $vivos trabajador(es) vivo(s); deberían ser dos."

paso "Los avisos en vivo llegan por nginx sin búfer (SSE)"
curl -sN -m 20 -D sse-cabeceras.txt -o sse.txt "$BASE/api/eventos" &
sse=$!
sleep 2

paso "Una tarea que falla dos veces y a la tercera sale bien se reintenta"
tarea=$(crear_tarea "reintentos" falla '{"fallosAntesDeExito":2,"tipo":"transitorio","duracionMs":50}' 3)
ejecucion=$(ejecutar "$tarea")
esperar_estado "$ejecucion" exitosa 60
json "$BASE/api/ejecuciones/$ejecucion" | jq -e '
  .ejecucion.intentosHechos == 3 and .ejecucion.fallos == 2
  and ([.intentos[].estado] == ["fallido", "fallido", "exitoso"])' >/dev/null || falla "La ejecución no tuvo dos fallos y un éxito."

paso "Un error permanente no se reintenta"
tarea=$(crear_tarea "permanente" falla '{"fallosAntesDeExito":5,"tipo":"permanente","duracionMs":50}' 3)
ejecucion=$(ejecutar "$tarea")
esperar_estado "$ejecucion" fallida 60
json "$BASE/api/ejecuciones/$ejecucion" | jq -e '.ejecucion.intentosHechos == 1' >/dev/null || falla "Un error permanente se reintentó."

paso "La guardia contra SSRF corta una llamada a la dirección de metadatos de la nube"
tarea=$(crear_tarea "SSRF" http '{"metodo":"GET","url":"http://169.254.169.254/latest/meta-data/"}' 1)
ejecucion=$(ejecutar "$tarea")
esperar_estado "$ejecucion" fallida 60
json "$BASE/api/ejecuciones/$ejecucion" | jq -e '.ejecucion.mensaje | contains("que no se permite")' >/dev/null || falla "La guardia no explicó el rechazo."

paso "Lo que no es válido se explica con un 400 por campo, y un nombre repetido con un 409"
estado=$(curl -s -o error.json -w '%{http_code}' -H 'Content-Type: application/json' -d '{"nombre":"x","tipo":"espera"}' "$BASE/api/tareas")
[[ "$estado" == 400 ]] || falla "Una tarea sin programación debía dar 400 y dio $estado."
jq -e '.errors.nombre | length > 0' error.json >/dev/null || falla "El 400 no señala el campo «nombre»."
nombre=$(json "$BASE/api/tareas/$(head -1 "$TAREAS")" | jq -r '.nombre')
estado=$(curl -s -o repetido.json -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "$(jq -n --arg nombre "$nombre" '{nombre: $nombre, tipo: "espera", parametros: {segundos: 1}, programacion: {tipo: "manual"}, reintentos: {maximoDeIntentos: 1, estrategia: "fija", esperaInicialSegundos: 1, factor: 2, esperaMaximaSegundos: 1, jitter: "ninguno"}, traslape: "omitir", ocurrenciasPerdidas: "omitir", tiempoLimiteSegundos: 30}')" \
  "$BASE/api/tareas")
[[ "$estado" == 409 ]] || falla "Un nombre repetido debía dar 409 y dio $estado."

paso "Los avisos en vivo llegaron al cliente mientras corrían las ejecuciones"
wait "$sse" || true
grep -qi '^content-type: text/event-stream' sse-cabeceras.txt || falla "La conexión de eventos no es text/event-stream."
grep -q '^event: listo' sse.txt || falla "No llegó el aviso «listo»."
grep -q '^event: ejecuciones' sse.txt || falla "No llegó ningún aviso de ejecuciones: el aviso del trabajador no cruzó la API y nginx."

paso "La app web se sirve con la CSP, las rutas de Angular caen en index.html y los archivos con hash se guardan un año"
curl -fsS -D web.txt -o index.html "$BASE/"
grep -qi "^content-security-policy: .*script-src 'self'" web.txt || falla "Falta la CSP."
grep -qi "^content-security-policy: .*connect-src 'self'" web.txt || falla "La CSP no limita connect-src."
grep -qi '^x-content-type-options: nosniff' web.txt || falla "Falta X-Content-Type-Options."
grep -qi '^cache-control: no-cache' web.txt || falla "index.html no debe guardarse en caché."
curl -fsS -o /dev/null "$BASE/tareas/una-ruta-de-angular"
js=$(grep -o 'main-[A-Za-z0-9_-]*\.js' index.html | head -1)
[[ -n "$js" ]] || falla "index.html no carga el main con hash."
curl -fsS -D js.txt -o /dev/null "$BASE/$js"
grep -qi '^cache-control: .*immutable' js.txt || falla "El archivo con hash no es inmutable."

paso "La API lleva las cabeceras de seguridad, no dice qué servidor es y un 404 sale en problem+json"
curl -fsS -D api.txt -o /dev/null "$BASE/api/health"
grep -qi '^x-content-type-options: nosniff' api.txt || falla "La API no lleva nosniff."
if grep -qi '^server: kestrel' api.txt; then falla "La API no debe decir qué servidor es."; fi
estado=$(curl -s -o noexiste.json -w '%{http_code} %{content_type}' "$BASE/api/no-existe")
[[ "$estado" == '404 application/problem+json'* ]] || falla "Un 404 debía salir en problem+json: «$estado»."

paso "nginx corta lo demasiado grande con un 413 en problem+json"
head -c 200000 /dev/zero > grande.bin
estado=$(curl -s -o grande.json -w '%{http_code}' -X POST -H 'Content-Type: application/json' --data-binary @grande.bin "$BASE/api/programaciones/vista-previa" || true)
[[ "$estado" == 413 ]] || falla "Un cuerpo de 200 KB debía dar 413 y dio $estado."
grep -q 'demasiado grande' grande.json || falla "El 413 no explica nada."

paso "Pasado el cupo de nginx, una ráfaga recibe 429 en problem+json, y antes de él todo funciona"
curl -s --parallel --parallel-max 60 -o /dev/null -w '%{http_code} %{content_type}\n' "$BASE/api/health?n=[1-150]" | tr -d '\r' > rafaga.txt
sort rafaga.txt | uniq -c
grep -qx '429 application/problem+json' rafaga.txt || falla "La ráfaga no recibió ningún 429."
grep -qx '200 application/json; charset=utf-8' rafaga.txt || falla "La ráfaga no recibió ningún 200."

echo "✔ Todo bien: Cronista responde, reintenta, avisa en vivo y está protegido por nginx."
