using System.Net;
using Cronista.Core.Manejadores;
using Cronista.Core.Red;
using Cronista.Datos;
using Cronista.Trabajador.Configuracion;
using Cronista.Trabajador.Servicios;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

var cadenaDeConexion = builder.Configuration.GetConnectionString("Cronista")
    ?? throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:Cronista.");
builder.Services.AddDatosDeCronista(cadenaDeConexion);

builder.Services.AddSingleton<IValidateOptions<OpcionesDelTrabajador>, ValidadorDeOpciones>();
builder.Services.AddOptions<OpcionesDelTrabajador>()
    .Bind(builder.Configuration.GetSection(OpcionesDelTrabajador.Seccion))
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFuenteDeAzar, FuenteDeAzar>();
builder.Services.AddSingleton<IProveedorDeSecretos, SecretosDeConfiguracion>();
builder.Services.AddSingleton(proveedor => new EstadoDelTrabajador(
    proveedor.GetRequiredService<TimeProvider>(),
    proveedor.GetRequiredService<IOptions<OpcionesDelTrabajador>>().Value.Concurrencia));

// Los tipos de tarea. El de http conecta a través de la guardia contra SSRF: solo a los hosts permitidos o a direcciones públicas.
var hostsPermitidos = builder.Configuration.GetSection("Http:HostsPermitidos").Get<string[]>() ?? [];
var guardia = new GuardiaDeRed(hostsPermitidos);
builder.Services.AddSingleton<IManejadorDeTarea>(_ => new ManejadorHttp(CrearClienteHttp(guardia)));
builder.Services.AddSingleton<IManejadorDeTarea, ManejadorEspera>();
builder.Services.AddSingleton<IManejadorDeTarea, ManejadorFalla>();
builder.Services.AddSingleton<CatalogoDeManejadores>();

builder.Services.AddSingleton<EjecutorDeIntentos>();
builder.Services.AddSingleton<Ejecutor>();

// Al apagarse, el ejecutor cancela lo que corre y espera a que vuelva a la cola: el host le da ese tiempo y diez segundos más.
var apagado = builder.Configuration.GetValue($"{OpcionesDelTrabajador.Seccion}:ApagadoSegundos", new OpcionesDelTrabajador().ApagadoSegundos);
builder.Services.Configure<HostOptions>(opciones => opciones.ShutdownTimeout = TimeSpan.FromSeconds(apagado + 10));

// Arrancan en este orden y se detienen al revés: el latido se detiene el último (después de que el ejecutor devuelva lo que
// corría), y la espera del esquema va primero porque nada puede reclamar ni planificar sin tablas.
builder.Services.AddHostedService<EsperaDelEsquema>();
builder.Services.AddHostedService<LatidoDelTrabajador>();
builder.Services.AddHostedService<Recuperador>();
builder.Services.AddHostedService<Planificador>();
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<Ejecutor>());

var app = builder.Build();

// Lo consulta el healthcheck de Docker: 200 si el planificador, el ejecutor y el latido completan sus ciclos.
app.MapGet("/salud", (EstadoDelTrabajador estado, TimeProvider reloj, IOptions<OpcionesDelTrabajador> opciones) =>
{
    var tolerancia = TimeSpan.FromSeconds(Math.Max(30, 4 * Math.Max(opciones.Value.LatidoDelTrabajadorSegundos, opciones.Value.SondeoMilisegundos / 1000)));
    var cuerpo = new { trabajador = estado.Id, enCurso = estado.EnCurso, capacidad = estado.Capacidad };
    return estado.EstaVivo(reloj.GetUtcNow(), tolerancia)
        ? Results.Json(new { estado = "ok", cuerpo.trabajador, cuerpo.enCurso, cuerpo.capacidad })
        : Results.Json(new { estado = "detenido", cuerpo.trabajador, cuerpo.enCurso, cuerpo.capacidad }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();

static HttpClient CrearClienteHttp(GuardiaDeRed guardia) =>
    new(new SocketsHttpHandler
    {
        ConnectCallback = guardia.ConectarAsync,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        // El tiempo límite lo pone cada tarea, con su cancelación.
        Timeout = Timeout.InfiniteTimeSpan,
    };

// Para que las pruebas de integración arranquen el trabajador con WebApplicationFactory<Program>.
public partial class Program;
