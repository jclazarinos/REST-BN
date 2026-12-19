using RestSistem.Api.Infraestructura;
using RestSistem.Application;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Infrastructure;
using RestSistem.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ---------- Servicios ----------
builder.Services.AddApplication();
builder.Services.AddInfrastructure();

// Quién hace la petición, para las reglas de alcance de los servicios (lee el JWT).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IUsuarioActual, UsuarioActual>();

// La misma configuración JSON para los controllers y para la que lee el generador de OpenAPI (ver OpcionesJson).
builder.Services
    .AddControllers()
    .AddJsonOptions(o => OpcionesJson.Configurar(o.JsonSerializerOptions));
builder.Services.ConfigureHttpJsonOptions(o => OpcionesJson.Configurar(o.SerializerOptions));

builder.Services.AddProblemDetails();
builder.Services.AddLimiteLogin(); // RN-122
builder.Services.AddExceptionHandler<ManejadorExcepciones>();

builder.Services.AddOpenApi(o =>
{
    o.AddDocumentTransformer<OpenApiBearer>();
    o.AddOperationTransformer<OpenApiParametrosDeRuta>();
    o.AddSchemaTransformer<OpenApiEnumsComoTexto>();
});

// CORS para el frontend (REST-FRONTEND). Orígenes en Cors:Origenes.
const string PoliticaFrontend = "frontend";
builder.Services.AddCors(o => o.AddPolicy(PoliticaFrontend, p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origenes").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

// ---------- Pipeline ----------
app.UseExceptionHandler();
app.UseStatusCodePages();

// El documento (contrato del frontend) también en Testing, para que los tests de integración lo verifiquen.
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi(); // /openapi/v1.json
}

if (app.Environment.IsDevelopment())
{
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "RestSistem API v1");
        o.RoutePrefix = "swagger";
    });
}

app.UseCors(PoliticaFrontend);
app.UseRateLimiter(); // solo actúa en los endpoints con [EnableRateLimiting] (el login)
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

await app.Services.InicializarBaseDeDatosAsync();

app.Run();

/// <summary>Visible para WebApplicationFactory en los tests de integración.</summary>
public partial class Program;
