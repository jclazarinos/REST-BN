using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarAjustesDeCaja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ajustes_caja",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    turno_caja_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pago_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metodo_origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    metodo_destino = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    registrado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ajustes_caja", x => x.id);
                    table.CheckConstraint("ck_ajustes_caja_metodos", "metodo_origen <> metodo_destino");
                    table.CheckConstraint("ck_ajustes_caja_monto", "monto > 0");
                    table.ForeignKey(
                        name: "fk_ajustes_caja_pagos_pago_id",
                        column: x => x.pago_id,
                        principalTable: "pagos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ajustes_caja_turnos_caja_turno_caja_id",
                        column: x => x.turno_caja_id,
                        principalTable: "turnos_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ajustes_caja_usuarios_registrado_por_id",
                        column: x => x.registrado_por_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ajustes_caja_registrado_por_id",
                table: "ajustes_caja",
                column: "registrado_por_id");

            migrationBuilder.CreateIndex(
                name: "ix_ajustes_caja_turno_caja_id",
                table: "ajustes_caja",
                column: "turno_caja_id");

            migrationBuilder.CreateIndex(
                name: "ux_ajustes_caja_pago",
                table: "ajustes_caja",
                column: "pago_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ajustes_caja");
        }
    }
}
