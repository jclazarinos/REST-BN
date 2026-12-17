using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// El documento OpenAPI es el contrato del frontend (RF-05: orval genera de él los tipos y los hooks).
/// Si miente, TypeScript miente. Se verifica el documento que realmente sirve la API en /openapi/v1.json.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed partial class OpenApiTests(ApiFactory api)
{
    private async Task<JsonElement> DocumentoAsync()
    {
        var resp = await api.CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task Los_enums_se_documentan_como_texto_con_sus_valores()
    {
        var esquemas = (await DocumentoAsync()).GetProperty("components").GetProperty("schemas");
        var enumsDelDominio = typeof(Local).Assembly.GetTypes().Where(t => t.IsEnum && t.IsPublic).ToList();

        var documentados = enumsDelDominio.Where(e => esquemas.TryGetProperty(e.Name, out _)).ToList();
        Assert.True(documentados.Count >= 16, $"Se esperaban al menos 16 enums documentados; hay {documentados.Count}.");

        foreach (var tipoEnum in documentados)
        {
            var esquema = esquemas.GetProperty(tipoEnum.Name);
            Assert.True(Tipos(esquema).SequenceEqual(["string"]), $"{tipoEnum.Name}: type debe ser string, es {esquema}");
            var valores = esquema.GetProperty("enum").EnumerateArray().Select(v => v.GetString()).ToArray();
            Assert.Equal(Enum.GetNames(tipoEnum), valores);
        }

        // Un enum nullable sigue admitiendo null en su uso (oneOf: [null, $ref]): el null sale del componente compartido,
        // no de los usos que lo aceptan.
        foreach (var (dto, propiedad) in new[] { ("CambiarEstadoPlatoRequest", "estado"), ("ClienteDto", "tipoDoc") })
        {
            var uso = esquemas.GetProperty(dto).GetProperty("properties").GetProperty(propiedad);
            Assert.Contains(uso.GetProperty("oneOf").EnumerateArray(), o => o.TryGetProperty("type", out var t) && t.GetString() == "null");
        }
    }

    [Fact]
    public async Task Los_numeros_no_se_documentan_como_texto()
    {
        var malos = new List<string>();
        Recorrer(await DocumentoAsync(), "$", (ruta, nodo) =>
        {
            var tipos = Tipos(nodo);
            if (tipos.Contains("string") && (tipos.Contains("integer") || tipos.Contains("number")))
            {
                malos.Add(ruta);
            }
        });

        Assert.True(malos.Count == 0, $"Números documentados como texto ({malos.Count}): {string.Join(", ", malos.Take(5))}");
    }

    [Fact]
    public async Task Los_parametros_de_ruta_coinciden_con_su_segmento()
    {
        var errores = new List<string>();
        foreach (var ruta in (await DocumentoAsync()).GetProperty("paths").EnumerateObject())
        {
            var segmentos = Segmento().Matches(ruta.Name).Select(m => m.Groups[1].Value).Order().ToList();
            foreach (var operacion in ruta.Value.EnumerateObject().Where(o => o.Value.ValueKind == JsonValueKind.Object))
            {
                var parametros = operacion.Value.TryGetProperty("parameters", out var ps)
                    ? ps.EnumerateArray().Where(p => p.GetProperty("in").GetString() == "path")
                        .Select(p => p.GetProperty("name").GetString()!).Order().ToList()
                    : [];
                if (!segmentos.SequenceEqual(parametros, StringComparer.Ordinal))
                {
                    errores.Add($"{operacion.Name.ToUpperInvariant()} {ruta.Name}: [{string.Join(", ", parametros)}]");
                }
            }
        }

        Assert.True(errores.Count == 0, "Parámetros de ruta que no coinciden con su segmento: " + string.Join("; ", errores));
    }

    [Fact]
    public async Task Un_numero_enviado_como_texto_responde_400()
    {
        var admin = await api.CrearClienteAutenticadoAsync(
            await api.CrearPersonalAsync("Administrador de local", await api.CrearLocalAsync()), ApiFactory.PasswordPersonal);

        var cuerpo = new StringContent("""{ "numero": "7", "capacidad": 4 }""", Encoding.UTF8, "application/json");
        var resp = await admin.PostAsync("/api/mesas", cuerpo);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- Ayudas ----------

    /// <summary>
    /// Los valores de "type" de un nodo del esquema (sin "null"): un texto o, en OpenAPI 3.1, un arreglo de textos.
    /// Un "type" que es un objeto no es la palabra clave sino una propiedad de un DTO llamada así: se ignora.
    /// </summary>
    private static List<string> Tipos(JsonElement nodo)
    {
        if (nodo.ValueKind != JsonValueKind.Object || !nodo.TryGetProperty("type", out var tipo))
        {
            return [];
        }

        return tipo.ValueKind switch
        {
            JsonValueKind.String => [tipo.GetString()!],
            JsonValueKind.Array when tipo.EnumerateArray().All(t => t.ValueKind == JsonValueKind.String) =>
                tipo.EnumerateArray().Select(t => t.GetString()!).Where(t => t != "null").Order().ToList(),
            _ => [],
        };
    }

    private static void Recorrer(JsonElement nodo, string ruta, Action<string, JsonElement> visitar)
    {
        switch (nodo.ValueKind)
        {
            case JsonValueKind.Object:
                visitar(ruta, nodo);
                foreach (var p in nodo.EnumerateObject())
                {
                    Recorrer(p.Value, $"{ruta}.{p.Name}", visitar);
                }

                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in nodo.EnumerateArray())
                {
                    Recorrer(item, $"{ruta}[{i++}]", visitar);
                }

                break;
        }
    }

    [GeneratedRegex(@"\{([^}:?=*]+)")]
    private static partial Regex Segmento();
}
