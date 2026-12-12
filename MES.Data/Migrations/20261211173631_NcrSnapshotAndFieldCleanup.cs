using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class NcrSnapshotAndFieldCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. 已删除 NcrStatus.Pending：存量「待处理」状态归入「处理中」（改列前先改数据，避免读列时枚举解析失败）
            migrationBuilder.Sql(
                "UPDATE [Ncr] SET [Status] = 'Processing' WHERE [Status] = 'Pending';");

            // 2. 删除废弃字段（结果判定 / 操作日期 / 追责完结 / 来源检验项目）
            migrationBuilder.DropColumn(name: "ActionResult", table: "Ncr");
            migrationBuilder.DropColumn(name: "OperationDate", table: "Ncr");
            migrationBuilder.DropColumn(name: "PersonIsCompleted", table: "Ncr");
            migrationBuilder.DropColumn(name: "SourceInspectionItem", table: "Ncr");

            // 3. 新增存档快照列（工单号 / 厂内牌号 / 规格）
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
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 4. 存量回填：按生产批号从 ProductionBatch 取当前值作为初始快照（此后不随批次修改而变）
            migrationBuilder.Sql(@"
UPDATE n
SET n.[WorkOrderNo]   = b.[WorkOrderNo],
    n.[PlantGrade]    = b.[PlantGrade],
    n.[Specification] = b.[Specification]
FROM [Ncr] n
INNER JOIN [ProductionBatch] b ON b.[ProductionBatchNo] = n.[ProductionBatchNo];");

            // 5. 删除已移除枚举值 NcrStatus.Pending 的显示配置行（幂等，存量库可能残留）
            migrationBuilder.Sql(
                "DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = 'NcrStatus' AND [Value] = 'Pending';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PlantGrade", table: "Ncr");
            migrationBuilder.DropColumn(name: "Specification", table: "Ncr");
            migrationBuilder.DropColumn(name: "WorkOrderNo", table: "Ncr");

            migrationBuilder.AddColumn<string>(
                name: "SourceInspectionItem",
                table: "Ncr",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PersonIsCompleted",
                table: "Ncr",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "OperationDate",
                table: "Ncr",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActionResult",
                table: "Ncr",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
