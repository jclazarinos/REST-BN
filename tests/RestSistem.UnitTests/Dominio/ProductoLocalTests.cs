using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-63: "agotado" vale solo el día en que se marcó.</summary>
public sealed class ProductoLocalTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 11);

    [Fact]
    public void Recien_publicado_no_esta_agotado()
    {
        Assert.False(new ProductoLocal().EstaAgotado(Hoy));
    }

    [Fact]
    public void Marcado_hoy_esta_agotado_hoy()
    {
        var oferta = new ProductoLocal();
        oferta.MarcarAgotado(Hoy);
        Assert.True(oferta.EstaAgotado(Hoy));
    }

    [Fact]
    public void Marcado_ayer_vuelve_a_estar_disponible_hoy_sin_reponerlo()
    {
        var oferta = new ProductoLocal();
        oferta.MarcarAgotado(Hoy.AddDays(-1));
        Assert.False(oferta.EstaAgotado(Hoy));
    }

    [Fact]
    public void Reponer_lo_deja_disponible_el_mismo_dia()
    {
        var oferta = new ProductoLocal();
        oferta.MarcarAgotado(Hoy);
        oferta.Reponer();
        Assert.False(oferta.EstaAgotado(Hoy));
    }
}
