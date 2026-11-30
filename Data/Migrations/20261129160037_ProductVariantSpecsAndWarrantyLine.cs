using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TechZone.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProductVariantSpecsAndWarrantyLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OrderDetailId",
                table: "WarrantyClaims",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ram",
                table: "ProductVariants",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rom",
                table: "ProductVariants",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WarrantyClaims_OrderDetailId",
                table: "WarrantyClaims",
                column: "OrderDetailId");

            migrationBuilder.Sql("""
                WITH Config(ProductName, VariantName, Ram, Rom) AS (VALUES
                    ('Xiaomi 15 5G', 'Đen / 256GB', '12GB', '256GB'),
                    ('Xiaomi 15 5G', 'Trắng / 256GB', '12GB', '256GB'),
                    ('Xiaomi 15 5G', 'Đen / 512GB', '12GB', '512GB'),
                    ('iPhone 15 Pro', 'Titan Tự nhiên / 256GB', '8GB', '256GB'),
                    ('iPhone 15 Pro', 'Titan Đen / 256GB', '8GB', '256GB'),
                    ('iPhone 15 Pro', 'Titan Tự nhiên / 512GB', '8GB', '512GB'),
                    ('Laptop ASUS TUF Gaming F15', '8GB / 512GB', '8GB', '512GB SSD'),
                    ('Laptop ASUS TUF Gaming F15', '16GB / 512GB', '16GB', '512GB SSD')
                )
                UPDATE ProductVariants AS v
                SET (Ram, Rom) = (
                    SELECT c.Ram, c.Rom FROM Config AS c
                    JOIN Products AS p ON p.Ten = c.ProductName
                    WHERE p.Id = v.ProductId AND c.VariantName = v.TenBienThe
                );
                """);

            migrationBuilder.Sql("""
                UPDATE WarrantyClaims
                SET OrderDetailId = (
                    SELECT MIN(d.Id) FROM OrderDetails AS d
                    WHERE d.OrderId = WarrantyClaims.OrderId AND d.ProductId = WarrantyClaims.ProductId
                    HAVING COUNT(*) = 1
                );
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_WarrantyClaims_OrderDetails_OrderDetailId",
                table: "WarrantyClaims",
                column: "OrderDetailId",
                principalTable: "OrderDetails",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WarrantyClaims_OrderDetails_OrderDetailId",
                table: "WarrantyClaims");

            migrationBuilder.DropIndex(
                name: "IX_WarrantyClaims_OrderDetailId",
                table: "WarrantyClaims");

            migrationBuilder.DropColumn(
                name: "OrderDetailId",
                table: "WarrantyClaims");

            migrationBuilder.DropColumn(
                name: "Ram",
                table: "ProductVariants");

            migrationBuilder.DropColumn(
                name: "Rom",
                table: "ProductVariants");
        }
    }
}
