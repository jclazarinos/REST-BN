using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarEntregas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "entregas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pedido_id = table.Column<Guid>(type: "uuid", nullable: false),
                    direccion = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    referencia = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    nombre_contacto = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    telefono_contacto = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    proveedor = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    costo_envio = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo_fallo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    despachado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    entregado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_entregas", x => x.id);
                    table.CheckConstraint("ck_entregas_costo_envio", "costo_envio >= 0");
                    table.CheckConstraint("ck_entregas_motivo_fallo", "estado <> 'Fallido' OR motivo_fallo IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_entregas_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_entregas_pedido_id",
                table: "entregas",
                column: "pedido_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "entregas");
        }
    }
}
