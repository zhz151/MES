using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddThresholdConfigs : Migration
    {
        /// <summary>
        /// 配置化阈值键补齐（2026-12-16 硬编码配置化改造）。
        /// 纯数据迁移：幂等插入各类目新增配置键（已存在则不覆盖），不涉及任何 DDL。
        /// - PackagingThreshold / WarehouseThreshold / EquipmentThreshold / SchedulingThreshold /
        ///   NotificationThreshold / OrderThreshold / ShiftThreshold：新增类目。
        /// - NumberingRule：单据编号流水号位数 11 键。
        /// - SubcontractThreshold：委外默认回收率 / 收回进度条完成阈值 / 待穿孔缺少量下限。
        /// - PurchaseThreshold：采购默认交货天数。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- ===== PackagingThreshold（仓库-包装入库阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'PackagingThreshold' AND [ParamKey] = 'WeightTolerance')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('PackagingThreshold', '仓库-包装入库阈值', '仓库', 'WeightTolerance', 0.05, '包装入库重量比较容差(kg)：入库容量校验与候选「已入完」判定共用', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== WarehouseThreshold（仓库-仓库阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'WarehouseThreshold' AND [ParamKey] = 'InboundCompleteProgressWindow')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('WarehouseThreshold', '仓库-仓库阈值', '仓库', 'InboundCompleteProgressWindow', 4, '普通入库完成判定进度窗口：批次当前进度距路线末端不超过该工位数即视为收尾阶段', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== EquipmentThreshold（设备-设备阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'PhotoMaxPerRecord')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('EquipmentThreshold', '设备-设备阈值', '设备', 'PhotoMaxPerRecord', 4, '维修记录照片张数上限（按记录计数，默认 4）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'DefaultInspectionCycleDays')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('EquipmentThreshold', '设备-设备阈值', '设备', 'DefaultInspectionCycleDays', 7, '新建设备默认点检周期(天)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'DefaultMaintCycleDays')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('EquipmentThreshold', '设备-设备阈值', '设备', 'DefaultMaintCycleDays', 30, '新建设备默认保养周期(天)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== SchedulingThreshold（排程-排程阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'SchedulingThreshold' AND [ParamKey] = 'ColdRollNearDays')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('SchedulingThreshold', '排程-排程阈值', '排程', 'ColdRollNearDays', 6, '冷轧排程「近期」窗口(天)：PositionDiff ≤ 此值视为近期', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== NotificationThreshold（系统-通知阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NotificationThreshold' AND [ParamKey] = 'WorkOrderChangedDedupeHours')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NotificationThreshold', '系统-通知阈值', '系统', 'WorkOrderChangedDedupeHours', 24, '工单变更通知去重窗口(小时)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NotificationThreshold' AND [ParamKey] = 'OrderChangedDedupeMinutes')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NotificationThreshold', '系统-通知阈值', '系统', 'OrderChangedDedupeMinutes', 5, '订单变更通知去重窗口(分钟)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== OrderThreshold（订单-订单阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'OrderThreshold' AND [ParamKey] = 'ThroughputWindowMonths')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('OrderThreshold', '订单-订单阈值', '订单', 'ThroughputWindowMonths', 12, '投料产出总况默认统计月数（近 N 个月）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== ShiftThreshold（系统-班次阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ShiftThreshold' AND [ParamKey] = 'DayShiftStartHour')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ShiftThreshold', '系统-班次阈值', '系统', 'DayShiftStartHour', 6, '白班开始时刻(0~23 时)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ShiftThreshold' AND [ParamKey] = 'MiddleShiftStartHour')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ShiftThreshold', '系统-班次阈值', '系统', 'MiddleShiftStartHour', 18, '中班开始时刻(0~23 时)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== NumberingRule（系统-单据编号规则，仅流水号位数）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'PurchaseOrderSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'PurchaseOrderSeqDigits', 3, '采购订单号流水号位数（CG+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'SubcontractOrderSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'SubcontractOrderSeqDigits', 3, '委外订单号流水号位数（WW+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'SubcontractFinishedSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'SubcontractFinishedSeqDigits', 3, '委外制成品单号流水号位数（WZ+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'EntrustedProcessingSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'EntrustedProcessingSeqDigits', 2, '受托加工单号流水号位数（JG+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'EntrustedInventorySeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'EntrustedInventorySeqDigits', 3, '受托加工台账单号流水号位数（DW+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'WarehouseInboundSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'WarehouseInboundSeqDigits', 3, '仓库入库号流水号位数（CK+yyMMdd+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'EquipmentSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'EquipmentSeqDigits', 3, '设备编号流水号位数（EQ-+流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'EquipmentOrderSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'EquipmentOrderSeqDigits', 3, '设备域单据编号流水号位数（点检 DJ- / 保养 BY- / 维修 WX-）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'ArchiveSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'ArchiveSeqDigits', 4, '档案编码流水号位数（客户 CU / 供应商 SU / 委外单位 WV）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'BatchNoSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'BatchNoSeqDigits', 4, '生产批号流水号位数（yyMM-流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] = 'CertificateSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('NumberingRule', '系统-单据编号规则', '系统', 'CertificateSeqDigits', 2, '质量证明书编号流水号位数（订单号-流水）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== SubcontractThreshold（物料-委外阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'SubcontractThreshold' AND [ParamKey] = 'PiercingMissingMinDisplayKg')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('SubcontractThreshold', '物料-委外阈值', '物料', 'PiercingMissingMinDisplayKg', 0.5, '圆钢待穿孔缺少量进表下限(kg)：缺少量小于此值不列入待穿孔表并显示', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'SubcontractThreshold' AND [ParamKey] = 'DefaultRecoveryRate')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('SubcontractThreshold', '物料-委外阈值', '物料', 'DefaultRecoveryRate', 96.5, '工段委外新建/编辑默认要求回收率(%)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'SubcontractThreshold' AND [ParamKey] = 'RecoveryProgressCompleteThreshold')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('SubcontractThreshold', '物料-委外阈值', '物料', 'RecoveryProgressCompleteThreshold', 95, '工段委外收回进度条完成阈值(%)：已收回重量÷发出重量×100 ≥ 此值进度条显示完成', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');

                -- ===== PurchaseThreshold（物料-采购阈值）=====
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'PurchaseThreshold' AND [ParamKey] = 'PurchaseDefaultLeadDays')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('PurchaseThreshold', '物料-采购阈值', '物料', 'PurchaseDefaultLeadDays', 30, '采购订单默认交货日期(今天+N 天)', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除本次补齐的配置键（不触碰同类目其它键）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'PackagingThreshold' AND [ParamKey] = 'WeightTolerance';
                DELETE FROM [ConfigParameters] WHERE [Category] = 'WarehouseThreshold' AND [ParamKey] = 'InboundCompleteProgressWindow';
                DELETE FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] IN ('PhotoMaxPerRecord', 'DefaultInspectionCycleDays', 'DefaultMaintCycleDays');
                DELETE FROM [ConfigParameters] WHERE [Category] = 'SchedulingThreshold' AND [ParamKey] = 'ColdRollNearDays';
                DELETE FROM [ConfigParameters] WHERE [Category] = 'NotificationThreshold' AND [ParamKey] IN ('WorkOrderChangedDedupeHours', 'OrderChangedDedupeMinutes');
                DELETE FROM [ConfigParameters] WHERE [Category] = 'OrderThreshold' AND [ParamKey] = 'ThroughputWindowMonths';
                DELETE FROM [ConfigParameters] WHERE [Category] = 'ShiftThreshold' AND [ParamKey] IN ('DayShiftStartHour', 'MiddleShiftStartHour');
                DELETE FROM [ConfigParameters] WHERE [Category] = 'NumberingRule' AND [ParamKey] IN ('PurchaseOrderSeqDigits', 'SubcontractOrderSeqDigits', 'SubcontractFinishedSeqDigits', 'EntrustedProcessingSeqDigits', 'EntrustedInventorySeqDigits', 'WarehouseInboundSeqDigits', 'EquipmentSeqDigits', 'EquipmentOrderSeqDigits', 'ArchiveSeqDigits', 'BatchNoSeqDigits', 'CertificateSeqDigits');
                DELETE FROM [ConfigParameters] WHERE [Category] = 'SubcontractThreshold' AND [ParamKey] IN ('PiercingMissingMinDisplayKg', 'DefaultRecoveryRate', 'RecoveryProgressCompleteThreshold');
                DELETE FROM [ConfigParameters] WHERE [Category] = 'PurchaseThreshold' AND [ParamKey] = 'PurchaseDefaultLeadDays';
                """);
        }
    }
}
