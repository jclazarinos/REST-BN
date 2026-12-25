using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-54 (documento), RN-99 (consentimiento), RN-100 (colaborador) y RN-101 (anonimizar), sin BD.</summary>
public sealed class ClienteTests
{
    private static readonly DateTime Ahora = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    private static FichaCliente Ficha(
        TipoCliente tipo = TipoCliente.Cliente,
        TipoDocumentoCliente? tipoDoc = TipoDocumentoCliente.DNI,
        string? numDoc = "12345678",
        string nombres = "Ana Pérez",
        string? telefono = "987654321",
        string? email = null,
        DateOnly? fechaNacimiento = null,
        bool aceptaPromociones = false,
        Guid? usuarioId = null) =>
        new(tipo, tipoDoc, numDoc, nombres, telefono, email, fechaNacimiento, aceptaPromociones, usuarioId);

    // ---------- Registro y documento (RN-54) ----------

    [Fact]
    public void Registrar_limpia_los_datos()
    {
        var cliente = Cliente.Registrar(Ficha(nombres: "  Ana Pérez ", email: " Ana@Correo.PE ", telefono: "  "), Ahora);

        Assert.Equal("Ana Pérez", cliente.Nombres);
        Assert.Equal("ana@correo.pe", cliente.Email);
        Assert.Null(cliente.Telefono);
        Assert.False(cliente.AceptaPromociones);
        Assert.Null(cliente.ConsentimientoEn);
    }

    [Fact]
    public void Sin_documento_es_valido()
    {
        var cliente = Cliente.Registrar(Ficha(tipoDoc: null, numDoc: null), Ahora);

        Assert.Null(cliente.TipoDoc);
        Assert.Null(cliente.NumDoc);
    }

    [Fact]
    public void Ninguno_sin_numero_equivale_a_sin_documento()
    {
        var cliente = Cliente.Registrar(Ficha(tipoDoc: TipoDocumentoCliente.Ninguno, numDoc: " "), Ahora);

        Assert.Null(cliente.TipoDoc);
    }

    [Theory]
    [InlineData(TipoDocumentoCliente.DNI, "1234567")]
    [InlineData(TipoDocumentoCliente.RUC, "20123456789")] // verificador incorrecto
    [InlineData(TipoDocumentoCliente.CE, "ABC-123")]
    [InlineData(TipoDocumentoCliente.DNI, null)]
    public void Documento_mal_formado_falla(TipoDocumentoCliente tipo, string? numero)
    {
        Assert.Throws<ReglaDominioException>(() => Cliente.Registrar(Ficha(tipoDoc: tipo, numDoc: numero), Ahora));
    }

    [Fact]
    public void Numero_sin_tipo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Cliente.Registrar(Ficha(tipoDoc: null, numDoc: "12345678"), Ahora));
    }

    [Fact]
    public void Ce_se_guarda_en_mayusculas()
    {
        var cliente = Cliente.Registrar(Ficha(tipoDoc: TipoDocumentoCliente.CE, numDoc: "abc123456"), Ahora);

        Assert.Equal("ABC123456", cliente.NumDoc);
    }

    [Fact]
    public void Nombre_en_blanco_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Cliente.Registrar(Ficha(nombres: "  "), Ahora));
    }

    // ---------- Teléfono (RN-143) ----------

    [Theory]
    [InlineData("987 654 321", "987654321")]
    [InlineData(" (01) 444-5555 ", "014445555")]
    [InlineData("+51 987654321", "+51987654321")]
    [InlineData(" - ", null)]
    [InlineData(null, null)]
    public void Telefono_se_guarda_sin_separadores(string? escrito, string? guardado)
    {
        Assert.Equal(guardado, Cliente.Registrar(Ficha(telefono: escrito), Ahora).Telefono);
    }

    [Fact]
    public void Telefono_de_solo_separadores_no_sirve_de_contacto()
    {
        Assert.Throws<ReglaDominioException>(() => Cliente.Registrar(Ficha(telefono: "--", aceptaPromociones: true), Ahora));
    }

    // ---------- Consentimiento (RN-99) ----------

    [Fact]
    public void Aceptar_promociones_registra_cuando()
    {
        var cliente = Cliente.Registrar(Ficha(aceptaPromociones: true, fechaNacimiento: new DateOnly(1990, 5, 1)), Ahora);

        Assert.True(cliente.AceptaPromociones);
        Assert.Equal(Ahora, cliente.ConsentimientoEn);
        Assert.Equal(new DateOnly(1990, 5, 1), cliente.FechaNacimiento);
    }

    [Fact]
    public void Consentimiento_exige_contacto()
    {
        var ex = Assert.Throws<ReglaDominioException>(() =>
            Cliente.Registrar(Ficha(telefono: null, email: null, aceptaPromociones: true), Ahora));
        Assert.Contains("email o un teléfono", ex.Message);
    }

    [Fact]
    public void Fecha_de_nacimiento_sin_consentimiento_falla()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Cliente.Registrar(Ficha(fechaNacimiento: new DateOnly(1990, 5, 1)), Ahora));
    }

    [Fact]
    public void Retirar_borra_la_fecha_de_nacimiento()
    {
        var cliente = Cliente.Registrar(Ficha(aceptaPromociones: true, fechaNacimiento: new DateOnly(1990, 5, 1)), Ahora);

        cliente.Actualizar(Ficha(aceptaPromociones: false), Ahora.AddDays(1));

        Assert.False(cliente.AceptaPromociones);
        Assert.Null(cliente.ConsentimientoEn);
        Assert.Null(cliente.FechaNacimiento);
    }

    [Fact]
    public void Editar_con_consentimiento_conserva_la_fecha_del_primer_consentimiento()
    {
        var cliente = Cliente.Registrar(Ficha(aceptaPromociones: true), Ahora);

        cliente.Actualizar(Ficha(nombres: "Ana María Pérez", aceptaPromociones: true), Ahora.AddDays(3));

        Assert.Equal(Ahora, cliente.ConsentimientoEn);
    }

    [Fact]
    public void Ficha_rechazada_no_deja_la_entidad_a_medio_cambiar()
    {
        var cliente = Cliente.Registrar(Ficha(), Ahora);

        Assert.Throws<ReglaDominioException>(() =>
            cliente.Actualizar(Ficha(nombres: "Otro nombre", telefono: null, aceptaPromociones: true), Ahora));

        Assert.Equal("Ana Pérez", cliente.Nombres);
        Assert.Equal("987654321", cliente.Telefono);
    }

    // ---------- Colaborador (RN-100) ----------

    [Fact]
    public void Colaborador_se_vincula_a_un_usuario()
    {
        var usuarioId = Guid.NewGuid();
        var cliente = Cliente.Registrar(Ficha(tipo: TipoCliente.Colaborador, usuarioId: usuarioId), Ahora);

        Assert.Equal(usuarioId, cliente.UsuarioId);
    }

    [Fact]
    public void Cliente_con_usuario_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Cliente.Registrar(Ficha(usuarioId: Guid.NewGuid()), Ahora));
    }

    // ---------- Anonimizar (RN-101) ----------

    [Fact]
    public void Anonimizar_borra_los_datos_personales()
    {
        var cliente = Cliente.Registrar(Ficha(tipo: TipoCliente.Colaborador, email: "ana@correo.pe",
            aceptaPromociones: true, fechaNacimiento: new DateOnly(1990, 5, 1), usuarioId: Guid.NewGuid()), Ahora);

        cliente.Anonimizar(Ahora.AddDays(10));

        Assert.Equal(Cliente.NombreAnonimizado, cliente.Nombres);
        Assert.Null(cliente.TipoDoc);
        Assert.Null(cliente.NumDoc);
        Assert.Null(cliente.Telefono);
        Assert.Null(cliente.Email);
        Assert.Null(cliente.FechaNacimiento);
        Assert.Null(cliente.UsuarioId);
        Assert.False(cliente.AceptaPromociones);
        Assert.Null(cliente.ConsentimientoEn);
        Assert.Equal(Ahora.AddDays(10), cliente.AnonimizadoEn);
        Assert.True(cliente.EstaAnonimizado);
    }

    [Fact]
    public void Anonimizado_no_se_edita_ni_se_anonimiza_otra_vez()
    {
        var cliente = Cliente.Registrar(Ficha(), Ahora);
        cliente.Anonimizar(Ahora);

        Assert.Throws<ReglaDominioException>(() => cliente.Actualizar(Ficha(), Ahora));
        Assert.Throws<ReglaDominioException>(() => cliente.Anonimizar(Ahora));
    }
}
