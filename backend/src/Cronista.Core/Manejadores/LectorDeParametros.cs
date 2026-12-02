using System.Text.Json;
using Cronista.Core.Comun;

namespace Cronista.Core.Manejadores;

/// <summary>Lee los parámetros de una tarea (un JSON) hacia el tipo que espera cada manejador.</summary>
internal static class LectorDeParametros
{
    /// <summary>
    /// Convierte los parámetros en <typeparamref name="T"/>. Sin parámetros (o <c>null</c>) vale <c>{}</c>. Si no son un
    /// objeto, o algún campo no tiene el tipo que se espera, devuelve el error (con la clave vacía: es el objeto completo).
    /// </summary>
    public static T? Leer<T>(JsonElement parametros, out ErrorDeCampo? error) where T : class
    {
        error = null;
        try
        {
            switch (parametros.ValueKind)
            {
                case JsonValueKind.Undefined or JsonValueKind.Null:
                    return JsonSerializer.Deserialize<T>("{}", OpcionesJson.Predeterminadas);
                case JsonValueKind.Object:
                    return parametros.Deserialize<T>(OpcionesJson.Predeterminadas);
            }
        }
        catch (JsonException)
        {
        }

        error = new ErrorDeCampo("", "Los parámetros deben ser un objeto JSON con los campos del tipo y los valores del tipo que se pide.");
        return null;
    }
}

/// <summary>Atajos para crear JSON a partir de texto.</summary>
public static class ElementosJson
{
    /// <summary>El objeto vacío: <c>{}</c>.</summary>
    public static JsonElement Vacio { get; } = Desde("{}");

    /// <summary>Un <see cref="JsonElement"/> que sobrevive al <see cref="JsonDocument"/> que lo leyó.</summary>
    public static JsonElement Desde(string json)
    {
        using var documento = JsonDocument.Parse(json);
        return documento.RootElement.Clone();
    }
}
