namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Quién hace la petición actual. Los servicios lo usan para aplicar reglas de alcance
/// ("solo tu local") sin saber nada de HTTP ni de JWT: lo implementa la capa Api leyendo el token.
/// </summary>
public interface IUsuarioActual
{
    Guid Id { get; }

    bool EsSuperAdmin { get; }

    /// <summary>Local de la sesión; null si no eligió uno (o si es super admin sin local).</summary>
    Guid? LocalId { get; }

    /// <summary>True si es super admin o si su token trae ese permiso.</summary>
    bool TienePermiso(string permiso);
}