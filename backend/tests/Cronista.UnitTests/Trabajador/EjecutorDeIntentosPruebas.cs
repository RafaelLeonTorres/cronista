using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Reintentos;
using Cronista.Trabajador.Configuracion;
using Cronista.Trabajador.Servicios;
using Cronista.UnitTests.Apoyo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Cronista.UnitTests.Trabajador;

public class EjecutorDeIntentosPruebas
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _reloj = new(Contextos.Programada);
    private readonly ColaEnMemoria _cola = new();
    private readonly OpcionesDelTrabajador _opciones = new() { ArriendoSegundos = 30, LatidoSegundos = 10 };
    private readonly EstadoDelTrabajador _estado;
    private double _azar;

    public EjecutorDeIntentosPruebas()
    {
        _estado = new EstadoDelTrabajador(_reloj, capacidad: 4);
    }

    private EjecutorDeIntentos Crear(params IManejadorDeTarea[] manejadores) =>
        new(_cola, new CatalogoDeManejadores(manejadores), SinSecretos.Instancia, new AzarFijo(_azar), Options.Create(_opciones), _estado, _reloj,
            NullLogger<EjecutorDeIntentos>.Instance);

    private async Task<EjecucionReclamada> ReclamarAsync() =>
        (await _cola.ReclamarAsync(_estado.Id, 1, _opciones.Arriendo, _reloj.GetUtcNow(), default)).Single();

    private static ManejadorPorFuncion Falla(Exception excepcion) => new("prueba", (_, _) => Task.FromException(excepcion));

    private ColaEnMemoria.Registro Pendiente(Action<ColaEnMemoria.Registro>? ajustar = null) =>
        _cola.Agregar(r =>
        {
            r.Tipo = "prueba";
            ajustar?.Invoke(r);
        });

    // ---- Lo que pasa cuando el manejador termina -----------------------------------------------------------------------

    [Fact]
    public async Task Un_intento_que_sale_bien_cierra_la_ejecucion_con_su_salida()
    {
        var registro = Pendiente();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (contexto, _) =>
        {
            contexto.Registrar("trabajando");
            return Task.CompletedTask;
        }));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.Exitosa, registro.Estado);
        var termino = Assert.Single(_cola.Aceptados);
        Assert.Equal(ResultadoDelIntento.Exito, termino.Resultado);
        Assert.Equal(EstadoDeIntento.Exitoso, termino.EstadoDelIntento);
        Assert.Equal(_estado.Id, termino.TrabajadorId);
        Assert.Contains("trabajando", termino.Salida);
        Assert.Null(termino.Error);
        Assert.Null(termino.Decision);
    }

    [Fact]
    public async Task Un_fallo_transitorio_agenda_el_reintento_con_la_espera_de_la_politica()
    {
        var registro = Pendiente();
        var ejecutor = Crear(Falla(new ErrorTransitorio("El destino respondió 503")));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, registro.Estado);
        Assert.Equal(1, registro.Fallos);
        Assert.Equal(_reloj.GetUtcNow().AddSeconds(5), registro.DisponibleDesde);
        Assert.Equal("El destino respondió 503", registro.Mensaje);

        var termino = Assert.Single(_cola.Aceptados);
        Assert.Equal(EstadoDeIntento.Fallido, termino.EstadoDelIntento);
        Assert.Contains("Error: El destino respondió 503", termino.Salida);
        Assert.Contains("Se reintenta en 5 s (fallo 1 de 3 intentos).", termino.Salida);
    }

    [Fact]
    public async Task El_jitter_usa_el_azar_que_le_dan()
    {
        _azar = 0.5;
        var registro = Pendiente(r => r.Reintentos = new PoliticaDeReintentos(3, EstrategiaDeEspera.Fija, 5, 2, 300, TipoDeJitter.Completo));
        var ejecutor = Crear(Falla(new ErrorTransitorio("x")));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(_reloj.GetUtcNow().AddSeconds(2.5), registro.DisponibleDesde);
    }

    [Fact]
    public async Task Retry_After_alarga_la_espera()
    {
        var registro = Pendiente();
        var ejecutor = Crear(Falla(new ErrorTransitorio("El destino respondió 429") { EsperarAlMenos = TimeSpan.FromSeconds(90) }));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(_reloj.GetUtcNow().AddSeconds(90), registro.DisponibleDesde);
    }

    [Fact]
    public async Task Un_fallo_permanente_no_se_reintenta_aunque_queden_intentos()
    {
        var registro = Pendiente();
        var ejecutor = Crear(Falla(new ErrorPermanente("El destino respondió 404")));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.Fallida, registro.Estado);
        Assert.Equal(1, registro.Fallos);
        Assert.Equal(_reloj.GetUtcNow(), registro.TerminadaEn);
        Assert.Contains("El error es permanente: no se reintenta.", Assert.Single(_cola.Aceptados).Salida);
    }

    [Fact]
    public async Task El_ultimo_intento_fallido_deja_la_ejecucion_fallida()
    {
        var registro = Pendiente(r =>
        {
            r.Fallos = 2;
            r.IntentosHechos = 2;
            r.Estado = EstadoDeEjecucion.EsperandoReintento;
        });
        var ejecutor = Crear(Falla(new ErrorTransitorio("sigue caído")));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.Fallida, registro.Estado);
        Assert.Equal(3, registro.Fallos);
        Assert.Contains("Se agotaron los 3 intentos.", Assert.Single(_cola.Aceptados).Salida);
    }

    [Fact]
    public async Task Una_excepcion_inesperada_se_trata_como_transitoria_y_dice_de_que_tipo_era()
    {
        var registro = Pendiente();
        var ejecutor = Crear(Falla(new InvalidOperationException("boom")));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, registro.Estado);
        Assert.Equal("Error inesperado (InvalidOperationException): boom", registro.Mensaje);
    }

    [Fact]
    public async Task Un_tipo_que_ya_no_existe_es_un_fallo_permanente()
    {
        var registro = Pendiente(r => r.Tipo = "ya-no-existe");
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, _) => Task.CompletedTask));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Equal(EstadoDeEjecucion.Fallida, registro.Estado);
        Assert.Equal("No existe el tipo de tarea «ya-no-existe».", registro.Mensaje);
    }

    // ---- El tiempo límite, la cancelación y el apagado ------------------------------------------------------------------

    [Fact]
    public async Task Al_pasarse_del_tiempo_limite_cancela_al_manejador_y_cuenta_un_fallo_transitorio()
    {
        var registro = Pendiente(r => r.TiempoLimiteSegundos = 5);
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => Task.Delay(Timeout.Infinite, cancelacion)));
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        _reloj.Advance(TimeSpan.FromSeconds(5));
        await tarea.WaitAsync(Espera);

        Assert.Equal(EstadoDeEjecucion.EsperandoReintento, registro.Estado);
        Assert.Equal(1, registro.Fallos);
        Assert.Equal("Se agotó el tiempo límite de 5 s.", registro.Mensaje);
        Assert.Equal(EstadoDeIntento.TiempoAgotado, Assert.Single(_cola.Aceptados).EstadoDelIntento);
    }

    [Fact]
    public async Task Si_alguien_pide_cancelar_el_siguiente_latido_detiene_al_manejador()
    {
        var registro = Pendiente();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => Task.Delay(Timeout.Infinite, cancelacion)));
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), default);
        registro.CancelacionSolicitada = true;

        _reloj.Advance(TimeSpan.FromSeconds(10));
        await tarea.WaitAsync(Espera);

        Assert.Equal(EstadoDeEjecucion.Cancelada, registro.Estado);
        Assert.Equal(0, registro.Fallos);
        var termino = Assert.Single(_cola.Aceptados);
        Assert.Equal(ResultadoDelIntento.Cancelado, termino.Resultado);
        Assert.Equal(EstadoDeIntento.Cancelado, termino.EstadoDelIntento);
    }

    [Fact]
    public async Task Al_apagarse_el_trabajador_devuelve_la_ejecucion_a_la_cola_sin_gastar_un_fallo()
    {
        var registro = Pendiente();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => Task.Delay(Timeout.Infinite, cancelacion)));
        using var apagado = new CancellationTokenSource();
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), apagado.Token);

        await apagado.CancelAsync();
        await tarea.WaitAsync(Espera);

        Assert.Equal(EstadoDeEjecucion.Pendiente, registro.Estado);
        Assert.Equal(0, registro.Fallos);
        Assert.Equal(1, registro.IntentosHechos);
        Assert.Equal(EstadoDeIntento.Interrumpido, Assert.Single(_cola.Aceptados).EstadoDelIntento);
        Assert.Contains("El trabajador se apagó", Assert.Single(_cola.Aceptados).Salida);
    }

    [Fact]
    public async Task Si_otro_trabajador_ya_es_el_dueno_el_latido_lo_descubre_y_no_se_escribe_nada()
    {
        var registro = Pendiente();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => Task.Delay(Timeout.Infinite, cancelacion)));
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        // Otro trabajador recuperó la ejecución mientras este estaba pausado.
        registro.TrabajadorId = "otro-trabajador";
        _reloj.Advance(TimeSpan.FromSeconds(10));
        await tarea.WaitAsync(Espera);

        Assert.Empty(_cola.Aceptados);
        Assert.Empty(_cola.Rechazados);
        Assert.Equal("otro-trabajador", registro.TrabajadorId);
    }

    [Fact]
    public async Task Cada_latido_renueva_el_arrendamiento()
    {
        var registro = Pendiente();
        var compuerta = new TaskCompletionSource();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => compuerta.Task.WaitAsync(cancelacion)));
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        for (var latido = 1; latido <= 3; latido++)
        {
            _reloj.Advance(TimeSpan.FromSeconds(10));
            await Esperar.HastaAsync(() => _cola.Renovaciones >= latido, $"el latido {latido}");
        }

        Assert.Equal(_reloj.GetUtcNow().AddSeconds(30), registro.ArrendadaHasta);
        Assert.Equal(EstadoDeEjecucion.EnCurso, registro.Estado);

        compuerta.SetResult();
        await tarea.WaitAsync(Espera);
        Assert.Equal(EstadoDeEjecucion.Exitosa, registro.Estado);
    }

    [Fact]
    public async Task Si_no_puede_renovar_durante_un_arrendamiento_entero_da_la_ejecucion_por_perdida()
    {
        var registro = Pendiente();
        _cola.FallanLasRenovaciones = true;
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, cancelacion) => Task.Delay(Timeout.Infinite, cancelacion)));
        var tarea = ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        for (var latido = 1; latido <= 3; latido++)
        {
            _reloj.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(50);
        }

        await tarea.WaitAsync(Espera);

        // Pasaron 30 s sin renovar: otro trabajador pudo recuperarla, así que este no escribe nada.
        Assert.Empty(_cola.Aceptados);
        Assert.Empty(_cola.Rechazados);
        Assert.Equal(EstadoDeEjecucion.EnCurso, registro.Estado);
    }

    // ---- El cercado y los errores al escribir -----------------------------------------------------------------------

    [Fact]
    public async Task Si_la_cola_rechaza_el_resultado_por_el_cercado_no_es_un_error()
    {
        var registro = Pendiente();
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, _) =>
        {
            // Mientras corría, la ejecución pasó a otro trabajador y a su intento 2.
            registro.TrabajadorId = "otro-trabajador";
            registro.IntentosHechos = 2;
            return Task.CompletedTask;
        }));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.Single(_cola.Rechazados);
        Assert.Empty(_cola.Aceptados);
        Assert.Equal(EstadoDeEjecucion.EnCurso, registro.Estado);
    }

    [Fact]
    public async Task Si_la_base_de_datos_no_deja_escribir_el_resultado_no_se_cae_el_trabajador()
    {
        Pendiente();
        _cola.FallaTerminar = true;
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (_, _) => Task.CompletedTask));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);
    }

    [Fact]
    public async Task El_manejador_recibe_el_intento_y_los_datos_de_la_ejecucion()
    {
        var registro = Pendiente(r =>
        {
            r.Estado = EstadoDeEjecucion.EsperandoReintento;
            r.IntentosHechos = 1;
            r.Fallos = 1;
            r.Parametros = ElementosJson.Desde("""{ "dato": 7 }""");
        });
        ContextoDeEjecucion? recibido = null;
        var ejecutor = Crear(new ManejadorPorFuncion("prueba", (contexto, _) =>
        {
            recibido = contexto;
            return Task.CompletedTask;
        }));

        await ejecutor.EjecutarAsync(await ReclamarAsync(), default);

        Assert.NotNull(recibido);
        Assert.Equal(registro.Id, recibido.EjecucionId);
        Assert.Equal(registro.TareaId, recibido.TareaId);
        Assert.Equal(2, recibido.Intento);
        Assert.Equal(3, recibido.IntentosMaximos);
        Assert.Equal(7, recibido.Parametros.GetProperty("dato").GetInt32());
        Assert.Equal(registro.ProgramadaPara, recibido.ProgramadaPara);
    }
}
