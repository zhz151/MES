using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractOrderRequiredRecoveryRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RequiredRecoveryRate",
                table: "SubcontractOrder",
                type: "decimal(5,1)",
                nullable: false,
                defaultValue: 96.5m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RequiredRecoveryRate",
                table: "SubcontractOrder");
        }
    }
}
