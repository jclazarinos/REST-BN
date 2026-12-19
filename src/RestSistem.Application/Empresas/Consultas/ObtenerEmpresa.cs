using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Empresas.Consultas;

/// <summary>CU-63 (ver). No hay id: es la única empresa (RN-128).</summary>
public sealed record ObtenerEmpresaQuery : IQuery<EmpresaDto>;

/// <summary>RN-114: solo lee. Sin configurar aún: 404.</summary>
internal sealed class ObtenerEmpresaHandler(ILecturaDb db) : IQueryHandler<ObtenerEmpresaQuery, EmpresaDto>
{
    public async ValueTask<EmpresaDto> Handle(ObtenerEmpresaQuery query, CancellationToken ct) =>
        await db.Empresas.Select(EmpresaDto.Proyeccion).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException("Empresa", "única");
}
