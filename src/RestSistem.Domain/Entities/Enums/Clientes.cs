namespace RestSistem.Domain.Entities;

// Se guarda como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>Colaborador: personal de la empresa (promociones dirigidas); puede vincularse a un usuario (RN-100).</summary>
public enum TipoCliente
{
    Cliente,
    Colaborador,
}
