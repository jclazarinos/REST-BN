using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarTiemposDeCocina : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "entregado_en",
                table: "pedido_detalles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "iniciado_en",
                table: "pedido_detalles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalles_en_curso",
                table: "pedido_detalles",
                columns: new[] { "estado_cocina", "creado_en" },
                filter: "estado_cocina IN ('Pendiente', 'EnPreparacion', 'Listo')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pedido_detalles_en_curso",
                table: "pedido_detalles");

            migrationBuilder.DropColumn(
                name: "entregado_en",
                table: "pedido_detalles");

            migrationBuilder.DropColumn(
                name: "iniciado_en",
                table: "pedido_detalles");
        }
    }
}
