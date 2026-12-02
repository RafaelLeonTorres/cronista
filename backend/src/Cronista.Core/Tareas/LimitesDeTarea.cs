namespace Cronista.Core.Tareas;

/// <summary>Los topes de lo que se acepta al definir una tarea.</summary>
public static class LimitesDeTarea
{
    public const int IntervaloMinimoSegundos = 10;

    public const int NombreMinimo = 3;

    public const int NombreMaximo = 100;

    public const int DescripcionMaxima = 500;

    /// <summary>Lo que puede pesar el JSON de los parámetros.</summary>
    public const int ParametrosMaximosBytes = 8 * 1024;

    public const int TiempoLimiteMinimoSegundos = 1;

    public const int TiempoLimiteMaximoSegundos = 3_600;

    public const int TiempoLimitePorOmisionSegundos = 60;
}
