using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Clientes;

/// <summary>Un cliente anonimizado (RN-101) se sigue viendo: sin datos personales y con Anonimizado = true.</summary>
public sealed record ClienteDto(
    Guid Id,
    TipoCliente Tipo,
    TipoDocumentoCliente? TipoDoc,
    string? NumDoc,
    string Nombres,
    string? Telefono,
    string? Email,
    DateOnly? FechaNacimiento,
    bool AceptaPromociones,
    DateTime? ConsentimientoEn,
    Guid? UsuarioId,
    bool Anonimizado,
    DateTime CreadoEn)
{
    public static ClienteDto Desde(Cliente c) => new(c.Id, c.Tipo, c.TipoDoc, c.NumDoc, c.Nombres, c.Telefono, c.Email,
        c.FechaNacimiento, c.AceptaPromociones, c.ConsentimientoEn, c.UsuarioId, c.EstaAnonimizado, c.CreadoEn);
}

/// <summary>
/// POST y PUT (el PUT reemplaza la ficha completa). Forma (400): el documento con el formato de su tipo (RN-54) y el
/// nombre, que solo puede faltar con DNI o RUC porque entonces se autocompleta (RN-102). Las reglas de negocio
/// (consentimiento, colaborador) son 422 y las decide la entidad.
/// </summary>
public sealed record GuardarClienteRequest : IValidatableObject
{
    public TipoCliente Tipo { get; init; } = TipoCliente.Cliente;

    /// <summary>Null o Ninguno: sin documento.</summary>
    public TipoDocumentoCliente? TipoDoc { get; init; }

    [StringLength(Cliente.NumDocMaxLength)]
    public string? NumDoc { get; init; }

    /// <summary>Con DNI o RUC puede omitirse: se completa con la consulta (RN-102).</summary>
    [StringLength(Cliente.NombresMaxLength)]
    public string? Nombres { get; init; }

    [StringLength(Cliente.TelefonoMaxLength)]
    public string? Telefono { get; init; }

    [EmailAddress, StringLength(Cliente.EmailMaxLength)]
    public string? Email { get; init; }

    /// <summary>Solo con AceptaPromociones (RN-99).</summary>
    public DateOnly? FechaNacimiento { get; init; }

    /// <summary>RN-99: consentimiento explícito; por defecto, no.</summary>
    public bool AceptaPromociones { get; init; }

    /// <summary>Solo para un Colaborador (RN-100).</summary>
    public Guid? UsuarioId { get; init; }

    internal bool TieneDocumento => TipoDoc is not (null or TipoDocumentoCliente.Ninguno);

    internal string? NumeroLimpio => string.IsNullOrWhiteSpace(NumDoc) ? null : NumDoc.Trim().ToUpperInvariant();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var numero = NumeroLimpio;
        if (!TieneDocumento && numero is not null)
        {
            yield return new ValidationResult("Indica el tipo de documento del número.", [nameof(TipoDoc)]);
        }
        else if (TieneDocumento && !FormatoDocumento.Valido(TipoDoc!.Value, numero))
        {
            yield return new ValidationResult($"El número no es un {TipoDoc} válido.", [nameof(NumDoc)]);
        }

        if (string.IsNullOrWhiteSpace(Nombres) && TipoDoc is not (TipoDocumentoCliente.DNI or TipoDocumentoCliente.RUC))
        {
            yield return new ValidationResult("Indica el nombre del cliente.", [nameof(Nombres)]);
        }

        if (FechaNacimiento is { } fecha && fecha > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            yield return new ValidationResult("La fecha de nacimiento no puede ser futura.", [nameof(FechaNacimiento)]);
        }
    }
}

public sealed record ListarClientesQuery : PaginacionQuery
{
    /// <summary>Parte del nombre, el documento o el teléfono.</summary>
    [StringLength(100)]
    public string? Buscar { get; init; }

    public TipoCliente? Tipo { get; init; }

    /// <summary>Los anonimizados no aparecen salvo que se pidan.</summary>
    public bool IncluirAnonimizados { get; init; }
}
