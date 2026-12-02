using System.Text.Json;
using System.Text.RegularExpressions;
using Cronista.Core.Comun;
using Cronista.Core.Ejecuciones;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Cronista.Datos.Modelo;

/// <summary>
/// El esquema de Cronista. EF Core lo usa para las migraciones y para los CRUD de la API; la cola (reclamar, arrendar,
/// cerrar, recuperar) va en SQL a mano en <c>Cola/</c> sobre las mismas tablas. Los nombres de tablas y columnas son
/// snake_case en español, y los enums se guardan como texto (<c>esperando_reintento</c>).
/// </summary>
public sealed partial class CronistaDbContext(DbContextOptions<CronistaDbContext> opciones) : DbContext(opciones)
{
    public DbSet<TareaEntidad> Tareas => Set<TareaEntidad>();

    public DbSet<EjecucionEntidad> Ejecuciones => Set<EjecucionEntidad>();

    public DbSet<IntentoEntidad> Intentos => Set<IntentoEntidad>();

    public DbSet<TrabajadorEntidad> Trabajadores => Set<TrabajadorEntidad>();

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        modelo.Entity<TareaEntidad>(tarea =>
        {
            tarea.ToTable("tareas", tabla =>
            {
                tabla.HasCheckConstraint("ck_tareas_tiempo_limite", "tiempo_limite_segundos BETWEEN 1 AND 3600");
            });
            tarea.HasKey(t => t.Id);
            tarea.Property(t => t.Id).ValueGeneratedNever();
            tarea.Property(t => t.Nombre).HasMaxLength(LimitesDeTarea.NombreMaximo).IsRequired();
            tarea.Property(t => t.Descripcion).HasMaxLength(LimitesDeTarea.DescripcionMaxima);
            tarea.Property(t => t.Tipo).HasMaxLength(40).IsRequired();
            tarea.Property(t => t.Parametros).HasColumnType("jsonb");
            tarea.Property(t => t.Programacion).HasColumnType("jsonb").HasConversion(Json<Programacion>());
            tarea.Property(t => t.Reintentos).HasColumnType("jsonb").HasConversion(Json<PoliticaDeReintentos>());
            tarea.Property(t => t.Traslape).HasMaxLength(20).HasConversion(new EnumComoTexto<PoliticaDeTraslape>());
            tarea.Property(t => t.OcurrenciasPerdidas).HasMaxLength(20).HasConversion(new EnumComoTexto<PoliticaDeOcurrenciasPerdidas>());
            tarea.Property(t => t.Version).IsConcurrencyToken();

            // El planificador solo mira las tareas activas con una próxima hora.
            tarea.HasIndex(t => t.ProximaEjecucion)
                .HasDatabaseName("ix_tareas_proxima_ejecucion")
                .HasFilter("activa AND proxima_ejecucion IS NOT NULL");
        });

        modelo.Entity<EjecucionEntidad>(ejecucion =>
        {
            ejecucion.ToTable("ejecuciones", tabla =>
            {
                tabla.HasCheckConstraint(
                    "ck_ejecuciones_estado",
                    "estado IN ('pendiente', 'en_curso', 'esperando_reintento', 'exitosa', 'fallida', 'cancelada', 'omitida')");
                tabla.HasCheckConstraint("ck_ejecuciones_origen", "origen IN ('programada', 'manual', 'ejemplo')");
                tabla.HasCheckConstraint("ck_ejecuciones_contadores", "intentos_hechos >= 0 AND fallos >= 0 AND intentos_maximos >= 1");
            });
            ejecucion.HasKey(e => e.Id);
            ejecucion.Property(e => e.Id).ValueGeneratedNever();
            ejecucion.Property(e => e.Origen).HasMaxLength(20).HasConversion(new EnumComoTexto<OrigenDeEjecucion>());
            ejecucion.Property(e => e.Estado).HasMaxLength(20).HasConversion(new EnumComoTexto<EstadoDeEjecucion>());
            ejecucion.Property(e => e.TrabajadorId).HasMaxLength(100);

            // El SQL a mano (la planificación) inserta ejecuciones sin nombrar esta columna.
            ejecucion.Property(e => e.CancelacionSolicitada).HasDefaultValue(false);
            ejecucion.Property(e => e.Tipo).HasMaxLength(40).IsRequired();
            ejecucion.Property(e => e.Parametros).HasColumnType("jsonb");
            ejecucion.Property(e => e.Reintentos).HasColumnType("jsonb").HasConversion(Json<PoliticaDeReintentos>());
            ejecucion.Property(e => e.Mensaje).HasMaxLength(2_000);
            ejecucion.Property(e => e.Nota).HasMaxLength(2_000);

            ejecucion.HasOne(e => e.Tarea).WithMany(t => t.Ejecuciones).HasForeignKey(e => e.TareaId).OnDelete(DeleteBehavior.Cascade);

            // Planear dos veces la misma ocurrencia es imposible: las programadas no se repiten por tarea y hora.
            ejecucion.HasIndex(e => new { e.TareaId, e.ProgramadaPara })
                .IsUnique()
                .HasDatabaseName("ux_ejecuciones_ocurrencia")
                .HasFilter("origen = 'programada'");

            // Reclamar es recorrer un trozo corto de este índice.
            ejecucion.HasIndex(e => e.DisponibleDesde)
                .HasDatabaseName("ix_ejecuciones_disponibles")
                .HasFilter("estado IN ('pendiente', 'esperando_reintento')");

            // Encontrar las huérfanas: en curso con el arrendamiento vencido.
            ejecucion.HasIndex(e => e.ArrendadaHasta)
                .HasDatabaseName("ix_ejecuciones_arrendadas")
                .HasFilter("estado = 'en_curso'");

            // Contar las activas de una tarea (el planificador) y listar su historial.
            ejecucion.HasIndex(e => new { e.TareaId, e.CreadaEn })
                .IsDescending(false, true)
                .HasDatabaseName("ix_ejecuciones_tarea_creada");

            // La purga y las ventanas de tiempo del panel.
            ejecucion.HasIndex(e => e.TerminadaEn)
                .HasDatabaseName("ix_ejecuciones_terminada")
                .HasFilter("terminada_en IS NOT NULL");

            ejecucion.HasIndex(e => new { e.Estado, e.CreadaEn })
                .IsDescending(false, true)
                .HasDatabaseName("ix_ejecuciones_estado_creada");
        });

        modelo.Entity<IntentoEntidad>(intento =>
        {
            intento.ToTable("intentos", tabla =>
            {
                tabla.HasCheckConstraint(
                    "ck_intentos_estado",
                    "estado IN ('en_curso', 'exitoso', 'fallido', 'tiempo_agotado', 'interrumpido', 'cancelado')");
                tabla.HasCheckConstraint("ck_intentos_numero", "numero >= 1");
            });
            intento.HasKey(i => new { i.EjecucionId, i.Numero });
            intento.Property(i => i.Estado).HasMaxLength(20).HasConversion(new EnumComoTexto<EstadoDeIntento>());
            intento.Property(i => i.TrabajadorId).HasMaxLength(100).IsRequired();
            intento.Property(i => i.Error).HasMaxLength(2_000);
            intento.Property(i => i.Salida).HasDefaultValue("");
            intento.HasOne(i => i.Ejecucion).WithMany(e => e.Intentos).HasForeignKey(i => i.EjecucionId).OnDelete(DeleteBehavior.Cascade);
            intento.HasIndex(i => i.TerminadoEn).HasDatabaseName("ix_intentos_terminado").HasFilter("terminado_en IS NOT NULL");
        });

        modelo.Entity<TrabajadorEntidad>(trabajador =>
        {
            trabajador.ToTable("trabajadores");
            trabajador.HasKey(t => t.Id);
            trabajador.Property(t => t.Id).HasMaxLength(100);
            trabajador.Property(t => t.Host).HasMaxLength(200).IsRequired();
            trabajador.Property(t => t.VersionDelServicio).HasMaxLength(40).IsRequired();
            trabajador.HasIndex(t => t.UltimoLatido).HasDatabaseName("ix_trabajadores_latido");
        });

        PonerNombresEnSnakeCase(modelo);
    }

    private static ValueConverter<T, string> Json<T>() where T : class =>
        new(valor => JsonSerializer.Serialize<T>(valor, OpcionesJson.Predeterminadas),
            texto => JsonSerializer.Deserialize<T>(texto, OpcionesJson.Predeterminadas)!);

    /// <summary>Las columnas y las llaves en snake_case (<c>programada_para</c>, <c>pk_ejecuciones</c>).</summary>
    private static void PonerNombresEnSnakeCase(ModelBuilder modelo)
    {
        foreach (var entidad in modelo.Model.GetEntityTypes())
        {
            var tabla = entidad.GetTableName()!;
            foreach (var propiedad in entidad.GetProperties())
            {
                propiedad.SetColumnName(ASnakeCase(propiedad.Name));
            }

            if (entidad.FindPrimaryKey() is { } llave)
            {
                llave.SetName($"pk_{tabla}");
            }

            foreach (var foranea in entidad.GetForeignKeys())
            {
                foranea.SetConstraintName($"fk_{tabla}_{foranea.PrincipalEntityType.GetTableName()}");
            }
        }
    }

    private static string ASnakeCase(string nombre) => Mayuscula().Replace(nombre, "_$1").ToLowerInvariant().TrimStart('_');

    [GeneratedRegex("(?<!^)([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex Mayuscula();
}

/// <summary>Guarda un enum como su texto en snake_case, igual que viaja por la API.</summary>
internal sealed class EnumComoTexto<T>() : ValueConverter<T, string>(valor => NombresDeEnum.Texto(valor), texto => NombresDeEnum.Valor<T>(texto))
    where T : struct, Enum;
