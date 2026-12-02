using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Programaciones;

namespace Cronista.UnitTests.Programaciones;

public class ProgramacionCronPruebas
{
    private static DateTimeOffset Utc(int año, int mes, int dia, int hora = 0, int minuto = 0, int segundo = 0) =>
        new(año, mes, dia, hora, minuto, segundo, TimeSpan.Zero);

    [Fact]
    public void Una_vez_al_dia_en_la_zona_de_la_Ciudad_de_Mexico()
    {
        // México no tiene horario de verano desde 2022: las 02:00 son siempre las 08:00 UTC.
        var cron = new ProgramacionCron("0 2 * * *");

        Assert.Equal(Utc(2026, 12, 2, 8), cron.Siguiente(Utc(2026, 12, 2, 1)));
        Assert.Equal(Utc(2026, 12, 3, 8), cron.Siguiente(Utc(2026, 12, 2, 8)));
    }

    [Fact]
    public void Cada_cinco_minutos_con_estrictamente_posterior()
    {
        var cron = new ProgramacionCron("*/5 * * * *", "UTC");

        Assert.Equal(Utc(2026, 12, 2, 10, 5), cron.Siguiente(Utc(2026, 12, 2, 10, 0)));
        Assert.Equal(Utc(2026, 12, 2, 10, 5), cron.Siguiente(Utc(2026, 12, 2, 10, 4, 59)));
    }

    [Fact]
    public void Con_seis_campos_los_segundos_van_primero()
    {
        var cron = new ProgramacionCron("*/20 * * * * *", "UTC");

        Assert.Equal(Utc(2026, 12, 2, 10, 0, 20), cron.Siguiente(Utc(2026, 12, 2, 10, 0, 0)));
    }

    [Fact]
    public void Proximas_da_las_siguientes_en_orden()
    {
        var cron = new ProgramacionCron("30 8 * * 1-5", "UTC");

        // 2026-12-04 es viernes: la siguiente es el lunes 7.
        var proximas = cron.Proximas(Utc(2026, 12, 4, 9), 3);

        Assert.Equal([Utc(2026, 12, 7, 8, 30), Utc(2026, 12, 8, 8, 30), Utc(2026, 12, 9, 8, 30)], proximas);
    }

    [Fact]
    public void Una_hora_que_no_existe_corre_al_terminar_el_salto_del_horario_de_verano()
    {
        // En Nueva York, el 8 de marzo de 2026 los relojes pasan de las 02:00 a las 03:00: las 02:30 no existen.
        var cron = new ProgramacionCron("30 2 * * *", "America/New_York");

        // El día anterior corre a las 02:30 EST (07:30 UTC).
        Assert.Equal(Utc(2026, 3, 7, 7, 30), cron.Siguiente(Utc(2026, 3, 7, 0)));

        // Ese día no existen las 02:30: corre a las 03:00 EDT (07:00 UTC), apenas termina el salto.
        Assert.Equal(Utc(2026, 3, 8, 7, 0), cron.Siguiente(Utc(2026, 3, 7, 7, 30)));

        // Y al día siguiente, a las 02:30 EDT (06:30 UTC).
        Assert.Equal(Utc(2026, 3, 9, 6, 30), cron.Siguiente(Utc(2026, 3, 8, 7, 0)));
    }

    [Fact]
    public void Una_hora_repetida_corre_una_sola_vez()
    {
        // En Nueva York, el 1 de noviembre de 2026 los relojes pasan de las 02:00 a las 01:00: la 01:30 ocurre dos veces.
        var cron = new ProgramacionCron("30 1 * * *", "America/New_York");

        // La primera vez (01:30 EDT, 05:30 UTC) corre.
        Assert.Equal(Utc(2026, 11, 1, 5, 30), cron.Siguiente(Utc(2026, 11, 1, 0)));

        // La segunda (01:30 EST, 06:30 UTC) no: la siguiente es la del día después.
        Assert.Equal(Utc(2026, 11, 2, 6, 30), cron.Siguiente(Utc(2026, 11, 1, 5, 30)));
    }

    [Fact]
    public void El_horario_de_verano_de_Madrid_tambien_se_respeta()
    {
        // 29 de marzo de 2026: de las 02:00 a las 03:00 (CET a CEST); las 02:30 no existen.
        var primavera = new ProgramacionCron("30 2 * * *", "Europe/Madrid");
        Assert.Equal(Utc(2026, 3, 29, 1, 0), primavera.Siguiente(Utc(2026, 3, 28, 2, 0)));

        // 25 de octubre de 2026: de las 03:00 a las 02:00 (CEST a CET); las 02:30 ocurren dos veces y corre la primera.
        var otono = new ProgramacionCron("30 2 * * *", "Europe/Madrid");
        Assert.Equal(Utc(2026, 10, 25, 0, 30), otono.Siguiente(Utc(2026, 10, 24, 12)));
        Assert.Equal(Utc(2026, 10, 26, 1, 30), otono.Siguiente(Utc(2026, 10, 25, 0, 30)));
    }

    [Theory]
    [InlineData("@daily", "UTC", 2026, 12, 3, 0)]
    [InlineData("@hourly", "UTC", 2026, 12, 2, 11)]
    public void Los_atajos_valen(string expresion, string zona, int año, int mes, int dia, int hora)
    {
        var cron = new ProgramacionCron(expresion, zona);

        Assert.Empty(cron.Validar());
        Assert.Equal(Utc(año, mes, dia, hora), cron.Siguiente(Utc(2026, 12, 2, 10, 30)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("* * *")]
    [InlineData("* * * * * * *")]
    [InlineData("61 * * * *")]
    [InlineData("* 25 * * *")]
    [InlineData("a b c d e")]
    public void Las_expresiones_mal_escritas_se_explican(string expresion)
    {
        var errores = new ProgramacionCron(expresion).Validar();

        var error = Assert.Single(errores);
        Assert.Equal("programacion.expresion", error.Campo);
        Assert.Contains("no es válida", error.Mensaje);
    }

    [Fact]
    public void Una_expresion_que_nunca_se_cumple_se_rechaza()
    {
        var error = Assert.Single(new ProgramacionCron("0 0 31 2 *").Validar());

        Assert.Equal("programacion.expresion", error.Campo);
        Assert.Contains("nunca se cumple", error.Mensaje);
    }

    [Theory]
    [InlineData("* * * * * *")]
    [InlineData("*/5 * * * * *")]
    [InlineData("0,5 * * * * *")]
    public void Lo_mas_frecuente_es_cada_diez_segundos(string expresion)
    {
        var error = Assert.Single(new ProgramacionCron(expresion, "UTC").Validar());

        Assert.Equal("programacion.expresion", error.Campo);
        Assert.Contains("menos de 10 segundos", error.Mensaje);
    }

    [Fact]
    public void Cada_diez_segundos_si_se_permite()
    {
        Assert.Empty(new ProgramacionCron("*/10 * * * * *", "UTC").Validar());
    }

    [Theory]
    [InlineData("Mordor/Barad-dur")]
    [InlineData("../../etc/passwd")]
    [InlineData("")]
    [InlineData("America/Mexico_City/../../x")]
    public void Las_zonas_horarias_que_no_existen_se_rechazan(string zona)
    {
        var error = Assert.Single(new ProgramacionCron("0 2 * * *", zona).Validar());

        Assert.Equal("programacion.zonaHoraria", error.Campo);
    }

    [Fact]
    public void Se_serializa_con_su_tipo_y_se_lee_aunque_el_tipo_no_vaya_primero()
    {
        var original = new ProgramacionCron("0 2 * * *", "America/Mexico_City");

        var json = JsonSerializer.Serialize<Programacion>(original, OpcionesJson.Predeterminadas);
        Assert.Equal("""{"tipo":"cron","expresion":"0 2 * * *","zonaHoraria":"America/Mexico_City"}""", json);

        var leida = JsonSerializer.Deserialize<Programacion>(
            """{"expresion":"0 2 * * *","zonaHoraria":"America/Mexico_City","tipo":"cron"}""", OpcionesJson.Predeterminadas);
        Assert.Equal(original, leida);
    }

    [Fact]
    public void Sin_zona_vale_la_de_la_Ciudad_de_Mexico()
    {
        var leida = JsonSerializer.Deserialize<Programacion>("""{"tipo":"cron","expresion":"0 2 * * *"}""", OpcionesJson.Predeterminadas);

        Assert.Equal(new ProgramacionCron("0 2 * * *", "America/Mexico_City"), leida);
    }

    [Theory]
    [InlineData("* * * * *", "Cada minuto")]
    [InlineData("*/5 * * * *", "Cada 5 minutos")]
    [InlineData("*/1 * * * *", "Cada minuto")]
    [InlineData("0 * * * *", "Cada hora, en punto")]
    [InlineData("45 * * * *", "Cada hora, en el minuto 45")]
    [InlineData("0 */2 * * *", "Cada 2 horas, en punto")]
    [InlineData("0 2 * * *", "Todos los días a las 02:00")]
    [InlineData("30 8 * * 1-5", "De lunes a viernes a las 08:30")]
    [InlineData("0 9 * * MON,WED,FRI", "Los lunes, miércoles y viernes a las 09:00")]
    [InlineData("0 0 * * 0", "Los domingos a las 00:00")]
    [InlineData("0 0 * * 7", "Los domingos a las 00:00")]
    [InlineData("0 0 * * 6,0", "Los domingos y sábados a las 00:00")]
    [InlineData("0 0 * * 1-3", "De lunes a miércoles a las 00:00")]
    [InlineData("0 0 1 * *", "El día 1 de cada mes a las 00:00")]
    [InlineData("15 10 25 12 *", "El 25 de diciembre a las 10:15")]
    [InlineData("15 10 25 DEC *", "El 25 de diciembre a las 10:15")]
    [InlineData("*/30 * * * * *", "Cada 30 segundos")]
    [InlineData("0 0 2 * * *", "Todos los días a las 02:00")]
    [InlineData("@daily", "Todos los días a las 00:00")]
    [InlineData("@hourly", "Cada hora, en punto")]
    [InlineData("0 0 1,15 * *", "Según la expresión cron 0 0 1,15 * *")]
    [InlineData("0 8-18 * * *", "Según la expresión cron 0 8-18 * * *")]
    public void Se_describe_en_palabras(string expresion, string esperado)
    {
        var descripcion = new ProgramacionCron(expresion, "UTC").Describir();

        Assert.Equal($"{esperado} (UTC)", descripcion);
    }
}
