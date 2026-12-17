using System.Text.Json;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// Deja el esquema de cada enum como <c>{"type": "string", "enum": [valores]}</c>. Corrige dos cosas del generador:
/// <list type="bullet">
/// <item>Con JsonStringEnumConverter publica los valores pero omite <c>"type"</c> (válido, pero implícito: cada
/// generador de clientes lo interpreta a su manera).</item>
/// <item>Si el primer uso que encuentra de un enum es <c>Nullable&lt;T&gt;</c>, registra ESA variante como componente
/// compartido, con <c>null</c> entre los valores: así los usos no nullables (p. ej. <c>ComprobanteDto.clienteTipoDoc</c>)
/// quedaban declarando que admiten null.</item>
/// </list>
/// Quitar el null del componente es seguro: cada uso nullable ya se documenta como <c>oneOf: [null, $ref]</c>
/// (lo verifica OpenApiTests).
/// </summary>
internal sealed class OpenApiEnumsComoTexto : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken ct)
    {
        var tipo = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (!tipo.IsEnum || schema.Enum is not { Count: > 0 })
        {
            return Task.CompletedTask;
        }

        schema.Enum = schema.Enum.Where(v => v is not null && v.GetValueKind() != JsonValueKind.Null).ToList();
        schema.Type = JsonSchemaType.String;
        return Task.CompletedTask;
    }
}
