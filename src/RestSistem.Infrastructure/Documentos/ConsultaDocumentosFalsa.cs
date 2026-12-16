using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Documentos;

/// <summary>Configuración de la consulta DNI/RUC (sección "ConsultaDocumentos"). El proveedor real y su token llegan cuando se elija.</summary>
public sealed class ConsultaDocumentosOptions
{
    public const string Seccion = "ConsultaDocumentos";
    public const string ProveedorFalso = "Falso";

    /// <summary>Falso (por defecto: no sale a internet). Otro valor exige implementar ese proveedor.</summary>
    public string Proveedor { get; set; } = ProveedorFalso;

    /// <summary>RN-51: un nombre casi no cambia.</summary>
    public int DiasVigenciaDni { get; set; } = 365;

    /// <summary>RN-51: el estado y la condición de un RUC sí cambian.</summary>
    public int DiasVigenciaRuc { get; set; } = 7;
}

/// <summary>
/// Consulta de mentira para desarrollo: no sale a internet y es determinista. Todo DNI o RUC válido existe, salvo el
/// DNI 00000000 (para probar "no existe"); todo RUC está ACTIVO y HABIDO. Igual que un proveedor real, devuelve solo lo
/// necesario (RN-53): para un DNI, el nombre.
/// </summary>
internal sealed class ConsultaDocumentosFalsa : IConsultaDocumentos
{
    public const string DniInexistente = "00000000";

    public Task<ResultadoConsulta> ConsultarAsync(TipoDocumentoCliente tipo, string numero, CancellationToken ct) =>
        Task.FromResult(tipo switch
        {
            TipoDocumentoCliente.DNI when numero == DniInexistente => ResultadoConsulta.NoExiste(),
            TipoDocumentoCliente.DNI => ResultadoConsulta.Encontrado(new DatosDocumento($"PERSONA DE PRUEBA {numero}", null, null, null)),
            TipoDocumentoCliente.RUC => ResultadoConsulta.Encontrado(new DatosDocumento(
                $"EMPRESA DE PRUEBA {numero} S.A.C.", "AV. DE PRUEBA 123, LIMA", DocumentoConsultado.Activo, DocumentoConsultado.Habido)),
            _ => ResultadoConsulta.NoExiste(),
        });
}
