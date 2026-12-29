using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddYieldRateToPurchaseAndSubcontract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProcessStatusRemark",
                table: "SubcontractReturnItem");

            migrationBuilder.AddColumn<decimal>(
                name: "YieldRate",
                table: "SubcontractReturnItem",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "YieldRate",
                table: "PurchaseOrder",
                type: "decimal(5,2)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "YieldRate",
                table: "SubcontractReturnItem");

            migrationBuilder.DropColumn(
                name: "YieldRate",
                table: "PurchaseOrder");

            migrationBuilder.AddColumn<string>(
                name: "ProcessStatusRemark",
                table: "SubcontractReturnItem",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }
    }
}
