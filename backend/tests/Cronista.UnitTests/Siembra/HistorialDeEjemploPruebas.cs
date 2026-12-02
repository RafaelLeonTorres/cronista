using System.Text.RegularExpressions;
using Cronista.Core.Ejecuciones;
using Cronista.Datos.Modelo;
using Cronista.Datos.Siembra;

namespace Cronista.UnitTests.Siembra;

public partial class HistorialDeEjemploPruebas
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
    private const string Practica = "http://api:8080/api/practica";

    private static List<TareaEntidad> Tareas() =>
        [.. EjemplosDeTareas.Crear(Practica).Select(ejemplo => new TareaEntidad
        {
            Id = Guid.CreateVersion7(),
            Nombre = ejemplo.Definicion.Nombre,
            Tipo = ejemplo.Definicion.Tipo,
            Parametros = ejemplo.Definicion.Parametros,
            Programacion = ejemplo.Definicion.Programacion,
            Reintentos = ejemplo.Definicion.Reintentos,
            TiempoLimiteSegundos = ejemplo.Definicion.TiempoLimiteSegundos,
        })];

    private static IReadOnlyList<EjecucionEntidad> Historial(List<TareaEntidad>? tareas = null) =>
        HistorialDeEjemplo.Crear(tareas ?? Tareas(), Ahora, Practica);

    private static IEnumerable<EjecucionEntidad> De(IReadOnlyList<EjecucionEntidad> historial, List<TareaEntidad> tareas, string nombre)
    {
        var id = tareas.Single(t => t.Nombre == nombre).Id;
        return historial.Where(e => e.TareaId == id);
    }

    [GeneratedRegex(@"^\d\d:\d\d:\d\d\.\d{3}Z ", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex LineaConHora();

    [Fact]
    public void Cada_tarea_de_ejemplo_tiene_una_semana_de_historial_a_su_cadencia_reducida()
    {
        var tareas = Tareas();
        var historial = Historial(tareas);

        var cuantas = EjemplosDeTareas.Crear(Practica).Select(e => e.Definicion.Nombre).ToDictionary(nombre => nombre, nombre => De(historial, tareas, nombre).Count());

        Assert.Equal(
            new Dictionary<string, int>
            {
                [EjemplosDeTareas.NombreDelLatido] = 672,              // cada 15 minutos
                [EjemplosDeTareas.NombreDelServicioInestable] = 168,   // cada hora
                [EjemplosDeTareas.NombreDelServicioConLimite] = 84,    // cada 2 horas
                [EjemplosDeTareas.NombreDelCobroRechazado] = 56,       // cada 3 horas
                [EjemplosDeTareas.NombreDeFallaYSeRecupera] = 84,      // cada 2 horas
                [EjemplosDeTareas.NombreDeLaSincronizacionLenta] = 28, // cada 6 horas
                [EjemplosDeTareas.NombreDelReporteNocturno] = 7,       // una por día
                [EjemplosDeTareas.NombreDeLaPurga] = 7,                // una por día
            },
            cuantas);
        Assert.Equal(1106, historial.Count);
    }

    [Fact]
    public void Sale_igual_en_cada_llamada_incluidos_los_ids_y_la_salida()
    {
        var tareas = Tareas();

        var una = Historial(tareas);
        var otra = Historial(tareas);

        Assert.Equal(una.Select(e => e.Id), otra.Select(e => e.Id));
        Assert.Equal(una.SelectMany(e => e.Intentos).Select(i => i.Salida), otra.SelectMany(e => e.Intentos).Select(i => i.Salida));
        Assert.Equal(una.Select(e => e.TerminadaEn), otra.Select(e => e.TerminadaEn));
    }

    [Fact]
    public void Cada_ejecucion_es_coherente_consigo_misma()
    {
        var tareas = Tareas();
        var historial = Historial(tareas);

        Assert.Equal(historial.Count, historial.Select(e => e.Id).Distinct().Count());
        foreach (var e in historial)
        {
            Assert.Equal(OrigenDeEjecucion.Ejemplo, e.Origen);
            Assert.Contains(e.Estado, new[] { EstadoDeEjecucion.Exitosa, EstadoDeEjecucion.Fallida });
            Assert.Equal(e.Intentos.Count, e.IntentosHechos);
            Assert.InRange(e.IntentosHechos, 1, e.IntentosMaximos);
            Assert.Equal(e.Intentos.Count(i => i.Estado != EstadoDeIntento.Exitoso), e.Fallos);
            Assert.Equal(Enumerable.Range(1, e.Intentos.Count), e.Intentos.Select(i => i.Numero));

            var exitosa = e.Estado == EstadoDeEjecucion.Exitosa;
            Assert.Equal(exitosa, e.Intentos[^1].Estado == EstadoDeIntento.Exitoso);
            Assert.Equal(exitosa ? null : e.Intentos[^1].Error, e.Mensaje);
            Assert.Null(e.Nota);
            Assert.Equal(e.ProgramadaPara, e.CreadaEn);
            Assert.Equal(e.ProgramadaPara, e.DisponibleDesde);

            // El tiempo sólo avanza: tocaba, un trabajador la tomó, cada intento empieza cuando terminó el anterior.
            Assert.True(e.IniciadaEn >= e.ProgramadaPara);
            Assert.Equal(e.IniciadaEn, e.Intentos[0].IniciadoEn);
            for (var i = 0; i < e.Intentos.Count; i++)
            {
                var intento = e.Intentos[i];
                Assert.Equal(e.Id, intento.EjecucionId);
                Assert.True(intento.TerminadoEn >= intento.IniciadoEn);
                Assert.Equal((int)(intento.TerminadoEn!.Value - intento.IniciadoEn).TotalMilliseconds, intento.DuracionMs);
                if (i > 0)
                {
                    Assert.True(intento.IniciadoEn >= e.Intentos[i - 1].TerminadoEn);
                }
            }

            Assert.Equal(e.Intentos[^1].TerminadoEn, e.TerminadaEn);
            Assert.True(e.TerminadaEn < Ahora);
        }
    }

    [Fact]
    public void La_salida_de_cada_intento_lleva_una_hora_UTC_con_su_Z_en_cada_renglon()
    {
        var historial = Historial();

        foreach (var intento in historial.SelectMany(e => e.Intentos))
        {
            Assert.EndsWith("\n", intento.Salida);
            Assert.All(intento.Salida.TrimEnd('\n').Split('\n'), linea => Assert.Matches(LineaConHora(), linea));
        }
    }

    [Fact]
    public void Lo_inventado_termina_antes_de_ahora_y_deja_libre_la_ultima_franja_para_las_tareas_de_verdad()
    {
        var historial = Historial();

        Assert.All(historial, e => Assert.True(e.ProgramadaPara <= Ahora - TimeSpan.FromMinutes(10)));
        Assert.All(historial, e => Assert.True(e.ProgramadaPara >= Ahora - TimeSpan.FromDays(7)));
    }

    [Fact]
    public void El_latido_siempre_sale_bien_al_primer_intento()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDelLatido).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado);
            Assert.Single(e.Intentos);
            Assert.Contains("Respuesta 200 OK", e.Intentos[0].Salida);
        });
    }

    [Fact]
    public void El_servicio_inestable_falla_dos_veces_con_un_503_y_a_la_tercera_responde()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDelServicioInestable).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado);
            Assert.Equal([EstadoDeIntento.Fallido, EstadoDeIntento.Fallido, EstadoDeIntento.Exitoso], e.Intentos.Select(i => i.Estado));
            Assert.All(e.Intentos.Take(2), i => Assert.StartsWith("El destino respondió 503 Service Unavailable. Respuesta: «", i.Error));
            Assert.Contains("Se reintenta en", e.Intentos[0].Salida);
            // La espera entre intentos es la del jitter completo: entre cero y 5 s después del primer fallo, y entre cero y 10 s después del segundo.
            Assert.InRange((e.Intentos[1].IniciadoEn - e.Intentos[0].TerminadoEn!.Value).TotalSeconds, 0, 5);
            Assert.InRange((e.Intentos[2].IniciadoEn - e.Intentos[1].TerminadoEn!.Value).TotalSeconds, 0, 10);
        });
    }

    [Fact]
    public void El_servicio_con_limite_espera_lo_que_pidio_el_servidor()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDelServicioConLimite).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado);
            Assert.Equal(2, e.Intentos.Count);
            Assert.Contains("429 Too Many Requests", e.Intentos[0].Error);
            Assert.Contains("Se reintenta en 15 s (fallo 1 de 3 intentos).", e.Intentos[0].Salida);
            Assert.Equal(15, (e.Intentos[1].IniciadoEn - e.Intentos[0].TerminadoEn!.Value).TotalSeconds, 3);
        });
    }

    [Fact]
    public void El_cobro_rechazado_falla_en_el_primer_intento_sin_gastar_los_demas()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDelCobroRechazado).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Fallida, e.Estado);
            Assert.Single(e.Intentos);
            Assert.Equal(1, e.Fallos);
            Assert.Contains("422 Unprocessable Entity", e.Mensaje);
            Assert.EndsWith("El error es permanente: no se reintenta.\n", e.Intentos[0].Salida);
        });
    }

    [Fact]
    public void Falla_y_se_recupera_espera_10_y_20_segundos_y_sale_bien_al_tercero()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDeFallaYSeRecupera).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado);
            Assert.Equal([EstadoDeIntento.Fallido, EstadoDeIntento.Fallido, EstadoDeIntento.Exitoso], e.Intentos.Select(i => i.Estado));
            Assert.Equal(10, (e.Intentos[1].IniciadoEn - e.Intentos[0].TerminadoEn!.Value).TotalSeconds, 3);
            Assert.Equal(20, (e.Intentos[2].IniciadoEn - e.Intentos[1].TerminadoEn!.Value).TotalSeconds, 3);
            Assert.EndsWith("Salió bien en el intento 3.\n", e.Intentos[2].Salida);
        });
    }

    [Fact]
    public void La_sincronizacion_lenta_se_corta_a_los_20_segundos_tres_veces_y_queda_fallida()
    {
        var tareas = Tareas();

        var ejecuciones = De(Historial(tareas), tareas, EjemplosDeTareas.NombreDeLaSincronizacionLenta).ToList();

        Assert.All(ejecuciones, e =>
        {
            Assert.Equal(EstadoDeEjecucion.Fallida, e.Estado);
            Assert.Equal(3, e.Intentos.Count);
            Assert.All(e.Intentos, i =>
            {
                Assert.Equal(EstadoDeIntento.TiempoAgotado, i.Estado);
                Assert.InRange(i.DuracionMs!.Value, 20_000, 20_050);
            });
            Assert.Equal("Se agotó el tiempo límite de 20 s.", e.Mensaje);
            Assert.EndsWith("Se agotaron los 3 intentos.\n", e.Intentos[2].Salida);
        });
    }

    [Fact]
    public void El_reporte_nocturno_y_la_purga_corren_una_vez_por_dia_a_las_2_y_las_3_de_la_Ciudad_de_Mexico()
    {
        var tareas = Tareas();
        var historial = Historial(tareas);

        var reportes = De(historial, tareas, EjemplosDeTareas.NombreDelReporteNocturno).ToList();
        var purgas = De(historial, tareas, EjemplosDeTareas.NombreDeLaPurga).ToList();

        Assert.All(reportes, e => Assert.Equal(TimeSpan.FromHours(8), e.ProgramadaPara.TimeOfDay));
        Assert.All(purgas, e => Assert.Equal(TimeSpan.FromHours(9), e.ProgramadaPara.TimeOfDay));
        Assert.Equal(7, reportes.Select(e => e.ProgramadaPara.Date).Distinct().Count());
        Assert.All(reportes, e => Assert.Equal(EstadoDeEjecucion.Exitosa, e.Estado));
        Assert.All(purgas, e => Assert.Contains("Listo: 0 ejecuciones y 0 trabajadores borrados.", e.Intentos[0].Salida));
    }

    [Fact]
    public void Una_tarea_que_no_es_de_ejemplo_no_tiene_historial()
    {
        var propia = new TareaEntidad { Id = Guid.CreateVersion7(), Nombre = "Mi tarea", Tipo = "http" };

        Assert.Empty(HistorialDeEjemplo.Crear([propia], Ahora, Practica));
    }

    [Fact]
    public void Los_ids_son_UUID_versiones_7_con_la_hora_de_la_ocurrencia()
    {
        var historial = Historial();

        Assert.All(historial.Take(50), e =>
        {
            var bytes = e.Id.ToByteArray(bigEndian: true);
            Assert.Equal(7, bytes[6] >> 4);
            var milisegundos = bytes.Take(6).Aggregate(0L, (suma, b) => (suma << 8) | b);
            Assert.Equal(e.ProgramadaPara.ToUnixTimeMilliseconds(), milisegundos);
        });
    }
}
