using System.Text.RegularExpressions;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// Documenta cada parámetro de ruta con el nombre de su segmento. Cuando un Request (record de Application) se enlaza
/// con [FromRoute], ApiExplorer toma el nombre de la PROPIEDAD (<c>Tipo</c>) y no el del segmento (<c>{tipo}</c>).
/// ASP.NET los enlaza igual (sin distinguir mayúsculas), pero OpenAPI sí distingue: el documento quedaba inválido y
/// los generadores de clientes (orval) lo rechazaban. Los records no pueden llevar [FromRoute(Name = …)] porque
/// Application no conoce HTTP; por eso se corrige aquí, para cualquier endpoint.
/// </summary>
internal sealed partial class OpenApiParametrosDeRuta : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken ct)
    {
        var segmentos = Segmento().Matches(context.Description.RelativePath ?? "").Select(m => m.Groups[1].Value).ToList();
        if (segmentos.Count == 0 || operation.Parameters is null)
        {
            return Task.CompletedTask;
        }

        foreach (var parametro in operation.Parameters.OfType<OpenApiParameter>().Where(p => p.In == ParameterLocation.Path))
        {
            var segmento = segmentos.FirstOrDefault(s => string.Equals(s, parametro.Name, StringComparison.OrdinalIgnoreCase));
            if (segmento is not null)
            {
                parametro.Name = segmento;
            }
        }

        return Task.CompletedTask;
    }

    [GeneratedRegex(@"\{([^}:?=*]+)")]
    private static partial Regex Segmento();
}
