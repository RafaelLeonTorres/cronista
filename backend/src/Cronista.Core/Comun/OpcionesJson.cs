using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cronista.Core.Comun;

/// <summary>
/// Las opciones de JSON de todo el sistema (la API, la base de datos y las pruebas): propiedades en camelCase, enums en
/// snake_case y sin nulos. Lo que se guarda en una columna <c>jsonb</c> se escribe con las mismas reglas que lo que viaja
/// por la API.
/// </summary>
public static class OpcionesJson
{
    public static JsonSerializerOptions Predeterminadas { get; } = Crear();

    /// <summary>Aplica las reglas a las opciones de otro serializador (por ejemplo, las de la API mínima).</summary>
    public static void Aplicar(JsonSerializerOptions opciones)
    {
        opciones.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        opciones.PropertyNameCaseInsensitive = true;
        opciones.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        // El tipo de una programación ("tipo": "cron") puede no ser la primera propiedad de lo que escribe una persona.
        opciones.AllowOutOfOrderMetadataProperties = true;
        opciones.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
    }

    private static JsonSerializerOptions Crear()
    {
        var opciones = new JsonSerializerOptions();
        Aplicar(opciones);
        return opciones;
    }
}
