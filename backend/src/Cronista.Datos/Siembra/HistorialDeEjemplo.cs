using System.Globalization;
using System.Text;
using Cronista.Core.Ejecuciones;
using Cronista.Datos.Modelo;

namespace Cronista.Datos.Siembra;

/// <summary>
/// Una semana de historial inventado para las tareas de ejemplo, para que el panel no arranque vacío: la gráfica, la tasa de
/// éxito, lo que se reintentó y lo que falló. Cada ejecución es de origen «ejemplo» (la pantalla lo dice) y sus intentos llevan la
/// misma salida que dejan los manejadores de verdad. Sale igual en cada instalación (el azar tiene semilla fija) y a una cadencia
/// menor que la real de cada tarea, para que sean unos cientos de filas y no decenas de miles.
/// </summary>
public static class HistorialDeEjemplo
{
    private const int Dias = 7;
    private const string Trabajador = "ejemplo";

    /// <summary>El mismo tope que usa <c>ManejadorHttp</c> para el fragmento de la respuesta que va al error.</summary>
    private const int FragmentoDeErrorCaracteres = 200;

    /// <summary>Lo último que se inventa termina diez minutos antes de «ahora»: lo demás lo van llenando las tareas de verdad.</summary>
    private static readonly TimeSpan Margen = TimeSpan.FromMinutes(10);

    private sealed record Linea(int Milisegundos, string Texto);

    private sealed record Paso(EstadoDeIntento Estado, int DuracionMs, string? Error, IReadOnlyList<Linea> Lineas, int EsperaAntesMs = 0);

    private sealed record Contexto(Random Azar, string Practica, DateTimeOffset Programada);

    private sealed record Plan(TimeSpan Cada, Func<Contexto, IReadOnlyList<Paso>> Guion, TimeSpan? HoraDelDia = null);

    /// <summary>El historial de las tareas de ejemplo que reconoce por su nombre; las demás tareas no tienen historial.</summary>
    public static IReadOnlyList<EjecucionEntidad> Crear(IEnumerable<TareaEntidad> tareas, DateTimeOffset ahora, string urlDeLaPractica)
    {
        var azar = new Random(20_261_202);
        var practica = urlDeLaPractica.TrimEnd('/');
        var ejecuciones = new List<EjecucionEntidad>();

        foreach (var tarea in tareas)
        {
            if (PlanDe(tarea.Nombre) is not { } plan)
            {
                continue;
            }

            foreach (var programada in Franjas(plan, ahora))
            {
                ejecuciones.Add(Armar(tarea, plan, programada, azar, practica));
            }
        }

        return ejecuciones;
    }

    private static Plan? PlanDe(string nombre) => nombre switch
    {
        EjemplosDeTareas.NombreDelLatido => new(TimeSpan.FromMinutes(15), Latido),
        EjemplosDeTareas.NombreDelServicioInestable => new(TimeSpan.FromHours(1), Inestable),
        EjemplosDeTareas.NombreDelServicioConLimite => new(TimeSpan.FromHours(2), ConLimite),
        EjemplosDeTareas.NombreDelCobroRechazado => new(TimeSpan.FromHours(3), CobroRechazado),
        EjemplosDeTareas.NombreDeFallaYSeRecupera => new(TimeSpan.FromHours(2), FallaYSeRecupera),
        EjemplosDeTareas.NombreDeLaSincronizacionLenta => new(TimeSpan.FromHours(6), SincronizacionLenta),
        // Las 2:00 y las 3:00 de la Ciudad de México son las 8:00 y las 9:00 UTC (allá no hay horario de verano desde 2022).
        EjemplosDeTareas.NombreDelReporteNocturno => new(TimeSpan.FromDays(1), ReporteNocturno, TimeSpan.FromHours(8)),
        EjemplosDeTareas.NombreDeLaPurga => new(TimeSpan.FromDays(1), Purga, TimeSpan.FromHours(9)),
        _ => null,
    };

    /// <summary>Las horas de la semana en que «tocaba» correr: alineadas a la cadencia, como las de un cron, o a una hora fija del día.</summary>
    private static IEnumerable<DateTimeOffset> Franjas(Plan plan, DateTimeOffset ahora)
    {
        var inicio = ahora - TimeSpan.FromDays(Dias);
        var fin = ahora - Margen;

        if (plan.HoraDelDia is { } hora)
        {
            for (var dia = inicio.UtcDateTime.Date; dia <= fin.UtcDateTime.Date; dia = dia.AddDays(1))
            {
                var franja = new DateTimeOffset(dia, TimeSpan.Zero) + hora;
                if (franja >= inicio && franja <= fin)
                {
                    yield return franja;
                }
            }

            yield break;
        }

        var paso = plan.Cada.Ticks;
        var primera = new DateTimeOffset((inicio.UtcTicks + paso - 1) / paso * paso, TimeSpan.Zero);
        for (var franja = primera; franja <= fin; franja += plan.Cada)
        {
            yield return franja;
        }
    }

    private static EjecucionEntidad Armar(TareaEntidad tarea, Plan plan, DateTimeOffset programada, Random azar, string practica)
    {
        var id = IdDeEjemplo(programada, azar);
        var pasos = plan.Guion(new Contexto(azar, practica, programada));

        // Lo que tarda un trabajador en tomarla desde que le tocaba.
        var momento = programada + TimeSpan.FromMilliseconds(azar.Next(300, 2_500));
        var iniciada = momento;
        var intentos = new List<IntentoEntidad>(pasos.Count);
        for (var i = 0; i < pasos.Count; i++)
        {
            var paso = pasos[i];
            momento += TimeSpan.FromMilliseconds(paso.EsperaAntesMs);
            var comienzo = momento;
            momento += TimeSpan.FromMilliseconds(paso.DuracionMs);
            intentos.Add(new IntentoEntidad
            {
                EjecucionId = id,
                Numero = i + 1,
                IniciadoEn = comienzo,
                TerminadoEn = momento,
                Estado = paso.Estado,
                TrabajadorId = Trabajador,
                Error = paso.Error,
                Salida = Salida(comienzo, paso.Lineas),
                DuracionMs = paso.DuracionMs,
            });
        }

        var ultimo = pasos[^1];
        var exitosa = ultimo.Estado == EstadoDeIntento.Exitoso;
        return new EjecucionEntidad
        {
            Id = id,
            TareaId = tarea.Id,
            ProgramadaPara = programada,
            Origen = OrigenDeEjecucion.Ejemplo,
            Estado = exitosa ? EstadoDeEjecucion.Exitosa : EstadoDeEjecucion.Fallida,
            IntentosHechos = pasos.Count,
            Fallos = pasos.Count(p => p.Estado != EstadoDeIntento.Exitoso),
            IntentosMaximos = tarea.Reintentos.MaximoDeIntentos,
            DisponibleDesde = programada,
            TrabajadorId = Trabajador,
            Tipo = tarea.Tipo,
            Parametros = tarea.Parametros,
            Reintentos = tarea.Reintentos,
            TiempoLimiteSegundos = tarea.TiempoLimiteSegundos,
            CreadaEn = programada,
            IniciadaEn = iniciada,
            TerminadaEn = momento,
            Mensaje = exitosa ? null : ultimo.Error,
            Intentos = intentos,
        };
    }

    // ---- Lo que hace cada tarea de ejemplo ------------------------------------------------------------------------------

    private static IReadOnlyList<Paso> Latido(Contexto c) => [ExitoHttp($"{c.Practica}/ok", c.Azar.Next(6, 26), 15)];

    /// <summary>Falla dos veces con un 503 y a la tercera responde, con la espera creciente (y el azar del jitter completo).</summary>
    private static IReadOnlyList<Paso> Inestable(Contexto c)
    {
        var url = $"{c.Practica}/inestable?…";
        var primera = c.Azar.NextDouble() * 5;
        var segunda = c.Azar.NextDouble() * 10;
        return
        [
            FalloHttp(url, c.Azar.Next(1, 6), 503, "Service Unavailable", Cuerpo503(c, 1), Reintento(primera, 1, 5)),
            FalloHttp(url, c.Azar.Next(1, 6), 503, "Service Unavailable", Cuerpo503(c, 2), Reintento(segunda, 2, 5), EsperaAntes(primera)),
            ExitoHttp(url, c.Azar.Next(1, 8), 15, EsperaAntes(segunda)),
        ];
    }

    /// <summary>Un 429 con <c>Retry-After</c>: el reintento espera lo que pidió el servidor.</summary>
    private static IReadOnlyList<Paso> ConLimite(Contexto c)
    {
        var url = $"{c.Practica}/limitado?…";
        return
        [
            FalloHttp(url, c.Azar.Next(10, 40), 429, "Too Many Requests", Cuerpo429(c, 15), Reintento(15, 1, 3)),
            ExitoHttp(url, c.Azar.Next(1, 8), 15, EsperaAntes(15)),
        ];
    }

    /// <summary>Un 422: un error permanente, que no se reintenta.</summary>
    private static IReadOnlyList<Paso> CobroRechazado(Contexto c)
    {
        var cuerpo = $$"""{"type":"https://tools.ietf.org/html/rfc4918#section-11.2","title":"No se puede hacer eso","status":422,"detail":"El banco rechazó el cobro (de mentira): repetirlo daría lo mismo.","traceId":"{{TraceId(c.Azar)}}"}""";
        return [FalloHttp($"{c.Practica}/permanente", c.Azar.Next(1, 6), 422, "Unprocessable Entity", cuerpo, "El error es permanente: no se reintenta.")];
    }

    /// <summary>Falla dos veces y a la tercera sale bien; la espera crece en pasos iguales (10 y 20 segundos).</summary>
    private static IReadOnlyList<Paso> FallaYSeRecupera(Contexto c)
    {
        Paso Falla(int intento, int milisegundos, int espera, int esperaAntes) =>
            new(EstadoDeIntento.Fallido, milisegundos, $"Falla controlada: el intento {intento} es de los 2 que fallan.",
            [
                new(milisegundos, $"Falla controlada: el intento {intento} es de los 2 que fallan."),
                new(milisegundos, $"Error: Falla controlada: el intento {intento} es de los 2 que fallan."),
                new(milisegundos, Reintento(espera, intento, 4)),
            ], esperaAntes * 1000);

        var (a, b, d) = (c.Azar.Next(400, 412), c.Azar.Next(400, 412), c.Azar.Next(400, 412));
        return
        [
            Falla(1, a, 10, 0),
            Falla(2, b, 20, 10),
            new Paso(EstadoDeIntento.Exitoso, d, null, [new(d, "Salió bien en el intento 3.")], 20_000),
        ];
    }

    /// <summary>Tarda 45 segundos con un tiempo límite de 20: cada intento se corta y la ejecución queda fallida.</summary>
    private static IReadOnlyList<Paso> SincronizacionLenta(Contexto c)
    {
        Paso Cortado(int intento, int esperaAntes)
        {
            var milisegundos = 20_000 + c.Azar.Next(5, 40);
            var decision = intento < 3 ? Reintento(intento == 1 ? 10 : 20, intento, 3) : "Se agotaron los 3 intentos.";
            return new Paso(EstadoDeIntento.TiempoAgotado, milisegundos, "Se agotó el tiempo límite de 20 s.",
            [
                new(0, "Espera de 45 segundos."),
                new(5_000, "Van 5 de 45 segundos."),
                new(10_000, "Van 10 de 45 segundos."),
                new(15_000, "Van 15 de 45 segundos."),
                new(milisegundos, "Error: Se agotó el tiempo límite de 20 s."),
                new(milisegundos, decision),
            ], esperaAntes * 1000);
        }

        return [Cortado(1, 0), Cortado(2, 10), Cortado(3, 20)];
    }

    private static IReadOnlyList<Paso> ReporteNocturno(Contexto c)
    {
        var milisegundos = 8_000 + c.Azar.Next(8, 60);
        return [new Paso(EstadoDeIntento.Exitoso, milisegundos, null, [new(0, "Espera de 8 segundos."), new(5_000, "Van 5 de 8 segundos."), new(milisegundos, "Listo.")])];
    }

    private static IReadOnlyList<Paso> Purga(Contexto c)
    {
        var milisegundos = c.Azar.Next(60, 200);
        var limite = (c.Programada - TimeSpan.FromDays(30)).UtcDateTime;
        return
        [
            new Paso(EstadoDeIntento.Exitoso, milisegundos, null,
            [
                new(0, string.Create(CultureInfo.InvariantCulture, $"Se borran las ejecuciones terminadas antes de {limite:yyyy-MM-dd HH:mm} UTC (30 días).")),
                new(milisegundos, "Listo: 0 ejecuciones y 0 trabajadores borrados."),
            ]),
        ];
    }

    // ---- Piezas ---------------------------------------------------------------------------------------------------------

    private static Paso ExitoHttp(string url, int milisegundos, int bytes, int esperaAntes = 0) =>
        new(EstadoDeIntento.Exitoso, milisegundos, null,
        [
            new(0, $"GET {url}"),
            new(milisegundos, $"Respuesta 200 OK en {milisegundos} ms ({bytes} bytes)"),
        ], esperaAntes);

    private static Paso FalloHttp(string url, int milisegundos, int estado, string razon, string cuerpo, string decision, int esperaAntes = 0)
    {
        var fragmento = cuerpo.Length > FragmentoDeErrorCaracteres ? cuerpo[..FragmentoDeErrorCaracteres] + "…" : cuerpo;
        var error = $"El destino respondió {estado} {razon}. Respuesta: «{fragmento}»";
        return new Paso(EstadoDeIntento.Fallido, milisegundos, error,
        [
            new(0, $"GET {url}"),
            new(milisegundos, $"Respuesta {estado} {razon} en {milisegundos} ms ({Encoding.UTF8.GetByteCount(cuerpo)} bytes)"),
            new(milisegundos, $"Error: {error}"),
            new(milisegundos, decision),
        ], esperaAntes);
    }

    private static string Cuerpo503(Contexto c, int llamada) =>
        $$"""{"type":"https://tools.ietf.org/html/rfc9110#section-15.6.4","title":"El servicio no está disponible","status":503,"detail":"Servicio de práctica caído a propósito: es la llamada {{llamada}} de las 2 que fallan.","traceId":"{{TraceId(c.Azar)}}"}""";

    private static string Cuerpo429(Contexto c, int segundos) =>
        $$"""{"title":"Demasiadas solicitudes","status":429,"detail":"Demasiadas solicitudes (de mentira): espera {{segundos}} segundos.","traceId":"{{TraceId(c.Azar)}}"}""";

    private static string TraceId(Random azar)
    {
        var bytes = new byte[24];
        azar.NextBytes(bytes);
        var hex = Convert.ToHexStringLower(bytes);
        return $"00-{hex[..32]}-{hex[32..]}-00";
    }

    private static string Reintento(double segundos, int fallo, int intentosMaximos) =>
        string.Create(CultureInfo.InvariantCulture, $"Se reintenta en {segundos:0.#} s (fallo {fallo} de {intentosMaximos} intentos).");

    private static int EsperaAntes(double segundos) => (int)Math.Round(segundos * 1000);

    private static string Salida(DateTimeOffset comienzo, IReadOnlyList<Linea> lineas)
    {
        var salida = new StringBuilder();
        foreach (var linea in lineas)
        {
            var hora = (comienzo + TimeSpan.FromMilliseconds(linea.Milisegundos)).UtcDateTime.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            salida.Append(hora).Append("Z ").Append(linea.Texto).Append('\n');
        }

        return salida.ToString();
    }

    /// <summary>Un UUID versión 7 (la hora adelante, como los de las ejecuciones de verdad) que sale igual en cada instalación.</summary>
    private static Guid IdDeEjemplo(DateTimeOffset momento, Random azar)
    {
        var bytes = new byte[16];
        azar.NextBytes(bytes);
        var milisegundos = momento.ToUnixTimeMilliseconds();
        for (var i = 0; i < 6; i++)
        {
            bytes[i] = (byte)(milisegundos >> (8 * (5 - i)));
        }

        bytes[6] = (byte)(0x70 | (bytes[6] & 0x0F));
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
        return new Guid(bytes, bigEndian: true);
    }
}
