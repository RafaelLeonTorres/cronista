using Cronista.Core.Ejecuciones;
using Cronista.IntegrationTests.Apoyo;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class EsquemaPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private Escenario _escenario = null!;

    public async Task InitializeAsync() => _escenario = await servidor.CrearEscenarioAsync();

    public async Task DisposeAsync() => await _escenario.DisposeAsync();

    private static string? CodigoDeError(Exception excepcion) =>
        (excepcion as PostgresException ?? excepcion.InnerException as PostgresException)?.SqlState;

    [Fact]
    public async Task Las_migraciones_crean_las_cuatro_tablas()
    {
        var tablas = await _escenario.ConsultarAsync<string[]>(
            "SELECT array_agg(table_name::text ORDER BY table_name) FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'");

        Assert.Equal(["ejecuciones", "intentos", "tareas", "trabajadores"], tablas);
    }

    [Fact]
    public async Task Estan_los_indices_que_hacen_funcionar_la_cola()
    {
        var indices = await _escenario.ConsultarAsync<string[]>(
            "SELECT array_agg(indexname::text ORDER BY indexname) FROM pg_indexes WHERE schemaname = 'public' AND indexname NOT ILIKE 'pk_%'");

        Assert.Equal(
            [
                "ix_ejecuciones_arrendadas", "ix_ejecuciones_disponibles", "ix_ejecuciones_estado_creada", "ix_ejecuciones_tarea_creada",
                "ix_ejecuciones_terminada", "ix_intentos_terminado", "ix_tareas_proxima_ejecucion", "ix_trabajadores_latido",
                "ux_ejecuciones_ocurrencia", "ux_tareas_nombre",
            ],
            indices);
    }

    [Theory]
    [InlineData("ix_ejecuciones_disponibles", "estado = ANY (ARRAY['pendiente'::text, 'esperando_reintento'::text])")]
    [InlineData("ix_ejecuciones_arrendadas", "estado")]
    [InlineData("ux_ejecuciones_ocurrencia", "origen")]
    [InlineData("ix_tareas_proxima_ejecucion", "activa")]
    public async Task Los_indices_de_la_cola_son_parciales(string indice, string fragmentoDelFiltro)
    {
        var definicion = await _escenario.ConsultarAsync<string>($"SELECT indexdef FROM pg_indexes WHERE indexname = '{indice}'");

        Assert.Contains(" WHERE ", definicion);
        Assert.Contains(fragmentoDelFiltro.Split(' ')[0], definicion.Split(" WHERE ")[1]);
    }

    [Fact]
    public async Task El_nombre_de_una_tarea_no_se_repite_aunque_cambien_las_mayusculas()
    {
        await _escenario.TareaAsync(nombre: "Latido del servicio");

        var excepcion = await Assert.ThrowsAsync<DbUpdateException>(() => _escenario.TareaAsync(nombre: "LATIDO DEL SERVICIO"));

        Assert.Equal("23505", CodigoDeError(excepcion));
    }

    [Fact]
    public async Task La_misma_ocurrencia_programada_no_se_repite_pero_las_manuales_si()
    {
        var tarea = await _escenario.TareaAsync();
        var hora = _escenario.Ahora;
        await _escenario.EjecucionAsync(tarea, origen: OrigenDeEjecucion.Programada, programadaPara: hora);

        var repetida = await Assert.ThrowsAsync<DbUpdateException>(
            () => _escenario.EjecucionAsync(tarea, origen: OrigenDeEjecucion.Programada, programadaPara: hora));
        Assert.Equal("23505", CodigoDeError(repetida));

        await _escenario.EjecucionAsync(tarea, origen: OrigenDeEjecucion.Manual, programadaPara: hora);
        await _escenario.EjecucionAsync(tarea, origen: OrigenDeEjecucion.Manual, programadaPara: hora);
    }

    [Fact]
    public async Task Un_estado_fuera_de_la_lista_se_rechaza_en_la_base()
    {
        var tarea = await _escenario.TareaAsync();
        var ejecucion = await _escenario.EjecucionAsync(tarea);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET estado = 'volando' WHERE id = '{ejecucion.Id}'"));

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Los_contadores_no_pueden_ser_negativos()
    {
        var tarea = await _escenario.TareaAsync();
        var ejecucion = await _escenario.EjecucionAsync(tarea);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => _escenario.EjecutarSqlAsync($"UPDATE ejecuciones SET fallos = -1 WHERE id = '{ejecucion.Id}'"));

        Assert.Equal("23514", error.SqlState);
    }

    [Fact]
    public async Task Borrar_una_tarea_borra_sus_ejecuciones_y_sus_intentos()
    {
        var tarea = await _escenario.TareaAsync();
        await _escenario.EjecucionAsync(tarea);
        var reclamadas = await _escenario.ReclamarAsync("trabajador-a");
        Assert.Single(reclamadas);

        await _escenario.EjecutarSqlAsync($"DELETE FROM tareas WHERE id = '{tarea.Id}'");

        Assert.Equal(0, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM ejecuciones"));
        Assert.Equal(0, await _escenario.ConsultarAsync<long>("SELECT count(*) FROM intentos"));
    }

    [Fact]
    public async Task Los_enums_se_guardan_como_texto_en_snake_case_y_el_json_con_nombres_de_la_API()
    {
        var tarea = await _escenario.TareaAsync(proxima: _escenario.Ahora);
        var ejecucion = await _escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento);

        Assert.Equal("esperando_reintento", await _escenario.ConsultarAsync<string>($"SELECT estado FROM ejecuciones WHERE id = '{ejecucion.Id}'"));
        Assert.Equal("omitir", await _escenario.ConsultarAsync<string>($"SELECT traslape FROM tareas WHERE id = '{tarea.Id}'"));
        Assert.Equal("ejecutar_una", await _escenario.ConsultarAsync<string>($"SELECT ocurrencias_perdidas FROM tareas WHERE id = '{tarea.Id}'"));
        Assert.Equal("cron", await _escenario.ConsultarAsync<string>($"SELECT programacion->>'tipo' FROM tareas WHERE id = '{tarea.Id}'"));
        Assert.Equal("fija", await _escenario.ConsultarAsync<string>($"SELECT reintentos->>'estrategia' FROM tareas WHERE id = '{tarea.Id}'"));
        Assert.Equal(3, await _escenario.ConsultarAsync<int>($"SELECT (reintentos->>'maximoDeIntentos')::int FROM tareas WHERE id = '{tarea.Id}'"));
    }

    [Fact]
    public async Task Lo_que_se_guarda_se_lee_igual()
    {
        var tarea = await _escenario.TareaAsync(proxima: _escenario.Ahora, parametros: """{ "segundos": 7 }""");

        var leida = await _escenario.LeerTareaAsync(tarea.Id);

        Assert.Equal(tarea.Programacion, leida.Programacion);
        Assert.Equal(tarea.Reintentos, leida.Reintentos);
        Assert.Equal(7, leida.Parametros.GetProperty("segundos").GetInt32());
        Assert.Equal(_escenario.Ahora, leida.ProximaEjecucion);
        Assert.Equal(TimeSpan.Zero, leida.CreadaEn.Offset);
    }
}
