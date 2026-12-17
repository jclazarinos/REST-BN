using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarCaja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cuentas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pedido_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<short>(type: "smallint", nullable: false),
                    etiqueta = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    monto = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cuentas", x => x.id);
                    table.CheckConstraint("ck_cuentas_monto", "monto >= 0");
                    table.ForeignKey(
                        name: "fk_cuentas_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "turnos_caja",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cajero_id = table.Column<Guid>(type: "uuid", nullable: false),
                    monto_inicial = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    cerrado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    monto_esperado = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    monto_declarado = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    diferencia = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    observaciones = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_turnos_caja", x => x.id);
                    table.CheckConstraint("ck_turnos_caja_monto_inicial", "monto_inicial >= 0");
                    table.ForeignKey(
                        name: "fk_turnos_caja_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_turnos_caja_usuarios_cajero_id",
                        column: x => x.cajero_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cuenta_items",
                columns: table => new
                {
                    cuenta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pedido_detalle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cuenta_items", x => new { x.cuenta_id, x.pedido_detalle_id });
                    table.CheckConstraint("ck_cuenta_items_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_cuenta_items_cuentas_cuenta_id",
                        column: x => x.cuenta_id,
                        principalTable: "cuentas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cuenta_items_pedido_detalles_pedido_detalle_id",
                        column: x => x.pedido_detalle_id,
                        principalTable: "pedido_detalles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pagos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    cuenta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    turno_caja_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metodo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pagos", x => x.id);
                    table.CheckConstraint("ck_pagos_monto", "monto > 0");
                    table.ForeignKey(
                        name: "fk_pagos_cuentas_cuenta_id",
                        column: x => x.cuenta_id,
                        principalTable: "cuentas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pagos_turnos_caja_turno_caja_id",
                        column: x => x.turno_caja_id,
                        principalTable: "turnos_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cuenta_items_pedido_detalle_id",
                table: "cuenta_items",
                column: "pedido_detalle_id");

            migrationBuilder.CreateIndex(
                name: "ix_cuentas_pedido_id_numero",
                table: "cuentas",
                columns: new[] { "pedido_id", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pagos_cuenta_id",
                table: "pagos",
                column: "cuenta_id");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_turno_caja_id",
                table: "pagos",
                column: "turno_caja_id");

            migrationBuilder.CreateIndex(
                name: "ix_turnos_caja_local_id_creado_en",
                table: "turnos_caja",
                columns: new[] { "local_id", "creado_en" });

            migrationBuilder.CreateIndex(
                name: "ux_turnos_caja_cajero_abierto",
                table: "turnos_caja",
                column: "cajero_id",
                unique: true,
                filter: "cerrado_en IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cuenta_items");

            migrationBuilder.DropTable(
                name: "pagos");

            migrationBuilder.DropTable(
                name: "cuentas");

            migrationBuilder.DropTable(
                name: "turnos_caja");
        }
    }
}
