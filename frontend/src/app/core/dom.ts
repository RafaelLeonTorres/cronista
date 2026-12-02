/** El texto que hay en el campo que disparó el evento (<c>input</c>, <c>textarea</c>). */
export function valorDe(evento: Event): string {
  return (evento.target as HTMLInputElement | HTMLTextAreaElement).value;
}
