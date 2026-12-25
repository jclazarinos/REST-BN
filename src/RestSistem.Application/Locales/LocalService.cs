using System.ComponentModel.DataAnnotations;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Locales;

/// <summary>Version: se devuelve tal cual al guardar (RN-150).</summary>
public sealed record LocalDto(
    Guid Id,
    string Nombre,
    string Direccion,
    string? Telefono,
    string? CodigoSunat,
    bool DeliveryHabilitado,
    bool ReservasHabilitadas,
    bool Activo,
    DateTime CreadoEn,
    DateTime? ActualizadoEn,
    uint Version);

/// <summary>Sirve para crear y para actualizar (en un local se editan todos sus campos a la vez).</summary>
public record GuardarLocalRequest
{
    [Required, StringLength(Local.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [Required, StringLength(Local.DireccionMaxLength, MinimumLength = 5)]
    public required string Direccion { get; init; }

    [StringLength(Local.TelefonoMaxLength)]
    public string? Telefono { get; init; }

    /// <summary>Código de anexo SUNAT: 4 dígitos (p. ej. "0001").</summary>
    [RegularExpression("^[0-9]{4}$", ErrorMessage = "El código SUNAT son 4 dígitos, p. ej. 0001.")]
    public string? CodigoSunat { get; init; }

    public bool DeliveryHabilitado { get; init; }

    public bool ReservasHabilitadas { get; init; }

    /// <summary>Desactivar un local lo saca del login; las sesiones abiertas lo pierden en su próximo refresh.</summary>
    public bool Activo { get; init; } = true;
}

public sealed record ActualizarLocalRequest : GuardarLocalRequest
{
    /// <summary>La versión que devolvió el local al abrirlo (RN-150). Si alguien lo cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

public sealed record ListarLocalesQuery : PaginacionQuery
{
    [StringLength(100)]
    public string? Buscar { get; init; }

    public bool? SoloActivos { get; init; }
}

public interface ILocalService
{
    Task<ResultadoPaginado<LocalDto>> ListarAsync(ListarLocalesQuery query, CancellationToken ct);
    Task<LocalDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<LocalDto> CrearAsync(GuardarLocalRequest request, CancellationToken ct);
    Task<LocalDto> ActualizarAsync(Guid id, ActualizarLocalRequest request, CancellationToken ct);
}

/// <summary>
/// Gestión de sedes. No hay borrado: un local tiene historia (ventas, cierres), así que se desactiva.
/// </summary>
internal sealed class LocalService(IAppDbContext db) : ILocalService
{
    public async Task<ResultadoPaginado<LocalDto>> ListarAsync(ListarLocalesQuery query, CancellationToken ct)
    {
        var q = db.Locales.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(l => l.Nombre.ToLower().Contains(texto) || l.Direccion.ToLower().Contains(texto));
        }

        if (query.SoloActivos is true)
        {
            q = q.Where(l => l.Activo);
        }

        return await Proyectar(q.OrderBy(l => l.Nombre)).PaginarAsync(query, ct);
    }

    public async Task<LocalDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await Proyectar(db.Locales.AsNoTracking().Where(l => l.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Local", id);

    public async Task<LocalDto> CrearAsync(GuardarLocalRequest request, CancellationToken ct)
    {
        var local = new Local { Nombre = "", Direccion = "" };
        await AplicarAsync(local, request, ct);
        db.Locales.Add(local);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(local.Id, ct);
    }

    public async Task<LocalDto> ActualizarAsync(Guid id, ActualizarLocalRequest request, CancellationToken ct)
    {
        var leido = await db.Locales
            .Where(l => l.Id == id)
            .Select(l => new { Local = l, Version = EF.Property<uint>(l, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Local", id);

        // RN-150: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leido.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó este local después de que lo abriste. Vuelve a cargarlo e intenta de nuevo.");
        }

        var local = leido.Local;
        if (local.Activo && !request.Activo)
        {
            await ComprobarQueSePuedeDesactivarAsync(local, ct);
        }

        await AplicarAsync(local, request, ct);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(local.Id, ct);
    }

    /// <summary>
    /// RN-136: sin ningún local activo nadie podría entrar a reactivarlo (RN-15), y un local con caja o pedidos abiertos
    /// dejaría ese trabajo sin nadie que pueda cerrarlo.
    /// </summary>
    private async Task ComprobarQueSePuedeDesactivarAsync(Local local, CancellationToken ct)
    {
        if (!await db.Locales.AnyAsync(l => l.Activo && l.Id != local.Id, ct))
        {
            throw new ReglaNegocioException(
                $"No puedes desactivar '{local.Nombre}': es el único local activo y nadie podría entrar al sistema.");
        }

        var turnos = await db.TurnosCaja.CountAsync(t => t.LocalId == local.Id && t.CerradoEn == null, ct);
        var pedidos = await db.Pedidos.CountAsync(
            p => p.LocalId == local.Id && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar), ct);

        List<string> pendientes = [];
        if (turnos > 0)
        {
            pendientes.Add(turnos == 1 ? "1 turno de caja abierto" : $"{turnos} turnos de caja abiertos");
        }

        if (pedidos > 0)
        {
            pendientes.Add(pedidos == 1 ? "1 pedido sin cerrar" : $"{pedidos} pedidos sin cerrar");
        }

        if (pendientes.Count > 0)
        {
            throw new ReglaNegocioException(
                $"No puedes desactivar '{local.Nombre}': tiene {string.Join(" y ", pendientes)}. Ciérralos primero.");
        }
    }

    /// <summary>La versión (xmin) es una propiedad sombra: el dominio no sabe de persistencia. La configura LocalConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    private static IQueryable<LocalDto> Proyectar(IQueryable<Local> locales) =>
        locales.Select(l => new LocalDto(l.Id, l.Nombre, l.Direccion, l.Telefono, l.CodigoSunat,
            l.DeliveryHabilitado, l.ReservasHabilitadas, l.Activo, l.CreadoEn, l.ActualizadoEn, EF.Property<uint>(l, PropiedadVersion)));

    private async Task AplicarAsync(Local local, GuardarLocalRequest request, CancellationToken ct)
    {
        var nombre = request.Nombre.Trim();
        var nombreLower = nombre.ToLower();
        if (await db.Locales.AnyAsync(l => l.Nombre.ToLower() == nombreLower && l.Id != local.Id, ct))
        {
            throw new ConflictoException($"Ya existe un local llamado '{nombre}'.");
        }

        local.Nombre = nombre;
        local.Direccion = request.Direccion.Trim();
        local.Telefono = string.IsNullOrWhiteSpace(request.Telefono) ? null : request.Telefono.Trim();
        local.CodigoSunat = string.IsNullOrWhiteSpace(request.CodigoSunat) ? null : request.CodigoSunat;
        local.DeliveryHabilitado = request.DeliveryHabilitado;
        local.ReservasHabilitadas = request.ReservasHabilitadas;
        local.Activo = request.Activo;
    }
}