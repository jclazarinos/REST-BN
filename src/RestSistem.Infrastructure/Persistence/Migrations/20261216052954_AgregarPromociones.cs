using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarPromociones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cliente_id",
                table: "pedidos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "promocion_id",
                table: "pedidos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promocion_publico",
                table: "pedidos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promocion_tipo",
                table: "pedidos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "promocion_valor",
                table: "pedidos",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "promociones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    tipo_descuento = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    valor = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    dirigida_a = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_promociones", x => x.id);
                    table.CheckConstraint("ck_promociones_valor", "valor > 0 AND (tipo_descuento <> 'Porcentaje' OR valor <= 100)");
                    table.CheckConstraint("ck_promociones_vigencia", "vigente_hasta IS NULL OR vigente_hasta >= vigente_desde");
                });

            migrationBuilder.CreateTable(
                name: "promocion_locales",
                columns: table => new
                {
                    promocion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_promocion_locales", x => new { x.promocion_id, x.local_id });
                    table.ForeignKey(
                        name: "fk_promocion_locales_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_promocion_locales_promociones_promocion_id",
                        column: x => x.promocion_id,
                        principalTable: "promociones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_cliente_id",
                table: "pedidos",
                column: "cliente_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_promocion_id",
                table: "pedidos",
                column: "promocion_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pedidos_promocion",
                table: "pedidos",
                sql: "(promocion_id IS NULL AND promocion_tipo IS NULL AND promocion_valor IS NULL AND promocion_publico IS NULL) OR (promocion_id IS NOT NULL AND promocion_tipo IS NOT NULL AND promocion_valor IS NOT NULL AND promocion_publico IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_promocion_locales_local_id",
                table: "promocion_locales",
                column: "local_id");

            migrationBuilder.CreateIndex(
                name: "ix_promociones_activa_vigente_desde",
                table: "promociones",
                columns: new[] { "activa", "vigente_desde" });

            migrationBuilder.AddForeignKey(
                name: "fk_pedidos_clientes_cliente_id",
                table: "pedidos",
                column: "cliente_id",
                principalTable: "clientes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_pedidos_promociones_promocion_id",
                table: "pedidos",
                column: "promocion_id",
                principalTable: "promociones",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_pedidos_clientes_cliente_id",
                table: "pedidos");

            migrationBuilder.DropForeignKey(
                name: "fk_pedidos_promociones_promocion_id",
                table: "pedidos");

            migrationBuilder.DropTable(
                name: "promocion_locales");

            migrationBuilder.DropTable(
                name: "promociones");

            migrationBuilder.DropIndex(
                name: "ix_pedidos_cliente_id",
                table: "pedidos");

            migrationBuilder.DropIndex(
                name: "ix_pedidos_promocion_id",
                table: "pedidos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pedidos_promocion",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "cliente_id",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "promocion_id",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "promocion_publico",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "promocion_tipo",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "promocion_valor",
                table: "pedidos");
        }
    }
}
