using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RN-148: xmin como versión del rol. Es una columna de SISTEMA de PostgreSQL: Npgsql no genera SQL para esto en ninguna
    /// dirección (verificado con "dotnet ef migrations script"). Solo actualiza el modelo de EF.
    /// </summary>
    public partial class ConcurrenciaRol : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "roles",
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
                table: "roles");
        }
    }
}
