/** Una conexión de eventos que las pruebas manejan a mano (jsdom no trae EventSource). */
export class FuenteFalsa {
  readyState = 0;
  cerrada = false;
  private readonly oyentes = new Map<string, ((evento: Event) => void)[]>();

  constructor(readonly url: string) {}

  addEventListener(tipo: string, oyente: (evento: Event) => void): void {
    this.oyentes.set(tipo, [...(this.oyentes.get(tipo) ?? []), oyente]);
  }

  close(): void {
    this.cerrada = true;
    this.readyState = 2;
  }

  /** Hace llegar un aviso del servidor; <c>datos</c> es el cuerpo del mensaje (un JSON como texto). */
  emitir(tipo: string, datos?: string): void {
    for (const oyente of this.oyentes.get(tipo) ?? []) {
      oyente(new MessageEvent(tipo, { data: datos }));
    }
  }
}
