namespace Cronista.Core.Comun;

/// <summary>Un problema de un campo de lo que envió una persona, con la ruta del campo (<c>parametros.url</c>).</summary>
public sealed record ErrorDeCampo(string Campo, string Mensaje);

/// <summary>
/// Lo que lanza un manejador cuando algo sale mal y sabe de qué clase es. Cualquier otra excepción se trata como
/// transitoria: se reintenta hasta agotar los intentos.
/// </summary>
public abstract class ErrorDeTarea : Exception
{
    protected ErrorDeTarea(string mensaje, Exception? causa = null)
        : base(mensaje, causa)
    {
    }

    /// <summary>Si tiene sentido volver a intentar: una red caída sí, una dirección mal escrita no.</summary>
    public abstract bool EsReintentable { get; }

    /// <summary>Lo que pidió el destino con <c>Retry-After</c>: no volver a intentar antes.</summary>
    public TimeSpan? EsperarAlMenos { get; init; }
}

/// <summary>Un fallo que puede pasar solo: un 503, una red caída, un tiempo agotado.</summary>
public sealed class ErrorTransitorio(string mensaje, Exception? causa = null) : ErrorDeTarea(mensaje, causa)
{
    public override bool EsReintentable => true;
}

/// <summary>Un fallo que se repetiría igual: un 404, unos parámetros inválidos, un tipo que no existe.</summary>
public sealed class ErrorPermanente(string mensaje, Exception? causa = null) : ErrorDeTarea(mensaje, causa)
{
    public override bool EsReintentable => false;
}
