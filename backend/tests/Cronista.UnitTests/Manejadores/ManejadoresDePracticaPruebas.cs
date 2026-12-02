using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.UnitTests.Apoyo;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.UnitTests.Manejadores;

public class ManejadorEsperaPruebas
{
    private static readonly ManejadorEspera Manejador = new();

    /// <summary>Adelanta el reloj de mentira, de a un paso, hasta que la tarea termine (o falle).</summary>
    internal static async Task AdelantarHastaTerminar(FakeTimeProvider reloj, Task tarea, TimeSpan paso)
    {
        for (var i = 0; i < 5_000 && !tarea.IsCompleted; i++)
        {
            reloj.Advance(paso);
            await Task.Yield();
        }

        await tarea.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Espera_los_segundos_pedidos_y_anota_su_avance()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);
        var contexto = Contextos.Crear("""{ "segundos": 12 }""", reloj: reloj);

        await AdelantarHastaTerminar(reloj, Manejador.EjecutarAsync(contexto, default), TimeSpan.FromSeconds(1));

        Assert.Contains("Espera de 12 segundos.", contexto.Salida);
        Assert.Contains("Van 5 de 12 segundos.", contexto.Salida);
        Assert.Contains("Van 10 de 12 segundos.", contexto.Salida);
        Assert.EndsWith("Listo.\n", contexto.Salida);
        Assert.True(reloj.GetUtcNow() - Contextos.Programada >= TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task No_termina_antes_de_tiempo()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);

        var tarea = Manejador.EjecutarAsync(Contextos.Crear("""{ "segundos": 10 }""", reloj: reloj), default);
        reloj.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(50);

        Assert.False(tarea.IsCompleted);
        await AdelantarHastaTerminar(reloj, tarea, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Se_cancela_en_cualquier_momento()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);
        using var fuente = new CancellationTokenSource();
        var tarea = Manejador.EjecutarAsync(Contextos.Crear("""{ "segundos": 100 }""", reloj: reloj), fuente.Token);
        reloj.Advance(TimeSpan.FromSeconds(3));

        await fuente.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarea);
    }

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "segundos": 0 }""")]
    [InlineData("""{ "segundos": 601 }""")]
    [InlineData("""{ "segundos": -4 }""")]
    public void Los_segundos_van_de_uno_a_seiscientos(string json)
    {
        var error = Assert.Single(Manejador.Validar(ElementosJson.Desde(json)));

        Assert.Equal("segundos", error.Campo);
    }

    [Fact]
    public void Unos_segundos_que_no_son_numero_se_explican()
    {
        var error = Assert.Single(Manejador.Validar(ElementosJson.Desde("""{ "segundos": "diez" }""")));

        Assert.Equal("", error.Campo);
    }

    [Fact]
    public async Task Unos_parametros_invalidos_son_un_error_permanente()
    {
        await Assert.ThrowsAsync<ErrorPermanente>(() => Manejador.EjecutarAsync(Contextos.Crear("""{ "segundos": 0 }"""), default));
    }

    [Fact]
    public void El_ejemplo_del_tipo_es_valido()
    {
        Assert.Empty(Manejador.Validar(Manejador.Descripcion.ParametrosDeEjemplo));
    }
}

public class ManejadorFallaPruebas
{
    private static readonly ManejadorFalla Manejador = new();

    private static Task Ejecutar(string parametros, int intento) =>
        Manejador.EjecutarAsync(Contextos.Crear(parametros, intento), default);

    [Fact]
    public async Task Falla_los_primeros_intentos_y_despues_sale_bien()
    {
        const string parametros = """{ "fallosAntesDeExito": 2, "duracionMs": 0 }""";

        await Assert.ThrowsAsync<ErrorTransitorio>(() => Ejecutar(parametros, intento: 1));
        await Assert.ThrowsAsync<ErrorTransitorio>(() => Ejecutar(parametros, intento: 2));
        await Ejecutar(parametros, intento: 3);
    }

    [Fact]
    public async Task El_mensaje_del_fallo_dice_que_intento_era()
    {
        var error = await Assert.ThrowsAsync<ErrorTransitorio>(
            () => Ejecutar("""{ "fallosAntesDeExito": 3, "duracionMs": 0 }""", intento: 2));

        Assert.Equal("Falla controlada: el intento 2 es de los 3 que fallan.", error.Message);
    }

    [Fact]
    public async Task Un_fallo_permanente_es_un_error_permanente()
    {
        var error = await Assert.ThrowsAsync<ErrorPermanente>(
            () => Ejecutar("""{ "fallosAntesDeExito": 1, "tipo": "permanente", "duracionMs": 0 }""", intento: 1));

        Assert.False(error.EsReintentable);
    }

    [Fact]
    public async Task Con_cero_fallos_siempre_sale_bien()
    {
        await Ejecutar("""{ "fallosAntesDeExito": 0, "duracionMs": 0 }""", intento: 1);
    }

    [Fact]
    public async Task Tarda_lo_que_dice_la_duracion()
    {
        var reloj = new FakeTimeProvider(Contextos.Programada);
        var tarea = Manejador.EjecutarAsync(Contextos.Crear("""{ "fallosAntesDeExito": 0, "duracionMs": 300 }""", reloj: reloj), default);

        Assert.False(tarea.IsCompleted);
        await ManejadorEsperaPruebas.AdelantarHastaTerminar(reloj, tarea, TimeSpan.FromMilliseconds(100));
    }

    [Theory]
    [InlineData("""{ }""", "fallosAntesDeExito")]
    [InlineData("""{ "fallosAntesDeExito": -1 }""", "fallosAntesDeExito")]
    [InlineData("""{ "fallosAntesDeExito": 21 }""", "fallosAntesDeExito")]
    [InlineData("""{ "fallosAntesDeExito": 1, "tipo": "raro" }""", "tipo")]
    [InlineData("""{ "fallosAntesDeExito": 1, "duracionMs": -1 }""", "duracionMs")]
    [InlineData("""{ "fallosAntesDeExito": 1, "duracionMs": 10001 }""", "duracionMs")]
    public void Los_parametros_fuera_de_rango_se_explican(string json, string campo)
    {
        var error = Assert.Single(Manejador.Validar(ElementosJson.Desde(json)));

        Assert.Equal(campo, error.Campo);
    }

    [Fact]
    public void El_ejemplo_del_tipo_es_valido()
    {
        Assert.Empty(Manejador.Validar(Manejador.Descripcion.ParametrosDeEjemplo));
    }
}
