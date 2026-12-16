using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Documentos;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-92 (formato y verificador), RN-51 (vigencia), RN-52 (alertas) y RN-53 (datos mínimos), sin BD.</summary>
public sealed class DocumentoConsultadoTests
{
    private static readonly DateTime Ahora = new(2026, 12, 15, 22, 0, 0, DateTimeKind.Utc);
    private static readonly VigenciaCache Vigencia = new(DiasDni: 365, DiasRuc: 7);

    private static DocumentoConsultado Ruc(string estado = "ACTIVO", string condicion = "HABIDO", DateTime? cuando = null) =>
        DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, "20131312955",
            new DatosDocumento("SUPERINTENDENCIA NACIONAL DE ADUANAS Y DE ADMINISTRACION TRIBUTARIA", "AV. GARCILASO DE LA VEGA 1472", estado, condicion),
            cuando ?? Ahora);

    // ---------- Formato (RN-92) ----------

    [Theory]
    [InlineData("20131312955")] // RUC de SUNAT
    [InlineData("10467925844")]
    [InlineData("20600000005")]
    [InlineData("17123456785")]
    [InlineData("20123456786")]
    public void Ruc_con_verificador_correcto_pasa(string ruc)
    {
        Assert.True(FormatoDocumento.RucValido(ruc));
    }

    [Theory]
    [InlineData("20131312954")] // verificador cambiado
    [InlineData("20123456789")]
    [InlineData("30131312955")] // prefijo inexistente
    [InlineData("2013131295")]  // 10 dígitos
    [InlineData("2013131295A")]
    [InlineData(null)]
    public void Ruc_con_verificador_incorrecto_o_mal_formado_falla(string? ruc)
    {
        Assert.False(FormatoDocumento.RucValido(ruc));
    }

    [Theory]
    [InlineData("45678912", true)]
    [InlineData("4567891", false)]
    [InlineData("456789123", false)]
    [InlineData("4567891A", false)]
    public void Dni_son_8_digitos(string dni, bool valido)
    {
        Assert.Equal(valido, FormatoDocumento.DniValido(dni));
    }

    [Fact]
    public void Registrar_documento_invalido_o_de_otro_tipo_falla()
    {
        var datos = new DatosDocumento("X", null, null, null);
        Assert.Throws<ReglaDominioException>(() => DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, "20123456789", datos, Ahora));
        Assert.Throws<ReglaDominioException>(() => DocumentoConsultado.Registrar(TipoDocumentoCliente.CE, "ABC123", datos, Ahora));
        Assert.Throws<ReglaDominioException>(() =>
            DocumentoConsultado.Registrar(TipoDocumentoCliente.DNI, "45678912", datos with { Nombre = " " }, Ahora));
    }

    // ---------- Datos mínimos (RN-53) ----------

    [Fact]
    public void Dni_no_guarda_direccion_ni_estado()
    {
        var dni = DocumentoConsultado.Registrar(TipoDocumentoCliente.DNI, "45678912",
            new DatosDocumento("  ANA PEREZ  ", "Jr. Privado 123", "ACTIVO", "HABIDO"), Ahora);

        Assert.Equal("ANA PEREZ", dni.Nombre);
        Assert.Null(dni.Direccion);
        Assert.Null(dni.Estado);
        Assert.Null(dni.Condicion);
    }

    [Fact]
    public void Ruc_guarda_direccion_y_normaliza_estado()
    {
        var ruc = DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, "20600000005",
            new DatosDocumento("EMPRESA SAC", "AV. LIMA 1", "activo", "habido"), Ahora);

        Assert.Equal("AV. LIMA 1", ruc.Direccion);
        Assert.Equal("ACTIVO", ruc.Estado);
        Assert.Equal("HABIDO", ruc.Condicion);
    }

    // ---------- Vigencia (RN-51) ----------

    [Fact]
    public void Dni_de_un_anio_sigue_vigente_y_de_mas_no()
    {
        var dni = DocumentoConsultado.Registrar(TipoDocumentoCliente.DNI, "45678912", new DatosDocumento("ANA", null, null, null), Ahora);
        Assert.True(dni.EstaVigente(Ahora.AddDays(365), Vigencia));
        Assert.False(dni.EstaVigente(Ahora.AddDays(366), Vigencia));
    }

    [Fact]
    public void Ruc_de_8_dias_esta_vencido()
    {
        var ruc = Ruc();
        Assert.True(ruc.EstaVigente(Ahora.AddDays(7), Vigencia));
        Assert.False(ruc.EstaVigente(Ahora.AddDays(8), Vigencia));
    }

    // ---------- Alertas (RN-52) ----------

    [Fact]
    public void Ruc_activo_y_habido_sin_alertas()
    {
        Assert.Empty(Ruc().Alertas());
    }

    [Fact]
    public void Ruc_no_habido_o_de_baja_tiene_alertas()
    {
        var alertas = Ruc(estado: "BAJA DE OFICIO", condicion: "NO HABIDO").Alertas();
        Assert.Equal(2, alertas.Count);
        Assert.Contains(alertas, a => a.Contains("crédito fiscal"));
    }

    // ---------- ConsultaDocumentosFalsa ----------

    [Fact]
    public async Task Consulta_falsa_encuentra_todo_menos_el_dni_inexistente()
    {
        var consulta = new ConsultaDocumentosFalsa();

        var ruc = await consulta.ConsultarAsync(TipoDocumentoCliente.RUC, "20131312955", CancellationToken.None);
        var dni = await consulta.ConsultarAsync(TipoDocumentoCliente.DNI, "45678912", CancellationToken.None);
        var inexistente = await consulta.ConsultarAsync(TipoDocumentoCliente.DNI, ConsultaDocumentosFalsa.DniInexistente, CancellationToken.None);

        Assert.Equal(ResultadoConsultaTipo.Encontrado, ruc.Tipo);
        Assert.Equal("HABIDO", ruc.Datos!.Condicion);
        Assert.Null(dni.Datos!.Direccion);
        Assert.Equal(ResultadoConsultaTipo.NoExiste, inexistente.Tipo);
    }
}
