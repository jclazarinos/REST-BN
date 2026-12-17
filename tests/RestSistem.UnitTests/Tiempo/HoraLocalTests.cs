using RestSistem.Application.Common.Tiempo;

namespace RestSistem.UnitTests.Tiempo;

/// <summary>RN-63: "hoy" es la fecha de Lima, no la del servidor en UTC.</summary>
public sealed class HoraLocalTests
{
    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    [Fact]
    public void A_las_21h_de_Lima_sigue_siendo_el_mismo_dia_aunque_en_UTC_ya_sea_mañana()
    {
        // 02:30 UTC del 12 = 21:30 del 11 en Lima.
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 12, 2, 30, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 11), reloj.HoyEnLima());
    }

    [Fact]
    public void A_medianoche_de_Lima_cambia_el_dia()
    {
        // 05:00 UTC del 12 = 00:00 del 12 en Lima.
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 12), reloj.HoyEnLima());
    }

    [Fact]
    public void Un_minuto_antes_de_medianoche_de_Lima_sigue_siendo_ayer()
    {
        var reloj = new RelojFijo(new DateTimeOffset(2026, 12, 12, 4, 59, 0, TimeSpan.Zero));
        Assert.Equal(new DateOnly(2026, 12, 11), reloj.HoyEnLima());
    }
}
