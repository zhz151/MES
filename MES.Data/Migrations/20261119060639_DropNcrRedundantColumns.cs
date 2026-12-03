using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropNcrRedundantColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlantGrade",
                table: "Ncr");

            migrationBuilder.DropColumn(
                name: "Specification",
                table: "Ncr");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "Ncr");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlantGrade",
                table: "Ncr",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Specification",
                table: "Ncr",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "Ncr",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 回填：按生产批号从生产批次取回三列（批号在 ProductionBatch 上唯一）
            migrationBuilder.Sql(@"
UPDATE n
SET n.WorkOrderNo  = b.WorkOrderNo,
    n.PlantGrade   = b.PlantGrade,
    n.Specification = b.Specification
FROM Ncr n
INNER JOIN ProductionBatch b ON b.ProductionBatchNo = n.ProductionBatchNo;");
        }
    }
}
