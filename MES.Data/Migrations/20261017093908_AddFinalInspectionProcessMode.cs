using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinalInspectionProcessMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "InspectionType",
                table: "FinalInspection",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessGroupId",
                table: "FinalInspection",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProcessName",
                table: "FinalInspection",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_ProcessGroupId",
                table: "FinalInspection",
                column: "ProcessGroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_FinalInspection_ProcessGroup_ProcessGroupId",
                table: "FinalInspection",
                column: "ProcessGroupId",
                principalTable: "ProcessGroup",
                principalColumn: "Id");

            // ==================== 数据迁移（2026-10-17） ====================
            // 口径：
            //   ①「成检」生产模式（ProcessName = AdditionalFinalInspection）= 终检/正式成检；
            //     其它检验生产模式 = 预检。
            //   ② 每个成品批次都有一条「成检」生产模式行，承载成品检验点（表检/内窥/水压/入库）。
            //      定尺族（Fixed/MultiFixed）：表检1 → 内窥2 → 水压3 → 入库4；
            //      非定尺（NonFixed/Range）：表检1 → 内窥2 → 入库3。
            //   ③ 成品检验点（表检）与成品入库从各非成检「成品规格行」迁到成检行。
            //   ④ 成检到料（MaterialReceiveCheck）统一挂到成检行；成检记录按生产模式回填。
            // 成品批次 = ManufacturingItem ∈ Finished / OrderFinished / SpecialDeliveryStatus（余料 Surplus 不算）。

            // 1) 生产模式配置显示名（幂等）
            migrationBuilder.Sql(@"
UPDATE ProcessDefinitions
SET ProcessName = N'成检',
    Remark      = N'成品检验生产模式（工段按批次长度状态自动填充）',
    UpdatedTime = SYSDATETIMEOFFSET(),
    UpdatedBy   = N'migration-20261017'
WHERE ProcessKey = N'AdditionalFinalInspection';
");

            // 2) 为缺「成检」行的成品批次补行（按批次长度状态预填工段）
            migrationBuilder.Sql(@"
INSERT INTO ProcessGroup
    (ProductionBatchId, SequenceNumber, ProcessName, ManufacturingSpec,
     Inspection, Endoscopy, HydrostaticPressure, Warehouse,
     CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT b.Id,
       ISNULL((SELECT MAX(p2.SequenceNumber) FROM ProcessGroup p2 WHERE p2.ProductionBatchId = b.Id), 0) + 1,
       N'AdditionalFinalInspection',
       b.Specification,
       1,
       2,
       CASE WHEN b.LengthStatus IN (N'Fixed', N'MultiFixed') THEN 3 ELSE NULL END,
       CASE WHEN b.LengthStatus IN (N'Fixed', N'MultiFixed') THEN 4 ELSE 3 END,
       SYSDATETIMEOFFSET(), N'migration-20261017', SYSDATETIMEOFFSET(), N'migration-20261017'
FROM ProductionBatch b
WHERE b.ManufacturingItem IN (N'Finished', N'OrderFinished', N'SpecialDeliveryStatus')
  AND NOT EXISTS (SELECT 1 FROM ProcessGroup p
                  WHERE p.ProductionBatchId = b.Id
                    AND p.ProcessName = N'AdditionalFinalInspection');
");

            // 3) 清空非成检「成品规格行」上的表检/入库（已迁到成检行）
            migrationBuilder.Sql(@"
UPDATE p
SET Inspection  = NULL,
    Warehouse   = NULL,
    UpdatedTime = SYSDATETIMEOFFSET(),
    UpdatedBy   = N'migration-20261017'
FROM ProcessGroup p
JOIN ProductionBatch b ON b.Id = p.ProductionBatchId
WHERE b.ManufacturingItem IN (N'Finished', N'OrderFinished', N'SpecialDeliveryStatus')
  AND p.ProcessName <> N'AdditionalFinalInspection'
  AND p.ManufacturingSpec = b.Specification
  AND (p.Inspection IS NOT NULL OR p.Warehouse IS NOT NULL);
");

            // 4) 修补存量成检行缺失的工段（定尺族补内窥/水压并后移入库；非定尺补内窥）
            migrationBuilder.Sql(@"
UPDATE p
SET Endoscopy           = p.Warehouse,
    HydrostaticPressure = p.Warehouse + 1,
    Warehouse           = p.Warehouse + 2,
    UpdatedTime         = SYSDATETIMEOFFSET(),
    UpdatedBy           = N'migration-20261017'
FROM ProcessGroup p
JOIN ProductionBatch b ON b.Id = p.ProductionBatchId
WHERE p.ProcessName = N'AdditionalFinalInspection'
  AND b.LengthStatus IN (N'Fixed', N'MultiFixed')
  AND p.Endoscopy IS NULL
  AND p.HydrostaticPressure IS NULL
  AND p.Warehouse IS NOT NULL;

UPDATE p
SET Endoscopy   = p.Warehouse,
    Warehouse   = p.Warehouse + 1,
    UpdatedTime = SYSDATETIMEOFFSET(),
    UpdatedBy   = N'migration-20261017'
FROM ProcessGroup p
JOIN ProductionBatch b ON b.Id = p.ProductionBatchId
WHERE p.ProcessName = N'AdditionalFinalInspection'
  AND b.LengthStatus IN (N'NonFixed', N'Range')
  AND p.Endoscopy IS NULL
  AND p.Warehouse IS NOT NULL;
");

            // 5) 成检到料改指成检行（类型=正式成检，序号按 9 个检验项取最大）
            migrationBuilder.Sql(@"
UPDATE m
SET ProcessGroupId = g.Id,
    ProcessName    = N'AdditionalFinalInspection',
    InspectionType = N'FormalInspection',
    SequenceNumber = ISNULL((SELECT MAX(v) FROM (VALUES
                        (g.PMIInspection), (g.Inspection), (g.Dimension), (g.Endoscopy),
                        (g.HydrostaticPressure), (g.UnderwaterPneumatic), (g.EddyCurrent),
                        (g.Ultrasonic), (g.PortColoring)) t(v)), 0),
    UpdatedTime    = SYSDATETIMEOFFSET(),
    UpdatedBy      = N'migration-20261017'
FROM MaterialReceiveCheck m
JOIN ProcessGroup g
  ON g.ProductionBatchId = m.ProductionBatchId
 AND g.ProcessName = N'AdditionalFinalInspection';
");

            // 6) 终检记录回填成检行
            migrationBuilder.Sql(@"
UPDATE f
SET ProcessGroupId = g.Id,
    ProcessName    = g.ProcessName,
    UpdatedTime    = SYSDATETIMEOFFSET(),
    UpdatedBy      = N'migration-20261017'
FROM FinalInspection f
JOIN ProductionBatch b ON b.Id = f.ProductionBatchId
JOIN ProcessGroup g
  ON g.ProductionBatchId = b.Id
 AND g.ProcessName = N'AdditionalFinalInspection'
WHERE f.InspectionType = N'FormalInspection';
");

            // 7) 预检记录回填实际生产模式行（优先批次成品规格行，其次最后一行）
            migrationBuilder.Sql(@"
UPDATE f
SET ProcessGroupId = x.Id,
    ProcessName    = x.ProcessName,
    UpdatedTime    = SYSDATETIMEOFFSET(),
    UpdatedBy      = N'migration-20261017'
FROM FinalInspection f
JOIN ProductionBatch b ON b.Id = f.ProductionBatchId
CROSS APPLY (
    SELECT TOP 1 p.Id, p.ProcessName
    FROM ProcessGroup p
    WHERE p.ProductionBatchId = f.ProductionBatchId
      AND p.ProcessName <> N'AdditionalFinalInspection'
    ORDER BY CASE WHEN p.ManufacturingSpec = b.Specification THEN 0 ELSE 1 END,
             p.SequenceNumber DESC
) x
WHERE f.InspectionType = N'PreInspection';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 说明：本迁移含不可逆的数据搬迁（成检行插入 / 表检与入库清空 / 成检到料改指 /
            // 成检记录回填）。Down 仅回滚表结构，数据需从备份恢复。
            migrationBuilder.DropForeignKey(
                name: "FK_FinalInspection_ProcessGroup_ProcessGroupId",
                table: "FinalInspection");

            migrationBuilder.DropIndex(
                name: "IX_FinalInspection_ProcessGroupId",
                table: "FinalInspection");

            migrationBuilder.DropColumn(
                name: "ProcessGroupId",
                table: "FinalInspection");

            migrationBuilder.DropColumn(
                name: "ProcessName",
                table: "FinalInspection");

            migrationBuilder.AlterColumn<string>(
                name: "InspectionType",
                table: "FinalInspection",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);
        }
    }
}
