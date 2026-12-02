using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Programaciones;

namespace Cronista.UnitTests.Programaciones;

public class OtrasProgramacionesPruebas
{
    private static DateTimeOffset Utc(int año, int mes, int dia, int hora = 0, int minuto = 0, int segundo = 0) =>
        new(año, mes, dia, hora, minuto, segundo, TimeSpan.Zero);

    private static readonly DateTimeOffset Ancla = Utc(2026, 12, 1);

    [Fact]
    public void El_intervalo_cuenta_desde_el_ancla_sin_deriva()
    {
        var cadaNoventa = new ProgramacionIntervalo(90, Ancla);

        Assert.Equal(Ancla, cadaNoventa.Siguiente(Utc(2026, 11, 30)));
        Assert.Equal(Utc(2026, 12, 1, 0, 3), cadaNoventa.Siguiente(Utc(2026, 12, 1, 0, 2)));
        Assert.Equal(Utc(2026, 12, 1, 0, 4, 30), cadaNoventa.Siguiente(Utc(2026, 12, 1, 0, 3)));

        // Aunque la anterior se haya atrasado, la siguiente cae donde le toca.
        Assert.Equal(Utc(2026, 12, 1, 0, 3), cadaNoventa.Siguiente(Utc(2026, 12, 1, 0, 1, 31)));
        Assert.Equal(Utc(2026, 12, 1, 0, 3), cadaNoventa.Siguiente(Utc(2026, 12, 1, 0, 1, 30).AddMilliseconds(1)));
    }

    [Fact]
    public void Despues_de_muchos_dias_sigue_en_su_cuenta()
    {
        var cadaSiete = new ProgramacionIntervalo(7 * 60, Ancla);

        // Del 1 de diciembre a las 00:00 al 20 a las 13:01 pasan 19 días y 13 horas con 1 minuto: 28,141 minutos.
        // 28,141 = 7 × 4,020 + 1, así que el siguiente múltiplo de 7 está 6 minutos después: 13:07.
        var proximas = cadaSiete.Proximas(Utc(2026, 12, 20, 13, 1), 3);

        Assert.Equal([Utc(2026, 12, 20, 13, 7), Utc(2026, 12, 20, 13, 14), Utc(2026, 12, 20, 13, 21)], proximas);
    }

    [Fact]
    public void Sin_ancla_el_intervalo_cuenta_desde_1970_y_cae_en_horas_redondas()
    {
        var cadaCinco = new ProgramacionIntervalo(300);

        Assert.Equal(Utc(2026, 12, 2, 10, 5), cadaCinco.Siguiente(Utc(2026, 12, 2, 10, 0, 23)));
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(31_536_000, true)]
    [InlineData(31_536_001, false)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    public void El_intervalo_va_de_diez_segundos_a_un_ano(int segundos, bool valido)
    {
        var errores = new ProgramacionIntervalo(segundos).Validar();

        Assert.Equal(valido, errores.Count == 0);
        Assert.All(errores, error => Assert.Equal("programacion.segundos", error.Campo));
    }

    [Theory]
    [InlineData(10, "Cada 10 segundos")]
    [InlineData(90, "Cada 90 segundos")]
    [InlineData(60, "Cada minuto")]
    [InlineData(300, "Cada 5 minutos")]
    [InlineData(3_600, "Cada hora")]
    [InlineData(7_200, "Cada 2 horas")]
    [InlineData(86_400, "Cada día")]
    [InlineData(172_800, "Cada 2 días")]
    public void El_intervalo_se_describe_en_palabras(int segundos, string esperado)
    {
        Assert.Equal(esperado, new ProgramacionIntervalo(segundos).Describir());
    }

    [Fact]
    public void Una_vez_corre_en_su_instante_y_despues_no_hay_mas()
    {
        var unaVez = new ProgramacionUnaVez(Utc(2027, 1, 15, 8));

        Assert.Equal(Utc(2027, 1, 15, 8), unaVez.Siguiente(Utc(2026, 12, 2)));
        Assert.Null(unaVez.Siguiente(Utc(2027, 1, 15, 8)));
        Assert.Null(unaVez.Siguiente(Utc(2027, 2, 1)));
        Assert.Equal("Una sola vez", unaVez.Describir());
    }

    [Fact]
    public void Una_vez_acepta_cualquier_zona_y_siempre_responde_en_utc()
    {
        var local = new ProgramacionUnaVez(new DateTimeOffset(2027, 1, 15, 8, 0, 0, TimeSpan.FromHours(-6)));

        var siguiente = local.Siguiente(Utc(2026, 12, 2));

        Assert.Equal(TimeSpan.Zero, siguiente!.Value.Offset);
        Assert.Equal(Utc(2027, 1, 15, 14), siguiente);
    }

    [Fact]
    public void Una_vez_rechaza_anos_absurdos()
    {
        Assert.Single(new ProgramacionUnaVez(Utc(1999, 1, 1)).Validar());
        Assert.Single(new ProgramacionUnaVez(Utc(2101, 1, 1)).Validar());
        Assert.Empty(new ProgramacionUnaVez(Utc(2027, 1, 1)).Validar());
    }

    [Fact]
    public void Manual_no_tiene_proxima_ocurrencia()
    {
        var manual = new ProgramacionManual();

        Assert.Null(manual.Siguiente(Utc(2026, 12, 2)));
        Assert.Empty(manual.Proximas(Utc(2026, 12, 2), 5));
        Assert.Empty(manual.Validar());
        Assert.Equal("Solo a pedido", manual.Describir());
    }

    [Fact]
    public void Las_cuatro_formas_se_guardan_y_se_leen_como_JSON()
    {
        Programacion[] todas =
        [
            new ProgramacionCron("0 2 * * *", "UTC"),
            new ProgramacionIntervalo(90, Ancla),
            new ProgramacionIntervalo(300),
            new ProgramacionUnaVez(Utc(2027, 1, 15, 8)),
            new ProgramacionManual(),
        ];

        foreach (var original in todas)
        {
            var json = JsonSerializer.Serialize(original, OpcionesJson.Predeterminadas);
            var leida = JsonSerializer.Deserialize<Programacion>(json, OpcionesJson.Predeterminadas);

            Assert.Equal(original, leida);
        }
    }

    [Fact]
    public void El_tipo_se_escribe_en_snake_case()
    {
        Assert.Equal("""{"tipo":"una_vez","en":"2027-01-15T08:00:00+00:00"}""",
            JsonSerializer.Serialize<Programacion>(new ProgramacionUnaVez(Utc(2027, 1, 15, 8)), OpcionesJson.Predeterminadas));
        Assert.Equal("""{"tipo":"manual"}""",
            JsonSerializer.Serialize<Programacion>(new ProgramacionManual(), OpcionesJson.Predeterminadas));
    }

    [Fact]
    public void Un_tipo_desconocido_no_se_lee()
    {
        Assert.ThrowsAny<JsonException>(() =>
            JsonSerializer.Deserialize<Programacion>("""{"tipo":"cada_luna_llena"}""", OpcionesJson.Predeterminadas));
    }
}
