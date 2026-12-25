using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-150 (productos, mesas, locales y promociones se guardan con su versión) y RN-151 (el precio por local se guarda contra
/// lo que mostraba la pantalla). Cada caso son dos personas con la misma ficha abierta: la segunda no pisa a la primera.
/// Se trabaja con el JSON tal cual, como lo ve una pantalla: lo que se envía es lo que se recibió.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class FichasConVersionTests(ApiFactory api)
{
    public static TheoryData<string> Fichas => ["productos", "mesas", "locales", "promociones"];

    /// <summary>Una ficha abierta: su ruta, el campo que se edita y el cuerpo del PUT con la versión que mostraba.</summary>
    private sealed record Ficha(HttpClient Cliente, string Ruta, string Campo, JsonObject Cuerpo)
    {
        public Task<HttpResponseMessage> GuardarAsync(JsonNode valor, JsonNode? version)
        {
            var cuerpo = Cuerpo.DeepClone().AsObject();
            cuerpo[Campo] = valor;
            cuerpo["version"] = version?.DeepClone();
            return Cliente.PutAsJsonAsync(Ruta, cuerpo);
        }

        public Task<JsonObject> LeerAsync() => FichasConVersionTests.LeerAsync(Cliente, Ruta);
    }

    private static async Task<JsonObject> LeerAsync(HttpClient cliente, string ruta) =>
        (await cliente.GetFromJsonAsync<JsonObject>(ruta))!;

    private static async Task<JsonObject> CrearAsync(HttpClient cliente, string ruta, object cuerpo)
    {
        var resp = await cliente.PostAsJsonAsync(ruta, cuerpo);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private static async Task<JsonObject> CrearProductoAsync(HttpClient duenio)
    {
        var categoria = await CrearAsync(duenio, "/api/categorias", new { nombre = Json.Unico("Fondos") });
        return await CrearAsync(duenio, "/api/productos",
            new { categoriaId = (Guid)categoria["id"]!, nombre = Json.Unico("Lomo"), precioBase = 30m });
    }

    private static object Promo(string nombre, params Guid[] locales) =>
        new { nombre, tipoDescuento = "Porcentaje", valor = 10m, vigenteDesde = "2026-12-01", locales };

    /// <summary>Crea la ficha y devuelve cómo editarla, con todos sus campos (el PUT los reemplaza todos).</summary>
    private async Task<Ficha> AbrirAsync(string ficha)
    {
        var duenio = await api.CrearClienteAutenticadoAsync();
        switch (ficha)
        {
            case "productos":
                var producto = await CrearProductoAsync(duenio);
                return new Ficha(duenio, $"/api/productos/{producto["id"]}", "precioBase", producto);
            case "mesas":
                var localId = await api.CrearLocalAsync();
                var admin = await api.CrearClienteAutenticadoAsync(
                    await api.CrearPersonalAsync("Administrador de local", localId), ApiFactory.PasswordPersonal);
                var mesa = await CrearAsync(admin, "/api/mesas", new { numero = 1, capacidad = 4 });
                return new Ficha(admin, $"/api/mesas/{mesa["id"]}", "capacidad", mesa);
            case "locales":
                var local = await LeerAsync(duenio, $"/api/locales/{await api.CrearLocalAsync()}");
                return new Ficha(duenio, $"/api/locales/{local["id"]}", "telefono", local);
            default:
                var sede = await api.CrearLocalAsync();
                var promo = await CrearAsync(duenio, "/api/promociones", Promo(Json.Unico("Promo"), sede));
                promo["locales"] = new JsonArray(sede);
                return new Ficha(duenio, $"/api/promociones/{promo["id"]}", "valor", promo);
        }
    }

    /// <summary>Un valor válido para ese campo (el teléfono es texto; los demás, números).</summary>
    private static JsonNode Valor(Ficha ficha, int n) => ficha.Campo == "telefono" ? $"98765432{n}" : n;

    private static string Texto(JsonNode? valor) => valor!.ToString().Replace(".00", "");

    // ---------- RN-150 ----------

    [Theory]
    [MemberData(nameof(Fichas))]
    public async Task Editar_con_version_vieja_409_y_no_pisa_el_cambio(string nombre)
    {
        var ficha = await AbrirAsync(nombre);
        var abierta = ficha.Cuerpo["version"];

        Assert.Equal(HttpStatusCode.OK, (await ficha.GuardarAsync(Valor(ficha, 5), abierta)).StatusCode);
        var segunda = await ficha.GuardarAsync(Valor(ficha, 8), abierta);

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Contains("Otra persona modificó est", await segunda.Content.ReadAsStringAsync());
        Assert.Equal(Texto(Valor(ficha, 5)), Texto((await ficha.LeerAsync())[ficha.Campo]));
    }

    [Theory]
    [MemberData(nameof(Fichas))]
    public async Task Lo_que_devuelve_guardar_sirve_para_volver_a_guardar(string nombre)
    {
        var ficha = await AbrirAsync(nombre);

        var primera = await ficha.GuardarAsync(Valor(ficha, 5), ficha.Cuerpo["version"]);
        var guardada = (await primera.Content.ReadFromJsonAsync<JsonObject>())!;

        Assert.Equal((uint)(await ficha.LeerAsync())["version"]!, (uint)guardada["version"]!);
        Assert.Equal(HttpStatusCode.OK, (await ficha.GuardarAsync(Valor(ficha, 8), guardada["version"])).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Fichas))]
    public async Task Editar_sin_version_400(string nombre)
    {
        var ficha = await AbrirAsync(nombre);

        Assert.Equal(HttpStatusCode.BadRequest, (await ficha.GuardarAsync(Valor(ficha, 5), version: null)).StatusCode);
    }

    [Fact]
    public async Task La_lista_de_mesas_trae_la_version_con_que_se_edita()
    {
        // La pantalla de mesas edita desde la lista, sin pedir cada mesa.
        var ficha = await AbrirAsync("mesas");

        var enLista = (await ficha.Cliente.GetFromJsonAsync<JsonArray>("/api/mesas?incluirInactivas=true"))!.Single()!;

        Assert.Equal(HttpStatusCode.OK, (await ficha.GuardarAsync(6, enLista["version"])).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ficha.GuardarAsync(7, enLista["version"])).StatusCode);
    }

    [Theory]
    [InlineData(1, 2)] // agrega una
    [InlineData(2, 1)] // quita una
    public async Task Cambiar_solo_las_sedes_cambia_la_version(int antes, int despues)
    {
        // Las sedes están en promocion_locales: sin tocar la fila de la promoción, su xmin seguiría igual.
        var ficha = await AbrirAsync("promociones");
        Guid[] sedes = [(Guid)ficha.Cuerpo["locales"]![0]!, await api.CrearLocalAsync()];
        Task<HttpResponseMessage> ElegirAsync(int cuantas, JsonNode? version)
        {
            var cambio = ficha.Cuerpo.DeepClone().AsObject();
            cambio["locales"] = new JsonArray([.. sedes.Take(cuantas).Select(s => JsonValue.Create(s))]);
            cambio["version"] = version?.DeepClone();
            return ficha.Cliente.PutAsJsonAsync(ficha.Ruta, cambio);
        }

        (await ElegirAsync(antes, ficha.Cuerpo["version"])).EnsureSuccessStatusCode();
        var abierta = (await ficha.LeerAsync())["version"];
        Assert.Equal(HttpStatusCode.OK, (await ElegirAsync(despues, abierta)).StatusCode);
        var segunda = await ficha.GuardarAsync(25, abierta);

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Equal(sedes.Take(despues).Order(), (await ficha.LeerAsync())["sedes"]!.AsArray().Select(s => (Guid)s!["localId"]!).Order());
    }

    // ---------- RN-151: el precio por local ----------

    private sealed record Oferta(HttpClient Duenio, Guid ProductoId, Guid LocalId)
    {
        public string Ruta => $"/api/productos/{ProductoId}/locales/{LocalId}";

        /// <summary>null = la pantalla no lo mostraba publicado.</summary>
        public static object? Visto(decimal precio, bool visible = true) => new { precio, visible };

        public Task<HttpResponseMessage> GuardarAsync(decimal precio, object? anterior, bool visible = true) =>
            Duenio.PutAsJsonAsync(Ruta, new { precio, visible, anterior });

        /// <summary>El precio y la visibilidad guardados; null si no está publicado.</summary>
        public async Task<(decimal, bool)?> LeerAsync()
        {
            var sede = (await FichasConVersionTests.LeerAsync(Duenio, $"/api/productos/{ProductoId}"))["sedes"]!.AsArray().SingleOrDefault();
            return sede is null ? null : ((decimal)sede["precio"]!, (bool)sede["visible"]!);
        }
    }

    /// <summary>Un producto publicado a S/ 30 en un local nuevo, salvo que se pida sin publicar.</summary>
    private async Task<Oferta> OfertaAsync(bool publicado = true)
    {
        var duenio = await api.CrearClienteAutenticadoAsync();
        var oferta = new Oferta(duenio, (Guid)(await CrearProductoAsync(duenio))["id"]!, await api.CrearLocalAsync());
        if (publicado)
        {
            Assert.Equal(HttpStatusCode.OK, (await oferta.GuardarAsync(30m, anterior: null)).StatusCode);
        }

        return oferta;
    }

    [Fact]
    public async Task Cambiar_el_precio_con_un_precio_viejo_409_y_no_lo_pisa()
    {
        var oferta = await OfertaAsync();
        Assert.Equal(HttpStatusCode.OK, (await oferta.GuardarAsync(35m, Oferta.Visto(30m))).StatusCode);

        var segunda = await oferta.GuardarAsync(28m, Oferta.Visto(30m));

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Contains("Otra persona cambió", await segunda.Content.ReadAsStringAsync());
        Assert.Equal((35m, true), await oferta.LeerAsync());
    }

    [Fact]
    public async Task Cambiar_el_precio_de_lo_que_otro_oculto_409()
    {
        // La pantalla lo mostraba visible: guardar solo el precio lo volvería a mostrar sin que nadie lo decidiera.
        var oferta = await OfertaAsync();
        Assert.Equal(HttpStatusCode.OK, (await oferta.GuardarAsync(30m, Oferta.Visto(30m), visible: false)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await oferta.GuardarAsync(35m, Oferta.Visto(30m))).StatusCode);
        Assert.Equal((30m, false), await oferta.LeerAsync());
    }

    [Fact]
    public async Task Publicar_lo_que_otro_ya_publico_409()
    {
        var oferta = await OfertaAsync();

        Assert.Equal(HttpStatusCode.Conflict, (await oferta.GuardarAsync(28m, anterior: null)).StatusCode);
        Assert.Equal((30m, true), await oferta.LeerAsync());
    }

    [Fact]
    public async Task Cambiar_lo_que_otro_retiro_409_y_no_lo_vuelve_a_publicar()
    {
        var oferta = await OfertaAsync();
        (await oferta.Duenio.DeleteAsync(oferta.Ruta)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await oferta.GuardarAsync(28m, Oferta.Visto(30m))).StatusCode);
        Assert.Null(await oferta.LeerAsync());
    }

    [Fact]
    public async Task Marcar_agotado_no_choca_con_el_cambio_de_precio()
    {
        // La cocina escribe en la misma fila (agotado_el): por eso la oferta no usa xmin.
        var oferta = await OfertaAsync();
        var hoy = new DateOnly(2026, 12, 24);
        await api.ConDbAsync(async db =>
        {
            (await db.ProductoLocales.SingleAsync(pl => pl.ProductoId == oferta.ProductoId && pl.LocalId == oferta.LocalId)).MarcarAgotado(hoy);
            return await db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.OK, (await oferta.GuardarAsync(35m, Oferta.Visto(30m))).StatusCode);
        var agotadoEl = await api.ConDbAsync(db => db.ProductoLocales
            .Where(pl => pl.ProductoId == oferta.ProductoId && pl.LocalId == oferta.LocalId).Select(pl => pl.AgotadoEl).SingleAsync());
        Assert.Equal(hoy, agotadoEl);
    }

    [Theory]
    [InlineData("""{ "precio": 28, "visible": true }""")]                                       // no dice qué mostraba
    [InlineData("""{ "precio": 28, "visible": true, "anterior": {} }""")]                       // ni precio ni visibilidad
    [InlineData("""{ "precio": 28, "visible": true, "anterior": { "precio": 30 } }""")]         // falta la visibilidad
    [InlineData("""{ "precio": 28, "visible": true, "anterior": { "visible": true } }""")]      // falta el precio
    public async Task Publicar_sin_decir_lo_que_se_veia_400(string cuerpo)
    {
        var oferta = await OfertaAsync();

        var resp = await oferta.Duenio.PutAsJsonAsync(oferta.Ruta, JsonSerializer.Deserialize<JsonElement>(cuerpo));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal((30m, true), await oferta.LeerAsync());
    }

    // ---------- Dos guardados en el mismo instante: los ataja la BD ----------

    /// <summary>Dos contextos leen la misma fila y guardan uno detrás del otro: el segundo debe fallar con 409.</summary>
    private async Task<string> ChoqueAsync(Func<Infrastructure.Persistence.AppDbContext, int, Task> cambiar) =>
        await api.ConDbAsync(primero => api.ConDbAsync(async segundo =>
        {
            await cambiar(primero, 1);
            await cambiar(segundo, 2);
            await primero.SaveChangesAsync();
            return (await Assert.ThrowsAsync<ConflictoException>(() => segundo.SaveChangesAsync())).Message;
        }));

    [Fact]
    public async Task Dos_guardados_simultaneos_de_la_misma_ficha_409()
    {
        async Task<Guid> IdAsync(string ficha) => (Guid)(await AbrirAsync(ficha)).Cuerpo["id"]!;
        var (productoId, mesaId, localId, promoId) =
            (await IdAsync("productos"), await IdAsync("mesas"), await IdAsync("locales"), await IdAsync("promociones"));
        var oferta = await OfertaAsync();
        var (sedeUno, sedeDos) = (await api.CrearLocalAsync(), await api.CrearLocalAsync());

        Assert.Contains("este producto", await ChoqueAsync(async (db, n) =>
            (await db.Productos.SingleAsync(p => p.Id == productoId)).PrecioBase = n));
        Assert.Contains("esta mesa", await ChoqueAsync(async (db, n) =>
            (await db.Mesas.SingleAsync(m => m.Id == mesaId)).Capacidad = n));
        Assert.Contains("este local", await ChoqueAsync(async (db, n) =>
            (await db.Locales.SingleAsync(l => l.Id == localId)).Telefono = $"{n}"));
        Assert.Contains("esta promoción", await ChoqueAsync(async (db, n) =>
        {
            var promo = await db.Promociones.Include(p => p.Locales).SingleAsync(p => p.Id == promoId);
            promo.Actualizar(new(promo.Nombre, null, promo.TipoDescuento, promo.Valor, promo.VigenteDesde, null, promo.DirigidaA, true),
                [n == 1 ? sedeUno : sedeDos]);
        }));
        Assert.Contains("el precio de este producto", await ChoqueAsync(async (db, n) =>
            (await db.ProductoLocales.SingleAsync(pl => pl.ProductoId == oferta.ProductoId && pl.LocalId == oferta.LocalId)).Precio = n));

        // Uno lo oculta mientras el otro cambia el precio: tampoco se mezclan.
        Assert.Contains("el precio de este producto", await ChoqueAsync(async (db, n) =>
        {
            var fila = await db.ProductoLocales.SingleAsync(pl => pl.ProductoId == oferta.ProductoId && pl.LocalId == oferta.LocalId);
            (fila.Visible, fila.Precio) = n == 1 ? (false, fila.Precio) : (fila.Visible, 20m);
        }));
    }
}