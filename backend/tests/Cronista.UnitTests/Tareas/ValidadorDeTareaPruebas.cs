using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;

namespace Cronista.UnitTests.Tareas;

public class ValidadorDeTareaPruebas
{
    private static readonly CatalogoDeManejadores Catalogo = new([new ManejadorHttp(new HttpClient()), new ManejadorEspera(), new ManejadorFalla()]);

    private static readonly ValidadorDeTarea Validador = new(Catalogo);

    private static DefinicionDeTarea Definicion(
        string nombre = "Latido del servicio",
        string? descripcion = null,
        string tipo = "espera",
        string parametros = """{ "segundos": 5 }""",
        Programacion? programacion = null,
        PoliticaDeReintentos? reintentos = null,
        int tiempoLimite = 60) =>
        new(nombre, descripcion, tipo, ElementosJson.Desde(parametros),
            programacion ?? new ProgramacionCron("*/5 * * * *", "UTC"),
            reintentos ?? new PoliticaDeReintentos(),
            TiempoLimiteSegundos: tiempoLimite);

    [Fact]
    public void Una_definicion_completa_y_correcta_no_tiene_errores()
    {
        Assert.Empty(Validador.Validar(Definicion(descripcion: "Para ver que el servicio responde.")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ab")]
    [InlineData("  ab  ")]
    public void Un_nombre_demasiado_corto_se_rechaza(string nombre)
    {
        var error = Assert.Single(Validador.Validar(Definicion(nombre: nombre)));

        Assert.Equal("nombre", error.Campo);
    }

    [Fact]
    public void El_nombre_se_mide_sin_los_espacios_de_los_lados()
    {
        Assert.Empty(Validador.Validar(Definicion(nombre: "  abc  ")));
    }

    [Fact]
    public void Un_nombre_demasiado_largo_se_rechaza()
    {
        var error = Assert.Single(Validador.Validar(Definicion(nombre: new string('a', 101))));

        Assert.Equal("nombre", error.Campo);
        Assert.Empty(Validador.Validar(Definicion(nombre: new string('a', 100))));
    }

    [Fact]
    public void Un_nombre_con_salto_de_linea_se_rechaza()
    {
        var error = Assert.Single(Validador.Validar(Definicion(nombre: "Primera\nSegunda línea")));

        Assert.Equal("nombre", error.Campo);
    }

    [Fact]
    public void La_descripcion_tiene_tope()
    {
        Assert.Empty(Validador.Validar(Definicion(descripcion: new string('d', 500))));
        Assert.Equal("descripcion", Assert.Single(Validador.Validar(Definicion(descripcion: new string('d', 501)))).Campo);
    }

    [Fact]
    public void Un_tipo_que_no_existe_lista_los_que_si()
    {
        var error = Assert.Single(Validador.Validar(Definicion(tipo: "correo")));

        Assert.Equal("tipo", error.Campo);
        Assert.Contains("espera, falla, http", error.Message());
    }

    [Fact]
    public void Los_errores_de_los_parametros_llevan_su_ruta()
    {
        var error = Assert.Single(Validador.Validar(Definicion(parametros: """{ "segundos": 9999 }""")));

        Assert.Equal("parametros.segundos", error.Campo);
    }

    [Fact]
    public void Unos_parametros_que_no_son_un_objeto_se_reportan_en_parametros()
    {
        var error = Assert.Single(Validador.Validar(Definicion(parametros: "[1, 2]")));

        Assert.Equal("parametros", error.Campo);
    }

    [Fact]
    public void Los_parametros_tienen_un_tope_de_tamano()
    {
        var grandes = $$"""{ "segundos": 5, "relleno": "{{new string('x', 9_000)}}" }""";

        var error = Assert.Single(Validador.Validar(Definicion(parametros: grandes)));

        Assert.Equal("parametros", error.Campo);
        Assert.Contains("8 KB", error.Message());
    }

    [Fact]
    public void Los_errores_de_la_programacion_y_de_los_reintentos_se_suman()
    {
        var errores = Validador.Validar(Definicion(
            programacion: new ProgramacionCron("esto no es cron"),
            reintentos: new PoliticaDeReintentos(MaximoDeIntentos: 50)));

        Assert.Equal(["programacion.expresion", "reintentos.maximoDeIntentos"], errores.Select(e => e.Campo));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3_601)]
    public void El_tiempo_limite_va_de_un_segundo_a_una_hora(int segundos)
    {
        Assert.Equal("tiempoLimiteSegundos", Assert.Single(Validador.Validar(Definicion(tiempoLimite: segundos))).Campo);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3_600)]
    public void Los_extremos_del_tiempo_limite_son_validos(int segundos)
    {
        Assert.Empty(Validador.Validar(Definicion(tiempoLimite: segundos)));
    }

    [Fact]
    public void Las_politicas_que_no_son_una_opcion_se_rechazan()
    {
        var definicion = Definicion() with
        {
            Traslape = (PoliticaDeTraslape)9,
            OcurrenciasPerdidas = (PoliticaDeOcurrenciasPerdidas)9,
        };

        Assert.Equal(["traslape", "ocurrenciasPerdidas"], Validador.Validar(definicion).Select(e => e.Campo));
    }

    [Fact]
    public void El_catalogo_no_acepta_dos_manejadores_del_mismo_tipo()
    {
        Assert.Throws<InvalidOperationException>(() => new CatalogoDeManejadores([new ManejadorEspera(), new ManejadorEspera()]));
    }

    [Fact]
    public void El_catalogo_busca_por_clave_y_las_lista_en_orden()
    {
        Assert.Same(Catalogo.Todos.Single(m => m.Tipo == "falla"), Catalogo.Buscar("falla"));
        Assert.Null(Catalogo.Buscar("nada"));
        Assert.Null(Catalogo.Buscar(null));
        Assert.Equal(["espera", "falla", "http"], Catalogo.Claves);
    }
}

internal static class ErroresExtensiones
{
    public static string Message(this ErrorDeCampo error) => error.Mensaje;
}
