using System.Text.Json;
using System.Text.Json.Serialization;

namespace RestSistem.IntegrationTests.Infraestructura;

/// <summary>Mismas opciones JSON que la API (camelCase + enums como texto).</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Sufijo único para evitar choques entre tests que comparten BD.</summary>
    public static string Unico(string prefijo) => $"{prefijo} {Guid.NewGuid().ToString("N")[..8]}";
}
