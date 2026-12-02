using Microsoft.Extensions.Options;

namespace Cronista.Trabajador.Configuracion;

/// <summary>La sección <c>Trabajador</c> de la configuración.</summary>
public sealed class OpcionesDelTrabajador
{
    public const string Seccion = "Trabajador";

    /// <summary>Cuántas ejecuciones corre este trabajador a la vez.</summary>
    public int Concurrencia { get; set; } = 4;

    /// <summary>Cada cuánto el ejecutor busca ejecuciones nuevas y el planificador, tareas vencidas.</summary>
    public int SondeoMilisegundos { get; set; } = 1_000;

    /// <summary>Cuánto dura un arrendamiento: si el dueño no lo renueva en este tiempo, otro trabajador recupera la ejecución.</summary>
    public int ArriendoSegundos { get; set; } = 30;

    /// <summary>Cada cuánto el trabajador renueva el arrendamiento de lo que está corriendo (y se entera de si pidieron cancelar).</summary>
    public int LatidoSegundos { get; set; } = 10;

    public int RecuperacionSegundos { get; set; } = 10;

    /// <summary>Cada cuánto el trabajador anota en la base de datos que sigue vivo.</summary>
    public int LatidoDelTrabajadorSegundos { get; set; } = 5;

    /// <summary>Con cuánto retraso una ocurrencia se considera perdida (el servicio estuvo apagado).</summary>
    public int ToleranciaSegundos { get; set; } = 60;

    /// <summary>Cuánto espera el trabajador, al apagarse, a que terminen de cerrarse las ejecuciones que cancela.</summary>
    public int ApagadoSegundos { get; set; } = 25;

    public int LoteDePlanificacion { get; set; } = 50;

    public int LoteDeRecuperacion { get; set; } = 50;

    public int MaximoDeActivasPorTarea { get; set; } = 10;

    /// <summary>Cuánto espera, al arrancar, a que la base de datos tenga el esquema (lo migra la API).</summary>
    public int EsperarEsquemaSegundos { get; set; } = 120;

    public TimeSpan Sondeo => TimeSpan.FromMilliseconds(SondeoMilisegundos);

    public TimeSpan Arriendo => TimeSpan.FromSeconds(ArriendoSegundos);

    public TimeSpan Latido => TimeSpan.FromSeconds(LatidoSegundos);

    public TimeSpan Tolerancia => TimeSpan.FromSeconds(ToleranciaSegundos);
}

/// <summary>Revisa la configuración al arrancar: un valor absurdo detiene el trabajador con un mensaje claro, no a las 3 de la mañana.</summary>
internal sealed class ValidadorDeOpciones : IValidateOptions<OpcionesDelTrabajador>
{
    public ValidateOptionsResult Validate(string? nombre, OpcionesDelTrabajador o)
    {
        var errores = new List<string>();
        if (o.Concurrencia is < 1 or > 64)
        {
            errores.Add("Trabajador:Concurrencia debe ir de 1 a 64.");
        }

        if (o.SondeoMilisegundos is < 50 or > 60_000)
        {
            errores.Add("Trabajador:SondeoMilisegundos debe ir de 50 a 60,000.");
        }

        if (o.LatidoSegundos < 1 || o.ArriendoSegundos < 3 * o.LatidoSegundos)
        {
            errores.Add("Trabajador:ArriendoSegundos debe ser al menos el triple de Trabajador:LatidoSegundos: así un latido perdido no cuesta la ejecución.");
        }

        if (o.RecuperacionSegundos < 1 || o.LatidoDelTrabajadorSegundos < 1 || o.ApagadoSegundos < 1)
        {
            errores.Add("Los intervalos de recuperación, de latido y de apagado deben ser de al menos 1 segundo.");
        }

        if (o.LoteDePlanificacion < 1 || o.LoteDeRecuperacion < 1 || o.MaximoDeActivasPorTarea < 1)
        {
            errores.Add("Los lotes y el máximo de ejecuciones activas por tarea deben ser de al menos 1.");
        }

        return errores.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errores);
    }
}
