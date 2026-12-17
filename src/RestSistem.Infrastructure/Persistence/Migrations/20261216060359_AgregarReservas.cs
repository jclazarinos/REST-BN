using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarReservas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reservas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cliente_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mesa_id = table.Column<Guid>(type: "uuid", nullable: true),
                    inicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fin = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    personas = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nota = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    motivo_cancelacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    pedido_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservas", x => x.id);
                    table.CheckConstraint("ck_reservas_atendida_con_pedido", "(estado = 'Atendida') = (pedido_id IS NOT NULL)");
                    table.CheckConstraint("ck_reservas_motivo", "motivo_cancelacion IS NULL OR estado = 'Cancelada'");
                    table.CheckConstraint("ck_reservas_personas", "personas BETWEEN 1 AND 50");
                    table.CheckConstraint("ck_reservas_rango", "fin > inicio");
                    table.ForeignKey(
                        name: "fk_reservas_clientes_cliente_id",
                        column: x => x.cliente_id,
                        principalTable: "clientes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservas_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservas_mesas_mesa_id",
                        column: x => x.mesa_id,
                        principalTable: "mesas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservas_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_reservas_cliente_id",
                table: "reservas",
                column: "cliente_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservas_local_id_inicio",
                table: "reservas",
                columns: new[] { "local_id", "inicio" });

            migrationBuilder.CreateIndex(
                name: "ix_reservas_mesa_id",
                table: "reservas",
                column: "mesa_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservas_pedido_id",
                table: "reservas",
                column: "pedido_id");

            // RN-108, escrito a mano: EF no sabe declarar restricciones de exclusión. Dos reservas ACTIVAS de la misma mesa
            // no pueden tener rangos [inicio, fin) que se crucen ('[)': una puede empezar justo cuando termina otra).
            // Un índice único compara valores iguales; EXCLUDE compara con cualquier operador, aquí && (se solapan).
            // btree_gist permite usar "=" sobre uuid dentro de un índice GiST. Viene con PostgreSQL (contrib).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql("""
                ALTER TABLE reservas ADD CONSTRAINT ex_reservas_mesa_horario
                EXCLUDE USING gist (mesa_id WITH =, tstzrange(inicio, fin, '[)') WITH &&)
                WHERE (mesa_id IS NOT NULL AND estado IN ('Pendiente', 'Confirmada'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // La restricción de exclusión cae con su tabla. La extensión btree_gist se deja: no estorba y otra tabla
            // podría usarla.
            migrationBuilder.DropTable(
                name: "reservas");
        }
    }
}
