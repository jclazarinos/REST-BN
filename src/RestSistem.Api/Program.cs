using System.Text.Json.Serialization;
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

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ManejadorExcepciones>();

builder.Services.AddOpenApi(o => o.AddDocumentTransformer<OpenApiBearer>());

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

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi(); // /openapi/v1.json
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "RestSistem API v1");
        o.RoutePrefix = "swagger";
    });
}

app.UseCors(PoliticaFrontend);
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

await app.Services.InicializarBaseDeDatosAsync();

app.Run();

/// <summary>Visible para WebApplicationFactory en los tests de integración.</summary>
public partial class Program;
