using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchStandardGrade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StandardGrade",
                table: "ProductionBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 存量回填：按工单号（字符串快照）关联 WorkOrder.StandardGrade（「非工单」批次无工单来源，不回填）
            migrationBuilder.Sql(@"
UPDATE pb
SET pb.StandardGrade = (
    SELECT TOP 1 wo.StandardGrade
    FROM WorkOrder wo
    WHERE wo.WorkOrderNo = pb.WorkOrderNo
      AND wo.StandardGrade IS NOT NULL
      AND LTRIM(RTRIM(wo.StandardGrade)) <> N''
)
FROM ProductionBatch pb
WHERE pb.WorkOrderNo IS NOT NULL
  AND pb.WorkOrderNo <> N''
  AND pb.WorkOrderNo <> N'非工单'
  AND EXISTS (
    SELECT 1 FROM WorkOrder wo
    WHERE wo.WorkOrderNo = pb.WorkOrderNo
      AND wo.StandardGrade IS NOT NULL
      AND LTRIM(RTRIM(wo.StandardGrade)) <> N''
  );
");

            // 工艺卡打印列配置：工单信息行2 新增「标准牌号」（ColumnIndex 14 原为空位，位于工厂牌号 15 之前）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM ProcessCardColumnDefinitions WHERE BlockKey = N'WorkOrder' AND FieldKey = N'StandardGrade')
BEGIN
    INSERT INTO ProcessCardColumnDefinitions (BlockKey, FieldKey, Label, Visible, RowIndex, ColumnIndex, ColumnWeight, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'WorkOrder', N'StandardGrade', N'标准牌号', 1, 2, 14, 4, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
END
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM ProcessCardColumnDefinitions
WHERE BlockKey = N'WorkOrder' AND FieldKey = N'StandardGrade';
");

            migrationBuilder.DropColumn(
                name: "StandardGrade",
                table: "ProductionBatch");
        }
    }
}
