using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestSistem.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IdsGeneradosPorLaEntidad : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Vacía a propósito: Id pasa a ValueGeneratedNever (lo genera Entidad). No cambia ninguna columna,
            // solo el modelo de EF; la migración existe para que el snapshot quede al día.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
