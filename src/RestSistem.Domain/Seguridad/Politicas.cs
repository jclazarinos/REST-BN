namespace RestSistem.Domain.Seguridad;

/// <summary>
/// Puertas que se abren con CUALQUIERA de varios permisos. No son permisos: no están en el catálogo ni se asignan a un
/// rol. Uso: [Authorize(Policy = Politicas.ComprobantesVer)].
/// </summary>
public static class Politicas
{
    /// <summary>Ver comprobantes (CU-49): quien los emite y también quien solo los anula, que si no, no vería qué anular.</summary>
    public const string ComprobantesVer = "politica.comprobantes_ver";

    /// <summary>Ver insumos (CU-71): quien mueve el stock y quien arma las recetas, que necesita elegirlos.</summary>
    public const string InsumosVer = "politica.insumos_ver";

    public static IReadOnlyDictionary<string, string[]> ConVariosPermisos { get; } = new Dictionary<string, string[]>
    {
        [ComprobantesVer] = [Permisos.ComprobantesEmitir, Permisos.ComprobantesAnular],
        [InsumosVer] = [Permisos.InventarioOperar, Permisos.InsumosGestionar],
    };
}
