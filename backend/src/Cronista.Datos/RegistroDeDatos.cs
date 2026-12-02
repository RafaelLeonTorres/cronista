using Cronista.Core.Ejecuciones;
using Cronista.Core.Manejadores;
using Cronista.Datos.Cola;
using Cronista.Datos.Lectura;
using Cronista.Datos.Manejadores;
using Cronista.Datos.Modelo;
using Cronista.Datos.Siembra;
using Cronista.Datos.Tareas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Cronista.Datos;

public static class RegistroDeDatos
{
    /// <summary>
    /// Registra el acceso a PostgreSQL: la fuente de datos de Npgsql (que se comparte entre EF Core y el SQL a mano), el
    /// contexto de EF Core, la cola de ejecuciones, el planificador, el registro de trabajadores y la tarea <c>purga</c>.
    /// </summary>
    public static IServiceCollection AddDatosDeCronista(this IServiceCollection servicios, string cadenaDeConexion)
    {
        servicios.AddSingleton(_ => new NpgsqlDataSourceBuilder(cadenaDeConexion).Build());
        servicios.AddDbContext<CronistaDbContext>((proveedor, opciones) =>
            opciones.UseNpgsql(proveedor.GetRequiredService<NpgsqlDataSource>()));

        servicios.AddSingleton<IColaDeEjecuciones, ColaPostgres>();
        servicios.AddSingleton<IPlanificacion, PlanificacionPostgres>();
        servicios.AddSingleton<IRegistroDeTrabajadores, RegistroDeTrabajadoresPostgres>();
        servicios.AddSingleton<IManejadorDeTarea, ManejadorPurga>();

        // Lo que usa la API (el trabajador no lo pide, así que no cuesta nada tenerlo registrado).
        servicios.AddOptions<OpcionesDeDatos>();
        servicios.AddScoped<RepositorioDeTareas>();
        servicios.AddScoped<ConsultasDeEjecuciones>();
        servicios.AddSingleton<AccionesDeEjecuciones>();
        servicios.AddSingleton<LectorDelPanel>();
        servicios.AddSingleton<Sembrador>();
        return servicios;
    }
}
