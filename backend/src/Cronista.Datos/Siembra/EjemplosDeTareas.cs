using System.Text.Json;
using Cronista.Core.Programaciones;
using Cronista.Core.Reintentos;
using Cronista.Core.Tareas;

namespace Cronista.Datos.Siembra;

/// <summary>
/// Las tareas de ejemplo: corren de verdad desde el primer arranque, y entre todas muestran lo que hace el servicio: lo que sale
/// bien, lo que sale bien después de reintentar (con la espera que crece y con <c>Retry-After</c>), lo que falla para siempre, lo
/// que se pasa del tiempo límite y el mantenimiento del propio historial.
/// </summary>
public static class EjemplosDeTareas
{
    public const string NombreDelLatido = "Latido del servicio";
    public const string NombreDelServicioInestable = "Servicio inestable";
    public const string NombreDelServicioConLimite = "Servicio con límite de uso";
    public const string NombreDelCobroRechazado = "Cobro rechazado";
    public const string NombreDeFallaYSeRecupera = "Falla y se recupera";
    public const string NombreDeLaSincronizacionLenta = "Sincronización lenta";
    public const string NombreDelReporteNocturno = "Reporte nocturno de ventas";
    public const string NombreDeLaPurga = "Limpieza del historial";

    /// <param name="urlDeLaPractica">La dirección del servicio de práctica, sin la barra final.</param>
    public static IReadOnlyList<(DefinicionDeTarea Definicion, bool EsDelSistema)> Crear(string urlDeLaPractica)
    {
        var practica = urlDeLaPractica.TrimEnd('/');
        return
        [
            (Http(
                NombreDelLatido,
                "Cada minuto pregunta si el servicio de práctica responde. Siempre sale bien.",
                practica + "/ok",
                new ProgramacionIntervalo(60),
                new PoliticaDeReintentos(3, EstrategiaDeEspera.Fija, 5, 2, 30, TipoDeJitter.Ninguno)), false),

            (Http(
                NombreDelServicioInestable,
                "El servicio falla las dos primeras veces de cada ejecución y a la tercera responde: se ve la espera que crece y el éxito después de reintentar.",
                practica + "/inestable?clave={{ejecucion}}&fallos=2",
                new ProgramacionCron("*/2 * * * *"),
                new PoliticaDeReintentos(5, EstrategiaDeEspera.Exponencial, 5, 2, 60, TipoDeJitter.Completo)), false),

            (Http(
                NombreDelServicioConLimite,
                "El servicio contesta 429 con Retry-After la primera vez: el reintento espera lo que pidió el servidor, no lo que diría la política.",
                practica + "/limitado?clave={{ejecucion}}",
                new ProgramacionCron("*/6 * * * *"),
                new PoliticaDeReintentos(3, EstrategiaDeEspera.Exponencial, 5, 2, 60, TipoDeJitter.Ninguno)), false),

            (Http(
                NombreDelCobroRechazado,
                "El servicio contesta 422: un error que se repetiría igual. La ejecución queda fallida en el primer intento, sin gastar los demás.",
                practica + "/permanente",
                new ProgramacionCron("*/7 * * * *"),
                new PoliticaDeReintentos(4, EstrategiaDeEspera.Exponencial, 5, 2, 60, TipoDeJitter.Completo)), false),

            (Personalizada(
                NombreDeFallaYSeRecupera,
                "Falla controlada: los dos primeros intentos fallan y el tercero sale bien. La espera entre intentos crece en pasos iguales.",
                "falla",
                JsonSerializer.SerializeToElement(new { fallosAntesDeExito = 2, tipo = "transitorio", duracionMs = 400 }),
                new ProgramacionCron("*/5 * * * *"),
                new PoliticaDeReintentos(4, EstrategiaDeEspera.Lineal, 10, 2, 60, TipoDeJitter.Ninguno),
                tiempoLimiteSegundos: 60), false),

            (Personalizada(
                NombreDeLaSincronizacionLenta,
                "Tarda 45 segundos con un tiempo límite de 20: cada intento se corta, y después de tres la ejecución queda fallida.",
                "espera",
                JsonSerializer.SerializeToElement(new { segundos = 45 }),
                new ProgramacionCron("*/10 * * * *"),
                new PoliticaDeReintentos(3, EstrategiaDeEspera.Exponencial, 10, 2, 60, TipoDeJitter.Ninguno),
                tiempoLimiteSegundos: 20), false),

            (Personalizada(
                NombreDelReporteNocturno,
                "Corre todos los días a las 2:00, hora de la Ciudad de México. Tarda unos segundos.",
                "espera",
                JsonSerializer.SerializeToElement(new { segundos = 8 }),
                new ProgramacionCron("0 2 * * *", "America/Mexico_City"),
                new PoliticaDeReintentos(3, EstrategiaDeEspera.Exponencial, 30, 2, 600, TipoDeJitter.Completo),
                tiempoLimiteSegundos: 120), false),

            (Personalizada(
                NombreDeLaPurga,
                "Borra el historial con más de 30 días y los trabajadores que ya no laten. Es una tarea del sistema: se puede pausar, pero no borrar.",
                "purga",
                JsonSerializer.SerializeToElement(new { conservarDias = 30 }),
                new ProgramacionCron("0 3 * * *", "America/Mexico_City"),
                new PoliticaDeReintentos(3, EstrategiaDeEspera.Fija, 60, 2, 300, TipoDeJitter.Ninguno),
                tiempoLimiteSegundos: 600), true),
        ];
    }

    private static DefinicionDeTarea Http(string nombre, string descripcion, string url, Programacion programacion, PoliticaDeReintentos reintentos) =>
        Personalizada(nombre, descripcion, "http", JsonSerializer.SerializeToElement(new { metodo = "GET", url }), programacion, reintentos, 30);

    private static DefinicionDeTarea Personalizada(
        string nombre, string descripcion, string tipo, JsonElement parametros, Programacion programacion, PoliticaDeReintentos reintentos, int tiempoLimiteSegundos) =>
        new(nombre, descripcion, tipo, parametros, programacion, reintentos, TiempoLimiteSegundos: tiempoLimiteSegundos);
}
