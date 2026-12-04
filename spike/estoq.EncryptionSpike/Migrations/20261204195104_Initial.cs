using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Estoq.EncryptionSpike.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "variants",
                columns: table => new
                {
                    variant_id = table.Column<string>(type: "TEXT", nullable: false),
                    sku = table.Column<string>(type: "TEXT", nullable: false),
                    variant_name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variants", x => x.variant_id);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                columns: table => new
                {
                    movement_id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    variant_id = table.Column<string>(type: "TEXT", nullable: false),
                    movement_date = table.Column<string>(type: "TEXT", nullable: false),
                    movement_type = table.Column<string>(type: "TEXT", nullable: false),
                    movement_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    reference_id = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stock_movements", x => x.movement_id);
                    table.ForeignKey(
                        name: "FK_stock_movements_variants_variant_id",
                        column: x => x.variant_id,
                        principalTable: "variants",
                        principalColumn: "variant_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_stock_movements_movement_date",
                table: "stock_movements",
                column: "movement_date");

            migrationBuilder.CreateIndex(
                name: "IX_stock_movements_variant_id_movement_date",
                table: "stock_movements",
                columns: new[] { "variant_id", "movement_date" });

            migrationBuilder.CreateIndex(
                name: "IX_variants_sku",
                table: "variants",
                column: "sku",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stock_movements");

            migrationBuilder.DropTable(
                name: "variants");
        }
    }
}
