using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarEnvioACocina : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "pedido_detalle_id",
                table: "movimientos_inventario",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "pantalla_cocina",
                table: "locales",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_inventario_pedido_detalle_id",
                table: "movimientos_inventario",
                column: "pedido_detalle_id");

            migrationBuilder.AddForeignKey(
                name: "fk_movimientos_inventario_pedido_detalles_pedido_detalle_id",
                table: "movimientos_inventario",
                column: "pedido_detalle_id",
                principalTable: "pedido_detalles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // RN-162: la pantalla nace apagada también en los locales que ya existen. Lo que estaba en la cola queda Listo;
            // si no, nadie podría marcarlo y el mozo no podría entregarlo ni delivery despacharlo.
            migrationBuilder.Sql("""
                UPDATE pedido_detalles SET estado_cocina = 'Listo', listo_en = now(), actualizado_en = now()
                WHERE estado_cocina IN ('Pendiente', 'EnPreparacion');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_movimientos_inventario_pedido_detalles_pedido_detalle_id",
                table: "movimientos_inventario");

            migrationBuilder.DropIndex(
                name: "ix_movimientos_inventario_pedido_detalle_id",
                table: "movimientos_inventario");

            migrationBuilder.DropColumn(
                name: "pedido_detalle_id",
                table: "movimientos_inventario");

            migrationBuilder.DropColumn(
                name: "pantalla_cocina",
                table: "locales");
        }
    }
}
