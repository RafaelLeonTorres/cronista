using Cronista.Core.Ejecuciones;
using Cronista.Datos.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Cronista.Datos.Lectura;

/// <summary>El historial de ejecuciones y el detalle de cada una, con sus intentos.</summary>
public sealed class ConsultasDeEjecuciones(CronistaDbContext db)
{
    public const int TamanoMaximoDePagina = 100;

    public async Task<Pagina<EjecucionResumen>> ListarAsync(FiltroDeEjecuciones filtro, CancellationToken cancelacion)
    {
        var pagina = Math.Max(1, filtro.Pagina);
        var tamano = Math.Clamp(filtro.Tamano, 1, TamanoMaximoDePagina);

        var consulta = db.Ejecuciones.AsNoTracking();
        if (filtro.TareaId is { } tarea)
        {
            consulta = consulta.Where(e => e.TareaId == tarea);
        }

        if (filtro.Estados is { Count: > 0 } estados)
        {
            var lista = estados.ToList();
            consulta = consulta.Where(e => lista.Contains(e.Estado));
        }

        if (filtro.Desde is { } desde)
        {
            consulta = consulta.Where(e => e.CreadaEn >= desde);
        }

        if (filtro.Hasta is { } hasta)
        {
            consulta = consulta.Where(e => e.CreadaEn < hasta);
        }

        var total = await consulta.CountAsync(cancelacion);
        var filas = await consulta
            .OrderByDescending(e => e.CreadaEn)
            .ThenByDescending(e => e.Id)
            .Skip((pagina - 1) * tamano)
            .Take(tamano)
            .Select(e => new
            {
                e.Id, e.TareaId, TareaNombre = e.Tarea!.Nombre, e.Tipo, e.Estado, e.Origen, e.ProgramadaPara, e.CreadaEn, e.IniciadaEn,
                e.TerminadaEn, e.IntentosHechos, e.IntentosMaximos, e.Fallos, e.DisponibleDesde, e.Mensaje, e.Nota, e.TrabajadorId,
            })
            .ToListAsync(cancelacion);

        var elementos = filas
            .Select(f => new EjecucionResumen(
                f.Id, f.TareaId, f.TareaNombre, f.Tipo, f.Estado, f.Origen, f.ProgramadaPara, f.CreadaEn, f.IniciadaEn, f.TerminadaEn,
                f.IntentosHechos, f.IntentosMaximos, f.Fallos, f.DisponibleDesde, f.Mensaje, f.Nota, f.TrabajadorId,
                Duracion(f.IniciadaEn, f.TerminadaEn)))
            .ToList();
        return new Pagina<EjecucionResumen>(total, pagina, tamano, elementos);
    }

    public async Task<EjecucionDetalle?> ObtenerAsync(Guid id, CancellationToken cancelacion)
    {
        var ejecucion = await db.Ejecuciones.AsNoTracking()
            .Include(e => e.Tarea)
            .Include(e => e.Intentos)
            .AsSplitQuery()
            .SingleOrDefaultAsync(e => e.Id == id, cancelacion);
        if (ejecucion is null)
        {
            return null;
        }

        var resumen = new EjecucionResumen(
            ejecucion.Id, ejecucion.TareaId, ejecucion.Tarea!.Nombre, ejecucion.Tipo, ejecucion.Estado, ejecucion.Origen,
            ejecucion.ProgramadaPara, ejecucion.CreadaEn, ejecucion.IniciadaEn, ejecucion.TerminadaEn, ejecucion.IntentosHechos,
            ejecucion.IntentosMaximos, ejecucion.Fallos, ejecucion.DisponibleDesde, ejecucion.Mensaje, ejecucion.Nota,
            ejecucion.TrabajadorId, Duracion(ejecucion.IniciadaEn, ejecucion.TerminadaEn));

        var intentos = ejecucion.Intentos
            .OrderBy(i => i.Numero)
            .Select(i => new IntentoDetalle(i.Numero, i.IniciadoEn, i.TerminadoEn, i.Estado, i.TrabajadorId, i.Error, i.Salida, i.DuracionMs))
            .ToList();

        return new EjecucionDetalle(
            resumen, ejecucion.Tipo, ejecucion.Reintentos, ejecucion.TiempoLimiteSegundos, ejecucion.CancelacionSolicitada, intentos);
    }

    private static int? Duracion(DateTimeOffset? inicio, DateTimeOffset? fin) =>
        inicio is { } desde && fin is { } hasta ? (int)Math.Min(int.MaxValue, Math.Max(0, (hasta - desde).TotalMilliseconds)) : null;
}
