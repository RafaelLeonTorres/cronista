using Cronista.Core.Manejadores;
using Microsoft.Extensions.Configuration;

namespace Cronista.Trabajador.Servicios;

/// <summary>De dónde sale el azar del jitter; las pruebas lo fijan.</summary>
public interface IFuenteDeAzar
{
    /// <summary>Un número de [0, 1).</summary>
    double Siguiente();
}

public sealed class FuenteDeAzar : IFuenteDeAzar
{
    public double Siguiente() => Random.Shared.NextDouble();
}

/// <summary>Los valores de <c>{{secreto:NOMBRE}}</c> salen de la sección <c>Secretos</c> de la configuración del trabajador (en Docker, variables <c>Secretos__NOMBRE</c>).</summary>
public sealed class SecretosDeConfiguracion(IConfiguration configuracion) : IProveedorDeSecretos
{
    public string? Obtener(string nombre) => configuracion[$"Secretos:{nombre}"];
}

/// <summary>
/// Lo que el trabajador sabe de sí mismo: su nombre, cuántas ejecuciones lleva y cuándo fue la última vez que cada
/// servicio completó un ciclo (para el <c>/salud</c> que consulta Docker).
/// </summary>
public sealed class EstadoDelTrabajador
{
    private int _enCurso;
    private long _ultimoCicloDelPlanificador;
    private long _ultimoCicloDelEjecutor;
    private long _ultimoLatido;

    public EstadoDelTrabajador(TimeProvider reloj, int capacidad)
    {
        IniciadoEn = reloj.GetUtcNow();
        Capacidad = capacidad;
        Host = Environment.MachineName.ToLowerInvariant();
        Id = $"{(Host.Length > 80 ? Host[..80] : Host)}-{Guid.NewGuid().ToString("N")[..6]}";
        var ahora = IniciadoEn.UtcTicks;
        _ultimoCicloDelPlanificador = _ultimoCicloDelEjecutor = _ultimoLatido = ahora;
    }

    /// <summary>El nombre con el que este trabajador reclama ejecuciones y late: el host y seis caracteres al azar (en Docker, dos réplicas no se repiten).</summary>
    public string Id { get; }

    public string Host { get; }

    public DateTimeOffset IniciadoEn { get; }

    public int Capacidad { get; }

    public int EnCurso => Volatile.Read(ref _enCurso);

    public void AjustarEnCurso(int cantidad) => Volatile.Write(ref _enCurso, cantidad);

    public void RegistrarCicloDelPlanificador(DateTimeOffset ahora) => Interlocked.Exchange(ref _ultimoCicloDelPlanificador, ahora.UtcTicks);

    public void RegistrarCicloDelEjecutor(DateTimeOffset ahora) => Interlocked.Exchange(ref _ultimoCicloDelEjecutor, ahora.UtcTicks);

    public void RegistrarLatido(DateTimeOffset ahora) => Interlocked.Exchange(ref _ultimoLatido, ahora.UtcTicks);

    /// <summary>Vivo si ninguno de sus servicios lleva más de <paramref name="tolerancia"/> sin completar un ciclo.</summary>
    public bool EstaVivo(DateTimeOffset ahora, TimeSpan tolerancia)
    {
        long[] ultimos =
        [
            Interlocked.Read(ref _ultimoCicloDelPlanificador),
            Interlocked.Read(ref _ultimoCicloDelEjecutor),
            Interlocked.Read(ref _ultimoLatido),
        ];
        return ultimos.All(ticks => ahora - new DateTimeOffset(ticks, TimeSpan.Zero) <= tolerancia);
    }
}
