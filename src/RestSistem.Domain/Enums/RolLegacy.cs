namespace RestSistem.Domain.Enums;

/// <summary>
/// TEMPORAL (patrón expand/contract). Es el rol global de antes, guardado en usuarios.rol.
/// Convive con las tablas roles/usuario_locales mientras se migra la autenticación,
/// y se elimina en el bloque 3 de la épica "Locales y permisos". No usar en código nuevo.
/// </summary>
public enum RolLegacy
{
    Admin,
    Mesero,
    Cocinero,
    Cajero,
}