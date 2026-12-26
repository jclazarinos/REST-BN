using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Clientes;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Reservas;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-41 Reservar · CU-55 Confirmar, cancelar, no asistió · CU-56 Llegada · RN-56, RN-108 a RN-111.
/// Cada test usa un local NUEVO (con reservas habilitadas) con sus propias mesas.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ReservasTests(ApiFactory api)
{
    private const string Ruta = "/api/reservas";

    /// <summary>Un local con reservas, la mesa 1 (4 personas) y la 2 (2 personas), un cliente y su personal.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient Cajero, HttpClient Mesero, HttpClient Admin, MesaDto Mesa1, MesaDto Mesa2, ClienteDto Cliente);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync(bool reservasHabilitadas = true)
    {
        var localId = await api.CrearLocalAsync(reservasHabilitadas: reservasHabilitadas);
        await api.CrearCajaAsync(localId); // RN-152: sin caja abierta no se abren pedidos
        var admin = await PersonalDeAsync("Administrador de local", localId);
        var cajero = await PersonalDeAsync("Cajero", localId);

        return new Escenario(localId, cajero, await PersonalDeAsync("Mesero", localId), admin,
            await CrearMesaAsync(admin, 1, 4), await CrearMesaAsync(admin, 2, 2), await RegistrarClienteAsync(cajero));
    }

    private static async Task<MesaDto> CrearMesaAsync(HttpClient admin, int numero, int capacidad)
    {
        var resp = await admin.PostAsJsonAsync("/api/mesas", new { numero, capacidad });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
    }

    private static async Task<ClienteDto> RegistrarClienteAsync(HttpClient cajero)
    {
        var resp = await cajero.PostAsJsonAsync("/api/clientes",
            new { nombres = Json.Unico("Reserva"), telefono = "987654321" }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!;
    }

    private static DateOnly HoyLima => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    private static DateOnly Manana => HoyLima.AddDays(1);

    private static object Reserva(Escenario e, string hora = "20:00", Guid? mesaId = null, int personas = 4,
        DateOnly? fecha = null, int? duracionMinutos = null, Guid? clienteId = null, string? nota = null, uint? version = null) => new
        {
            clienteId = clienteId ?? e.Cliente.Id,
            fecha = fecha ?? Manana,
            hora,
            personas,
            mesaId,
            duracionMinutos,
            nota,
            version,
        };

    private static async Task<ReservaDto> LeerAsync(HttpResponseMessage resp, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.Equal(esperado, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ReservaDto>(Json.Opciones))!;
    }

    private static async Task<ReservaDto> ReservarAsync(HttpClient cliente, object cuerpo) =>
        await LeerAsync(await cliente.PostAsJsonAsync(Ruta, cuerpo, Json.Opciones), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> PostAsync(HttpClient cliente, string ruta, object? cuerpo = null) =>
        cliente.PostAsJsonAsync(ruta, cuerpo ?? new { }, Json.Opciones);

    /// <summary>Corre la reserva al pasado (la API no deja crearla así) para probar lo que ocurre pasada la hora.</summary>
    private Task MoverAlPasadoAsync(Guid reservaId) => api.ConDbAsync(db => db.Database.ExecuteSqlRawAsync(
        "UPDATE reservas SET inicio = inicio - interval '3 days', fin = fin - interval '3 days' WHERE id = {0}", reservaId));

    /// <summary>Mueve la reserva a esa fecha y hora de Lima (2 horas), sin pasar por la API, que solo acepta futuras.</summary>
    private Task MoverAAsync(Guid reservaId, DateOnly fecha, TimeOnly hora) => MoverAAsync(reservaId, HoraLocal.DesdeLima(fecha, hora));

    private Task MoverAAsync(Guid reservaId, DateTime inicio) => api.ConDbAsync(db => db.Reservas.Where(r => r.Id == reservaId)
        .ExecuteUpdateAsync(s => s.SetProperty(r => r.Inicio, inicio).SetProperty(r => r.Fin, inicio.AddHours(2))));

    /// <summary>Hoy a las 23:59 de Lima: su día ya llegó y su hora todavía no (RN-145).</summary>
    private Task TraerAHoyAsync(Guid reservaId) => MoverAAsync(reservaId, HoyLima, new TimeOnly(23, 59));

    // ---------- CU-41: reservar, editar y agenda (RN-56, RN-110) ----------

    [Fact]
    public async Task Reservar_201_en_hora_de_Lima()
    {
        var e = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, "20:30", e.Mesa1.Id, nota: "Cumpleaños"), Json.Opciones);
        var reserva = await LeerAsync(resp, HttpStatusCode.Created);

        Assert.Equal($"{Ruta}/{reserva.Id}", resp.Headers.Location!.AbsolutePath);
        Assert.Equal(EstadoReserva.Pendiente, reserva.Estado);
        Assert.Equal(Manana, reserva.Fecha);
        Assert.Equal(new TimeOnly(20, 30), reserva.Hora);
        Assert.Equal(Manana.AddDays(1).ToDateTime(new TimeOnly(1, 30)), reserva.Inicio); // 20:30 en Lima = 01:30 UTC
        Assert.Equal(TimeSpan.FromMinutes(120), reserva.Fin - reserva.Inicio);
        Assert.Equal(e.Cliente.Nombres, reserva.Cliente);
        Assert.Equal(1, reserva.MesaNumero);
        Assert.Equal("Cumpleaños", reserva.Nota);
        Assert.Null(reserva.PedidoId);
    }

    [Fact]
    public async Task Reservar_sin_mesa_y_con_duracion_propia_201()
    {
        var e = await PrepararAsync();

        var reserva = await ReservarAsync(e.Cajero, Reserva(e, personas: 20, duracionMinutos: 180));

        Assert.Null(reserva.MesaId);
        Assert.Equal(TimeSpan.FromMinutes(180), reserva.Fin - reserva.Inicio);
    }

    [Fact]
    public async Task Editar_200()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));

        var editada = await LeerAsync(await e.Cajero.PutAsJsonAsync($"{Ruta}/{reserva.Id}",
            Reserva(e, "20:30", e.Mesa1.Id, personas: 3, version: reserva.Version), Json.Opciones)); // se corre 30 min: no choca consigo misma

        Assert.Equal(new TimeOnly(20, 30), editada.Hora);
        Assert.Equal(3, editada.Personas);
    }

    [Fact]
    public async Task Agenda_del_dia_ordenada_por_hora()
    {
        var e = await PrepararAsync();
        var tarde = await ReservarAsync(e.Cajero, Reserva(e, "21:00"));
        var temprano = await ReservarAsync(e.Cajero, Reserva(e, "13:00"));
        await ReservarAsync(e.Cajero, Reserva(e, "20:00", fecha: Manana.AddDays(1)));
        (await PostAsync(e.Cajero, $"{Ruta}/{tarde.Id}/confirmar")).EnsureSuccessStatusCode();

        var agenda = await e.Cajero.GetFromJsonAsync<List<ReservaDto>>($"{Ruta}?fecha={Manana:yyyy-MM-dd}", Json.Opciones);
        var confirmadas = await e.Cajero.GetFromJsonAsync<List<ReservaDto>>(
            $"{Ruta}?fecha={Manana:yyyy-MM-dd}&estado=Confirmada", Json.Opciones);

        Assert.Equal([temprano.Id, tarde.Id], agenda!.Select(r => r.Id));
        Assert.Equal([tarde.Id], confirmadas!.Select(r => r.Id));
    }

    [Fact]
    public async Task Sede_sin_reservas_422()
    {
        var e = await PrepararAsync(reservasHabilitadas: false);

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e), Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Desactivar_reservas_no_anula_las_existentes()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e));
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.ReservasHabilitadas, false)));

        var confirmada = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/confirmar"));

        Assert.Equal(EstadoReserva.Confirmada, confirmada.Estado);
    }

    [Fact]
    public async Task Reserva_en_el_pasado_422()
    {
        var e = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, fecha: HoyLima.AddDays(-1)), Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Mas_personas_que_la_capacidad_422()
    {
        var e = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, mesaId: e.Mesa2.Id, personas: 3), Json.Opciones);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Cliente_anonimizado_422_e_inexistente_404()
    {
        var e = await PrepararAsync();
        var otro = await RegistrarClienteAsync(e.Cajero);
        (await PostAsync(e.Cajero, $"/api/clientes/{otro.Id}/anonimizar")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, clienteId: otro.Id), Json.Opciones)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, clienteId: Guid.NewGuid()), Json.Opciones)).StatusCode);
    }

    [Fact]
    public async Task Mesa_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, mesaId: otro.Mesa1.Id), Json.Opciones);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Theory]
    [InlineData(0, null, true)]   // personas 0
    [InlineData(51, null, true)]  // personas > 50
    [InlineData(4, 10, true)]     // duración menor a 30
    [InlineData(4, null, false)]  // sin cliente
    public async Task Datos_invalidos_400(int personas, int? duracion, bool conCliente)
    {
        var e = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, new
        {
            clienteId = conCliente ? e.Cliente.Id : (Guid?)null,
            fecha = Manana,
            hora = "20:00",
            personas,
            duracionMinutos = duracion,
        }, Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-108: una mesa, una reserva a la vez ----------

    [Fact]
    public async Task Mesa_ya_reservada_en_ese_horario_409()
    {
        var e = await PrepararAsync();
        await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id));

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, "21:30", e.Mesa1.Id), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Reservas_contiguas_en_la_misma_mesa_201()
    {
        var e = await PrepararAsync();
        await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id));

        await ReservarAsync(e.Cajero, Reserva(e, "22:00", e.Mesa1.Id)); // [20:00, 22:00) y [22:00, 00:00) no se cruzan
        await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa2.Id, personas: 2)); // otra mesa, misma hora
    }

    [Fact]
    public async Task Cancelar_libera_la_mesa()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id));

        var cancelada = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/cancelar", new { motivo = "Avisó" }));
        await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id));

        Assert.Equal(EstadoReserva.Cancelada, cancelada.Estado);
        Assert.Equal("Avisó", cancelada.MotivoCancelacion);
    }

    [Fact]
    public async Task Dos_reservas_simultaneas_de_la_misma_mesa_una_gana_y_otra_409()
    {
        var e = await PrepararAsync();
        var otroCajero = await PersonalDeAsync("Cajero", e.LocalId);

        var respuestas = await Task.WhenAll(
            e.Cajero.PostAsJsonAsync(Ruta, Reserva(e, "20:00", e.Mesa1.Id), Json.Opciones),
            otroCajero.PostAsJsonAsync(Ruta, Reserva(e, "20:30", e.Mesa1.Id), Json.Opciones));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], respuestas.Select(r => r.StatusCode).Order());
    }

    [Fact]
    public async Task La_base_de_datos_rechaza_el_cruce_aunque_el_servicio_no_lo_vea()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id));

        // Una segunda reserva insertada directamente (como si dos servicios hubieran validado a la vez).
        var ex = await Assert.ThrowsAsync<Application.Common.Exceptions.ConflictoException>(() => api.ConDbAsync(async db =>
        {
            db.Reservas.Add(Domain.Entities.Reserva.Registrar(e.LocalId,
                new DatosReserva(e.Cliente.Id, reserva.Inicio.AddMinutes(60), reserva.Fin.AddMinutes(60), 2, e.Mesa1.Id, null, null),
                DateTime.UtcNow));
            return await db.SaveChangesAsync();
        }));

        Assert.Contains("reservada", ex.Message);
    }

    // ---------- CU-55 y RN-109: ciclo ----------

    [Fact]
    public async Task Confirmar_200_y_un_estado_final_no_cambia_422()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e));

        var confirmada = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/confirmar"));
        Assert.Equal(EstadoReserva.Confirmada, confirmada.Estado);

        var cancelada = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/cancelar"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/confirmar")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await e.Cajero.PutAsJsonAsync($"{Ruta}/{reserva.Id}", Reserva(e, version: cancelada.Version), Json.Opciones)).StatusCode);
    }

    [Fact]
    public async Task No_asistio_antes_de_la_hora_422_y_despues_200()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/no-asistio")).StatusCode);

        await MoverAlPasadoAsync(reserva.Id);
        var noAsistio = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/no-asistio"));

        Assert.Equal(EstadoReserva.NoAsistio, noAsistio.Estado);
    }

    // ---------- CU-56 y RN-111: la llegada abre el pedido ----------

    [Fact]
    public async Task Llegada_abre_el_pedido_con_el_cliente_200()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id, nota: "Ventana"));

        await TraerAHoyAsync(reserva.Id);

        var atendida = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada"));

        Assert.Equal(EstadoReserva.Atendida, atendida.Estado);
        Assert.NotNull(atendida.PedidoId);

        var pedido = await e.Cajero.GetFromJsonAsync<PedidoDto>($"/api/pedidos/{atendida.PedidoId}", Json.Opciones);
        Assert.Equal(TipoPedido.Salon, pedido!.Tipo);
        Assert.Equal(EstadoPedido.Abierto, pedido.Estado);
        Assert.Equal(e.Mesa1.Id, pedido.MesaId);
        Assert.Equal(e.Cliente.Id, pedido.Cliente!.Id);
        Assert.Equal("Ventana", pedido.Observaciones);

        var mesa = await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa1.Id}", Json.Opciones);
        Assert.True(mesa!.Ocupada);
    }

    [Fact]
    public async Task Llegada_sin_mesa_exige_indicarla()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e));
        await TraerAHoyAsync(reserva.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada")).StatusCode);

        var atendida = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada", new { mesaId = e.Mesa2.Id }));
        Assert.Equal(e.Mesa2.Id, atendida.MesaId);
    }

    [Fact]
    public async Task Mesa_ocupada_409_y_la_reserva_sigue_pendiente()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));
        (await e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "Salon", mesaId = e.Mesa1.Id }, Json.Opciones))
            .EnsureSuccessStatusCode();
        await TraerAHoyAsync(reserva.Id);

        var resp = await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada");

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var leida = await e.Cajero.GetFromJsonAsync<ReservaDto>($"{Ruta}/{reserva.Id}", Json.Opciones);
        Assert.Equal(EstadoReserva.Pendiente, leida!.Estado);
    }

    [Fact]
    public async Task Llegada_sin_pedidos_crear_403()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));
        var rol = await CrearRolSoloReservasAsync();
        var anfitrion = await PersonalDeAsync(rol, e.LocalId);

        Assert.Equal(HttpStatusCode.OK, (await anfitrion.GetAsync($"{Ruta}/{reserva.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(anfitrion, $"{Ruta}/{reserva.Id}/llegada")).StatusCode);
    }

    [Fact]
    public async Task Llegada_un_dia_antes_422_y_no_abre_pedido()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));

        var resp = await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains($"La reserva es para el {Manana:dd/MM/yyyy}", await resp.Content.ReadAsStringAsync());
        var leida = await e.Cajero.GetFromJsonAsync<ReservaDto>($"{Ruta}/{reserva.Id}", Json.Opciones);
        Assert.Equal(EstadoReserva.Pendiente, leida!.Estado);
        Assert.False(await api.ConDbAsync(db => db.Pedidos.AnyAsync(p => p.LocalId == e.LocalId)));
    }

    [Theory]
    [InlineData(0, 23, 59)] // hoy, antes de la hora: llegó temprano
    [InlineData(-1, 23, 30)] // reservó para anoche y llegó pasada la medianoche
    public async Task Llegada_desde_el_dia_de_la_reserva_200(int dias, int hora, int minuto)
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));
        await MoverAAsync(reserva.Id, HoyLima.AddDays(dias), new TimeOnly(hora, minuto));

        var atendida = await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{reserva.Id}/llegada"));

        Assert.Equal(EstadoReserva.Atendida, atendida.Estado);
    }

    // ---------- RN-144: la reserva se guarda con su versión ----------

    [Fact]
    public async Task Editar_con_version_vieja_409_y_no_pisa_el_cambio()
    {
        var e = await PrepararAsync();
        var abierta = await ReservarAsync(e.Cajero, Reserva(e, nota: "Ventana"));

        var cambiada = await LeerAsync(await e.Admin.PutAsJsonAsync($"{Ruta}/{abierta.Id}",
            Reserva(e, nota: "Alergia al maní", version: abierta.Version), Json.Opciones));
        var vieja = await e.Cajero.PutAsJsonAsync($"{Ruta}/{abierta.Id}",
            Reserva(e, personas: 2, nota: "Ventana", version: abierta.Version), Json.Opciones);

        Assert.Equal(HttpStatusCode.Conflict, vieja.StatusCode);
        Assert.Contains("Otra persona modificó esta reserva", await vieja.Content.ReadAsStringAsync());
        var actual = await e.Cajero.GetFromJsonAsync<ReservaDto>($"{Ruta}/{abierta.Id}", Json.Opciones);
        Assert.Equal("Alergia al maní", actual!.Nota);
        Assert.Equal(cambiada.Version, actual.Version);
        Assert.NotEqual(abierta.Version, actual.Version);
    }

    [Fact]
    public async Task Editar_sin_version_400()
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e));

        var resp = await e.Cajero.PutAsJsonAsync($"{Ruta}/{reserva.Id}", Reserva(e, personas: 2), Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-146: el plano avisa la próxima reserva ----------

    private static async Task<MesaDto> MesaEnElPlanoAsync(HttpClient cliente, Guid mesaId) =>
        (await cliente.GetFromJsonAsync<List<MesaDto>>("/api/mesas", Json.Opciones))!.Single(m => m.Id == mesaId);

    [Fact]
    public async Task El_plano_avisa_la_proxima_reserva_sin_datos_del_cliente()
    {
        var e = await PrepararAsync();
        var segunda = await ReservarAsync(e.Cajero, Reserva(e, "20:00", e.Mesa1.Id, personas: 2));
        var primera = await ReservarAsync(e.Cajero, Reserva(e, "12:00", e.Mesa1.Id, personas: 3));
        await MoverAAsync(primera.Id, DateTime.UtcNow.AddMinutes(-90)); // empezó y el cliente aún no llega
        await MoverAAsync(segunda.Id, DateTime.UtcNow.AddMinutes(60));

        var mesa = await MesaEnElPlanoAsync(e.Mesero, e.Mesa1.Id);

        Assert.Equal(3, mesa.ProximaReserva!.Personas); // la más cercana
        Assert.False(mesa.Ocupada); // avisa, no ocupa
        Assert.Null((await MesaEnElPlanoAsync(e.Mesero, e.Mesa2.Id)).ProximaReserva);
        var json = await e.Mesero.GetStringAsync("/api/mesas");
        Assert.DoesNotContain(e.Cliente.Nombres, json);
        Assert.DoesNotContain(e.Cliente.Telefono!, json);

        await LeerAsync(await PostAsync(e.Cajero, $"{Ruta}/{primera.Id}/cancelar"));
        Assert.Equal(2, (await MesaEnElPlanoAsync(e.Mesero, e.Mesa1.Id)).ProximaReserva!.Personas);
    }

    [Theory]
    [InlineData(130)] // faltan más de 2 horas
    [InlineData(-130)] // ya terminó
    public async Task Reserva_lejana_o_terminada_no_avisa(int minutos)
    {
        var e = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e, mesaId: e.Mesa1.Id));
        await MoverAAsync(reserva.Id, DateTime.UtcNow.AddMinutes(minutos));

        Assert.Null((await MesaEnElPlanoAsync(e.Mesero, e.Mesa1.Id)).ProximaReserva);
    }

    // ---------- Seguridad y 404 ----------

    [Fact]
    public async Task Mesero_sin_permiso_403()
    {
        var e = await PrepararAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.PostAsJsonAsync(Ruta, Reserva(e), Json.Opciones)).StatusCode);
    }

    [Fact]
    public async Task Reserva_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        var reserva = await ReservarAsync(e.Cajero, Reserva(e));

        Assert.Equal(HttpStatusCode.NotFound, (await otro.Cajero.GetAsync($"{Ruta}/{reserva.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(otro.Cajero, $"{Ruta}/{reserva.Id}/confirmar")).StatusCode);
        Assert.DoesNotContain(await otro.Cajero.GetFromJsonAsync<List<ReservaDto>>($"{Ruta}?fecha={Manana:yyyy-MM-dd}", Json.Opciones)
            ?? [], r => r.Id == reserva.Id);
    }

    /// <summary>Un rol "anfitrión" que solo gestiona reservas (sin pedidos.crear).</summary>
    private Task<string> CrearRolSoloReservasAsync() => api.ConDbAsync(async db =>
    {
        var permiso = await db.Permisos.SingleAsync(p => p.Codigo == Permisos.ReservasGestionar);
        var rol = new Rol { Nombre = Json.Unico("Anfitrion") };
        rol.Permisos.Add(new RolPermiso { Rol = rol, Permiso = permiso });
        db.Roles.Add(rol);
        await db.SaveChangesAsync();
        return rol.Nombre;
    });
}
