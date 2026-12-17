using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RN-73: xmin como token de concurrencia de pedidos. xmin es una columna de SISTEMA de PostgreSQL (existe en
    /// toda fila): Npgsql no genera SQL para este AddColumn ni para el DropColumn (verificado con
    /// "dotnet ef migrations script" en ambas direcciones). Solo actualiza el modelo de EF.
    /// </summary>
    public partial class ConcurrenciaPedido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "pedidos",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                table: "pedidos");
        }
    }
}
