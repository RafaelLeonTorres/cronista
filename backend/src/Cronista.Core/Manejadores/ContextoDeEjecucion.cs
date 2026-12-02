using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Cronista.Core.Manejadores;

/// <summary>De dónde salen los valores de <c>{{secreto:NOMBRE}}</c>: la configuración del trabajador, no la definición de la tarea.</summary>
public interface IProveedorDeSecretos
{
    string? Obtener(string nombre);
}

/// <summary>Un proveedor sin ningún secreto.</summary>
public sealed class SinSecretos : IProveedorDeSecretos
{
    public static SinSecretos Instancia { get; } = new();

    public string? Obtener(string nombre) => null;
}

/// <summary>Lo que recibe un manejador al correr un intento, y donde deja la salida que se guarda con él.</summary>
public sealed class ContextoDeEjecucion
{
    /// <summary>Lo más que se guarda de la salida de un intento.</summary>
    public const int SalidaMaximaCaracteres = 16_000;

    private const int LineaMaximaCaracteres = 2_000;

    private readonly StringBuilder _salida = new();
    private readonly object _candado = new();
    private bool _truncada;

    public required Guid EjecucionId { get; init; }

    public required Guid TareaId { get; init; }

    /// <summary>El número del intento, desde 1. Sigue creciendo aunque la ejecución se reintente a mano.</summary>
    public required int Intento { get; init; }

    public required int IntentosMaximos { get; init; }

    public required DateTimeOffset ProgramadaPara { get; init; }

    public required JsonElement Parametros { get; init; }

    public required TimeProvider Reloj { get; init; }

    public IProveedorDeSecretos Secretos { get; init; } = SinSecretos.Instancia;

    /// <summary>Lo que se ha registrado hasta ahora.</summary>
    public string Salida
    {
        get
        {
            lock (_candado)
            {
                return _salida.ToString();
            }
        }
    }

    /// <summary>
    /// Anota una línea en la salida del intento, con la hora en UTC (con la «Z» al final, para que no se confunda con la hora de
    /// quien mira la pantalla). Pasado el tope (16,000 caracteres) se descarta lo demás.
    /// </summary>
    public void Registrar(string mensaje)
    {
        lock (_candado)
        {
            if (_truncada)
            {
                return;
            }

            var hora = Reloj.GetUtcNow().ToString("HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            var linea = mensaje.Length > LineaMaximaCaracteres ? mensaje[..LineaMaximaCaracteres] + "…" : mensaje;
            var texto = $"{hora} {linea}\n";
            if (_salida.Length + texto.Length > SalidaMaximaCaracteres)
            {
                _salida.Append("[…salida truncada]\n");
                _truncada = true;
                return;
            }

            _salida.Append(texto);
        }
    }
}
