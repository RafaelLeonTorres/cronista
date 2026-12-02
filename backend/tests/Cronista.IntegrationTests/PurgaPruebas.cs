using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Datos.Manejadores;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class PurgaPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    private ContextoDeEjecucion Contexto(string parametros) =>
        new()
        {
            EjecucionId = Guid.NewGuid(),
            TareaId = Guid.NewGuid(),
            Intento = 1,
            IntentosMaximos = 1,
            ProgramadaPara = _escenario.Ahora,
            Parametros = ElementosJson.Desde(parametros),
            Reloj = _escenario.Reloj,
        };

    [Fact]
    public async Task Borra_lo_terminado_hace_mas_de_los_dias_que_se_conservan_y_deja_todo_lo_demas()
    {
        var tarea = await _escenario.TareaAsync();
        var vieja = _escenario.Ahora.AddDays(-31);
        var reciente = _escenario.Ahora.AddDays(-10);

        var exitosaVieja = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: vieja);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: vieja);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Cancelada, terminadaEn: vieja);
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Omitida, terminadaEn: vieja);
        var exitosaReciente = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: reciente);
        var pendiente = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Pendiente);
        var esperando = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, fallos: 1);
        await _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET creada_en = '{vieja:O}' WHERE id IN ('{pendiente.Id}', '{esperando.Id}')");
        await _escenario.EjecutarSqlAsync(
            $"INSERT INTO intentos (ejecucion_id, numero, iniciado_en, estado, trabajador_id) VALUES ('{exitosaVieja.Id}', 1, '{vieja:O}', 'exitoso', 'w')");
        await _escenario.EjecutarSqlAsync(
            $"INSERT INTO intentos (ejecucion_id, numero, iniciado_en, estado, trabajador_id) VALUES ('{exitosaReciente.Id}', 1, '{reciente:O}', 'exitoso', 'w')");
        await _escenario.EjecutarSqlAsync(
            $"""
            INSERT INTO trabajadores (id, host, version_del_servicio, capacidad, en_curso, iniciado_en, ultimo_latido)
            VALUES ('muerto', 'h', '1', 4, 0, '{_escenario.Ahora.AddDays(-5):O}', '{_escenario.Ahora.AddDays(-2):O}'),
                   ('vivo', 'h', '1', 4, 0, '{_escenario.Ahora.AddDays(-5):O}', '{_escenario.Ahora:O}')
            """);

        var contexto = Contexto("""{ "conservarDias": 30 }""");
        await new ManejadorPurga(_escenario.Datos).EjecutarAsync(contexto, CancellationToken.None);

        var quedan = await _escenario.ConsultarAsync<Guid[]>("SELECT array_agg(id ORDER BY id) FROM ejecuciones");
        Assert.Equal(new[] { exitosaReciente.Id, pendiente.Id, esperando.Id }.Order().ToArray(), quedan);
        Assert.Equal(1, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM intentos"));
        Assert.Equal("vivo", await _escenario.ConsultarAsync<string>("SELECT string_agg(id, ',') FROM trabajadores"));
        Assert.Contains("Listo: 4 ejecuciones y 1 trabajadores borrados.", contexto.Salida);
    }

    [Fact]
    public async Task Borra_por_lotes_cuando_hay_mas_de_cinco_mil()
    {
        var tarea = await _escenario.TareaAsync();
        var vieja = _escenario.Ahora.AddDays(-60);
        await _escenario.EjecutarSqlAsync(
            $$"""
            INSERT INTO ejecuciones (id, tarea_id, programada_para, origen, estado, intentos_hechos, fallos, intentos_maximos,
                                     disponible_desde, tipo, parametros, reintentos, tiempo_limite_segundos, creada_en, terminada_en)
            SELECT gen_random_uuid(), '{{tarea.Id}}', '{{vieja:O}}'::timestamptz + (n * interval '1 second'), 'manual', 'exitosa', 1, 0, 1,
                   '{{vieja:O}}', 'espera', '{}', '{}', 60, '{{vieja:O}}', '{{vieja:O}}'
            FROM generate_series(1, 5500) AS n
            """);
        var reciente = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora);

        var contexto = Contexto("""{ "conservarDias": 30 }""");
        await new ManejadorPurga(_escenario.Datos).EjecutarAsync(contexto, CancellationToken.None);

        Assert.Equal(reciente.Id, await _escenario.ConsultarAsync<Guid>("SELECT id FROM ejecuciones"));
        Assert.Contains("Listo: 5500 ejecuciones", contexto.Salida);
    }

    [Theory]
    [InlineData("""{ }""")]
    [InlineData("""{ "conservarDias": 0 }""")]
    [InlineData("""{ "conservarDias": 366 }""")]
    public async Task Sin_unos_dias_validos_no_borra_nada(string parametros)
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: _escenario.Ahora.AddDays(-400));
        var manejador = new ManejadorPurga(_escenario.Datos);

        Assert.Single(manejador.Validar(ElementosJson.Desde(parametros)));
        await Assert.ThrowsAsync<ErrorPermanente>(() => manejador.EjecutarAsync(Contexto(parametros), CancellationToken.None));

        Assert.Equal(1, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones"));
    }

    [Fact]
    public void El_ejemplo_del_tipo_es_valido()
    {
        var manejador = new ManejadorPurga(_escenario.Datos);

        Assert.Empty(manejador.Validar(manejador.Descripcion.ParametrosDeEjemplo));
    }
}
