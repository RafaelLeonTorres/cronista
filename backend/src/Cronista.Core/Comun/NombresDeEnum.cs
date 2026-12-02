using System.Text.Json;

namespace Cronista.Core.Comun;

/// <summary>
/// Los enums se escriben igual en la base de datos, en el JSON de la API y en las pruebas: en snake_case
/// (<c>EsperandoReintento</c> es <c>esperando_reintento</c>). Esta tabla los convierte en las dos direcciones.
/// </summary>
public static class NombresDeEnum
{
    public static string Texto<T>(T valor) where T : struct, Enum => Tabla<T>.Textos[valor];

    public static T Valor<T>(string texto) where T : struct, Enum =>
        Tabla<T>.Valores.TryGetValue(texto, out var valor)
            ? valor
            : throw new ArgumentOutOfRangeException(nameof(texto), texto, $"No es un valor de {typeof(T).Name}.");

    public static bool TryValor<T>(string? texto, out T valor) where T : struct, Enum
    {
        valor = default;
        return texto is not null && Tabla<T>.Valores.TryGetValue(texto, out valor);
    }

    /// <summary>Los valores del enum, ya como texto, para armar listas de opciones.</summary>
    public static IReadOnlyList<string> Opciones<T>() where T : struct, Enum => Tabla<T>.Opciones;

    private static class Tabla<T> where T : struct, Enum
    {
        public static readonly IReadOnlyDictionary<T, string> Textos = Enum.GetValues<T>()
            .ToDictionary(valor => valor, valor => JsonNamingPolicy.SnakeCaseLower.ConvertName(valor.ToString()));

        public static readonly IReadOnlyDictionary<string, T> Valores = Textos.ToDictionary(par => par.Value, par => par.Key);

        public static readonly IReadOnlyList<string> Opciones = [.. Textos.Values];
    }
}
