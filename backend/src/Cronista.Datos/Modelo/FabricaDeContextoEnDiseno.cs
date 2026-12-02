using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cronista.Datos.Modelo;

/// <summary>Para que <c>dotnet ef migrations add</c> arme el contexto sin arrancar la API. No se conecta a la base.</summary>
internal sealed class FabricaDeContextoEnDiseno : IDesignTimeDbContextFactory<CronistaDbContext>
{
    public CronistaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CronistaDbContext>()
            .UseNpgsql("Host=localhost;Port=5437;Database=cronista;Username=cronista;Password=cronista-dev")
            .Options);
}
