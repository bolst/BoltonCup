using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoltonCup.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTournamentVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_visible",
                schema: "core",
                table: "tournaments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Existing tournaments are already public; only new ones start hidden.
            migrationBuilder.Sql("UPDATE core.tournaments SET is_visible = TRUE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_visible",
                schema: "core",
                table: "tournaments");
        }
    }
}
