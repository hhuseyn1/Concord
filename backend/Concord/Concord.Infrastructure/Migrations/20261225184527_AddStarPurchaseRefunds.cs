using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Concord.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStarPurchaseRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DisputedStars",
                table: "StarPurchase",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RefundedStars",
                table: "StarPurchase",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_StarPurchase_StripePaymentIntentId",
                table: "StarPurchase",
                column: "StripePaymentIntentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StarPurchase_StripePaymentIntentId",
                table: "StarPurchase");

            migrationBuilder.DropColumn(
                name: "DisputedStars",
                table: "StarPurchase");

            migrationBuilder.DropColumn(
                name: "RefundedStars",
                table: "StarPurchase");
        }
    }
}
