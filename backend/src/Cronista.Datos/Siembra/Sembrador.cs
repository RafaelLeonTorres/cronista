using Cronista.Core.Programaciones;
using Cronista.Core.Tareas;
using Cronista.Datos.Modelo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Cronista.Datos.Siembra;

/// <summary>La sección <c>Datos</c> de la configuración de la API.</summary>
public sealed class OpcionesDeDatos
{
    public const string Seccion = "Datos";

    /// <summary>Aplicar las migraciones al arrancar (la API lo hace; el trabajador espera a que estén).</summary>
    public bool Migrar { get; set; } = true;

    /// <summary>En una base vacía, crear las tareas de ejemplo (siempre se crea la purga del historial).</summary>
    public bool SembrarEjemplos { get; set; } = true;

    /// <summary>En una base vacía, cargar también una semana de historial de ejemplo, inventado, para que el panel no esté vacío.</summary>
    public bool HistorialDeEjemplo { get; set; } = true;

    /// <summary>La dirección del servicio de práctica a la que llaman las tareas de ejemplo (dentro de Docker, la API es <c>api</c>).</summary>
    public string UrlDeLaPractica { get; set; } = "http://api:8080/api/practica";
}

/// <summary>
/// Prepara la base de datos al arrancar la API: aplica las migraciones y, si está vacía, carga las tareas de ejemplo. Todo bajo un
/// candado de PostgreSQL, para que dos instancias de la API que arranquen a la vez no migren ni siembren dos veces.
/// </summary>
public sealed class Sembrador(
    IServiceScopeFactory ambitos,
    NpgsqlDataSource datos,
    IOptions<OpcionesDeDatos> opciones,
    TimeProvider reloj,
    ILogger<Sembrador> registro)
{
    /// <summary>Un número cualquiera que identifica este candado entre los de la base de datos.</summary>
    private const long CandadoDeArranque = 7_700_201_226;

    public async Task PrepararAsync(CancellationToken cancelacion)
    {
        var configuracion = opciones.Value;

        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await using (var tomar = new NpgsqlCommand("SELECT pg_advisory_lock(@candado)", conexion))
        {
            tomar.Parameters.AddWithValue("candado", CandadoDeArranque);
            await tomar.ExecuteNonQueryAsync(cancelacion);
        }

        try
        {
            await using var ambito = ambitos.CreateAsyncScope();
            var db = ambito.ServiceProvider.GetRequiredService<CronistaDbContext>();
            if (configuracion.Migrar)
            {
                var pendientes = (await db.Database.GetPendingMigrationsAsync(cancelacion)).Count();
                if (pendientes > 0)
                {
                    registro.LogInformation("Se aplican {Pendientes} migraciones", pendientes);
                    await db.Database.MigrateAsync(cancelacion);
                }
            }

            await SembrarAsync(db, configuracion, cancelacion);
        }
        finally
        {
            await using var soltar = new NpgsqlCommand("SELECT pg_advisory_unlock(@candado)", conexion);
            soltar.Parameters.AddWithValue("candado", CandadoDeArranque);
            await soltar.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private async Task SembrarAsync(CronistaDbContext db, OpcionesDeDatos configuracion, CancellationToken cancelacion)
    {
        // Solo en una base vacía: si alguien borró las tareas de ejemplo, no reaparecen cada vez que arranca la API.
        if (await db.Tareas.AnyAsync(cancelacion))
        {
            return;
        }

        var ahora = reloj.GetUtcNow();
        var ejemplos = EjemplosDeTareas.Crear(configuracion.UrlDeLaPractica)
            .Where(ejemplo => configuracion.SembrarEjemplos || ejemplo.EsDelSistema)
            .ToList();
        var tareas = new List<TareaEntidad>();
        foreach (var (definicion, esDelSistema) in ejemplos)
        {
            tareas.Add(new TareaEntidad
            {
                Id = Guid.CreateVersion7(),
                Nombre = definicion.Nombre,
                Descripcion = definicion.Descripcion,
                Tipo = definicion.Tipo,
                Parametros = definicion.Parametros,
                Programacion = definicion.Programacion,
                Reintentos = definicion.Reintentos,
                Traslape = definicion.Traslape,
                OcurrenciasPerdidas = definicion.OcurrenciasPerdidas,
                TiempoLimiteSegundos = definicion.TiempoLimiteSegundos,
                Activa = true,
                EsDelSistema = esDelSistema,
                ProximaEjecucion = definicion.Programacion.Siguiente(ahora),
                CreadaEn = ahora,
                ActualizadaEn = ahora,
                Version = 1,
            });
        }

        db.Tareas.AddRange(tareas);

        // Solo con las tareas de ejemplo: el historial inventado es el de ellas.
        var historial = configuracion.HistorialDeEjemplo && configuracion.SembrarEjemplos
            ? HistorialDeEjemplo.Crear(tareas, ahora, configuracion.UrlDeLaPractica)
            : [];
        db.Ejecuciones.AddRange(historial);

        await db.SaveChangesAsync(cancelacion);
        registro.LogInformation("Se crearon {Cantidad} tareas de ejemplo y {Historial} ejecuciones de historial de ejemplo", ejemplos.Count, historial.Count);
    }
}
