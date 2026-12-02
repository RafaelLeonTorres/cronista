using System.Text;
using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;

namespace Cronista.Core.Tareas;

/// <summary>Lo que define a una tarea: qué corre, cuándo, y qué hacer si falla.</summary>
public sealed record DefinicionDeTarea(
    string Nombre,
    string? Descripcion,
    string Tipo,
    JsonElement Parametros,
    Programacion Programacion,
    PoliticaDeReintentos Reintentos,
    PoliticaDeTraslape Traslape = PoliticaDeTraslape.Omitir,
    PoliticaDeOcurrenciasPerdidas OcurrenciasPerdidas = PoliticaDeOcurrenciasPerdidas.EjecutarUna,
    int TiempoLimiteSegundos = LimitesDeTarea.TiempoLimitePorOmisionSegundos);

/// <summary>Revisa una definición contra los límites y contra el tipo de tarea que eligió, y explica cada problema por campo.</summary>
public sealed class ValidadorDeTarea(CatalogoDeManejadores catalogo)
{
    public IReadOnlyList<ErrorDeCampo> Validar(DefinicionDeTarea tarea)
    {
        var errores = new List<ErrorDeCampo>();

        var nombre = tarea.Nombre?.Trim() ?? "";
        if (nombre.Length is < LimitesDeTarea.NombreMinimo or > LimitesDeTarea.NombreMaximo)
        {
            errores.Add(new("nombre", $"El nombre debe tener de {LimitesDeTarea.NombreMinimo} a {LimitesDeTarea.NombreMaximo} caracteres."));
        }
        else if (nombre.Any(char.IsControl))
        {
            errores.Add(new("nombre", "El nombre no puede tener saltos de línea ni otros caracteres de control."));
        }

        if (tarea.Descripcion is { Length: > LimitesDeTarea.DescripcionMaxima })
        {
            errores.Add(new("descripcion", $"La descripción pesa más de {LimitesDeTarea.DescripcionMaxima} caracteres."));
        }

        ValidarTipoYParametros(tarea, errores);

        if (tarea.Programacion is null)
        {
            errores.Add(new("programacion", "Falta la programación."));
        }
        else
        {
            errores.AddRange(tarea.Programacion.Validar());
        }

        if (tarea.Reintentos is null)
        {
            errores.Add(new("reintentos", "Faltan los reintentos (usa un solo intento para no reintentar)."));
        }
        else
        {
            errores.AddRange(tarea.Reintentos.Validar());
        }

        if (tarea.TiempoLimiteSegundos is < LimitesDeTarea.TiempoLimiteMinimoSegundos or > LimitesDeTarea.TiempoLimiteMaximoSegundos)
        {
            errores.Add(new("tiempoLimiteSegundos",
                $"El tiempo límite va de {LimitesDeTarea.TiempoLimiteMinimoSegundos} segundo a una hora ({LimitesDeTarea.TiempoLimiteMaximoSegundos} segundos)."));
        }

        if (!Enum.IsDefined(tarea.Traslape))
        {
            errores.Add(new("traslape", "El traslape no es una de las opciones (omitir o permitir)."));
        }

        if (!Enum.IsDefined(tarea.OcurrenciasPerdidas))
        {
            errores.Add(new("ocurrenciasPerdidas", "Las ocurrencias perdidas no son una de las opciones (ejecutar_una u omitir)."));
        }

        return errores;
    }

    private void ValidarTipoYParametros(DefinicionDeTarea tarea, List<ErrorDeCampo> errores)
    {
        var manejador = catalogo.Buscar(tarea.Tipo);
        if (manejador is null)
        {
            errores.Add(new("tipo", $"No existe el tipo «{tarea.Tipo}». Los tipos son: {string.Join(", ", catalogo.Claves)}."));
            return;
        }

        var bytes = tarea.Parametros.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? 0
            : Encoding.UTF8.GetByteCount(tarea.Parametros.GetRawText());
        if (bytes > LimitesDeTarea.ParametrosMaximosBytes)
        {
            errores.Add(new("parametros", $"Los parámetros pesan más de {LimitesDeTarea.ParametrosMaximosBytes / 1024} KB."));
            return;
        }

        foreach (var error in manejador.Validar(tarea.Parametros))
        {
            errores.Add(new(error.Campo.Length == 0 ? "parametros" : $"parametros.{error.Campo}", error.Mensaje));
        }
    }
}
