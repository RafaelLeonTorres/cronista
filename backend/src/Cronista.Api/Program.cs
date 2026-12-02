using Cronista.Api;
using Cronista.Api.Endpoints;
using Cronista.Api.Errores;
using Cronista.Api.Eventos;
using Cronista.Api.Seguridad;
using Cronista.Core.Comun;
using Cronista.Core.Manejadores;
using Cronista.Core.Tareas;
using Cronista.Datos;
using Cronista.Datos.Siembra;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    // Sin "Server: Kestrel". El tope es un respaldo: lo más grande que se envía es la definición de una tarea (8 KB de parámetros).
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 256 * 1024;
});

var cadenaDeConexion = builder.Configuration.GetConnectionString("Cronista")
    ?? throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:Cronista.");
builder.Services.AddDatosDeCronista(cadenaDeConexion);
builder.Services.AddOptions<OpcionesDeDatos>().BindConfiguration(OpcionesDeDatos.Seccion);

builder.Services.AddSingleton(TimeProvider.System);

// Los tipos de tarea que conoce el sistema. La API solo los describe y valida sus parámetros: nunca ejecuta uno, eso es del
// trabajador (que es quien tiene la guardia contra SSRF en su cliente HTTP).
builder.Services.AddSingleton<IManejadorDeTarea>(_ => new ManejadorHttp(new HttpClient()));
builder.Services.AddSingleton<IManejadorDeTarea, ManejadorEspera>();
builder.Services.AddSingleton<IManejadorDeTarea, ManejadorFalla>();
builder.Services.AddSingleton<CatalogoDeManejadores>();
builder.Services.AddSingleton<ValidadorDeTarea>();

builder.Services.AddSingleton<ServicioDePractica>();
builder.Services.AddSingleton<ConcentradorDeEventos>();
builder.Services.AddHostedService<MigradorAlIniciar>();
builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<ConcentradorDeEventos>());

// Las mismas reglas de JSON que usa la base de datos: propiedades en camelCase y enums en snake_case.
builder.Services.ConfigureHttpJsonOptions(opciones => OpcionesJson.Aplicar(opciones.SerializerOptions));

// Un JSON mal formado debe dar el mismo 400 en cualquier entorno (por omisión, en Development lanza la excepción).
builder.Services.Configure<RouteHandlerOptions>(opciones => opciones.ThrowOnBadRequest = false);
builder.Services.AddProblemasEnEspanol();
builder.Services.AddExceptionHandler<ManejadorDeErrores>();
builder.Services.AddLimiteDeSolicitudes();
builder.Services.AddOpenApi();

var app = builder.Build();

// Primero el registro, para que vea el estado final; después los errores en español y los límites, antes de leer nada.
app.UseMiddleware<RegistroDeSolicitudes>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseWhen(LimiteDeCuerpo.Aplica, rama => rama.UseMiddleware<LimiteDeCuerpo>());

// La documentación vive bajo /api para que nginx la sirva junto con el resto de la API.
// Sin la barra de herramientas, el asistente ni el botón del cliente de Scalar: llevan a sus servicios y a publicidad.
// Probar las peticiones desde la propia página sigue disponible.
app.MapOpenApi("/api/openapi/{documentName}.json");
app.MapScalarApiReference("/api/scalar", opciones => opciones
    .WithTitle("Cronista: API")
    .WithOpenApiRoutePattern("/api/openapi/{documentName}.json")
    .HideDeveloperTools()
    .DisableAgent()
    .HideClientButton());

app.MapPanel();
app.MapTareas();
app.MapEjecuciones();
app.MapEventos();
app.MapPractica();

app.Run();
