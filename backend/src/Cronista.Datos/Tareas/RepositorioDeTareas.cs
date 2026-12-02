using System.Text.Json;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Core.Tareas;
using Cronista.Datos.Cola;
using Cronista.Datos.Modelo;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cronista.Datos.Tareas;

/// <summary>Lo que pasó al guardar o cambiar una tarea.</summary>
public abstract record ResultadoDeTarea
{
    private ResultadoDeTarea()
    {
    }

    public sealed record Guardada(TareaEntidad Tarea) : ResultadoDeTarea;

    public sealed record NoExiste : ResultadoDeTarea;

    /// <summary>Alguien editó la tarea después de que quien guarda la leyó.</summary>
    public sealed record VersionDistinta : ResultadoDeTarea;

    public sealed record NombreRepetido : ResultadoDeTarea;

    public sealed record NoPermitido(string Motivo) : ResultadoDeTarea;
}

/// <summary>Lo que pasó al pedir "Ejecutar ahora".</summary>
public abstract record ResultadoDeEjecutarAhora
{
    private ResultadoDeEjecutarAhora()
    {
    }

    public sealed record Creada(EjecucionEntidad Ejecucion) : ResultadoDeEjecutarAhora;

    public sealed record NoExiste : ResultadoDeEjecutarAhora;

    /// <summary>La tarea ya tiene el máximo de ejecuciones activas.</summary>
    public sealed record DemasiadasActivas(int Activas) : ResultadoDeEjecutarAhora;
}

/// <summary>Crear, editar, pausar, borrar y ejecutar a mano las tareas.</summary>
public sealed class RepositorioDeTareas(CronistaDbContext db, NpgsqlDataSource datos, TimeProvider reloj)
{
    private const string RestriccionDeNombre = "ux_tareas_nombre";

    public Task<TareaEntidad?> ObtenerAsync(Guid id, CancellationToken cancelacion) =>
        db.Tareas.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancelacion);

    public Task<int> ContarAsync(CancellationToken cancelacion) => db.Tareas.CountAsync(cancelacion);

    public async Task<ResultadoDeTarea> CrearAsync(DefinicionDeTarea definicion, bool activa, CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        var tarea = new TareaEntidad
        {
            Id = Guid.CreateVersion7(),
            Activa = activa,
            CreadaEn = ahora,
            ActualizadaEn = ahora,
            Version = 1,
        };
        Aplicar(tarea, definicion);
        tarea.ProximaEjecucion = activa ? definicion.Programacion.Siguiente(ahora) : null;

        db.Tareas.Add(tarea);
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateException excepcion) when (EsNombreRepetido(excepcion))
        {
            return new ResultadoDeTarea.NombreRepetido();
        }

        await AvisarAsync(tarea.Id, cancelacion);
        return new ResultadoDeTarea.Guardada(tarea);
    }

    /// <summary>
    /// Reemplaza la definición de una tarea. <paramref name="version"/> es la que leyó quien edita: si ya cambió, no se guarda
    /// (nadie pisa lo que otra persona editó). Si cambia la programación, la próxima hora se calcula de nuevo desde ahora.
    /// </summary>
    public async Task<ResultadoDeTarea> ReemplazarAsync(Guid id, DefinicionDeTarea definicion, int version, CancellationToken cancelacion)
    {
        var tarea = await db.Tareas.SingleOrDefaultAsync(t => t.Id == id, cancelacion);
        if (tarea is null)
        {
            return new ResultadoDeTarea.NoExiste();
        }

        if (tarea.Version != version)
        {
            return new ResultadoDeTarea.VersionDistinta();
        }

        if (tarea.EsDelSistema
            && (!string.Equals(tarea.Nombre, definicion.Nombre.Trim(), StringComparison.Ordinal) || tarea.Tipo != definicion.Tipo))
        {
            return new ResultadoDeTarea.NoPermitido("El nombre y el tipo de una tarea del sistema no se pueden cambiar.");
        }

        var ahora = reloj.GetUtcNow();
        var cambioLaProgramacion = tarea.Programacion != definicion.Programacion;
        Aplicar(tarea, definicion);
        tarea.Version = version + 1;
        tarea.ActualizadaEn = ahora;
        if (cambioLaProgramacion)
        {
            tarea.ProximaEjecucion = tarea.Activa ? definicion.Programacion.Siguiente(ahora) : null;
        }

        // El UPDATE lleva "WHERE version = <la que se leyó>": si otro guardó entre la lectura y este momento, no cambia nada.
        db.Entry(tarea).Property(t => t.Version).OriginalValue = version;
        try
        {
            await db.SaveChangesAsync(cancelacion);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ResultadoDeTarea.VersionDistinta();
        }
        catch (DbUpdateException excepcion) when (EsNombreRepetido(excepcion))
        {
            return new ResultadoDeTarea.NombreRepetido();
        }

        await AvisarAsync(tarea.Id, cancelacion);
        return new ResultadoDeTarea.Guardada(tarea);
    }

    /// <summary>
    /// Pausa o reanuda. Pausar detiene la planificación (lo que ya está en cola sigue). Reanudar calcula la próxima hora desde
    /// ahora: lo que cayó durante la pausa no cuenta como perdido.
    /// </summary>
    public async Task<ResultadoDeTarea> CambiarActivaAsync(Guid id, bool activa, CancellationToken cancelacion)
    {
        var tarea = await db.Tareas.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancelacion);
        if (tarea is null)
        {
            return new ResultadoDeTarea.NoExiste();
        }

        if (tarea.Activa != activa)
        {
            var ahora = reloj.GetUtcNow();
            var proxima = activa ? tarea.Programacion.Siguiente(ahora) : null;
            await db.Tareas.Where(t => t.Id == id).ExecuteUpdateAsync(
                cambios => cambios
                    .SetProperty(t => t.Activa, activa)
                    .SetProperty(t => t.ProximaEjecucion, proxima)
                    .SetProperty(t => t.ActualizadaEn, ahora),
                cancelacion);
            tarea.Activa = activa;
            tarea.ProximaEjecucion = proxima;
            tarea.ActualizadaEn = ahora;
            await AvisarAsync(id, cancelacion);
        }

        return new ResultadoDeTarea.Guardada(tarea);
    }

    public async Task<ResultadoDeTarea> BorrarAsync(Guid id, CancellationToken cancelacion)
    {
        var tarea = await db.Tareas.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancelacion);
        if (tarea is null)
        {
            return new ResultadoDeTarea.NoExiste();
        }

        if (tarea.EsDelSistema)
        {
            return new ResultadoDeTarea.NoPermitido("Las tareas del sistema se pueden pausar, pero no borrar.");
        }

        // Las ejecuciones y los intentos se van en cascada.
        await db.Tareas.Where(t => t.Id == id).ExecuteDeleteAsync(cancelacion);
        await AvisarAsync(id, cancelacion);
        return new ResultadoDeTarea.Guardada(tarea);
    }

    /// <summary>"Ejecutar ahora": una ejecución manual pendiente. No respeta el traslape (es una orden explícita) pero sí el máximo de activas.</summary>
    public async Task<ResultadoDeEjecutarAhora> EjecutarAhoraAsync(Guid id, int maximoDeActivas, CancellationToken cancelacion)
    {
        var tarea = await db.Tareas.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancelacion);
        if (tarea is null)
        {
            return new ResultadoDeEjecutarAhora.NoExiste();
        }

        var activas = await db.Ejecuciones.CountAsync(
            e => e.TareaId == id
                && (e.Estado == EstadoDeEjecucion.Pendiente || e.Estado == EstadoDeEjecucion.EnCurso || e.Estado == EstadoDeEjecucion.EsperandoReintento),
            cancelacion);
        if (activas >= maximoDeActivas)
        {
            return new ResultadoDeEjecutarAhora.DemasiadasActivas(activas);
        }

        var ahora = reloj.GetUtcNow();
        var ejecucion = new EjecucionEntidad
        {
            Id = Guid.CreateVersion7(),
            TareaId = tarea.Id,
            ProgramadaPara = ahora,
            Origen = OrigenDeEjecucion.Manual,
            Estado = EstadoDeEjecucion.Pendiente,
            IntentosMaximos = tarea.Reintentos.MaximoDeIntentos,
            DisponibleDesde = ahora,
            Tipo = tarea.Tipo,
            Parametros = tarea.Parametros,
            Reintentos = tarea.Reintentos,
            TiempoLimiteSegundos = tarea.TiempoLimiteSegundos,
            CreadaEn = ahora,
        };
        db.Ejecuciones.Add(ejecucion);
        await db.SaveChangesAsync(cancelacion);
        await AvisarAsync(id, cancelacion, Avisos.Ejecuciones);
        return new ResultadoDeEjecutarAhora.Creada(ejecucion);
    }

    private static void Aplicar(TareaEntidad tarea, DefinicionDeTarea definicion)
    {
        tarea.Nombre = definicion.Nombre.Trim();
        tarea.Descripcion = string.IsNullOrWhiteSpace(definicion.Descripcion) ? null : definicion.Descripcion.Trim();
        tarea.Tipo = definicion.Tipo;
        tarea.Parametros = definicion.Parametros.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? ElementosJson.Vacio : definicion.Parametros.Clone();
        tarea.Programacion = definicion.Programacion;
        tarea.Reintentos = definicion.Reintentos;
        tarea.Traslape = definicion.Traslape;
        tarea.OcurrenciasPerdidas = definicion.OcurrenciasPerdidas;
        tarea.TiempoLimiteSegundos = definicion.TiempoLimiteSegundos;
    }

    private static bool EsNombreRepetido(DbUpdateException excepcion) =>
        excepcion.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RestriccionDeNombre };

    private async Task AvisarAsync(Guid tarea, CancellationToken cancelacion, string tipo = Avisos.Tareas)
    {
        await using var conexion = await datos.OpenConnectionAsync(cancelacion);
        await Avisos.EmitirAsync(conexion, null, tipo, [tarea], cancelacion);
    }
}
