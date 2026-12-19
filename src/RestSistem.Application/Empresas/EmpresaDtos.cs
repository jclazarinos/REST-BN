using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Empresas;

/// <summary>CU-63: la empresa emisora (una sola, RN-128).</summary>
public sealed record EmpresaDto(
    Guid Id,
    string Ruc,
    string RazonSocial,
    string? NombreComercial,
    string DomicilioFiscal,
    DateTime CreadoEn,
    DateTime? ActualizadoEn)
{
    public static EmpresaDto Desde(Empresa e) =>
        new(e.Id, e.Ruc, e.RazonSocial, e.NombreComercial, e.DomicilioFiscal, e.CreadoEn, e.ActualizadoEn);

    /// <summary>La misma forma que Desde, como expresión: la query proyecta en la BD.</summary>
    public static readonly Expression<Func<Empresa, EmpresaDto>> Proyeccion =
        e => new EmpresaDto(e.Id, e.Ruc, e.RazonSocial, e.NombreComercial, e.DomicilioFiscal, e.CreadoEn, e.ActualizadoEn);
}

/// <summary>
/// CU-63. Todo es de forma (400): el RUC con su dígito verificador (RN-92) y las longitudes. La primera vez crea la
/// empresa; después la actualiza (RN-128: nunca hay dos).
/// </summary>
public sealed record GuardarEmpresaRequest : IValidatableObject
{
    [Required, StringLength(Empresa.RucLength, MinimumLength = Empresa.RucLength)]
    public required string Ruc { get; init; }

    [Required, StringLength(Empresa.RazonSocialMaxLength, MinimumLength = 2)]
    public required string RazonSocial { get; init; }

    [StringLength(Empresa.NombreComercialMaxLength)]
    public string? NombreComercial { get; init; }

    [Required, StringLength(Empresa.DomicilioFiscalMaxLength, MinimumLength = 5)]
    public required string DomicilioFiscal { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!FormatoDocumento.RucValido(Ruc?.Trim()))
        {
            yield return new ValidationResult("El RUC no es válido: 11 dígitos con su dígito verificador.", [nameof(Ruc)]);
        }
    }
}
