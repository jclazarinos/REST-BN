using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Documentos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Clientes;

public interface IClienteService
{
    Task<ResultadoPaginado<ClienteDto>> ListarAsync(ListarClientesQuery query, CancellationToken ct);
    Task<ClienteDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<ClienteDto> CrearAsync(GuardarClienteRequest request, CancellationToken ct);
    Task<ClienteDto> ActualizarAsync(Guid id, ActualizarClienteRequest request, CancellationToken ct);
    Task<ClienteDto> AnonimizarAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// CU-39 y CU-52. La cartera es global: no se filtra por el local de la sesión. Las reglas de la ficha (RN-99, RN-100,
/// RN-101) las aplica la entidad; aquí, lo que necesita la BD: documento y usuario sin repetir (RN-54, RN-100; el índice
/// único cubre además las carreras), que el usuario exista, y el nombre desde la consulta DNI/RUC (RN-102).
/// </summary>
internal sealed class ClienteService(IAppDbContext db, ConsultaDocumentoService documentos, TimeProvider reloj) : IClienteService
{
    public async Task<ResultadoPaginado<ClienteDto>> ListarAsync(ListarClientesQuery query, CancellationToken ct)
    {
        var q = db.Clientes.AsNoTracking();

        if (!query.IncluirAnonimizados)
        {
            q = q.Where(c => c.AnonimizadoEn == null);
        }

        if (query.Tipo is { } tipo)
        {
            q = q.Where(c => c.Tipo == tipo);
        }

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            // RN-143: los separadores se ignoran también en lo guardado, por los teléfonos anteriores a la regla.
            // Sin nada que comparar ("-"), el teléfono no se mira: Contains("") los devolvería todos.
            var telefono = Cliente.NormalizarTelefono(texto);
            q = q.Where(c => c.Nombres.ToLower().Contains(texto)
                || (c.NumDoc != null && c.NumDoc.ToLower().StartsWith(texto))
                || (telefono != null && c.Telefono != null && c.Telefono.Replace(" ", "").Replace("-", "")
                    .Replace("(", "").Replace(")", "").Contains(telefono)));
        }

        return await Proyectar(q.OrderBy(c => c.Nombres).ThenBy(c => c.Id)).PaginarAsync(query, ct);
    }

    public async Task<ClienteDto> ObtenerAsync(Guid id, CancellationToken ct)
    {
        return await Proyectar(db.Clientes.AsNoTracking().Where(c => c.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Cliente", id);
    }

    public async Task<ClienteDto> CrearAsync(GuardarClienteRequest request, CancellationToken ct)
    {
        var ficha = await FichaAsync(request, ct);
        await ValidarUnicosAsync(ficha, excepto: null, ct);

        var cliente = Cliente.Registrar(ficha, Ahora());
        db.Clientes.Add(cliente);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(cliente.Id, ct);
    }

    public async Task<ClienteDto> ActualizarAsync(Guid id, ActualizarClienteRequest request, CancellationToken ct)
    {
        var leido = await db.Clientes.Where(c => c.Id == id)
            .Select(c => new { Cliente = c, Version = EF.Property<uint>(c, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Cliente", id);
        var cliente = leido.Cliente;
        if (cliente.EstaAnonimizado)
        {
            // Antes de consultar el documento: no gastar una consulta pagada en una ficha que no se puede editar.
            throw new ReglaNegocioException("El cliente fue anonimizado: sus datos ya no se pueden editar.");
        }

        // RN-142: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leido.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó esta ficha después de que la abriste. Vuelve a cargarla e intenta de nuevo.");
        }

        var ficha = await FichaAsync(request, ct);
        await ValidarUnicosAsync(ficha, excepto: id, ct);

        cliente.Actualizar(ficha, Ahora());
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(id, ct);
    }

    public async Task<ClienteDto> AnonimizarAsync(Guid id, CancellationToken ct)
    {
        var cliente = await db.Clientes.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NoEncontradoException("Cliente", id);

        cliente.Anonimizar(Ahora());
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(id, ct);
    }

    /// <summary>La versión (xmin) es una propiedad sombra: el dominio no sabe de persistencia. La configura ClienteConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    private IQueryable<ClienteDto> Proyectar(IQueryable<Cliente> clientes) =>
        clientes.Select(c => new ClienteDto(c.Id, c.Tipo, c.TipoDoc, c.NumDoc, c.Nombres, c.Telefono, c.Email,
            c.FechaNacimiento, c.AceptaPromociones, c.ConsentimientoEn, c.UsuarioId,
            db.Usuarios.Where(u => u.Id == c.UsuarioId).Select(u => u.Nombre).FirstOrDefault(),
            c.AnonimizadoEn != null, c.CreadoEn, EF.Property<uint>(c, PropiedadVersion)));

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;

    /// <summary>
    /// RN-102: con DNI o RUC y sin nombre, se completa con la consulta (caché primero, RN-51). Registrar un cliente no es
    /// una venta: si no hay nombre que poner (no existe o el proveedor cayó sin caché), se le pide al usuario (422).
    /// Lo que escribe el usuario manda: con nombre, no se consulta. Fuera de cualquier transacción.
    /// </summary>
    private async Task<FichaCliente> FichaAsync(GuardarClienteRequest request, CancellationToken ct)
    {
        var tipoDoc = request.TieneDocumento ? request.TipoDoc : null;
        var numero = request.TieneDocumento ? request.NumeroLimpio : null;
        var nombres = request.Nombres?.Trim();

        if (string.IsNullOrEmpty(nombres) && tipoDoc is TipoDocumentoCliente.DNI or TipoDocumentoCliente.RUC)
        {
            var consulta = await documentos.BuscarAsync(tipoDoc.Value, numero!, ct);
            nombres = consulta switch
            {
                { Documento: { } documento } => documento.Nombre,
                { Resultado: ResultadoConsultaTipo.NoExiste } => throw new ReglaNegocioException(
                    $"El {tipoDoc} {numero} no existe: revisa el número o indica el nombre del cliente."),
                _ => throw new ReglaNegocioException(
                    "El servicio de consulta DNI/RUC no responde: indica el nombre del cliente."),
            };
        }

        return new FichaCliente(request.Tipo, tipoDoc, numero, nombres ?? string.Empty, request.Telefono, request.Email,
            request.FechaNacimiento, request.AceptaPromociones, request.UsuarioId);
    }

    /// <summary>
    /// RN-54 y RN-100, con mensaje claro. No basta para dos registros simultáneos: ahí responde el índice único (también 409).
    /// El colaborador se valida primero en la entidad (422), así que aquí solo se mira el usuario de un Colaborador.
    /// </summary>
    private async Task ValidarUnicosAsync(FichaCliente ficha, Guid? excepto, CancellationToken ct)
    {
        if (ficha.TipoDoc is { } tipoDoc && ficha.NumDoc is { } numero
            && await db.Clientes.AnyAsync(c => c.TipoDoc == tipoDoc && c.NumDoc == numero && c.Id != excepto, ct))
        {
            throw new ConflictoException($"Ya hay un cliente registrado con el {tipoDoc} {numero}.");
        }

        if (ficha.UsuarioId is not { } usuarioId || ficha.Tipo != TipoCliente.Colaborador)
        {
            return;
        }

        if (!await db.Usuarios.AnyAsync(u => u.Id == usuarioId, ct))
        {
            throw new NoEncontradoException("Usuario", usuarioId);
        }

        if (await db.Clientes.AnyAsync(c => c.UsuarioId == usuarioId && c.Id != excepto, ct))
        {
            throw new ConflictoException("Ese usuario ya está vinculado a otro colaborador.");
        }
    }
}
