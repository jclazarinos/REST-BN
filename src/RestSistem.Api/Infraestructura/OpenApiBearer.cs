using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RestSistem.Api.Infraestructura;

/// <summary>Agrega el esquema Bearer al documento OpenAPI: habilita el botón "Authorize" en Swagger UI.</summary>
internal sealed class OpenApiBearer : IOpenApiDocumentTransformer
{
    private const string Esquema = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[Esquema] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Pega aquí el accessToken obtenido en POST /api/auth/login",
        };

        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(Esquema, document)] = [],
        });

        return Task.CompletedTask;
    }
}
