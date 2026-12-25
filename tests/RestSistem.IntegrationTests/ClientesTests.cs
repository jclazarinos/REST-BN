using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Clientes;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-39 Gestionar clientes · CU-52 Anonimizar · RN-54 (documento único), RN-99 (consentimiento), RN-100 (colaborador),
/// RN-101 (no se borra) y RN-102 (nombre desde el DNI/RUC). La cartera es global: cada test usa nombres y números propios.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ClientesTests(ApiFactory api)
{
    private const string Ruta = "/api/clientes";

    private Task<HttpClient> CajeroAsync() => api.CrearClientePersonalAsync("Cajero");

    private static string NuevoTelefono() => $"9{Random.Shared.Next(10_000_000, 99_999_999)}";

    private static object Cliente(
        string? nombres = null,
        string? tipoDoc = "DNI",
        string? numDoc = null,
        string? telefono = null,
        string? email = null,
        string? fechaNacimiento = null,
        bool aceptaPromociones = false,
        string tipo = "Cliente",
        Guid? usuarioId = null,
        uint? version = null) => new
        {
            tipo,
            tipoDoc,
            numDoc = tipoDoc is null ? numDoc : numDoc ?? ConsultaDocumentosDePrueba.NuevoDni(),
            nombres = nombres ?? Json.Unico("Cliente"),
            telefono = telefono ?? NuevoTelefono(),
            email,
            fechaNacimiento,
            aceptaPromociones,
            usuarioId,
            version,
        };

    private static async Task<ClienteDto> LeerAsync(HttpResponseMessage resp, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.Equal(esperado, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!;
    }

    private static async Task<ClienteDto> RegistrarAsync(HttpClient cliente, object body) =>
        await LeerAsync(await cliente.PostAsJsonAsync(Ruta, body, Json.Opciones), HttpStatusCode.Created);

    private Task<Guid> UsuarioIdAsync(string email) =>
        api.ConDbAsync(db => db.Usuarios.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    // ---------- CU-39: registrar, ver, buscar y editar ----------

    [Fact]
    public async Task Registrar_cliente_201()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();

        var resp = await cajero.PostAsJsonAsync(Ruta,
            Cliente(nombres: "  Ana Pérez ", numDoc: dni, email: " Ana@Correo.PE ", aceptaPromociones: true, fechaNacimiento: "1990-05-01"),
            Json.Opciones);
        var creado = await LeerAsync(resp, HttpStatusCode.Created);

        Assert.Equal($"{Ruta}/{creado.Id}", resp.Headers.Location!.AbsolutePath);
        Assert.Equal("Ana Pérez", creado.Nombres);
        Assert.Equal(TipoDocumentoCliente.DNI, creado.TipoDoc);
        Assert.Equal(dni, creado.NumDoc);
        Assert.Equal("ana@correo.pe", creado.Email);
        Assert.True(creado.AceptaPromociones);
        Assert.NotNull(creado.ConsentimientoEn);
        Assert.Equal(new DateOnly(1990, 5, 1), creado.FechaNacimiento);
        Assert.False(creado.Anonimizado);

        // PostgreSQL guarda microsegundos y .NET ticks de 100 ns: las fechas leídas pueden diferir en menos de 1 µs.
        var leido = await LeerAsync(await cajero.GetAsync($"{Ruta}/{creado.Id}"));
        Assert.Equal(creado with { CreadoEn = leido.CreadoEn, ConsentimientoEn = leido.ConsentimientoEn }, leido);
        Assert.Equal(creado.CreadoEn, leido.CreadoEn, TimeSpan.FromMilliseconds(1));
        Assert.Equal(creado.ConsentimientoEn!.Value, leido.ConsentimientoEn!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Registrar_sin_documento_201_y_promociones_apagadas_por_defecto()
    {
        var cajero = await CajeroAsync();

        var creado = await RegistrarAsync(cajero, new { nombres = Json.Unico("Sin doc"), telefono = NuevoTelefono() });

        Assert.Equal(TipoCliente.Cliente, creado.Tipo);
        Assert.Null(creado.TipoDoc);
        Assert.Null(creado.NumDoc);
        Assert.False(creado.AceptaPromociones);
        Assert.Null(creado.ConsentimientoEn);
    }

    [Fact]
    public async Task Buscar_por_nombre_documento_o_telefono()
    {
        var cajero = await CajeroAsync();
        var marca = Json.Unico("Buscable");
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        var telefono = NuevoTelefono();
        var porNombre = await RegistrarAsync(cajero, Cliente(nombres: $"{marca} Rosa"));
        var porDocumento = await RegistrarAsync(cajero, Cliente(numDoc: dni));
        var porTelefono = await RegistrarAsync(cajero, Cliente(telefono: telefono));

        async Task<IReadOnlyList<ClienteDto>> BuscarAsync(string texto) =>
            (await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>($"{Ruta}?buscar={Uri.EscapeDataString(texto)}", Json.Opciones))!.Items;

        Assert.Equal([porNombre.Id], (await BuscarAsync(marca.ToUpperInvariant())).Select(c => c.Id));
        Assert.Equal([porDocumento.Id], (await BuscarAsync(dni)).Select(c => c.Id));
        Assert.Equal([porTelefono.Id], (await BuscarAsync(telefono)).Select(c => c.Id));
    }

    [Fact]
    public async Task Filtrar_por_tipo_y_paginar()
    {
        var cajero = await CajeroAsync();
        var marca = Json.Unico("Pagina");
        for (var i = 0; i < 3; i++)
        {
            await RegistrarAsync(cajero, Cliente(nombres: $"{marca} {i}", tipo: "Colaborador"));
        }
        await RegistrarAsync(cajero, Cliente(nombres: $"{marca} cliente"));

        var pagina = (await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>(
            $"{Ruta}?buscar={Uri.EscapeDataString(marca)}&tipo=Colaborador&tamano=2", Json.Opciones))!;

        Assert.Equal(3, pagina.Total);
        Assert.Equal(2, pagina.Items.Count);
        Assert.All(pagina.Items, c => Assert.Equal(TipoCliente.Colaborador, c.Tipo));
        Assert.Equal([$"{marca} 0", $"{marca} 1"], pagina.Items.Select(c => c.Nombres)); // ordenados por nombre
    }

    [Fact]
    public async Task Actualizar_200_reemplaza_la_ficha()
    {
        var cajero = await CajeroAsync();
        var creado = await RegistrarAsync(cajero, Cliente());
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();

        var editado = await LeerAsync(await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}",
            Cliente(nombres: "Empresa Editada S.A.C.", tipoDoc: "RUC", numDoc: ruc, telefono: null, email: "compras@empresa.pe", version: creado.Version),
            Json.Opciones));

        Assert.Equal("Empresa Editada S.A.C.", editado.Nombres);
        Assert.Equal(TipoDocumentoCliente.RUC, editado.TipoDoc);
        Assert.Equal(ruc, editado.NumDoc);
        Assert.Equal("compras@empresa.pe", editado.Email);
    }

    [Fact]
    public async Task Actualizar_conservando_su_propio_documento_200()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        var creado = await RegistrarAsync(cajero, Cliente(numDoc: dni));

        var editado = await LeerAsync(await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(nombres: "Nombre nuevo", numDoc: dni, version: creado.Version), Json.Opciones));

        Assert.Equal("Nombre nuevo", editado.Nombres);
    }

    [Fact]
    public async Task Cliente_registrado_en_una_sede_se_ve_en_otra()
    {
        var cajeroPrincipal = await CajeroAsync();
        var otroLocal = await api.CrearLocalAsync();
        var cajeroOtro = await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync("Cajero", otroLocal), ApiFactory.PasswordPersonal);
        var creado = await RegistrarAsync(cajeroPrincipal, Cliente());

        var visto = await LeerAsync(await cajeroOtro.GetAsync($"{Ruta}/{creado.Id}"));
        Assert.Equal(creado.Nombres, visto.Nombres);

        // Y el documento sigue siendo único entre sedes.
        var resp = await cajeroOtro.PostAsJsonAsync(Ruta, Cliente(numDoc: creado.NumDoc), Json.Opciones);
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Buscar_telefono_con_o_sin_separadores()
    {
        var cajero = await CajeroAsync();
        var t = NuevoTelefono();
        var conEspacios = $"{t[..3]} {t[3..6]} {t[6..]}";
        var creado = await RegistrarAsync(cajero, Cliente(telefono: conEspacios));
        Assert.Equal(t, creado.Telefono);

        // Uno anterior a RN-143, guardado con separadores.
        var otro = NuevoTelefono();
        var viejo = await RegistrarAsync(cajero, Cliente(telefono: otro));
        var otroConGuiones = $"({otro[..3]}) {otro[3..6]}-{otro[6..]}";
        await api.ConDbAsync(db => db.Clientes.Where(c => c.Id == viejo.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Telefono, otroConGuiones)));

        foreach (var (texto, id) in new[] { (t, creado.Id), (conEspacios, creado.Id), (otro, viejo.Id), (otroConGuiones, viejo.Id) })
        {
            var pagina = await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>($"{Ruta}?buscar={Uri.EscapeDataString(texto)}", Json.Opciones);
            Assert.Equal([id], pagina!.Items.Select(c => c.Id));
        }
    }

    [Fact]
    public async Task Buscar_solo_separadores_no_devuelve_a_todos_por_su_telefono()
    {
        var cajero = await CajeroAsync();
        await RegistrarAsync(cajero, Cliente(nombres: "Sin separadores"));

        var pagina = await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>($"{Ruta}?buscar=()", Json.Opciones);

        Assert.Empty(pagina!.Items);
    }

    // ---------- RN-142: la ficha se guarda con su versión ----------

    [Fact]
    public async Task Guardar_con_version_vieja_409_y_no_revive_el_consentimiento()
    {
        var ana = await CajeroAsync();
        var luis = await CajeroAsync();
        var abierta = await RegistrarAsync(ana, Cliente(aceptaPromociones: true, fechaNacimiento: "1990-05-01"));
        object Ficha(bool acepta, uint version) => Cliente(abierta.Nombres, "DNI", abierta.NumDoc, abierta.Telefono,
            aceptaPromociones: acepta, version: version);

        var retirado = await LeerAsync(await luis.PutAsJsonAsync($"{Ruta}/{abierta.Id}", Ficha(false, abierta.Version), Json.Opciones));
        var vieja = await ana.PutAsJsonAsync($"{Ruta}/{abierta.Id}", Ficha(true, abierta.Version), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, vieja.StatusCode);
        Assert.Contains("Otra persona modificó esta ficha", await vieja.Content.ReadAsStringAsync());
        var actual = await LeerAsync(await ana.GetAsync($"{Ruta}/{abierta.Id}"));
        Assert.False(actual.AceptaPromociones);
        Assert.Equal(retirado.Version, actual.Version);
        Assert.NotEqual(abierta.Version, actual.Version);
    }

    [Fact]
    public async Task Actualizar_sin_version_400()
    {
        var cajero = await CajeroAsync();
        var creado = await RegistrarAsync(cajero, Cliente());

        var resp = await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(), Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Dos_ediciones_simultaneas_una_gana_y_otra_409()
    {
        var cajero1 = await CajeroAsync();
        var cajero2 = await CajeroAsync();
        var creado = await RegistrarAsync(cajero1, Cliente());

        var respuestas = await Task.WhenAll(
            cajero1.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(version: creado.Version), Json.Opciones),
            cajero2.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(version: creado.Version), Json.Opciones));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], respuestas.Select(r => r.StatusCode).Order());
    }

    /// <summary>La carrera que la comparación del servicio no ve: el otro guarda entre la lectura y el UPDATE (xmin).</summary>
    [Fact]
    public async Task Cambio_entre_la_lectura_y_el_guardado_409()
    {
        var cajero = await CajeroAsync();
        var creado = await RegistrarAsync(cajero, Cliente());

        var ex = await Assert.ThrowsAsync<ConflictoException>(() => api.ConDbAsync(async db =>
        {
            var cliente = await db.Clientes.SingleAsync(c => c.Id == creado.Id);
            await LeerAsync(await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(version: creado.Version), Json.Opciones));
            cliente.Anonimizar(DateTime.UtcNow);
            return await db.SaveChangesAsync();
        }));

        Assert.Contains("este cliente", ex.Message);
    }

    // ---------- RN-54: documento ----------

    [Fact]
    public async Task Documento_repetido_409()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        await RegistrarAsync(cajero, Cliente(numDoc: dni));

        var resp = await cajero.PostAsJsonAsync(Ruta, Cliente(numDoc: dni), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Editar_con_el_documento_de_otro_409()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        await RegistrarAsync(cajero, Cliente(numDoc: dni));
        var otro = await RegistrarAsync(cajero, Cliente());

        var resp = await cajero.PutAsJsonAsync($"{Ruta}/{otro.Id}", Cliente(numDoc: dni, version: otro.Version), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Dos_registros_simultaneos_con_el_mismo_documento_uno_gana_y_otro_409()
    {
        var cajero1 = await CajeroAsync();
        var cajero2 = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();

        var respuestas = await Task.WhenAll(
            cajero1.PostAsJsonAsync(Ruta, Cliente(numDoc: dni), Json.Opciones),
            cajero2.PostAsJsonAsync(Ruta, Cliente(numDoc: dni), Json.Opciones));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], respuestas.Select(r => r.StatusCode).Order());
    }

    [Theory]
    [InlineData("DNI", "1234567")]
    [InlineData("RUC", "20123456789")] // verificador incorrecto
    [InlineData("CE", "ABC-123")]
    [InlineData(null, "12345678")]     // número sin tipo
    [InlineData("DNI", null)]          // tipo sin número
    public async Task Documento_mal_formado_400(string? tipoDoc, string? numDoc)
    {
        var cajero = await CajeroAsync();

        var resp = await cajero.PostAsJsonAsync(Ruta,
            new { tipoDoc, numDoc, nombres = Json.Unico("Mal doc"), telefono = NuevoTelefono() }, Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_nombre_y_sin_dni_ni_ruc_400()
    {
        var cajero = await CajeroAsync();

        var resp = await cajero.PostAsJsonAsync(Ruta, new { tipoDoc = "CE", numDoc = "X12345678", telefono = NuevoTelefono() }, Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-99: consentimiento ----------

    [Fact]
    public async Task Aceptar_promociones_sin_contacto_422()
    {
        var cajero = await CajeroAsync();

        var resp = await cajero.PostAsJsonAsync(Ruta, new { nombres = Json.Unico("Sin contacto"), aceptaPromociones = true }, Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Fecha_de_nacimiento_sin_consentimiento_422()
    {
        var cajero = await CajeroAsync();

        var resp = await cajero.PostAsJsonAsync(Ruta, Cliente(fechaNacimiento: "1990-05-01"), Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Retirar_consentimiento_borra_la_fecha_de_nacimiento()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        var creado = await RegistrarAsync(cajero, Cliente(numDoc: dni, aceptaPromociones: true, fechaNacimiento: "1990-05-01"));

        var editado = await LeerAsync(await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}",
            Cliente(nombres: creado.Nombres, numDoc: dni, telefono: creado.Telefono, version: creado.Version), Json.Opciones));

        Assert.False(editado.AceptaPromociones);
        Assert.Null(editado.ConsentimientoEn);
        Assert.Null(editado.FechaNacimiento);
    }

    // ---------- RN-100: colaborador ----------

    [Fact]
    public async Task Registrar_colaborador_vinculado_201()
    {
        var cajero = await CajeroAsync();
        var usuarioId = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero"));

        var creado = await RegistrarAsync(cajero, Cliente(tipo: "Colaborador", usuarioId: usuarioId));

        Assert.Equal(TipoCliente.Colaborador, creado.Tipo);
        Assert.Equal(usuarioId, creado.UsuarioId);
    }

    [Fact]
    public async Task La_ficha_trae_el_nombre_del_usuario_vinculado()
    {
        var cajero = await CajeroAsync();
        var email = await api.CrearPersonalAsync("Mesero");
        var usuario = await api.ConDbAsync(db => db.Usuarios.Where(u => u.Email == email).Select(u => new { u.Id, u.Nombre }).SingleAsync());

        var creado = await RegistrarAsync(cajero, Cliente(tipo: "Colaborador", usuarioId: usuario.Id));

        Assert.Equal(usuario.Nombre, creado.Usuario);
        var lista = await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>($"{Ruta}?buscar={creado.NumDoc}", Json.Opciones);
        Assert.Equal(usuario.Nombre, Assert.Single(lista!.Items).Usuario);
        Assert.Null((await RegistrarAsync(cajero, Cliente())).Usuario);
    }

    [Fact]
    public async Task Cliente_con_usuario_422()
    {
        var cajero = await CajeroAsync();
        var usuarioId = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero"));

        var resp = await cajero.PostAsJsonAsync(Ruta, Cliente(usuarioId: usuarioId), Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Usuario_ya_vinculado_409()
    {
        var cajero = await CajeroAsync();
        var usuarioId = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero"));
        await RegistrarAsync(cajero, Cliente(tipo: "Colaborador", usuarioId: usuarioId));

        var resp = await cajero.PostAsJsonAsync(Ruta, Cliente(tipo: "Colaborador", usuarioId: usuarioId), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Usuario_inexistente_404()
    {
        var cajero = await CajeroAsync();

        var resp = await cajero.PostAsJsonAsync(Ruta, Cliente(tipo: "Colaborador", usuarioId: Guid.NewGuid()), Json.Opciones);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    // ---------- RN-102: nombre desde el DNI/RUC ----------

    [Fact]
    public async Task Registrar_solo_con_ruc_autocompleta_el_nombre()
    {
        var cajero = await CajeroAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();

        var creado = await RegistrarAsync(cajero, new { tipoDoc = "RUC", numDoc = ruc, email = "pagos@empresa.pe" });

        Assert.Equal($"EMPRESA {ruc} S.A.C.", creado.Nombres);
        Assert.Equal(1, api.Documentos.LlamadasA(ruc));
    }

    [Fact]
    public async Task Con_nombre_no_se_consulta()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();

        var creado = await RegistrarAsync(cajero, Cliente(nombres: "Como lo escribió", numDoc: dni));

        Assert.Equal("Como lo escribió", creado.Nombres);
        Assert.Equal(0, api.Documentos.LlamadasA(dni));
    }

    [Fact]
    public async Task Dni_inexistente_sin_nombre_422()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.NoExiste(dni);

        var resp = await cajero.PostAsJsonAsync(Ruta, new { tipoDoc = "DNI", numDoc = dni, telefono = NuevoTelefono() }, Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Proveedor_caido_sin_nombre_422_pide_el_nombre()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.SinRespuesta(dni);

        var resp = await cajero.PostAsJsonAsync(Ruta, new { tipoDoc = "DNI", numDoc = dni, telefono = NuevoTelefono() }, Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("indica el nombre", await resp.Content.ReadAsStringAsync());
    }

    // ---------- CU-52 y RN-101: anonimizar en lugar de borrar ----------

    [Fact]
    public async Task Anonimizar_borra_los_datos_personales()
    {
        var cajero = await CajeroAsync();
        var marca = Json.Unico("Suprimir");
        var creado = await RegistrarAsync(cajero,
            Cliente(nombres: marca, email: "ana@correo.pe", aceptaPromociones: true, fechaNacimiento: "1990-05-01"));

        var anonimo = await LeerAsync(await cajero.PostAsync($"{Ruta}/{creado.Id}/anonimizar", null));

        Assert.True(anonimo.Anonimizado);
        Assert.Equal(Domain.Entities.Cliente.NombreAnonimizado, anonimo.Nombres);
        Assert.Null(anonimo.TipoDoc);
        Assert.Null(anonimo.NumDoc);
        Assert.Null(anonimo.Telefono);
        Assert.Null(anonimo.Email);
        Assert.Null(anonimo.FechaNacimiento);
        Assert.False(anonimo.AceptaPromociones);

        // Ya no aparece al buscar (ni por su nombre ni en el listado), salvo que se pidan los anonimizados.
        var lista = await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>($"{Ruta}?tamano=100", Json.Opciones);
        Assert.DoesNotContain(lista!.Items, c => c.Id == creado.Id);
        var conAnonimos = await cajero.GetFromJsonAsync<ResultadoPaginado<ClienteDto>>(
            $"{Ruta}?buscar={Uri.EscapeDataString(Domain.Entities.Cliente.NombreAnonimizado)}&incluirAnonimizados=true&tamano=100", Json.Opciones);
        Assert.Contains(conAnonimos!.Items, c => c.Id == creado.Id);
        Assert.True((await LeerAsync(await cajero.GetAsync($"{Ruta}/{creado.Id}"))).Anonimizado);
    }

    [Fact]
    public async Task Anonimizado_no_se_edita_ni_se_anonimiza_otra_vez_422()
    {
        var cajero = await CajeroAsync();
        var creado = await RegistrarAsync(cajero, Cliente());
        await LeerAsync(await cajero.PostAsync($"{Ruta}/{creado.Id}/anonimizar", null));

        var editar = await cajero.PutAsJsonAsync($"{Ruta}/{creado.Id}", Cliente(version: creado.Version), Json.Opciones);
        var otraVez = await cajero.PostAsync($"{Ruta}/{creado.Id}/anonimizar", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, editar.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otraVez.StatusCode);
    }

    [Fact]
    public async Task Anonimizado_libera_su_documento()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        var creado = await RegistrarAsync(cajero, Cliente(numDoc: dni));
        await LeerAsync(await cajero.PostAsync($"{Ruta}/{creado.Id}/anonimizar", null));

        var nuevo = await RegistrarAsync(cajero, Cliente(numDoc: dni));

        Assert.Equal(dni, nuevo.NumDoc);
    }

    [Fact]
    public async Task No_existe_DELETE_405()
    {
        var cajero = await CajeroAsync();
        var creado = await RegistrarAsync(cajero, Cliente());

        var resp = await cajero.DeleteAsync($"{Ruta}/{creado.Id}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, resp.StatusCode);
    }

    // ---------- Seguridad y 404 ----------

    [Fact]
    public async Task Sin_token_401()
    {
        var resp = await api.CreateClient().GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [InlineData("Mesero")]
    [InlineData("Cocinero")]
    public async Task Sin_permiso_no_gestiona_clientes_403(string rol)
    {
        var personal = await api.CrearClientePersonalAsync(rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await personal.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await personal.PostAsJsonAsync(Ruta, Cliente(), Json.Opciones)).StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_gestiona_clientes()
    {
        var admin = await api.CrearClientePersonalAsync("Administrador de local");

        await RegistrarAsync(admin, Cliente());
    }

    [Fact]
    public async Task Cliente_inexistente_404()
    {
        var cajero = await CajeroAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await cajero.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cajero.PutAsJsonAsync($"{Ruta}/{id}", Cliente(version: 1), Json.Opciones)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cajero.PostAsync($"{Ruta}/{id}/anonimizar", null)).StatusCode);
    }
}
