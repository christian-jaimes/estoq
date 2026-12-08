using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Estoq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedMasterColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "department",
                table: "product_types");

            migrationBuilder.DropColumn(
                name: "finish",
                table: "colors");

            migrationBuilder.DropColumn(
                name: "slug",
                table: "categories");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "department",
                table: "product_types",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "finish",
                table: "colors",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "slug",
                table: "categories",
                type: "TEXT",
                nullable: true);
        }
    }
}
