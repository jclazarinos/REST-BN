using System.Text.Json;
using System.Text.Json.Serialization;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// Una sola configuración JSON para los controllers (MVC) y para <c>ConfigureHttpJsonOptions</c>, que es la que lee
/// el generador de OpenAPI. Si divergen, el documento miente: los enums salían como <c>integer</c> sin valores
/// aunque la API los envía como texto.
/// </summary>
internal static class OpcionesJson
{
    public static void Configurar(JsonSerializerOptions opciones)
    {
        // Enums como texto ("PorCobrar"), igual que en la BD.
        opciones.Converters.Add(new JsonStringEnumConverter());

        // Los números son números: JsonSerializerDefaults.Web acepta "12.5" como texto y el documento los publicaba como
        // number | string. Un número enviado como texto responde 400.
        opciones.NumberHandling = JsonNumberHandling.Strict;
    }
}
