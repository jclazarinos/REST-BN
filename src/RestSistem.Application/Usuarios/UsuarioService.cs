using Microsoft.EntityFrameworkCore;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Usuarios;

public interface IUsuarioService
{
    Task<ResultadoPaginado<UsuarioDto>> ListarAsync(ListarUsuariosQuery query, CancellationToken ct);
    Task<UsuarioDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<UsuarioDto> CrearAsync(CrearUsuarioRequest request, CancellationToken ct);
}

internal sealed class UsuarioService(IAppDbContext db, IPasswordHasher passwordHasher) : IUsuarioService
{
    public async Task<ResultadoPaginado<UsuarioDto>> ListarAsync(ListarUsuariosQuery query, CancellationToken ct)
    {
        var q = db.Usuarios.AsNoTracking();
        if (query.Rol is { } rol)
        {
            q = q.Where(u => u.Rol == rol);
        }

        return await q
            .OrderBy(u => u.Nombre)
            .Select(u => new UsuarioDto(u.Id, u.Nombre, u.Email, u.Rol, u.Activo, u.CreadoEn))
            .PaginarAsync(query, ct);
    }

    public async Task<UsuarioDto> ObtenerAsync(Guid id, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NoEncontradoException("Usuario", id);
        return UsuarioDto.Desde(usuario);
    }

    public async Task<UsuarioDto> CrearAsync(CrearUsuarioRequest request, CancellationToken ct)
    {
        var email = Usuario.NormalizarEmail(request.Email);
        if (await db.Usuarios.AnyAsync(u => u.Email == email, ct))
        {
            throw new ConflictoException($"Ya existe un usuario con el email '{email}'.");
        }

        var usuario = new Usuario
        {
            Nombre = request.Nombre.Trim(),
            Email = email,
            Rol = request.Rol,
        };
        usuario.PasswordHash = passwordHasher.Hash(request.Password);

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);
        return UsuarioDto.Desde(usuario);
    }
}
