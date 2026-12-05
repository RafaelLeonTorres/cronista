using System.Text.Json;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Cronista.Datos.Cola;
using Cronista.Datos.Modelo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Cronista.IntegrationTests.Apoyo;

/// <summary>Un PostgreSQL 19 desechable (necesita Docker), compartido por todas las pruebas; cada una crea su propia base.</summary>
public sealed class ServidorPostgres : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:19").Build();

    public string CadenaDeConexion => _postgres.GetConnectionString();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    /// <summary>Una base nueva, ya migrada: así ninguna prueba ve lo que dejó otra.</summary>
    public async Task<Escenario> CrearEscenarioAsync()
    {
        var nombre = $"prueba_{Guid.NewGuid():N}";
        await using (var administracion = new NpgsqlConnection(CadenaDeConexion))
        {
            await administracion.OpenAsync();
            await using var crear = new NpgsqlCommand($"CREATE DATABASE {nombre}", administracion);
            await crear.ExecuteNonQueryAsync();
        }

        var cadena = new NpgsqlConnectionStringBuilder(CadenaDeConexion) { Database = nombre, Pooling = true, MaxPoolSize = 60 }.ConnectionString;
        var escenario = new Escenario(cadena);
        await using var contexto = escenario.NuevoContexto();
        await contexto.Database.MigrateAsync();
        return escenario;
    }
}

[CollectionDefinition(Nombre)]
public sealed class ColeccionDePostgres : ICollectionFixture<ServidorPostgres>
{
    public const string Nombre = "postgres";
}

/// <summary>Una base de datos de prueba con un reloj de mentira y atajos para armar tareas y ejecuciones.</summary>
public sealed class Escenario : IAsyncDisposable
{
    public static readonly DateTimeOffset Inicio = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private int _contador;

    public Escenario(string cadenaDeConexion)
    {
        CadenaDeConexion = cadenaDeConexion;
        Datos = NpgsqlDataSource.Create(cadenaDeConexion);
        Cola = new ColaPostgres(Datos, NullLogger<ColaPostgres>.Instance);
        Planificacion = new PlanificacionPostgres(Datos, NullLogger<PlanificacionPostgres>.Instance);
        Trabajadores = new RegistroDeTrabajadoresPostgres(Datos);
    }

    public string CadenaDeConexion { get; }

    public NpgsqlDataSource Datos { get; }

    public FakeTimeProvider Reloj { get; } = new(Inicio);

    public ColaPostgres Cola { get; }

    public PlanificacionPostgres Planificacion { get; }

    public RegistroDeTrabajadoresPostgres Trabajadores { get; }

    public DateTimeOffset Ahora => Reloj.GetUtcNow();

    public CronistaDbContext NuevoContexto() =>
        new(new DbContextOptionsBuilder<CronistaDbContext>().UseNpgsql(Datos).Options);

    public async Task<TareaEntidad> TareaAsync(
        string? nombre = null,
        Programacion? programacion = null,
        DateTimeOffset? proxima = null,
        bool activa = true,
        PoliticaDeReintentos? reintentos = null,
        PoliticaDeTraslape traslape = PoliticaDeTraslape.Omitir,
        PoliticaDeOcurrenciasPerdidas perdidas = PoliticaDeOcurrenciasPerdidas.EjecutarUna,
        string tipo = "espera",
        string parametros = """{ "segundos": 1 }""")
    {
        var tarea = new TareaEntidad
        {
            Id = Guid.CreateVersion7(),
            Nombre = nombre ?? $"Tarea {Interlocked.Increment(ref _contador)}",
            Tipo = tipo,
            Parametros = ElementosJson.Desde(parametros),
            Programacion = programacion ?? new ProgramacionCron("*/5 * * * *", "UTC"),
            Reintentos = reintentos ?? new PoliticaDeReintentos(3, EstrategiaDeEspera.Fija, 5, 2, 300, TipoDeJitter.Ninguno),
            Traslape = traslape,
            OcurrenciasPerdidas = perdidas,
            TiempoLimiteSegundos = 60,
            Activa = activa,
            ProximaEjecucion = proxima,
            CreadaEn = Ahora,
            ActualizadaEn = Ahora,
        };
        await using var contexto = NuevoContexto();
        contexto.Tareas.Add(tarea);
        await contexto.SaveChangesAsync();
        return tarea;
    }

    public async Task<EjecucionEntidad> EjecucionAsync(
        TareaEntidad tarea,
        EstadoDeEjecucion estado = EstadoDeEjecucion.Pendiente,
        DateTimeOffset? disponibleDesde = null,
        DateTimeOffset? terminadaEn = null,
        int intentosMaximos = 3,
        int fallos = 0,
        int intentosHechos = 0,
        OrigenDeEjecucion origen = OrigenDeEjecucion.Manual,
        DateTimeOffset? programadaPara = null)
    {
        var ahora = Ahora;
        var ejecucion = new EjecucionEntidad
        {
            Id = Guid.CreateVersion7(),
            TareaId = tarea.Id,
            ProgramadaPara = programadaPara ?? ahora.AddMilliseconds(Interlocked.Increment(ref _contador)),
            Origen = origen,
            Estado = estado,
            IntentosHechos = intentosHechos,
            Fallos = fallos,
            IntentosMaximos = intentosMaximos,
            DisponibleDesde = disponibleDesde ?? ahora,
            Tipo = tarea.Tipo,
            Parametros = tarea.Parametros,
            Reintentos = tarea.Reintentos,
            TiempoLimiteSegundos = tarea.TiempoLimiteSegundos,
            CreadaEn = ahora,
            TerminadaEn = terminadaEn,
        };
        await using var contexto = NuevoContexto();
        contexto.Ejecuciones.Add(ejecucion);
        await contexto.SaveChangesAsync();
        return ejecucion;
    }

    public async Task<EjecucionEntidad> LeerAsync(Guid ejecucionId)
    {
        await using var contexto = NuevoContexto();
        return await contexto.Ejecuciones.AsNoTracking().Include(e => e.Intentos).SingleAsync(e => e.Id == ejecucionId);
    }

    public async Task<TareaEntidad> LeerTareaAsync(Guid tareaId)
    {
        await using var contexto = NuevoContexto();
        return await contexto.Tareas.AsNoTracking().SingleAsync(t => t.Id == tareaId);
    }

    public async Task<List<EjecucionEntidad>> EjecucionesDeAsync(Guid tareaId)
    {
        await using var contexto = NuevoContexto();
        return await contexto.Ejecuciones.AsNoTracking().Where(e => e.TareaId == tareaId).OrderBy(e => e.ProgramadaPara).ToListAsync();
    }

    public async Task<T> ConsultarAsync<T>(string sql)
    {
        await using var comando = Datos.CreateCommand(sql);
        var valor = await comando.ExecuteScalarAsync();

        // Npgsql devuelve un DateTime (UTC) para timestamptz cuando se lee como objeto.
        return typeof(T) == typeof(DateTimeOffset) && valor is DateTime fecha
            ? (T)(object)new DateTimeOffset(DateTime.SpecifyKind(fecha, DateTimeKind.Utc))
            : (T)valor!;
    }

    public async Task EjecutarSqlAsync(string sql)
    {
        await using var comando = Datos.CreateCommand(sql);
        await comando.ExecuteNonQueryAsync();
    }

    /// <summary>El plan de siempre: el planificador puro del núcleo.</summary>
    public Task<int> PlanificarAsync(int lote = 50, int maximoDeActivas = 10, TimeSpan? tolerancia = null) =>
        Planificacion.PlanificarAsync(
            Ahora,
            lote,
            tarea => PlanificadorDeOcurrencias.Planificar(tarea, Ahora, tolerancia ?? TimeSpan.FromSeconds(60), maximoDeActivas),
            CancellationToken.None);

    public Task<IReadOnlyList<EjecucionReclamada>> ReclamarAsync(string trabajador, int cantidad = 1, int arriendoSegundos = 30) =>
        Cola.ReclamarAsync(trabajador, cantidad, TimeSpan.FromSeconds(arriendoSegundos), Ahora, CancellationToken.None);

    public Task<bool> TerminarAsync(
        EjecucionReclamada reclamada,
        string trabajador,
        ResultadoDelIntento resultado,
        EstadoDeIntento estadoDelIntento,
        DecisionDeFallo? decision = null,
        string? error = null) =>
        Cola.TerminarAsync(
            new TerminoDeIntento(
                reclamada.EjecucionId, reclamada.Intento, trabajador, Ahora, resultado, estadoDelIntento,
                Salida: "salida de prueba", Duracion: TimeSpan.FromMilliseconds(250), error, decision),
            CancellationToken.None);

    /// <summary>Lo que llega por <c>LISTEN cronista</c> mientras corre <paramref name="accion"/>, apenas llega algo (o falla a los 5 s).</summary>
    public async Task<List<string>> AvisosDeAsync(Func<Task> accion)
    {
        var recibidos = new List<string>();
        await using var oyente = await Datos.OpenConnectionAsync();
        oyente.Notification += (_, evento) =>
        {
            lock (recibidos)
            {
                recibidos.Add(evento.Payload);
            }
        };
        await using (var escuchar = new NpgsqlCommand("LISTEN cronista", oyente))
        {
            await escuchar.ExecuteNonQueryAsync();
        }

        await accion();

        using var espera = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            lock (recibidos)
            {
                if (recibidos.Count > 0)
                {
                    return [.. recibidos];
                }
            }

            await oyente.WaitAsync(espera.Token);
        }
    }

    public async ValueTask DisposeAsync() => await Datos.DisposeAsync();
}
