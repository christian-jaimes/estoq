using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Estoq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductImageName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "image_name",
                table: "product_images",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "image_name",
                table: "product_images");
        }
    }
}
