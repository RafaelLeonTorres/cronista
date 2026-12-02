using Cronista.Core.Comun;

namespace Cronista.Core.Reintentos;

/// <summary>Cómo crece la espera entre un intento y el siguiente.</summary>
public enum EstrategiaDeEspera
{
    /// <summary>Siempre la misma espera.</summary>
    Fija,

    /// <summary>La espera inicial multiplicada por el número de fallos: 5, 10, 15...</summary>
    Lineal,

    /// <summary>La espera inicial por el factor elevado al número de fallos menos uno: 5, 10, 20, 40...</summary>
    Exponencial,
}

/// <summary>Cuánto se mueve al azar la espera, para que cien reintentos no lleguen todos juntos.</summary>
public enum TipoDeJitter
{
    /// <summary>La espera calculada, tal cual.</summary>
    Ninguno,

    /// <summary>Entre la mitad de la espera y la espera completa.</summary>
    Parcial,

    /// <summary>Entre cero y la espera completa.</summary>
    Completo,
}

/// <summary>Qué hacer cuando un intento falla: cuántos intentos hay, cuánto se espera entre ellos y cómo crece esa espera.</summary>
/// <param name="MaximoDeIntentos">Intentos en total, el primero incluido; 1 significa sin reintentos.</param>
/// <param name="Factor">Solo para la estrategia exponencial.</param>
public sealed record PoliticaDeReintentos(
    int MaximoDeIntentos = 3,
    EstrategiaDeEspera Estrategia = EstrategiaDeEspera.Exponencial,
    int EsperaInicialSegundos = 5,
    double Factor = 2,
    int EsperaMaximaSegundos = 300,
    TipoDeJitter Jitter = TipoDeJitter.Completo)
{
    public const int MaximoPermitidoDeIntentos = 10;

    public const int EsperaMaximaPermitidaSegundos = 86_400;

    public static PoliticaDeReintentos SinReintentos { get; } = new(MaximoDeIntentos: 1);

    public IReadOnlyList<ErrorDeCampo> Validar(string prefijo = "reintentos")
    {
        var errores = new List<ErrorDeCampo>();
        if (MaximoDeIntentos is < 1 or > MaximoPermitidoDeIntentos)
        {
            errores.Add(new($"{prefijo}.maximoDeIntentos",
                $"Los intentos van de 1 (sin reintentos) a {MaximoPermitidoDeIntentos}."));
        }

        if (EsperaInicialSegundos is < 1 or > EsperaMaximaPermitidaSegundos)
        {
            errores.Add(new($"{prefijo}.esperaInicialSegundos", "La espera inicial va de 1 segundo a un día (86,400 segundos)."));
        }

        if (EsperaMaximaSegundos is < 1 or > EsperaMaximaPermitidaSegundos)
        {
            errores.Add(new($"{prefijo}.esperaMaximaSegundos", "La espera máxima va de 1 segundo a un día (86,400 segundos)."));
        }
        else if (EsperaMaximaSegundos < EsperaInicialSegundos)
        {
            errores.Add(new($"{prefijo}.esperaMaximaSegundos", "La espera máxima no puede ser menor que la inicial."));
        }

        if (Estrategia == EstrategiaDeEspera.Exponencial && (double.IsNaN(Factor) || Factor is < 1.1 or > 10))
        {
            errores.Add(new($"{prefijo}.factor", "El factor va de 1.1 a 10."));
        }

        if (!Enum.IsDefined(Estrategia))
        {
            errores.Add(new($"{prefijo}.estrategia", "La estrategia no es una de las opciones."));
        }

        if (!Enum.IsDefined(Jitter))
        {
            errores.Add(new($"{prefijo}.jitter", "El jitter no es una de las opciones."));
        }

        return errores;
    }
}
