using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInspectionTypeAndKeyQptByProcessGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ① 先加新列（QPT 唯一键改为「批次 + 生产模式行」）
            migrationBuilder.AddColumn<int>(
                name: "ProcessGroupId",
                table: "QualityProcessTracking",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ProcessName",
                table: "QualityProcessTracking",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // ② 来源到料 ID 降级为可空（一行按生产模式行聚合，不再一一对应到料）
            migrationBuilder.AlterColumn<int>(
                name: "MaterialReceiveCheckId",
                table: "QualityProcessTracking",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            // ③ 由来源到料行回填生产模式（逐行幂等）
            migrationBuilder.Sql(@"
UPDATE q
SET q.[ProcessGroupId] = m.[ProcessGroupId],
    q.[ProcessName]    = m.[ProcessName]
FROM [QualityProcessTracking] q
INNER JOIN [MaterialReceiveCheck] m ON m.[Id] = q.[MaterialReceiveCheckId]
WHERE q.[ProcessGroupId] = 0;");

            // ④ 清理无法归属生产模式行的孤儿读模型行（来源到料已删除；真库 1 行）
            migrationBuilder.Sql(@"
DELETE FROM [QualityProcessTracking] WHERE [ProcessGroupId] = 0;");

            // ⑤ 拆掉旧唯一键与三表 InspectionType 列（成检类型改由生产模式名称推导，不落库）
            migrationBuilder.DropIndex(
                name: "UK_QPT_ProductionBatchType",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "InspectionType",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "InspectionType",
                table: "MaterialReceiveCheck");

            migrationBuilder.DropColumn(
                name: "InspectionType",
                table: "FinalInspection");

            // ⑥ 新唯一键：同一批次下每个生产模式行只允许一行读模型
            migrationBuilder.CreateIndex(
                name: "UK_QPT_BatchProcessGroup",
                table: "QualityProcessTracking",
                columns: new[] { "ProductionBatchId", "ProcessGroupId" },
                unique: true);

            // ⑦ 枚举显示配置改名：InspectionType → InspectionStage（值不变，存量配置不丢）
            migrationBuilder.Sql(@"
UPDATE [EnumDisplayDefinitions]
SET [EnumKey] = N'InspectionStage',
    [UpdatedTime] = SYSDATETIMEOFFSET(),
    [UpdatedBy] = N'migration-20261018'
WHERE [EnumKey] = N'InspectionType';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_QPT_BatchProcessGroup",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "ProcessGroupId",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "ProcessName",
                table: "QualityProcessTracking");

            migrationBuilder.AlterColumn<int>(
                name: "MaterialReceiveCheckId",
                table: "QualityProcessTracking",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionType",
                table: "QualityProcessTracking",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionType",
                table: "MaterialReceiveCheck",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionType",
                table: "FinalInspection",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_QPT_ProductionBatchType",
                table: "QualityProcessTracking",
                columns: new[] { "ProductionBatchId", "InspectionType" },
                unique: true,
                filter: "[InspectionType] IS NOT NULL");

            migrationBuilder.Sql(@"
UPDATE [EnumDisplayDefinitions]
SET [EnumKey] = N'InspectionType',
    [UpdatedTime] = SYSDATETIMEOFFSET(),
    [UpdatedBy] = N'migration-20261018'
WHERE [EnumKey] = N'InspectionStage';");
        }
    }
}
