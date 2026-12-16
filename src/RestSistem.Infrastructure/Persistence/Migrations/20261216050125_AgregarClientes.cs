using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarClientes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clientes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tipo_doc = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    num_doc = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    nombres = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    telefono = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    email = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    fecha_nacimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    acepta_promociones = table.Column<bool>(type: "boolean", nullable: false),
                    consentimiento_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    anonimizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clientes", x => x.id);
                    table.CheckConstraint("ck_clientes_consentimiento", "(acepta_promociones AND consentimiento_en IS NOT NULL) OR (NOT acepta_promociones AND fecha_nacimiento IS NULL)");
                    table.CheckConstraint("ck_clientes_documento", "(tipo_doc IS NULL) = (num_doc IS NULL)");
                    table.CheckConstraint("ck_clientes_usuario_colaborador", "usuario_id IS NULL OR tipo = 'Colaborador'");
                    table.ForeignKey(
                        name: "fk_clientes_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ux_clientes_documento",
                table: "clientes",
                columns: new[] { "tipo_doc", "num_doc" },
                unique: true,
                filter: "num_doc IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_clientes_usuario",
                table: "clientes",
                column: "usuario_id",
                unique: true,
                filter: "usuario_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "clientes");
        }
    }
}
