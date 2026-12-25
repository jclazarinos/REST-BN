using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RN-142: xmin como versión de la ficha del cliente. Es una columna de SISTEMA de PostgreSQL: Npgsql no genera SQL
    /// para esto en ninguna dirección (verificado con "dotnet ef migrations script"). Solo actualiza el modelo de EF.
    /// </summary>
    public partial class ConcurrenciaCliente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "clientes",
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
                table: "clientes");
        }
    }
}
