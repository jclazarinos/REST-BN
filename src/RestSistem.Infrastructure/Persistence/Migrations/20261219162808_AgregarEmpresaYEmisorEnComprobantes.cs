using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarEmpresaYEmisorEnComprobantes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "emisor_domicilio_fiscal",
                table: "comprobantes",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "emisor_nombre_comercial",
                table: "comprobantes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "emisor_razon_social",
                table: "comprobantes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "emisor_ruc",
                table: "comprobantes",
                type: "character varying(11)",
                maxLength: 11,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "establecimiento_codigo",
                table: "comprobantes",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "establecimiento_direccion",
                table: "comprobantes",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "empresa",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ruc = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    razon_social = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    nombre_comercial = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    domicilio_fiscal = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_empresa", x => x.id);
                    table.CheckConstraint("ck_empresa_ruc", "ruc ~ '^[0-9]{11}$'");
                });

            // RN-128: una sola empresa. Escrito a mano (EF no modela un índice sobre una expresión constante): todas las
            // filas tendrían la misma clave (true), así la BD rechaza una segunda aunque dos dueños guarden a la vez.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_empresa_unica ON empresa ((true));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "empresa");

            migrationBuilder.DropColumn(
                name: "emisor_domicilio_fiscal",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "emisor_nombre_comercial",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "emisor_razon_social",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "emisor_ruc",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "establecimiento_codigo",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "establecimiento_direccion",
                table: "comprobantes");
        }
    }
}
