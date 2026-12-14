using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarSalonYPedidos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contadores_pedido",
                columns: table => new
                {
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    ultimo = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contadores_pedido", x => new { x.local_id, x.fecha });
                    table.ForeignKey(
                        name: "fk_contadores_pedido_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "mesas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    capacidad = table.Column<int>(type: "integer", nullable: false),
                    zona = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mesas", x => x.id);
                    table.CheckConstraint("ck_mesas_capacidad", "capacidad > 0");
                    table.ForeignKey(
                        name: "fk_mesas_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pedidos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mesa_id = table.Column<Guid>(type: "uuid", nullable: true),
                    mesero_id = table.Column<Guid>(type: "uuid", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    modo_division = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    descuento = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    observaciones = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    cerrado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    motivo_cancelacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pedidos", x => x.id);
                    table.CheckConstraint("ck_pedidos_descuento", "descuento >= 0");
                    table.CheckConstraint("ck_pedidos_motivo_cancelacion", "estado <> 'Cancelado' OR motivo_cancelacion IS NOT NULL");
                    table.CheckConstraint("ck_pedidos_salon_con_mesa", "tipo <> 'Salon' OR mesa_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_pedidos_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_mesas_mesa_id",
                        column: x => x.mesa_id,
                        principalTable: "mesas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_usuarios_mesero_id",
                        column: x => x.mesero_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pedido_detalles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pedido_id = table.Column<Guid>(type: "uuid", nullable: false),
                    producto_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    precio_unitario = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    nota = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    estado_cocina = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    listo_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    motivo_cancelacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pedido_detalles", x => x.id);
                    table.CheckConstraint("ck_pedido_detalles_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_pedido_detalles_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pedido_detalles_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_mesas_local_id_numero",
                table: "mesas",
                columns: new[] { "local_id", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalles_pedido_id",
                table: "pedido_detalles",
                column: "pedido_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalles_producto_id",
                table: "pedido_detalles",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_local_id_fecha_numero",
                table: "pedidos",
                columns: new[] { "local_id", "fecha", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_mesero_id",
                table: "pedidos",
                column: "mesero_id");

            migrationBuilder.CreateIndex(
                name: "ux_pedidos_mesa_activa",
                table: "pedidos",
                column: "mesa_id",
                unique: true,
                filter: "estado IN ('Abierto', 'PorCobrar')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contadores_pedido");

            migrationBuilder.DropTable(
                name: "pedido_detalles");

            migrationBuilder.DropTable(
                name: "pedidos");

            migrationBuilder.DropTable(
                name: "mesas");
        }
    }
}
