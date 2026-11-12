using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowMultipleBatchWeighingPerDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_BatchWeighing_Batch_Group",
                table: "BatchWeighing");

            migrationBuilder.CreateIndex(
                name: "UK_BatchWeighing_Batch_Group_Date",
                table: "BatchWeighing",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "WeighDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_BatchWeighing_Batch_Group_Date",
                table: "BatchWeighing");

            migrationBuilder.CreateIndex(
                name: "UK_BatchWeighing_Batch_Group",
                table: "BatchWeighing",
                columns: new[] { "ProductionBatchId", "ProcessGroupId" },
                unique: true);
        }
    }
}
