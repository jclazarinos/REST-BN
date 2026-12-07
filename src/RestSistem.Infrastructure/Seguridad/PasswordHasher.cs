using Microsoft.AspNetCore.Identity;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Infrastructure.Seguridad;

/// <summary>
/// Adaptador sobre el PasswordHasher de ASP.NET Core Identity (PBKDF2 + salt, 100k iteraciones).
/// No escribir algoritmos de hash propios.
/// </summary>
internal sealed class PasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<object> _hasher = new();
    private static readonly object Usuario = new();

    public string Hash(string password) => _hasher.HashPassword(Usuario, password);

    public bool Verificar(string hash, string password) =>
        _hasher.VerifyHashedPassword(Usuario, hash, password) != PasswordVerificationResult.Failed;
}
