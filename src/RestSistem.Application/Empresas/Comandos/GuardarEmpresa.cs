using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Empresas.Comandos;

/// <summary>CU-63 (guardar). RN-116: el Request es el cuerpo HTTP tal cual.</summary>
public sealed record GuardarEmpresaCommand(GuardarEmpresaRequest Datos) : ICommand<EmpresaDto>;

/// <summary>
/// RN-128: crea la empresa si no existe y si no actualiza la única fila. Si dos dueños la crean a la vez, el índice único
/// ux_empresa_unica rechaza la segunda (409, "El registro ya existe."). Los comprobantes ya emitidos no cambian (RN-127).
/// </summary>
internal sealed class GuardarEmpresaHandler(IAppDbContext db) : ICommandHandler<GuardarEmpresaCommand, EmpresaDto>
{
    public async ValueTask<EmpresaDto> Handle(GuardarEmpresaCommand command, CancellationToken ct)
    {
        var datos = command.Datos;
        var ruc = datos.Ruc.Trim();
        var razonSocial = datos.RazonSocial.Trim();
        var nombreComercial = string.IsNullOrWhiteSpace(datos.NombreComercial) ? null : datos.NombreComercial.Trim();
        var domicilio = datos.DomicilioFiscal.Trim();

        // Con tracking: se va a modificar.
        var empresa = await db.Empresas.FirstOrDefaultAsync(ct);
        if (empresa is null)
        {
            empresa = new Empresa { Ruc = ruc, RazonSocial = razonSocial, NombreComercial = nombreComercial, DomicilioFiscal = domicilio };
            db.Empresas.Add(empresa);
        }
        else
        {
            empresa.Ruc = ruc;
            empresa.RazonSocial = razonSocial;
            empresa.NombreComercial = nombreComercial;
            empresa.DomicilioFiscal = domicilio;
        }

        await db.SaveChangesAsync(ct); // RN-115
        return EmpresaDto.Desde(empresa);
    }
}
