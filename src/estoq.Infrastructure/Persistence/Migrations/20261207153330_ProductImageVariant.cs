using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Estoq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductImageVariant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "variant_id",
                table: "product_images",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_images_variant_id",
                table: "product_images",
                column: "variant_id");

            migrationBuilder.AddForeignKey(
                name: "fk_product_images_variant_id",
                table: "product_images",
                column: "variant_id",
                principalTable: "product_variants",
                principalColumn: "variant_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_product_images_variant_id",
                table: "product_images");

            migrationBuilder.DropIndex(
                name: "ix_product_images_variant_id",
                table: "product_images");

            migrationBuilder.DropColumn(
                name: "variant_id",
                table: "product_images");
        }
    }
}
