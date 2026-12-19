using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

/// <summary>
/// RN-128: una sola fila. La BD lo garantiza con el índice único ux_empresa_unica sobre una expresión constante, que EF
/// no modela: está escrito a mano en la migración AgregarEmpresaYEmisorEnComprobantes (como ex_reservas_mesa_horario).
/// </summary>
internal sealed class EmpresaConfiguration : IEntityTypeConfiguration<Empresa>
{
    public void Configure(EntityTypeBuilder<Empresa> builder)
    {
        builder.ToTable("empresa", t => t.HasCheckConstraint("ck_empresa_ruc", "ruc ~ '^[0-9]{11}$'"));

        builder.Property(e => e.Ruc).HasMaxLength(Empresa.RucLength).IsRequired();
        builder.Property(e => e.RazonSocial).HasMaxLength(Empresa.RazonSocialMaxLength).IsRequired();
        builder.Property(e => e.NombreComercial).HasMaxLength(Empresa.NombreComercialMaxLength);
        builder.Property(e => e.DomicilioFiscal).HasMaxLength(Empresa.DomicilioFiscalMaxLength).IsRequired();
    }
}
