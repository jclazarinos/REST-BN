using System.Reflection;
using System.Text.RegularExpressions;

using RestSistem.Domain.Seguridad;

namespace RestSistem.UnitTests.Dominio;

/// <summary>El catálogo es la fuente de verdad de los permisos: estos tests evitan errores al ampliarlo.</summary>
public sealed partial class PermisosCatalogoTests
{
    [Fact]
    public void Codigos_son_unicos()
    {
        var duplicados = Permisos.Catalogo.GroupBy(p => p.Codigo).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(duplicados);
    }

    [Fact]
    public void Codigos_tienen_formato_modulo_punto_accion()
    {
        var invalidos = Permisos.Catalogo.Where(p => !FormatoCodigo().IsMatch(p.Codigo)).Select(p => p.Codigo);
        Assert.Empty(invalidos);
    }

    [Fact]
    public void Toda_constante_esta_en_el_catalogo()
    {
        // Evita el error típico: crear la constante y olvidar agregarla a Catalogo (no se sembraría).
        var constantes = typeof(Permisos)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);

        var enCatalogo = Permisos.Catalogo.Select(p => p.Codigo).ToHashSet();
        Assert.All(constantes, c => Assert.Contains(c, enCatalogo));
    }

    [GeneratedRegex("^[a-z]+\\.[a-z_]+$")]
    private static partial Regex FormatoCodigo();
}