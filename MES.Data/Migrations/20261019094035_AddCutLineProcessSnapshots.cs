using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCutLineProcessSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManufacturingSpec",
                table: "ProductionRecordCutLine",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessGroupId",
                table: "ProductionRecordCutLine",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ProcessName",
                table: "ProductionRecordCutLine",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            // 幂等回填存量：从父记录（ProductionRecord）取生产模式快照，只补尚未写入的行
            migrationBuilder.Sql(@"
UPDATE cl
SET cl.ProcessGroupId = pr.ProcessGroupId,
    cl.ProcessName = pr.ProcessName,
    cl.ManufacturingSpec = pr.ManufacturingSpec
FROM [ProductionRecordCutLine] AS cl
INNER JOIN [ProductionRecord] AS pr ON pr.[Id] = cl.[ProductionRecordId]
WHERE cl.ProcessGroupId = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_Batch_Process",
                table: "ProductionRecordCutLine",
                columns: new[] { "ProductionBatchNo", "ProcessGroupId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductionRecordCutLine_Batch_Process",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropColumn(
                name: "ManufacturingSpec",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropColumn(
                name: "ProcessGroupId",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropColumn(
                name: "ProcessName",
                table: "ProductionRecordCutLine");
        }
    }
}
