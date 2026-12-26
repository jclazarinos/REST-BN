using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarCajaDeAperturaAlPedido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "turno_apertura_id",
                table: "pedidos",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_turno_apertura_id",
                table: "pedidos",
                column: "turno_apertura_id");

            migrationBuilder.AddForeignKey(
                name: "fk_pedidos_turnos_caja_turno_apertura_id",
                table: "pedidos",
                column: "turno_apertura_id",
                principalTable: "turnos_caja",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_pedidos_turnos_caja_turno_apertura_id",
                table: "pedidos");

            migrationBuilder.DropIndex(
                name: "ix_pedidos_turno_apertura_id",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "turno_apertura_id",
                table: "pedidos");
        }
    }
}
