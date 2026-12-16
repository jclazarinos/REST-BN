using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-44 (cuadre al cerrar) y las reglas propias del turno, sin BD.</summary>
public sealed class TurnoCajaTests
{
    private static readonly DateTime Ahora = new(2026, 12, 15, 23, 0, 0, DateTimeKind.Utc);

    private static TurnoCaja Turno(decimal inicial = 100m) => TurnoCaja.Abrir(Guid.NewGuid(), Guid.NewGuid(), inicial);

    [Fact]
    public void Turno_nuevo_esta_abierto()
    {
        var turno = Turno();
        Assert.True(turno.EstaAbierto);
        Assert.Equal(100m, turno.MontoInicial);
        Assert.Null(turno.Diferencia);
    }

    [Fact]
    public void Monto_inicial_negativo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Turno(-1m));
    }

    [Theory]
    [InlineData(250, 250, 0)]   // cuadra
    [InlineData(240, 250, -10)] // falta dinero
    [InlineData(255, 250, 5)]   // sobra
    public void Cerrar_calcula_la_diferencia(decimal declarado, decimal esperado, decimal diferencia)
    {
        var turno = Turno();
        turno.Cerrar(declarado, esperado, Ahora, "  Fin del día  ");

        Assert.False(turno.EstaAbierto);
        Assert.Equal(esperado, turno.MontoEsperado);
        Assert.Equal(declarado, turno.MontoDeclarado);
        Assert.Equal(diferencia, turno.Diferencia);
        Assert.Equal("Fin del día", turno.Observaciones);
        Assert.Equal(Ahora, turno.CerradoEn);
    }

    [Fact]
    public void Cerrar_dos_veces_falla()
    {
        var turno = Turno();
        turno.Cerrar(100m, 100m, Ahora, null);
        Assert.Throws<ReglaDominioException>(() => turno.Cerrar(100m, 100m, Ahora, null));
    }

    [Fact]
    public void Declarado_negativo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Turno().Cerrar(-5m, 100m, Ahora, null));
    }
}
