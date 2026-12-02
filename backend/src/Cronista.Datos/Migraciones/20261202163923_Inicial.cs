using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cronista.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261202163923_Inicial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "tareas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                tipo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                parametros = table.Column<JsonElement>(type: "jsonb", nullable: false),
                programacion = table.Column<string>(type: "jsonb", nullable: false),
                reintentos = table.Column<string>(type: "jsonb", nullable: false),
                traslape = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ocurrencias_perdidas = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                tiempo_limite_segundos = table.Column<int>(type: "integer", nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                es_del_sistema = table.Column<bool>(type: "boolean", nullable: false),
                proxima_ejecucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                actualizada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tareas", x => x.id);
                table.CheckConstraint("ck_tareas_tiempo_limite", "tiempo_limite_segundos BETWEEN 1 AND 3600");
            });

        migrationBuilder.CreateTable(
            name: "trabajadores",
            columns: table => new
            {
                id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                host = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                version_del_servicio = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                capacidad = table.Column<int>(type: "integer", nullable: false),
                en_curso = table.Column<int>(type: "integer", nullable: false),
                iniciado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_latido = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                detenido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_trabajadores", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "ejecuciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tarea_id = table.Column<Guid>(type: "uuid", nullable: false),
                programada_para = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                intentos_hechos = table.Column<int>(type: "integer", nullable: false),
                fallos = table.Column<int>(type: "integer", nullable: false),
                intentos_maximos = table.Column<int>(type: "integer", nullable: false),
                disponible_desde = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                trabajador_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                arrendada_hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelacion_solicitada = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                tipo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                parametros = table.Column<JsonElement>(type: "jsonb", nullable: false),
                reintentos = table.Column<string>(type: "jsonb", nullable: false),
                tiempo_limite_segundos = table.Column<int>(type: "integer", nullable: false),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                iniciada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                terminada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                mensaje = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                nota = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ejecuciones", x => x.id);
                table.CheckConstraint("ck_ejecuciones_contadores", "intentos_hechos >= 0 AND fallos >= 0 AND intentos_maximos >= 1");
                table.CheckConstraint("ck_ejecuciones_estado", "estado IN ('pendiente', 'en_curso', 'esperando_reintento', 'exitosa', 'fallida', 'cancelada', 'omitida')");
                table.CheckConstraint("ck_ejecuciones_origen", "origen IN ('programada', 'manual', 'ejemplo')");
                table.ForeignKey(
                    name: "fk_ejecuciones_tareas",
                    column: x => x.tarea_id,
                    principalTable: "tareas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "intentos",
            columns: table => new
            {
                ejecucion_id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<int>(type: "integer", nullable: false),
                iniciado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                terminado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                trabajador_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                salida = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                duracion_ms = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_intentos", x => new { x.ejecucion_id, x.numero });
                table.CheckConstraint("ck_intentos_estado", "estado IN ('en_curso', 'exitoso', 'fallido', 'tiempo_agotado', 'interrumpido', 'cancelado')");
                table.CheckConstraint("ck_intentos_numero", "numero >= 1");
                table.ForeignKey(
                    name: "fk_intentos_ejecuciones",
                    column: x => x.ejecucion_id,
                    principalTable: "ejecuciones",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_ejecuciones_arrendadas",
            table: "ejecuciones",
            column: "arrendada_hasta",
            filter: "estado = 'en_curso'");

        migrationBuilder.CreateIndex(
            name: "ix_ejecuciones_disponibles",
            table: "ejecuciones",
            column: "disponible_desde",
            filter: "estado IN ('pendiente', 'esperando_reintento')");

        migrationBuilder.CreateIndex(
            name: "ix_ejecuciones_estado_creada",
            table: "ejecuciones",
            columns: new[] { "estado", "creada_en" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_ejecuciones_tarea_creada",
            table: "ejecuciones",
            columns: new[] { "tarea_id", "creada_en" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_ejecuciones_terminada",
            table: "ejecuciones",
            column: "terminada_en",
            filter: "terminada_en IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_ejecuciones_ocurrencia",
            table: "ejecuciones",
            columns: new[] { "tarea_id", "programada_para" },
            unique: true,
            filter: "origen = 'programada'");

        migrationBuilder.CreateIndex(
            name: "ix_intentos_terminado",
            table: "intentos",
            column: "terminado_en",
            filter: "terminado_en IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_tareas_proxima_ejecucion",
            table: "tareas",
            column: "proxima_ejecucion",
            filter: "activa AND proxima_ejecucion IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_trabajadores_latido",
            table: "trabajadores",
            column: "ultimo_latido");

        // Dos tareas no se llaman igual aunque cambien las mayúsculas. EF Core no describe índices sobre expresiones,
        // así que este va en SQL y no aparece en el modelo.
        migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tareas_nombre ON tareas (lower(nombre));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "intentos");

        migrationBuilder.DropTable(
            name: "trabajadores");

        migrationBuilder.DropTable(
            name: "ejecuciones");

        migrationBuilder.DropTable(
            name: "tareas");
    }
}
