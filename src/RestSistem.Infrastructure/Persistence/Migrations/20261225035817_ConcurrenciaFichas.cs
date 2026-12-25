using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// RN-150: xmin como versión de productos, mesas, locales y promociones. Es una columna de SISTEMA de PostgreSQL: Npgsql no
    /// genera SQL para esto en ninguna dirección (verificado con "dotnet ef migrations script"). Solo actualiza el modelo de EF.
    /// </summary>
    public partial class ConcurrenciaFichas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "promociones",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "productos",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "mesas",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "locales",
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
                table: "promociones");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "productos");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "mesas");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "locales");
        }
    }
}
