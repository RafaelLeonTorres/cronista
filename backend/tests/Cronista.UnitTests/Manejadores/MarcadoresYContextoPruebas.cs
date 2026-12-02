using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.UnitTests.Apoyo;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.UnitTests.Manejadores;

public class MarcadoresPruebas
{
    [Fact]
    public void Reemplaza_cada_marcador_conocido()
    {
        var ejecucion = Guid.NewGuid();
        var contexto = Contextos.Crear("{}", intento: 3, ejecucionId: ejecucion);

        var texto = Marcadores.Resolver("e={{ejecucion}} t={{tarea}} i={{intento}} p={{programada}}", contexto, incluirSecretos: true);

        Assert.Equal($"e={ejecucion} t={contexto.TareaId} i=3 p=2026-12-02T12:00:00Z", texto);
    }

    [Fact]
    public void Tolera_espacios_dentro_de_las_llaves()
    {
        var contexto = Contextos.Crear("{}", intento: 2);

        Assert.Equal("2", Marcadores.Resolver("{{ intento }}", contexto, incluirSecretos: true));
    }

    [Fact]
    public void Un_texto_sin_marcadores_queda_igual()
    {
        Assert.Equal("hola {mundo}", Marcadores.Resolver("hola {mundo}", Contextos.Crear("{}"), incluirSecretos: true));
    }

    [Fact]
    public void Los_secretos_salen_del_proveedor_o_como_asteriscos_si_no_se_incluyen()
    {
        var contexto = Contextos.Crear("{}", secretos: new SecretosFijos(new() { ["TOKEN"] = "abc" }));

        Assert.Equal("Bearer abc", Marcadores.Resolver("Bearer {{secreto:TOKEN}}", contexto, incluirSecretos: true));
        Assert.Equal("Bearer ***", Marcadores.Resolver("Bearer {{secreto:TOKEN}}", contexto, incluirSecretos: false));
    }

    [Fact]
    public void Un_secreto_que_falta_es_un_error_permanente()
    {
        var error = Assert.Throws<ErrorPermanente>(() => Marcadores.Resolver("{{secreto:FALTA}}", Contextos.Crear("{}"), incluirSecretos: true));

        Assert.Contains("FALTA", error.Message);
    }

    [Theory]
    [InlineData("{{usuario}}")]
    [InlineData("{{ejecucion:x}}")]
    [InlineData("{{secreto}}")]
    public void Un_marcador_que_no_existe_es_un_error_permanente(string texto)
    {
        Assert.Throws<ErrorPermanente>(() => Marcadores.Resolver(texto, Contextos.Crear("{}"), incluirSecretos: true));
    }

    [Fact]
    public void Desconocidos_encuentra_los_que_no_existen_sin_repetirlos()
    {
        var desconocidos = Marcadores.Desconocidos("{{ejecucion}} {{usuario}} {{usuario}} {{secreto:X}} {{secreto}} {{intento:2}}");

        Assert.Equal(["{{usuario}}", "{{secreto}}", "{{intento:2}}"], desconocidos);
    }

    [Fact]
    public void Secretos_lista_los_nombres_que_se_mencionan()
    {
        Assert.Equal(["A", "B_2"], Marcadores.Secretos("{{secreto:A}} x {{secreto:B_2}} {{secreto:A}} {{ejecucion}}"));
    }
}

public class ContextoDeEjecucionPruebas
{
    [Fact]
    public void Registrar_anota_una_linea_con_la_hora_del_reloj()
    {
        var reloj = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 30, 15, 250, TimeSpan.Zero));
        var contexto = Contextos.Crear("{}", reloj: reloj);

        contexto.Registrar("Empieza");
        reloj.Advance(TimeSpan.FromSeconds(2));
        contexto.Registrar("Termina");

        Assert.Equal("12:30:15.250Z Empieza\n12:30:17.250Z Termina\n", contexto.Salida);
    }

    [Fact]
    public void La_salida_tiene_un_tope_y_lo_avisa_una_sola_vez()
    {
        var contexto = Contextos.Crear("{}");

        for (var i = 0; i < 5_000; i++)
        {
            contexto.Registrar($"línea {i}");
        }

        var salida = contexto.Salida;
        Assert.True(salida.Length <= ContextoDeEjecucion.SalidaMaximaCaracteres + 40);
        Assert.EndsWith("[…salida truncada]\n", salida);
        Assert.Equal(1, salida.Split("[…salida truncada]").Length - 1);
    }

    [Fact]
    public void Una_linea_enorme_se_recorta()
    {
        var contexto = Contextos.Crear("{}");

        contexto.Registrar(new string('x', 10_000));

        Assert.True(contexto.Salida.Length < 2_100);
        Assert.Contains("…", contexto.Salida);
    }

    [Fact]
    public async Task Se_puede_registrar_desde_varios_hilos()
    {
        var contexto = Contextos.Crear("{}");

        // 400 líneas de unos 30 caracteres caben en el tope de la salida (16,000), así que no se pierde ninguna.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(h => Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                contexto.Registrar($"hilo {h} línea {i}");
            }
        })));

        Assert.Equal(400, contexto.Salida.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }
}

public class NombresDeEnumPruebas
{
    [Theory]
    [InlineData(Cronista.Core.Ejecuciones.EstadoDeEjecucion.Pendiente, "pendiente")]
    [InlineData(Cronista.Core.Ejecuciones.EstadoDeEjecucion.EnCurso, "en_curso")]
    [InlineData(Cronista.Core.Ejecuciones.EstadoDeEjecucion.EsperandoReintento, "esperando_reintento")]
    public void Se_escriben_en_snake_case_y_se_leen_de_vuelta(Cronista.Core.Ejecuciones.EstadoDeEjecucion estado, string texto)
    {
        Assert.Equal(texto, NombresDeEnum.Texto(estado));
        Assert.Equal(estado, NombresDeEnum.Valor<Cronista.Core.Ejecuciones.EstadoDeEjecucion>(texto));
    }

    [Fact]
    public void Un_texto_que_no_es_del_enum_no_se_convierte()
    {
        Assert.False(NombresDeEnum.TryValor<Cronista.Core.Ejecuciones.EstadoDeEjecucion>("EnCurso", out _));
        Assert.False(NombresDeEnum.TryValor<Cronista.Core.Ejecuciones.EstadoDeEjecucion>(null, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => NombresDeEnum.Valor<Cronista.Core.Ejecuciones.EstadoDeEjecucion>("inventado"));
    }

    [Fact]
    public void Las_opciones_son_todos_los_valores()
    {
        Assert.Equal(
            ["pendiente", "en_curso", "esperando_reintento", "exitosa", "fallida", "cancelada", "omitida"],
            NombresDeEnum.Opciones<Cronista.Core.Ejecuciones.EstadoDeEjecucion>());
    }

    [Fact]
    public void Los_estados_activos_y_terminales_son_complementarios()
    {
        foreach (var estado in Enum.GetValues<Cronista.Core.Ejecuciones.EstadoDeEjecucion>())
        {
            Assert.NotEqual(Cronista.Core.Ejecuciones.EstadosExtensiones.EsActiva(estado), Cronista.Core.Ejecuciones.EstadosExtensiones.EsTerminal(estado));
        }

        Assert.True(Cronista.Core.Ejecuciones.EstadosExtensiones.EsActiva(Cronista.Core.Ejecuciones.EstadoDeEjecucion.EsperandoReintento));
        Assert.True(Cronista.Core.Ejecuciones.EstadosExtensiones.EsTerminal(Cronista.Core.Ejecuciones.EstadoDeEjecucion.Omitida));
    }
}
