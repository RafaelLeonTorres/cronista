namespace Cronista.Core.Reintentos;

/// <summary>Cuánto esperar antes del siguiente intento, según la política.</summary>
public static class CalculadoraDeEspera
{
    /// <summary>
    /// La espera después del fallo número <paramref name="fallos"/> (1, 2, 3...) sin jitter y sin pasar de la máxima. Con 5 s,
    /// factor 2 y tope de 60 s sale 5, 10, 20, 40, 60.
    /// </summary>
    public static TimeSpan Base(PoliticaDeReintentos politica, int fallos)
    {
        var k = Math.Max(1, fallos);
        var segundos = politica.Estrategia switch
        {
            EstrategiaDeEspera.Fija => (double)politica.EsperaInicialSegundos,
            EstrategiaDeEspera.Lineal => (double)politica.EsperaInicialSegundos * k,
            EstrategiaDeEspera.Exponencial => politica.EsperaInicialSegundos * Math.Pow(politica.Factor, k - 1),
            _ => throw new ArgumentOutOfRangeException(nameof(politica), politica.Estrategia, "Estrategia desconocida."),
        };

        return Redondear(Math.Min(segundos, politica.EsperaMaximaSegundos));
    }

    /// <summary>La espera más corta y la más larga que puede dar el jitter después del fallo número <paramref name="fallos"/>.</summary>
    public static (TimeSpan Minima, TimeSpan Maxima) Rango(PoliticaDeReintentos politica, int fallos)
    {
        var completa = Base(politica, fallos);
        return politica.Jitter switch
        {
            TipoDeJitter.Ninguno => (completa, completa),
            TipoDeJitter.Parcial => (completa / 2, completa),
            TipoDeJitter.Completo => (TimeSpan.Zero, completa),
            _ => throw new ArgumentOutOfRangeException(nameof(politica), politica.Jitter, "Jitter desconocido."),
        };
    }

    /// <summary>
    /// La espera después del fallo número <paramref name="fallos"/>, con el jitter aplicado. <paramref name="azar"/> es un número
    /// de [0, 1) que pone quien llama (así las pruebas son exactas). Si el destino pidió esperar con <c>Retry-After</c>
    /// (<paramref name="esperarAlMenos"/>), la espera no es menor, pero tampoco pasa de la máxima de la política.
    /// </summary>
    public static TimeSpan Calcular(PoliticaDeReintentos politica, int fallos, double azar, TimeSpan? esperarAlMenos = null)
    {
        var (minima, maxima) = Rango(politica, fallos);
        var conJitter = minima + (maxima - minima) * Math.Clamp(azar, 0, 1);
        var espera = esperarAlMenos is { } pedida && pedida > conJitter ? pedida : conJitter;
        return Redondear(Math.Min(espera.TotalSeconds, politica.EsperaMaximaSegundos));
    }

    private static TimeSpan Redondear(double segundos) => TimeSpan.FromMilliseconds(Math.Round(segundos * 1000));
}
