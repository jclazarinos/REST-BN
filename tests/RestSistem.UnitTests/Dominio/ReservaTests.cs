using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-109 (ciclo), RN-110 (datos) y RN-111 (llegada), sin BD.</summary>
public sealed class ReservaTests
{
    private static readonly DateTime Ahora = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Manana = Ahora.AddDays(1);

    private static DatosReserva Datos(
        DateTime? inicio = null, int minutos = 120, int personas = 4, Guid? mesaId = null, int? capacidad = null, string? nota = null)
    {
        var desde = inicio ?? Manana;
        return new DatosReserva(Guid.NewGuid(), desde, desde.AddMinutes(minutos), personas, mesaId, capacidad, nota);
    }

    private static Reserva Nueva(DatosReserva? datos = null) => Reserva.Registrar(Guid.NewGuid(), datos ?? Datos(), Ahora);

    // ---------- Datos (RN-110) ----------

    [Fact]
    public void Registrar_queda_pendiente()
    {
        var reserva = Nueva(Datos(nota: "  Cumpleaños  "));

        Assert.Equal(EstadoReserva.Pendiente, reserva.Estado);
        Assert.Equal(Manana, reserva.Inicio);
        Assert.Equal(Manana.AddHours(2), reserva.Fin);
        Assert.Equal("Cumpleaños", reserva.Nota);
        Assert.True(reserva.EstaActiva);
    }

    [Fact]
    public void En_el_pasado_o_ahora_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Nueva(Datos(inicio: Ahora)));
        Assert.Throws<ReglaDominioException>(() => Nueva(Datos(inicio: Ahora.AddMinutes(-1))));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(361)]
    public void Duracion_fuera_de_rango_falla(int minutos)
    {
        Assert.Throws<ReglaDominioException>(() => Nueva(Datos(minutos: minutos)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void Personas_fuera_de_rango_falla(int personas)
    {
        Assert.Throws<ReglaDominioException>(() => Nueva(Datos(personas: personas)));
    }

    [Fact]
    public void Mas_personas_que_la_capacidad_de_la_mesa_falla_y_sin_mesa_no()
    {
        Assert.Throws<ReglaDominioException>(() => Nueva(Datos(personas: 6, mesaId: Guid.NewGuid(), capacidad: 4)));

        Nueva(Datos(personas: 4, mesaId: Guid.NewGuid(), capacidad: 4));
        Nueva(Datos(personas: 30)); // grupo grande: se reserva sin mesa
    }

    // ---------- Ciclo (RN-109) ----------

    [Fact]
    public void Confirmar_solo_desde_pendiente()
    {
        var reserva = Nueva();

        reserva.Confirmar();

        Assert.Equal(EstadoReserva.Confirmada, reserva.Estado);
        Assert.Throws<ReglaDominioException>(reserva.Confirmar);
    }

    [Fact]
    public void Cancelar_guarda_el_motivo_y_es_final()
    {
        var reserva = Nueva();
        reserva.Confirmar();

        reserva.Cancelar("  Avisó por teléfono ");

        Assert.Equal(EstadoReserva.Cancelada, reserva.Estado);
        Assert.Equal("Avisó por teléfono", reserva.MotivoCancelacion);
        Assert.False(reserva.EstaActiva);
        Assert.Throws<ReglaDominioException>(() => reserva.Cancelar(null));
        Assert.Throws<ReglaDominioException>(() => reserva.Editar(Datos(), Ahora));
        Assert.Throws<ReglaDominioException>(() => reserva.RegistrarLlegada(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public void No_asistio_solo_desde_la_hora_de_inicio()
    {
        var reserva = Nueva();

        Assert.Throws<ReglaDominioException>(() => reserva.MarcarNoAsistio(Manana.AddMinutes(-1)));

        reserva.MarcarNoAsistio(Manana.AddMinutes(20));
        Assert.Equal(EstadoReserva.NoAsistio, reserva.Estado);
    }

    [Fact]
    public void Editar_activa_vuelve_a_validar_todo()
    {
        var reserva = Nueva();
        var nuevaHora = Manana.AddHours(3);

        reserva.Editar(Datos(inicio: nuevaHora, personas: 2), Ahora);

        Assert.Equal(nuevaHora, reserva.Inicio);
        Assert.Equal(2, reserva.Personas);
        Assert.Throws<ReglaDominioException>(() => reserva.Editar(Datos(inicio: Ahora.AddHours(-1)), Ahora));
    }

    // ---------- Llegada (RN-111) ----------

    [Fact]
    public void Llegada_la_deja_atendida_con_su_pedido_y_su_mesa()
    {
        var reserva = Nueva();
        var pedidoId = Guid.NewGuid();
        var mesaId = Guid.NewGuid();

        reserva.RegistrarLlegada(pedidoId, mesaId);

        Assert.Equal(EstadoReserva.Atendida, reserva.Estado);
        Assert.Equal(pedidoId, reserva.PedidoId);
        Assert.Equal(mesaId, reserva.MesaId);
        Assert.Throws<ReglaDominioException>(() => reserva.MarcarNoAsistio(Manana.AddHours(1)));
    }
}
