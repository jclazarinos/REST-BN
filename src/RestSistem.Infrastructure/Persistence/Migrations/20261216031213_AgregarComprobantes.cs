using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarComprobantes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "comprobantes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cuenta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    serie = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    correlativo = table.Column<int>(type: "integer", nullable: false),
                    cliente_tipo_doc = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    cliente_num_doc = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    cliente_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    cliente_direccion = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    descuento = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    op_gravada = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    igv = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo_anulacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    estado_sunat = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    entorno_sunat = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    enlace_pdf = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    hash = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_comprobantes", x => x.id);
                    table.CheckConstraint("ck_comprobantes_factura_ruc", "tipo <> 'Factura' OR (cliente_tipo_doc = 'RUC' AND cliente_num_doc IS NOT NULL)");
                    table.CheckConstraint("ck_comprobantes_montos", "total >= 0 AND descuento >= 0 AND op_gravada >= 0 AND igv >= 0");
                    table.CheckConstraint("ck_comprobantes_motivo_anulacion", "estado <> 'Anulado' OR motivo_anulacion IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_comprobantes_cuentas_cuenta_id",
                        column: x => x.cuenta_id,
                        principalTable: "cuentas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_comprobantes_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "series_comprobante",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    local_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    serie = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    ultimo_correlativo = table.Column<int>(type: "integer", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_series_comprobante", x => x.id);
                    table.CheckConstraint("ck_series_comprobante_ultimo_correlativo", "ultimo_correlativo >= 0");
                    table.ForeignKey(
                        name: "fk_series_comprobante_locales_local_id",
                        column: x => x.local_id,
                        principalTable: "locales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "comprobante_detalles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    comprobante_id = table.Column<Guid>(type: "uuid", nullable: false),
                    descripcion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    precio_unitario = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_comprobante_detalles", x => x.id);
                    table.CheckConstraint("ck_comprobante_detalles_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_comprobante_detalles_comprobantes_comprobante_id",
                        column: x => x.comprobante_id,
                        principalTable: "comprobantes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "comprobante_envios",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    comprobante_id = table.Column<Guid>(type: "uuid", nullable: false),
                    intento = table.Column<short>(type: "smallint", nullable: false),
                    operacion = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    entorno = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    codigo_respuesta = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    mensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    solicitud = table.Column<string>(type: "jsonb", nullable: false),
                    respuesta = table.Column<string>(type: "jsonb", nullable: true),
                    enviado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_comprobante_envios", x => x.id);
                    table.ForeignKey(
                        name: "fk_comprobante_envios_comprobantes_comprobante_id",
                        column: x => x.comprobante_id,
                        principalTable: "comprobantes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_comprobante_detalles_comprobante_id",
                table: "comprobante_detalles",
                column: "comprobante_id");

            migrationBuilder.CreateIndex(
                name: "ix_comprobante_envios_comprobante_id_intento",
                table: "comprobante_envios",
                columns: new[] { "comprobante_id", "intento" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_comprobantes_local_id_creado_en",
                table: "comprobantes",
                columns: new[] { "local_id", "creado_en" });

            migrationBuilder.CreateIndex(
                name: "ix_comprobantes_serie_correlativo",
                table: "comprobantes",
                columns: new[] { "serie", "correlativo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_comprobantes_cuenta_vigente",
                table: "comprobantes",
                column: "cuenta_id",
                unique: true,
                filter: "tipo IN ('Boleta', 'Factura') AND estado = 'Emitido'");

            migrationBuilder.CreateIndex(
                name: "ix_series_comprobante_local_id_tipo",
                table: "series_comprobante",
                columns: new[] { "local_id", "tipo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_series_comprobante_serie",
                table: "series_comprobante",
                column: "serie",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "comprobante_detalles");

            migrationBuilder.DropTable(
                name: "comprobante_envios");

            migrationBuilder.DropTable(
                name: "series_comprobante");

            migrationBuilder.DropTable(
                name: "comprobantes");
        }
    }
}
