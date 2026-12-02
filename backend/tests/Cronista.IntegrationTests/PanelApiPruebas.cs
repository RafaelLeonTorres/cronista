using System.Net;
using Cronista.Core.Ejecuciones;
using Cronista.IntegrationTests.Apoyo;

namespace Cronista.IntegrationTests;

[Collection(ColeccionDePostgres.Nombre)]
public class PanelApiPruebas(ServidorPostgres servidor) : IAsyncLifetime
{
    private ApiDePrueba _api = null!;
    private Escenario Escenario => _api.Escenario;

    public async Task InitializeAsync() => _api = await ApiDePrueba.CrearAsync(servidor);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private Task InsertarIntentoAsync(Guid ejecucion, int numero, string estado, int duracionMs, DateTimeOffset terminado) =>
        Escenario.EjecutarSqlAsync(
            $"""
            INSERT INTO intentos (ejecucion_id, numero, iniciado_en, terminado_en, estado, trabajador_id, duracion_ms)
            VALUES ('{ejecucion}', {numero}, '{terminado.AddMilliseconds(-duracionMs):O}', '{terminado:O}', '{estado}', 'w', {duracionMs})
            """);

    [Fact]
    public async Task La_salud_responde_ok_cuando_llega_a_la_base_de_datos()
    {
        var salud = await _api.GetJsonAsync("/api/health");

        Assert.Equal("ok", (string?)salud["estado"]);
    }

    [Fact]
    public async Task El_resumen_cuenta_lo_que_hay_y_coincide_con_el_SQL_directo()
    {
        var tarea = await Escenario.TareaAsync();
        await Escenario.TareaAsync(activa: false);
        var ahora = Escenario.Ahora;

        // Dentro de las últimas 24 horas: tres exitosas, una fallida (con dos intentos fallidos), una cancelada y una omitida.
        foreach (var (horas, duracion) in new[] { (1, 100), (2, 200), (3, 300) })
        {
            var e = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: ahora.AddHours(-horas), intentosHechos: 1);
            await InsertarIntentoAsync(e.Id, 1, "exitoso", duracion, ahora.AddHours(-horas));
        }

        var fallida = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: ahora.AddHours(-1), fallos: 2, intentosHechos: 2);
        await InsertarIntentoAsync(fallida.Id, 1, "fallido", 400, ahora.AddHours(-1).AddMinutes(-1));
        await InsertarIntentoAsync(fallida.Id, 2, "tiempo_agotado", 600, ahora.AddHours(-1));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Cancelada, terminadaEn: ahora.AddHours(-4));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Omitida, terminadaEn: ahora.AddHours(-5));

        // Fuera de la ventana: no cuenta (ni sus intentos).
        var vieja = await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: ahora.AddHours(-30), intentosHechos: 1);
        await InsertarIntentoAsync(vieja.Id, 1, "exitoso", 9_999, ahora.AddHours(-30));

        // Lo que está activo ahora.
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EnCurso, intentosHechos: 1);
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Pendiente);
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Pendiente);
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.EsperandoReintento, fallos: 1, intentosHechos: 1);

        // Un trabajador vivo y otro que dejó de latir.
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("vivo", "h", "1", 4, 1, ahora), ahora, CancellationToken.None);
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("muerto", "h", "1", 4, 0, ahora.AddHours(-3)), ahora.AddMinutes(-5), CancellationToken.None);

        var resumen = await _api.GetJsonAsync("/api/panel/resumen");

        Assert.Equal(24, (int?)resumen["horas"]);
        Assert.Equal(1, (int?)resumen["enCurso"]);
        Assert.Equal(2, (int?)resumen["enCola"]);
        Assert.Equal(1, (int?)resumen["reintentando"]);
        Assert.Equal(3, (int?)resumen["exitosas"]);
        Assert.Equal(1, (int?)resumen["fallidas"]);
        Assert.Equal(1, (int?)resumen["canceladas"]);
        Assert.Equal(1, (int?)resumen["omitidas"]);
        Assert.Equal(75.0, (double?)resumen["porcentajeDeExito"]);
        Assert.Equal(5, (int?)resumen["intentos"]);
        Assert.Equal(2, (int?)resumen["intentosFallidos"]);
        Assert.Equal(200.0, (double?)resumen["duracionMedianaMs"]);
        Assert.Equal(290.0, (double?)resumen["duracionP95Ms"]);
        Assert.Equal(2, (int?)resumen["tareasActivas"]); // la purga del sistema y la creada aquí
        Assert.Equal(1, (int?)resumen["tareasPausadas"]);
        Assert.Equal(1, (int?)resumen["trabajadoresVivos"]);

        // Y lo mismo, preguntado directo a la base de datos.
        var desde = $"'{ahora.AddHours(-24):O}'";
        Assert.Equal(3, await Escenario.ConsultarAsync<long>($"SELECT count(*) FROM ejecuciones WHERE estado = 'exitosa' AND terminada_en >= {desde}"));
        Assert.Equal(5, await Escenario.ConsultarAsync<long>($"SELECT count(*) FROM intentos WHERE terminado_en >= {desde}"));
    }

    [Fact]
    public async Task Sin_ejecuciones_el_resumen_no_inventa_un_porcentaje()
    {
        var resumen = await _api.GetJsonAsync("/api/panel/resumen?horas=6");

        Assert.Equal(6, (int?)resumen["horas"]);
        Assert.Null(resumen["porcentajeDeExito"]);
        Assert.Null(resumen["duracionMedianaMs"]);
        Assert.Equal(0, (int?)resumen["exitosas"]);
    }

    [Fact]
    public async Task Las_horas_del_resumen_tienen_tope()
    {
        var resumen = await _api.GetJsonAsync("/api/panel/resumen?horas=100000");

        Assert.Equal(168, (int?)resumen["horas"]);
    }

    [Fact]
    public async Task La_serie_cuenta_por_franja_y_rellena_con_ceros()
    {
        var tarea = await Escenario.TareaAsync();

        // La hora de ahora es las 12:00 del 2 de diciembre. Las 10:00 de esa mañana abren una franja.
        var a = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: a.AddMinutes(30));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: a.AddMinutes(45));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Fallida, terminadaEn: a.AddMinutes(50));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Exitosa, terminadaEn: a.AddHours(1).AddMinutes(59).AddSeconds(59));
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Omitida, terminadaEn: Escenario.Ahora);
        await Escenario.EjecucionAsync(tarea, EstadoDeEjecucion.Cancelada, terminadaEn: Escenario.Ahora.AddHours(-30));

        var serie = await _api.GetJsonAsync("/api/panel/serie?horas=24");

        Assert.Equal(3_600, (int?)serie["cubetaSegundos"]);
        var puntos = serie["puntos"]!.AsArray();
        // De las 12:00 de ayer a las 12:00 de hoy (las franjas son horas completas) y la franja de ahora: 25 puntos.
        Assert.Equal(25, puntos.Count);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T12:00:00Z"), (DateTimeOffset?)puntos[0]!["inicio"]);
        Assert.Equal(DateTimeOffset.Parse("2026-12-02T12:00:00Z"), (DateTimeOffset?)puntos[^1]!["inicio"]);

        var diezDeLaManana = puntos.Single(p => (DateTimeOffset?)p!["inicio"] == a)!;
        Assert.Equal(2, (int?)diezDeLaManana["exitosas"]);
        Assert.Equal(1, (int?)diezDeLaManana["fallidas"]);

        var once = puntos.Single(p => (DateTimeOffset?)p!["inicio"] == a.AddHours(1))!;
        Assert.Equal(1, (int?)once["exitosas"]);
        Assert.Equal(0, (int?)once["fallidas"]);

        Assert.Equal(1, (int?)puntos[^1]!["omitidas"]);

        // La cancelada de hace 30 horas queda fuera de la ventana; las franjas vacías traen ceros.
        Assert.Equal(0, puntos.Sum(p => (int)p!["canceladas"]!));
        Assert.Equal(0, (int?)puntos[3]!["exitosas"]);
    }

    [Theory]
    [InlineData(3, 600)]
    [InlineData(24, 3_600)]
    [InlineData(72, 21_600)]
    public async Task El_tamano_de_la_franja_depende_de_cuantas_horas_se_piden(int horas, int segundos)
    {
        var serie = await _api.GetJsonAsync($"/api/panel/serie?horas={horas}");

        Assert.Equal(segundos, (int?)serie["cubetaSegundos"]);
        Assert.True(serie["puntos"]!.AsArray().Count >= horas * 3600 / segundos);
    }

    [Fact]
    public async Task Los_trabajadores_dicen_cuales_estan_vivos_y_los_detenidos_van_al_final()
    {
        var ahora = Escenario.Ahora;
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("a-vivo", "contenedor-1", "1.0.0", 4, 2, ahora.AddHours(-1)), ahora.AddSeconds(-3), CancellationToken.None);
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("b-sin-latir", "contenedor-2", "1.0.0", 4, 0, ahora.AddHours(-1)), ahora.AddMinutes(-2), CancellationToken.None);
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("c-detenido", "contenedor-3", "1.0.0", 4, 0, ahora.AddHours(-1)), ahora.AddSeconds(-10), CancellationToken.None);
        await Escenario.Trabajadores.DetenerAsync("c-detenido", ahora.AddSeconds(-5), CancellationToken.None);
        await Escenario.Trabajadores.LatirAsync(new InstanciaDeTrabajador("d-viejo", "contenedor-4", "1.0.0", 4, 0, ahora.AddDays(-9)), ahora.AddDays(-3), CancellationToken.None);

        var trabajadores = await _api.GetJsonAsync("/api/panel/trabajadores");

        var lista = trabajadores.AsArray();
        Assert.Equal(["a-vivo", "b-sin-latir", "c-detenido"], lista.Select(t => (string)t!["id"]!).ToArray());
        Assert.Equal([true, false, false], lista.Select(t => (bool)t!["vivo"]!).ToArray());
        Assert.Equal(2, (int?)lista[0]!["enCurso"]);
        Assert.Equal(4, (int?)lista[0]!["capacidad"]);
        Assert.Null(lista[0]!["detenidoEn"]);
        Assert.NotNull(lista[2]!["detenidoEn"]);
    }

    [Fact]
    public async Task Las_proximas_van_en_orden_y_no_incluyen_las_pausadas()
    {
        await _api.CrearTareaAsync(Cuerpos.Tarea("Tarda", programacion: """{ "tipo": "intervalo", "segundos": 3600 }"""));
        await _api.CrearTareaAsync(Cuerpos.Tarea("Pronto", programacion: """{ "tipo": "intervalo", "segundos": 60 }"""));
        var pausada = await _api.CrearTareaAsync(Cuerpos.Tarea("Pausada", programacion: """{ "tipo": "intervalo", "segundos": 30 }"""));
        using (await _api.PostAsync($"/api/tareas/{pausada["id"]}/pausar"))
        {
        }

        var proximas = await _api.GetJsonAsync("/api/panel/proximas?cantidad=3");

        // A las 12:00: "Pronto" cae en 12:01; "Tarda", en 13:00; la purga es a las 03:00 de México (09:00 UTC) del día siguiente.
        Assert.Equal(["Pronto", "Tarda", "Limpieza del historial"], proximas.AsArray().Select(p => (string)p!["nombre"]!).ToArray());
    }

    [Fact]
    public async Task Una_cantidad_fuera_de_rango_se_ajusta_en_lugar_de_fallar()
    {
        using var respuesta = await _api.Cliente.GetAsync("/api/panel/proximas?cantidad=-4");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }
}
