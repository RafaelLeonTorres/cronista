using System.Text.Json;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.UnitTests.Apoyo;

namespace Cronista.UnitTests.Manejadores;

/// <summary>El manejador que muestra el README («Agregar un tipo de tarea»): si deja de compilar o de funcionar, el README miente.</summary>
public class EjemploDelReadmePruebas
{
    public sealed class ManejadorDeSaludo : IManejadorDeTarea
    {
        private sealed record Parametros(string? Nombre);

        public string Tipo => "saludo";

        public DescripcionDeTipo Descripcion { get; } = new(
            "saludo", "Saludo", "Escribe un saludo en la salida del intento.",
            [new("nombre", "Nombre", TipoDeCampo.Texto, Obligatorio: true)],
            ElementosJson.Desde("""{ "nombre": "mundo" }"""));

        public IReadOnlyList<ErrorDeCampo> Validar(JsonElement parametros) =>
            LectorDeParametros.Leer<Parametros>(parametros, out var error) is { Nombre.Length: > 0 }
                ? [] : [error ?? new("nombre", "Escribe un nombre.")];

        public Task EjecutarAsync(ContextoDeEjecucion contexto, CancellationToken cancelacion)
        {
            var parametros = LectorDeParametros.Leer<Parametros>(contexto.Parametros, out var error)
                ?? throw new ErrorPermanente(error!.Mensaje);   // permanente: no se reintenta
            contexto.Registrar($"Hola, {parametros.Nombre}.");
            return Task.CompletedTask;                          // un ErrorTransitorio sí se reintenta
        }
    }

    [Fact]
    public void El_tipo_se_registra_en_el_catalogo_con_su_descripcion_para_el_formulario()
    {
        var catalogo = new CatalogoDeManejadores([new ManejadorDeSaludo()]);

        var tipo = Assert.Single(catalogo.Todos).Descripcion;

        Assert.Equal("saludo", tipo.Tipo);
        Assert.Equal("nombre", Assert.Single(tipo.Campos).Nombre);
        Assert.Equal("mundo", tipo.ParametrosDeEjemplo.GetProperty("nombre").GetString());
        Assert.NotNull(catalogo.Buscar("saludo"));
    }

    [Theory]
    [InlineData("""{ "nombre": "Ana" }""", 0)]
    [InlineData("""{ "nombre": "" }""", 1)]
    [InlineData("""{}""", 1)]
    public void Validar_acepta_un_nombre_y_rechaza_su_ausencia(string parametros, int errores)
    {
        var resultado = new ManejadorDeSaludo().Validar(ElementosJson.Desde(parametros));

        Assert.Equal(errores, resultado.Count);
    }

    [Fact]
    public async Task Ejecutar_deja_el_saludo_en_la_salida_del_intento()
    {
        var contexto = Contextos.Crear("""{ "nombre": "Ana" }""");

        await new ManejadorDeSaludo().EjecutarAsync(contexto, CancellationToken.None);

        Assert.Contains("Hola, Ana.", contexto.Salida);
    }

    [Fact]
    public async Task Con_parametros_que_ya_no_sirven_falla_con_un_error_permanente_que_no_se_reintenta()
    {
        var contexto = Contextos.Crear("[1, 2]");

        var fallo = await Assert.ThrowsAsync<ErrorPermanente>(() => new ManejadorDeSaludo().EjecutarAsync(contexto, CancellationToken.None));

        Assert.False(fallo.EsReintentable);
    }
}
