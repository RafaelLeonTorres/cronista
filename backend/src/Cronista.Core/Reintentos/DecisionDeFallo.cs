namespace Cronista.Core.Reintentos;

/// <summary>Por qué ya no se reintenta.</summary>
public enum MotivoDeRendicion
{
    /// <summary>El error se repetiría igual: no tiene caso volver a intentar.</summary>
    ErrorPermanente,

    /// <summary>Se usaron todos los intentos que permitía la política.</summary>
    IntentosAgotados,
}

/// <summary>Lo que sigue después de que un intento falla: volver a intentar a cierta hora o rendirse.</summary>
public abstract record DecisionDeFallo
{
    private DecisionDeFallo()
    {
    }

    public sealed record Reintentar(DateTimeOffset Cuando, TimeSpan Espera) : DecisionDeFallo;

    public sealed record Rendirse(MotivoDeRendicion Motivo) : DecisionDeFallo;

    /// <summary>Decide qué sigue después de un fallo.</summary>
    /// <param name="fallos">Los fallos de esta ejecución contando el que acaba de pasar (1 después del primer intento).</param>
    /// <param name="intentosMaximos">Los intentos que permite esta ejecución (viene de la política con la que nació).</param>
    /// <param name="esReintentable">Si el error puede pasar solo (un 503) o se repetiría igual (un 404).</param>
    /// <param name="esperarAlMenos">Lo que pidió el destino con <c>Retry-After</c>, si pidió algo.</param>
    /// <param name="azar">Un número de [0, 1) para el jitter.</param>
    public static DecisionDeFallo Decidir(
        PoliticaDeReintentos politica,
        int intentosMaximos,
        int fallos,
        bool esReintentable,
        TimeSpan? esperarAlMenos,
        DateTimeOffset ahora,
        double azar)
    {
        if (!esReintentable)
        {
            return new Rendirse(MotivoDeRendicion.ErrorPermanente);
        }

        if (fallos >= intentosMaximos)
        {
            return new Rendirse(MotivoDeRendicion.IntentosAgotados);
        }

        var espera = CalculadoraDeEspera.Calcular(politica, fallos, azar, esperarAlMenos);
        return new Reintentar(ahora + espera, espera);
    }
}
