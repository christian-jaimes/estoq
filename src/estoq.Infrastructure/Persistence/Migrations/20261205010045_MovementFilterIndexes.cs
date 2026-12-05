using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Estoq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MovementFilterIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_user_id",
                table: "stock_movements");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_movement_type_created_at",
                table: "stock_movements",
                columns: new[] { "movement_type", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_user_id_created_at",
                table: "stock_movements",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_movement_type_created_at",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_stock_movements_user_id_created_at",
                table: "stock_movements");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_user_id",
                table: "stock_movements",
                column: "user_id");
        }
    }
}
