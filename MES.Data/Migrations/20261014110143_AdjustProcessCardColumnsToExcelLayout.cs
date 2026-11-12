using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 工艺卡打印列布局对齐 Excel「生产工艺流转卡」：按 Excel 各区块字段，调整 ProcessCardColumnDefinitions 的
    /// 显隐 / 所属区块 / 行 / 列序 / 列宽，并补齐 Excel 有、MES 缺的 4 列（内模规、热处理温度、热处理保温、交态附录）。
    /// 纯数据迁移（无 DDL），幂等可重跑（UPDATE 自带条件、INSERT 前置 IF NOT EXISTS）。
    /// </summary>
    public partial class AdjustProcessCardColumnsToExcelLayout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ========== 1. 批次基本信息 ==========
            // Excel「基础信息」无 生产类型/制造状态/创建人 三项 → 隐藏。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Visible] = 0
                WHERE [BlockKey] = N'BatchInfo' AND [FieldKey] IN (N'ProductionType', N'ManufacturingStatus', N'CreatedBy');
                """);

            // 「质量要求」独立区块取消：备注2/备注3 并入「批次基本信息」第 3 行（对齐 Excel「备注要求」与其它信息同区）。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [BlockKey] = N'BatchInfo', [RowIndex] = 3, [ColumnIndex] = 21, [ColumnWeight] = 2
                WHERE [BlockKey] = N'Quality' AND [FieldKey] = N'Remark2';

                UPDATE [ProcessCardColumnDefinitions]
                SET [BlockKey] = N'BatchInfo', [RowIndex] = 3, [ColumnIndex] = 22, [ColumnWeight] = 10
                WHERE [BlockKey] = N'Quality' AND [FieldKey] = N'Remark3';
                """);

            // ========== 2. 投料信息 ==========
            // Excel「投料信息」无 仓库批/来料单位/投料类型/有效原料支数/有效原料重量 → 隐藏。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Visible] = 0
                WHERE [BlockKey] = N'Warehouse'
                  AND [FieldKey] IN (N'SourceBatchNo', N'SourceName', N'InputType', N'CurrentValidQty', N'CurrentValidWeight');
                """);

            // ========== 3. 工单信息 ==========
            // 隐藏：工单号/签订日期/业务员/技术要求（MES 独有）、最小长度/最大长度/总项次数/明细。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Visible] = 0
                WHERE [BlockKey] = N'WorkOrder'
                  AND [FieldKey] IN (N'WorkOrderNo', N'SignDate', N'Salesman', N'TechnicalRequirements',
                                     N'MinLength', N'MaxLength', N'TotalItemCount', N'ItemDetails');
                """);

            // 行2/行3 列序重排，为新列「交态附录」在第 2 行末（外径壁厚公差已迁至技术要求的同类信息）腾出 22 位。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [ColumnIndex] = CASE [FieldKey]
                    WHEN N'LengthStatus'   THEN 17
                    WHEN N'TotalQuantity'  THEN 18
                    WHEN N'TotalMeters'    THEN 19
                    WHEN N'TotalWeight'    THEN 20
                    WHEN N'DeliveryState'  THEN 21
                    WHEN N'MinLength'      THEN 23
                    WHEN N'MaxLength'      THEN 24
                    WHEN N'TotalItemCount' THEN 25
                    WHEN N'ItemDetails'    THEN 26
                    ELSE [ColumnIndex] END
                WHERE [BlockKey] = N'WorkOrder'
                  AND [FieldKey] IN (N'LengthStatus', N'TotalQuantity', N'TotalMeters', N'TotalWeight', N'DeliveryState',
                                     N'MinLength', N'MaxLength', N'TotalItemCount', N'ItemDetails');
                """);

            // 新增「交态附录」（Excel 订单信息 W 列；数据源 = 工单 WorkOrder.DeliveryStateAppendix）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] = N'DeliveryStateAppendix')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WorkOrder', N'DeliveryStateAppendix', N'交态附录', 1, 2, 22, 4, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);

            // ========== 4. 技术要求 ==========
            // 隐藏：表面质量/直线度/椭圆度/表检/射线探伤（Excel「终检要求」无此 5 项）。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Visible] = 0
                WHERE [BlockKey] = N'TechReq'
                  AND [FieldKey] IN (N'SurfaceQuality', N'Straightness', N'Ovality', N'SurfaceInspection', N'RadiographicTest');
                """);

            // ========== 5. 工序组 ==========
            // 基础列扩至 10 列（新增 内模规/热处理温度/热处理保温），故整区块列序按
            // 「Excel 加工信息列序 = StandardWorkDays.DisplayOrder」重排：基础列 1..10，生产工段 11..38，检验项 39..47。
            // 制造长度/备注 Excel「加工信息」无对应列 → 隐藏。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Visible] = 0
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] IN (N'ManufacturingLength', N'Remark');
                """);

            migrationBuilder.Sql("""
                UPDATE d
                SET d.[ColumnIndex] = v.[ColumnIndex]
                FROM [ProcessCardColumnDefinitions] AS d
                INNER JOIN (VALUES
                    -- 基础列
                    (N'ProcessName', 1),
                    (N'ManufacturingSpec', 2),
                    (N'OuterDiameterTolerance', 4),
                    (N'WallThicknessTolerance', 5),
                    (N'CuttingTreatment', 6),
                    (N'ManufacturingLength', 9),
                    (N'Remark', 10),
                    -- 生产工段（按 StandardWorkDays.DisplayOrder）
                    (N'ColdRollDraw', 11),
                    (N'ColdDraw', 12),
                    (N'OtherDeformation', 13),
                    (N'OilPipeCut', 14),
                    (N'Degrease', 15),
                    (N'EmulsionWash', 16),
                    (N'UltrasonicWash', 17),
                    (N'ClothPolish', 18),
                    (N'Solution', 19),
                    (N'BrightAnnealing', 20),
                    (N'Straighten', 21),
                    (N'ThicknessMeasure', 22),
                    (N'Cut2', 23),
                    (N'Cut', 24),
                    (N'Pickle', 25),
                    (N'OuterPolish', 26),
                    (N'InnerPolish', 27),
                    (N'OuterSpotGrinding', 28),
                    (N'InnerGrinding', 29),
                    (N'WeldingHead', 30),
                    (N'Welding', 31),
                    (N'Lubrication', 32),
                    (N'SandBlasting', 33),
                    (N'ShotBlasting', 34),
                    (N'Packing', 35),
                    (N'Warehouse', 36),
                    (N'Extra1', 37),
                    (N'Extra2', 38),
                    -- 检验项（按 InspectionItemDefs.Ordered，恒排生产工段之后）
                    (N'PMIInspection', 39),
                    (N'Inspection', 40),
                    (N'Dimension', 41),
                    (N'Endoscopy', 42),
                    (N'HydrostaticPressure', 43),
                    (N'UnderwaterPneumatic', 44),
                    (N'EddyCurrent', 45),
                    (N'Ultrasonic', 46),
                    (N'PortColoring', 47)
                ) AS v([FieldKey], [ColumnIndex]) ON v.[FieldKey] = d.[FieldKey]
                WHERE d.[BlockKey] = N'ProcessGroup';
                """);

            // 新增 3 列：内模规（3 位）/ 热处理温度（7 位）/ 热处理保温（8 位）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'InnerDieSpec')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'InnerDieSpec', N'内模规', 1, 1, 3, 3, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'HeatTreatmentTemp')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'HeatTreatmentTemp', N'热处理温度', 1, 1, 7, 3, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'HeatTreatmentSoak')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'HeatTreatmentSoak', N'热处理保温', 1, 1, 8, 3, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);

            // 新增 3 个工段列（2026-09-27 扩键空间时未落配置表：冷拔 12 / 其它变形 13 / 切头尾 23）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'ColdDraw')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'ColdDraw', N'冷拔', 1, 1, 12, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OtherDeformation')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'OtherDeformation', N'其它变形', 1, 1, 13, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Cut2')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ProcessGroup', N'Cut2', N'切头尾', 1, 1, 23, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯布局数据迁移，不提供回退（布局配置可由页面「格式设置」随时调整）。
        }
    }
}
