using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Reintentos;

namespace Cronista.UnitTests.Reintentos;

public class CalculadoraDeEsperaPruebas
{
    private static PoliticaDeReintentos Politica(
        EstrategiaDeEspera estrategia, int inicial = 5, int maxima = 300, double factor = 2, TipoDeJitter jitter = TipoDeJitter.Ninguno) =>
        new(MaximoDeIntentos: 10, estrategia, inicial, factor, maxima, jitter);

    private static double[] EsperasEnSegundos(PoliticaDeReintentos politica, int cuantas) =>
        [.. Enumerable.Range(1, cuantas).Select(fallos => CalculadoraDeEspera.Base(politica, fallos).TotalSeconds)];

    [Fact]
    public void La_espera_fija_es_siempre_la_misma()
    {
        Assert.Equal([5, 5, 5, 5], EsperasEnSegundos(Politica(EstrategiaDeEspera.Fija), 4));
    }

    [Fact]
    public void La_espera_lineal_crece_en_pasos_iguales()
    {
        Assert.Equal([5, 10, 15, 20], EsperasEnSegundos(Politica(EstrategiaDeEspera.Lineal), 4));
    }

    [Fact]
    public void La_espera_exponencial_se_multiplica_por_el_factor()
    {
        Assert.Equal([5, 10, 20, 40, 80], EsperasEnSegundos(Politica(EstrategiaDeEspera.Exponencial), 5));
        Assert.Equal([2, 6, 18, 54], EsperasEnSegundos(Politica(EstrategiaDeEspera.Exponencial, inicial: 2, factor: 3), 4));
    }

    [Fact]
    public void Ninguna_espera_pasa_del_tope()
    {
        Assert.Equal([5, 10, 20, 40, 60, 60, 60], EsperasEnSegundos(Politica(EstrategiaDeEspera.Exponencial, maxima: 60), 7));
        Assert.Equal([5, 10, 15, 20, 20], EsperasEnSegundos(Politica(EstrategiaDeEspera.Lineal, maxima: 20), 5));
    }

    [Fact]
    public void Un_exponente_enorme_no_desborda_ni_se_vuelve_negativo()
    {
        var politica = Politica(EstrategiaDeEspera.Exponencial, factor: 10, maxima: 86_400);

        Assert.Equal(86_400, CalculadoraDeEspera.Base(politica, 500).TotalSeconds);
    }

    [Fact]
    public void Un_numero_de_fallo_menor_que_uno_se_trata_como_el_primero()
    {
        Assert.Equal(CalculadoraDeEspera.Base(Politica(EstrategiaDeEspera.Lineal), 1), CalculadoraDeEspera.Base(Politica(EstrategiaDeEspera.Lineal), 0));
    }

    [Theory]
    [InlineData(TipoDeJitter.Ninguno, 40, 40)]
    [InlineData(TipoDeJitter.Parcial, 20, 40)]
    [InlineData(TipoDeJitter.Completo, 0, 40)]
    public void El_rango_del_jitter_despues_del_cuarto_fallo(TipoDeJitter jitter, double minimaEsperada, double maximaEsperada)
    {
        var politica = Politica(EstrategiaDeEspera.Exponencial, jitter: jitter);

        var (minima, maxima) = CalculadoraDeEspera.Rango(politica, 4);

        Assert.Equal(minimaEsperada, minima.TotalSeconds);
        Assert.Equal(maximaEsperada, maxima.TotalSeconds);
    }

    [Theory]
    [InlineData(TipoDeJitter.Ninguno, 0.0, 40)]
    [InlineData(TipoDeJitter.Ninguno, 0.99, 40)]
    [InlineData(TipoDeJitter.Parcial, 0.0, 20)]
    [InlineData(TipoDeJitter.Parcial, 0.5, 30)]
    [InlineData(TipoDeJitter.Parcial, 1.0, 40)]
    [InlineData(TipoDeJitter.Completo, 0.0, 0)]
    [InlineData(TipoDeJitter.Completo, 0.25, 10)]
    [InlineData(TipoDeJitter.Completo, 1.0, 40)]
    public void El_jitter_mueve_la_espera_segun_el_azar(TipoDeJitter jitter, double azar, double esperados)
    {
        var politica = Politica(EstrategiaDeEspera.Exponencial, jitter: jitter);

        Assert.Equal(esperados, CalculadoraDeEspera.Calcular(politica, 4, azar).TotalSeconds);
    }

    [Fact]
    public void Un_azar_fuera_de_rango_se_recorta()
    {
        var politica = Politica(EstrategiaDeEspera.Fija, jitter: TipoDeJitter.Completo);

        Assert.Equal(5, CalculadoraDeEspera.Calcular(politica, 1, 7).TotalSeconds);
        Assert.Equal(0, CalculadoraDeEspera.Calcular(politica, 1, -3).TotalSeconds);
    }

    [Fact]
    public void Retry_After_alarga_la_espera_pero_nunca_la_acorta()
    {
        var politica = Politica(EstrategiaDeEspera.Fija, inicial: 5, maxima: 120);

        Assert.Equal(30, CalculadoraDeEspera.Calcular(politica, 1, 0, TimeSpan.FromSeconds(30)).TotalSeconds);
        Assert.Equal(5, CalculadoraDeEspera.Calcular(politica, 1, 0, TimeSpan.FromSeconds(2)).TotalSeconds);
    }

    [Fact]
    public void Retry_After_no_pasa_de_la_espera_maxima_de_la_politica()
    {
        var politica = Politica(EstrategiaDeEspera.Fija, inicial: 5, maxima: 60);

        Assert.Equal(60, CalculadoraDeEspera.Calcular(politica, 1, 0, TimeSpan.FromHours(3)).TotalSeconds);
    }

    [Fact]
    public void Con_jitter_completo_Retry_After_sigue_mandando()
    {
        var politica = Politica(EstrategiaDeEspera.Exponencial, jitter: TipoDeJitter.Completo);

        // El jitter daría 0 s, pero el destino pidió 45.
        Assert.Equal(45, CalculadoraDeEspera.Calcular(politica, 3, 0, TimeSpan.FromSeconds(45)).TotalSeconds);
    }
}

public class DecisionDeFalloPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly PoliticaDeReintentos Politica =
        new(MaximoDeIntentos: 3, EstrategiaDeEspera.Exponencial, 5, 2, 300, TipoDeJitter.Ninguno);

    [Fact]
    public void Si_quedan_intentos_y_el_error_es_reintentable_se_reintenta_con_la_espera_de_la_politica()
    {
        var decision = DecisionDeFallo.Decidir(Politica, 3, fallos: 1, esReintentable: true, null, Ahora, 0);

        var reintentar = Assert.IsType<DecisionDeFallo.Reintentar>(decision);
        Assert.Equal(TimeSpan.FromSeconds(5), reintentar.Espera);
        Assert.Equal(Ahora.AddSeconds(5), reintentar.Cuando);
    }

    [Fact]
    public void La_espera_crece_con_cada_fallo()
    {
        var segundo = DecisionDeFallo.Decidir(Politica, 5, fallos: 2, esReintentable: true, null, Ahora, 0);
        var tercero = DecisionDeFallo.Decidir(Politica, 5, fallos: 3, esReintentable: true, null, Ahora, 0);

        Assert.Equal(TimeSpan.FromSeconds(10), Assert.IsType<DecisionDeFallo.Reintentar>(segundo).Espera);
        Assert.Equal(TimeSpan.FromSeconds(20), Assert.IsType<DecisionDeFallo.Reintentar>(tercero).Espera);
    }

    [Fact]
    public void Con_el_ultimo_intento_fallido_se_rinde_por_intentos_agotados()
    {
        var decision = DecisionDeFallo.Decidir(Politica, 3, fallos: 3, esReintentable: true, null, Ahora, 0);

        Assert.Equal(MotivoDeRendicion.IntentosAgotados, Assert.IsType<DecisionDeFallo.Rendirse>(decision).Motivo);
    }

    [Fact]
    public void Un_error_permanente_no_se_reintenta_aunque_queden_intentos()
    {
        var decision = DecisionDeFallo.Decidir(Politica, 10, fallos: 1, esReintentable: false, null, Ahora, 0);

        Assert.Equal(MotivoDeRendicion.ErrorPermanente, Assert.IsType<DecisionDeFallo.Rendirse>(decision).Motivo);
    }

    [Fact]
    public void Con_un_solo_intento_nunca_se_reintenta()
    {
        var decision = DecisionDeFallo.Decidir(PoliticaDeReintentos.SinReintentos, 1, fallos: 1, esReintentable: true, null, Ahora, 0);

        Assert.Equal(MotivoDeRendicion.IntentosAgotados, Assert.IsType<DecisionDeFallo.Rendirse>(decision).Motivo);
    }

    [Fact]
    public void Retry_After_cambia_la_hora_del_siguiente_intento()
    {
        var decision = DecisionDeFallo.Decidir(Politica, 3, fallos: 1, esReintentable: true, TimeSpan.FromSeconds(90), Ahora, 0);

        Assert.Equal(Ahora.AddSeconds(90), Assert.IsType<DecisionDeFallo.Reintentar>(decision).Cuando);
    }
}

public class PoliticaDeReintentosPruebas
{
    [Fact]
    public void La_de_siempre_es_valida()
    {
        Assert.Empty(new PoliticaDeReintentos().Validar());
        Assert.Empty(PoliticaDeReintentos.SinReintentos.Validar());
    }

    [Theory]
    [InlineData(0, "reintentos.maximoDeIntentos")]
    [InlineData(11, "reintentos.maximoDeIntentos")]
    [InlineData(-1, "reintentos.maximoDeIntentos")]
    public void Los_intentos_van_de_uno_a_diez(int intentos, string campo)
    {
        var error = Assert.Single(new PoliticaDeReintentos(MaximoDeIntentos: intentos).Validar());

        Assert.Equal(campo, error.Campo);
    }

    [Theory]
    [InlineData(0, 300, "reintentos.esperaInicialSegundos")]
    [InlineData(5, 0, "reintentos.esperaMaximaSegundos")]
    [InlineData(5, 86_401, "reintentos.esperaMaximaSegundos")]
    [InlineData(60, 30, "reintentos.esperaMaximaSegundos")]
    public void Las_esperas_tienen_limites(int inicial, int maxima, string campo)
    {
        var error = Assert.Single(new PoliticaDeReintentos(3, EstrategiaDeEspera.Fija, inicial, 2, maxima).Validar());

        Assert.Equal(campo, error.Campo);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(10.5)]
    [InlineData(double.NaN)]
    public void El_factor_va_de_uno_punto_uno_a_diez_solo_si_es_exponencial(double factor)
    {
        var error = Assert.Single(new PoliticaDeReintentos(3, EstrategiaDeEspera.Exponencial, 5, factor, 300).Validar());
        Assert.Equal("reintentos.factor", error.Campo);

        Assert.Empty(new PoliticaDeReintentos(3, EstrategiaDeEspera.Lineal, 5, factor, 300).Validar());
    }

    [Fact]
    public void Una_estrategia_o_un_jitter_inexistentes_se_rechazan()
    {
        var errores = new PoliticaDeReintentos(3, (EstrategiaDeEspera)99, 5, 2, 300, (TipoDeJitter)42).Validar();

        Assert.Equal(["reintentos.estrategia", "reintentos.jitter"], errores.Select(e => e.Campo));
    }

    [Fact]
    public void Se_lee_y_se_escribe_como_JSON_con_los_nombres_de_la_API()
    {
        var json = JsonSerializer.Serialize(new PoliticaDeReintentos(5, EstrategiaDeEspera.Lineal, 10, 2, 120, TipoDeJitter.Parcial), OpcionesJson.Predeterminadas);

        Assert.Equal(
            """{"maximoDeIntentos":5,"estrategia":"lineal","esperaInicialSegundos":10,"factor":2,"esperaMaximaSegundos":120,"jitter":"parcial"}""",
            json);

        var leida = JsonSerializer.Deserialize<PoliticaDeReintentos>("""{"maximoDeIntentos":2}""", OpcionesJson.Predeterminadas);
        Assert.Equal(new PoliticaDeReintentos(MaximoDeIntentos: 2), leida);
    }

    [Fact]
    public void Un_numero_en_lugar_del_nombre_de_la_estrategia_no_se_acepta()
    {
        Assert.ThrowsAny<JsonException>(() =>
            JsonSerializer.Deserialize<PoliticaDeReintentos>("""{"estrategia":1}""", OpcionesJson.Predeterminadas));
    }
}
