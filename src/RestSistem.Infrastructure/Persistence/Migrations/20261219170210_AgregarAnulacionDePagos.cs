using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarAnulacionDePagos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "anulado_en",
                table: "pagos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "anulado_por_id",
                table: "pagos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "motivo_anulacion",
                table: "pagos",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pagos_anulado_por_id",
                table: "pagos",
                column: "anulado_por_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pagos_anulacion",
                table: "pagos",
                sql: "(anulado_en IS NULL AND anulado_por_id IS NULL AND motivo_anulacion IS NULL) OR (anulado_en IS NOT NULL AND anulado_por_id IS NOT NULL AND motivo_anulacion IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_pagos_usuarios_anulado_por_id",
                table: "pagos",
                column: "anulado_por_id",
                principalTable: "usuarios",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_pagos_usuarios_anulado_por_id",
                table: "pagos");

            migrationBuilder.DropIndex(
                name: "ix_pagos_anulado_por_id",
                table: "pagos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pagos_anulacion",
                table: "pagos");

            migrationBuilder.DropColumn(
                name: "anulado_en",
                table: "pagos");

            migrationBuilder.DropColumn(
                name: "anulado_por_id",
                table: "pagos");

            migrationBuilder.DropColumn(
                name: "motivo_anulacion",
                table: "pagos");
        }
    }
}
