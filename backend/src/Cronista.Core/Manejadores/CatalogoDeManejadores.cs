namespace Cronista.Core.Manejadores;

/// <summary>Los tipos de tarea que conoce el sistema, por su clave.</summary>
public sealed class CatalogoDeManejadores
{
    private readonly Dictionary<string, IManejadorDeTarea> _porTipo;

    public CatalogoDeManejadores(IEnumerable<IManejadorDeTarea> manejadores)
    {
        _porTipo = new Dictionary<string, IManejadorDeTarea>(StringComparer.Ordinal);
        foreach (var manejador in manejadores)
        {
            if (!_porTipo.TryAdd(manejador.Tipo, manejador))
            {
                throw new InvalidOperationException($"Hay dos manejadores para el tipo '{manejador.Tipo}'.");
            }
        }
    }

    public IReadOnlyList<IManejadorDeTarea> Todos => [.. _porTipo.Values.OrderBy(manejador => manejador.Tipo, StringComparer.Ordinal)];

    public IManejadorDeTarea? Buscar(string? tipo) => tipo is not null && _porTipo.TryGetValue(tipo, out var manejador) ? manejador : null;

    public IReadOnlyList<string> Claves => [.. _porTipo.Keys.OrderBy(clave => clave, StringComparer.Ordinal)];
}
