using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExtractConfigToDedicatedForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BufferDays",
                table: "ProcessCycleDefaults",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "InspectionFixedDays",
                table: "ProcessCycleDefaults",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // 1) 交期排程天数：全局参数 WorkOrderDays 的 2 键并入「周期-默认天数」单行（无行时保持默认 1）
            migrationBuilder.Sql(@"
UPDATE [ProcessCycleDefaults] SET [BufferDays] = ISNULL((
    SELECT TOP 1 CAST([ParamValue] AS int) FROM [ConfigParameters]
    WHERE [Category] = N'WorkOrderDays' AND [ParamKey] = N'BufferDays'), 1);
UPDATE [ProcessCycleDefaults] SET [InspectionFixedDays] = ISNULL((
    SELECT TOP 1 CAST([ParamValue] AS int) FROM [ConfigParameters]
    WHERE [Category] = N'WorkOrderDays' AND [ParamKey] = N'InspectionFixedDays'), 1);
");

            migrationBuilder.CreateTable(
                name: "AttachmentRetentionConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    BatchSize = table.Column<int>(type: "int", nullable: false),
                    ProductionRecordYears = table.Column<int>(type: "int", nullable: false),
                    QualityInspectionYears = table.Column<int>(type: "int", nullable: false),
                    InspectionPatrolYears = table.Column<int>(type: "int", nullable: false),
                    NonconformingFeedbackYears = table.Column<int>(type: "int", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttachmentRetentionConfigs", x => x.Id);
                });

            // 2) 附件保留期：全局参数 AttachmentRetention 的 6 键 → 单行（无旧配置时取实体默认值）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [AttachmentRetentionConfigs])
BEGIN
    INSERT INTO [AttachmentRetentionConfigs]
        ([Enabled], [BatchSize], [ProductionRecordYears], [QualityInspectionYears],
         [InspectionPatrolYears], [NonconformingFeedbackYears], [Remark],
         [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    SELECT
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'Enabled' THEN [ParamValue] END), 1) AS bit),
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'BatchSize' THEN [ParamValue] END), 200) AS int),
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'ProductionRecordYears' THEN [ParamValue] END), 1) AS int),
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'QualityInspectionYears' THEN [ParamValue] END), 1) AS int),
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'InspectionPatrolYears' THEN [ParamValue] END), 1) AS int),
        CAST(ISNULL(MAX(CASE WHEN [ParamKey] = N'NonconformingFeedbackYears' THEN [ParamValue] END), 5) AS int),
        NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
    FROM [ConfigParameters] WHERE [Category] = N'AttachmentRetention';
END
");

            // 3) 删除已迁出的旧配置行（WorkOrderDays 2 键 + AttachmentRetention 6 键）
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters] WHERE [Category] IN (N'WorkOrderDays', N'AttachmentRetention');
");

            // 4) 补齐 ProductionThreshold 原仅写在代码默认值里的 3 键（幂等）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold' AND [ParamKey] = N'ProcessInspectionNeedAdjustRatio')
    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'ProcessInspectionNeedAdjustRatio', 0.03, N'过程检需调整判定偏差比率(理论成品支偏差>此比率判定需调整)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold' AND [ParamKey] = N'CutDoubtRatio')
    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'CutDoubtRatio', 0.05, N'定尺切割疑问判定偏差比率', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold' AND [ParamKey] = N'DefectRateAlarmRatio')
    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'DefectRateAlarmRatio', 0.03, N'次品率告警比率', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
");

            // 5) WarehouseThreshold 一揽子 11 键按消费域拆三类（顺序不可颠倒：先摘出采购/委外，余下即工单侧）
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters] SET [Category] = N'PurchaseThreshold', [CategoryDisplay] = N'物料-采购阈值'
WHERE [Category] = N'WarehouseThreshold' AND [ParamKey] LIKE N'Purchase%';

UPDATE [ConfigParameters] SET [Category] = N'SubcontractThreshold', [CategoryDisplay] = N'物料-委外阈值', [Context] = N'物料'
WHERE [Category] = N'WarehouseThreshold'
  AND ([ParamKey] LIKE N'Subcontract%' OR [ParamKey] = N'OutsourceRecoveryRatio');

UPDATE [ConfigParameters] SET [Category] = N'WorkOrderWarehouseThreshold', [CategoryDisplay] = N'工单-入库完结阈值'
WHERE [Category] = N'WarehouseThreshold'
  AND [ParamKey] IN (N'CompleteRatio', N'CompleteDeviation', N'CompleteOverRatio');
");

            // 6) DefaultValue 语义修正为 BatchSequence（该类目实际只存生产批号最大序号）
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters] SET [Category] = N'BatchSequence' WHERE [Category] = N'DefaultValue';
");

            // 7) 用料测算 6 类目显示名统一「工单-用料测算·」分区（类目代码不变；按 Category 匹配，不依赖历史 display 文本）
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·计划系数'   WHERE [Category] = N'MaterialPlanRatio';
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·尺寸公差'   WHERE [Category] = N'DimensionTolerance';
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·改制系数'   WHERE [Category] = N'ReworkRatio';
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·长度默认值' WHERE [Category] = N'LengthDefault';
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·状态阈值'   WHERE [Category] = N'MaterialPlanStatus';
UPDATE [ConfigParameters] SET [CategoryDisplay] = N'工单-用料测算·执行容差'   WHERE [Category] = N'MaterialPlanTolerance';
");

            // 8) seed 与真库值对齐（仅当仍是旧 seed 值时才改，保护手工调过的现场值）
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters] SET [ParamValue] = 22 WHERE [Category] = N'DateBucket' AND [ParamKey] = N'Bucket3' AND [ParamValue] = 30;
UPDATE [ConfigParameters] SET [ParamValue] = 30 WHERE [Category] = N'DateBucket' AND [ParamKey] = N'Bucket4' AND [ParamValue] = 45;
UPDATE [ConfigParameters] SET [ParamValue] = 45 WHERE [Category] = N'DateBucket' AND [ParamKey] = N'Bucket5' AND [ParamValue] = 60;
UPDATE [ConfigParameters] SET [ParamValue] = 0  WHERE [Category] = N'UrgencyThreshold' AND [ParamKey] = N'APlus' AND [ParamValue] = 7;
UPDATE [ConfigParameters] SET [ParamValue] = -5 WHERE [Category] = N'UrgencyThreshold' AND [ParamKey] = N'A'     AND [ParamValue] = -3;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 逆操作：先回写配置行，再删表/删列
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold'
  AND [ParamKey] IN (N'ProcessInspectionNeedAdjustRatio', N'CutDoubtRatio', N'DefectRateAlarmRatio');

UPDATE [ConfigParameters] SET [Category] = N'WarehouseThreshold'
WHERE [Category] IN (N'WorkOrderWarehouseThreshold', N'PurchaseThreshold', N'SubcontractThreshold');
UPDATE [ConfigParameters] SET [Category] = N'DefaultValue' WHERE [Category] = N'BatchSequence';

INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT N'AttachmentRetention', N'系统-附件保留期', N'系统', x.[K], x.[V], NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
FROM [AttachmentRetentionConfigs]
CROSS APPLY (VALUES
    (N'Enabled', CAST([Enabled] AS decimal(18,4))),
    (N'BatchSize', CAST([BatchSize] AS decimal(18,4))),
    (N'ProductionRecordYears', CAST([ProductionRecordYears] AS decimal(18,4))),
    (N'QualityInspectionYears', CAST([QualityInspectionYears] AS decimal(18,4))),
    (N'InspectionPatrolYears', CAST([InspectionPatrolYears] AS decimal(18,4))),
    (N'NonconformingFeedbackYears', CAST([NonconformingFeedbackYears] AS decimal(18,4)))
) AS x([K], [V]);

INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT N'WorkOrderDays', N'工单-交期排程天数', N'工单', N'BufferDays', CAST([BufferDays] AS decimal(18,4)), N'原料锁定缓冲天数', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
FROM [ProcessCycleDefaults];
INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT N'WorkOrderDays', N'工单-交期排程天数', N'工单', N'InspectionFixedDays', CAST([InspectionFixedDays] AS decimal(18,4)), N'成品检验固定天数', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
FROM [ProcessCycleDefaults];
");

            migrationBuilder.DropTable(
                name: "AttachmentRetentionConfigs");

            migrationBuilder.DropColumn(
                name: "BufferDays",
                table: "ProcessCycleDefaults");

            migrationBuilder.DropColumn(
                name: "InspectionFixedDays",
                table: "ProcessCycleDefaults");
        }
    }
}
