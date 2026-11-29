using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Adapters.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class DropAskStatusError : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "error",
                table: "asks");

            migrationBuilder.DropColumn(
                name: "status",
                table: "asks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "error",
                table: "asks",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "asks",
                type: "text",
                nullable: true);
        }
    }
}
