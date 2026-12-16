using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarCodigoRolBase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "codigo",
                table: "roles",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            // RN-112, escrito a mano: los roles base que ya existen reciben su código por su nombre ACTUAL. Los códigos son
            // los de SemillaSeguridad.RolesBase, copiados aquí a propósito (una migración no debe depender del código vivo).
            // Si un dueño ya renombró alguno, queda sin código y el arranque lo avisa en el log.
            migrationBuilder.Sql("""
                UPDATE roles SET codigo = 'administrador_local' WHERE es_sistema AND nombre = 'Administrador de local';
                UPDATE roles SET codigo = 'mesero' WHERE es_sistema AND nombre = 'Mesero';
                UPDATE roles SET codigo = 'cocinero' WHERE es_sistema AND nombre = 'Cocinero';
                UPDATE roles SET codigo = 'cajero' WHERE es_sistema AND nombre = 'Cajero';
                """);

            migrationBuilder.CreateIndex(
                name: "ux_roles_codigo",
                table: "roles",
                column: "codigo",
                unique: true,
                filter: "codigo IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_roles_codigo_sistema",
                table: "roles",
                sql: "codigo IS NULL OR es_sistema");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_roles_codigo",
                table: "roles");

            migrationBuilder.DropCheckConstraint(
                name: "ck_roles_codigo_sistema",
                table: "roles");

            migrationBuilder.DropColumn(
                name: "codigo",
                table: "roles");
        }
    }
}
