using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class CleanupDeprecatedEnumDictAndAlignConfigDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ========== 1）删除已废弃枚举的残留配置行（24 行）==========
            // FinishedProductType(2) / InventoryPlanStatus(4) / MaterialType(14) / TaskOrderStatus(3) 枚举已从代码删除；
            // NotificationType/BatchPlanAutoCompleted 枚举值已删除。
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                WHERE EnumKey IN (N'FinishedProductType', N'InventoryPlanStatus', N'MaterialType', N'TaskOrderStatus')
                   OR (EnumKey = N'NotificationType' AND Value = N'BatchPlanAutoCompleted');
                """);

            // ========== 2）补齐代码已注册但库内缺失的 12 个枚举（34 行）+ 4 个新增枚举值，共 38 行 ==========
            // 显示名与 DisplayOrder 严格按 EnumHelper.Register 的注册顺序；幂等（已存在则跳过）。
            migrationBuilder.Sql("""
                INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.EnumKey, v.Value, v.DisplayName, v.DisplayOrder, v.Remark, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                FROM (VALUES
                    (N'PricingUnit', N'PerKg', N'元/Kg', 1, N'订单项次计价单位：元/Kg（按重量计价）'),
                    (N'PricingUnit', N'PerMeter', N'元/米', 2, N'订单项次计价单位：元/米（按长度计价）'),
                    (N'PricingUnit', N'PerPiece', N'元/支', 3, N'订单项次计价单位：元/支（按支数计价）'),
                    (N'OutboundUsageDestination', N'SelfWorkOrder', N'本工单', 1, N'出库领用去向：本工单'),
                    (N'OutboundUsageDestination', N'OtherWorkOrder', N'其它工单', 2, N'出库领用去向：其它工单'),
                    (N'OutboundUsageDestination', N'NotWorkOrder', N'非工单', 3, N'出库领用去向：非工单'),
                    (N'CustomerBusinessType', N'Sales', N'销售', 1, N'客户业务类型：销售'),
                    (N'CustomerBusinessType', N'Processing', N'加工', 2, N'客户业务类型：加工'),
                    (N'EntrustedProcessingStatus', N'Registered', N'已登记', 1, N'受托加工单状态：已登记'),
                    (N'EntrustedProcessingStatus', N'Processing', N'加工中', 2, N'受托加工单状态：加工中'),
                    (N'EntrustedProcessingStatus', N'CompletionDoubt', N'完成存疑', 3, N'受托加工单状态：完成存疑（成品入库重量÷实收来料重量超过阈值）'),
                    (N'EntrustedProcessingStatus', N'Completed', N'已完成', 4, N'受托加工单状态：已完成'),
                    (N'MaterialForm', N'RoughTube', N'荒管', 1, N'物料形态：荒管'),
                    (N'MaterialForm', N'SemiFinished', N'半成品', 2, N'物料形态：半成品'),
                    (N'MaterialForm', N'Finished', N'成品管', 3, N'物料形态：成品管'),
                    (N'MaterialForm', N'RoundBar', N'圆棒', 4, N'物料形态：圆棒'),
                    (N'MaterialForm', N'Surplus', N'余料', 5, N'物料形态：余料'),
                    (N'QualityStatus', N'Qualified', N'合格', 1, N'质量状态：合格'),
                    (N'QualityStatus', N'Defect', N'次品', 2, N'质量状态：次品'),
                    (N'QualityStatus', N'Scrap', N'报废', 3, N'质量状态：报废'),
                    (N'OrderMatch', N'Stock', N'备料', 1, N'成品归属：备料（库存成品）'),
                    (N'OrderMatch', N'Order', N'订单成品', 2, N'成品归属：订单成品'),
                    (N'OrderMatch', N'Critical', N'临界成品', 3, N'成品归属：临界成品'),
                    (N'NcrPendingSourceType', N'ProcessInspection', N'过程检验', 1, N'NCR待处理来源：过程检验'),
                    (N'NcrPendingSourceType', N'FinalInspection', N'成品检验', 2, N'NCR待处理来源：成品检验'),
                    (N'NcrPendingSourceType', N'NonconformingFeedback', N'自检反馈', 3, N'NCR待处理来源：自检反馈'),
                    (N'NcrPendingSourceType', N'InspectionPatrol', N'巡检', 4, N'NCR待处理来源：巡检'),
                    (N'InspectionResultJudgment', N'Pass', N'合格', 1, N'检验结果判定：合格'),
                    (N'InspectionResultJudgment', N'Fail', N'不合格', 2, N'检验结果判定：不合格'),
                    (N'NcrPendingBucket', N'NormalSubmitted', N'正常提交', 1, N'NCR待处理分组：正常提交'),
                    (N'NcrPendingBucket', N'OverageMissing', N'超阈值遗漏', 2, N'NCR待处理分组：超阈值遗漏（超阈值未建单）'),
                    (N'BatchQuantityBalanceStatus', N'Normal', N'正常', 1, N'批次数量均衡状态：正常'),
                    (N'BatchQuantityBalanceStatus', N'Doubt', N'疑问', 2, N'批次数量均衡状态：疑问（超出数量均衡上下限比率）'),
                    (N'CutLengthMatchType', N'FullMatch', N'完全匹配', 1, N'定尺匹配类型：完全匹配'),
                    (N'OutboundType', N'ExemptTransferOut', N'免检转出', 7, N'仓库出库类型：免检转出'),
                    (N'NotificationType', N'ExemptTransferInPending', N'免检转入待确认', 9, N'系统通知类型：免检转入待确认'),
                    (N'NotificationType', N'PackagingInboundPending', N'成品包装入库待确认', 10, N'系统通知类型：成品包装入库待确认'),
                    (N'ReportTemplateType', N'FinishedPackaging', N'成品包装', 7, N'报工模板类型：成品包装')
                ) v(EnumKey, Value, DisplayName, DisplayOrder, Remark)
                WHERE NOT EXISTS (
                    SELECT 1 FROM [EnumDisplayDefinitions] e WHERE e.EnumKey = v.EnumKey AND e.Value = v.Value
                );

                -- NotificationType 删除 BatchPlanAutoCompleted(原序 8) 后，后续项前移对齐 EnumHelper 注册顺序
                UPDATE [EnumDisplayDefinitions]
                SET [DisplayOrder] = 8, [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE EnumKey = N'NotificationType' AND Value = N'InboundMismatchAlert';
                """);

            // ========== 3）补齐字典缺失行：InboundSourceKey/ExemptTransferIn ==========
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE DictKey = N'InboundSourceKey' AND Value = N'ExemptTransferIn')
                    INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'InboundSourceKey', N'ExemptTransferIn', N'免检转入', 7, 1, N'仓库入库来源：免检转入（转出记录驱动，系统生成）',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);

            // ========== 4）全局参数：删除 2 个零消费死配置 + 幂等补齐 3 个代码在用但库内缺失的键 ==========
            migrationBuilder.Sql("""
                -- 死配置：FixedLengthCutRatio/CutDeviationRatio（全仓零消费，仅缓存失效钩子）
                DELETE FROM [ConfigParameters] WHERE Category = N'FixedLengthCutRatio' AND ParamKey = N'CutDeviationRatio';
                -- 死配置：SubcontractThreshold/SubcontractOverDeviation（全仓零消费；穿孔委外已有专属 SubcontractPiercingOverDeviation）
                DELETE FROM [ConfigParameters] WHERE Category = N'SubcontractThreshold' AND ParamKey = N'SubcontractOverDeviation';

                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE Category = N'ProductionThreshold' AND ParamKey = N'RawMaterialLockInputRatio')
                    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
                    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'RawMaterialLockInputRatio', 100,
                            N'原料锁定档门槛：有效投料比率(%)低于此值且流转状态为未投产/在产时归入原料锁定档',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE Category = N'ProductionThreshold' AND ParamKey = N'PhotoMaxPerRecord')
                    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
                    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'PhotoMaxPerRecord', 4,
                            N'生产记录/轧拉坯称重记录照片张数上限（按记录计数，默认 4）',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE Category = N'MaterialPlanStatus' AND ParamKey = N'DefaultDensity')
                    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
                    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'DefaultDensity', 7.93,
                            N'用料测算默认密度(g/cm³)，牌号密度缺失时兜底',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- 撤销 4）删除补齐的 3 个参数，回插 2 个死配置
                DELETE FROM [ConfigParameters] WHERE Category = N'ProductionThreshold' AND ParamKey = N'RawMaterialLockInputRatio';
                DELETE FROM [ConfigParameters] WHERE Category = N'ProductionThreshold' AND ParamKey = N'PhotoMaxPerRecord';
                DELETE FROM [ConfigParameters] WHERE Category = N'MaterialPlanStatus' AND ParamKey = N'DefaultDensity';

                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE Category = N'FixedLengthCutRatio' AND ParamKey = N'CutDeviationRatio')
                    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
                    VALUES (N'FixedLengthCutRatio', N'工单-定尺切割偏差', N'工单', N'CutDeviationRatio', 0.035,
                            N'定尺工单切割偏差阈值(3.5%)：|实切支数-理论已切支数|/理论已切支数 > 此比率判定异常',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE Category = N'SubcontractThreshold' AND ParamKey = N'SubcontractOverDeviation')
                    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
                    VALUES (N'SubcontractThreshold', N'物料-委外阈值', N'物料', N'SubcontractOverDeviation', 100,
                            N'工段委外超额回收绝对偏差(kg)：回收重量>需求×超额比率且超出量>此阈值判定超量到货',
                            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                -- 撤销 3）字典补齐行
                DELETE FROM [DictValueDefinitions] WHERE DictKey = N'InboundSourceKey' AND Value = N'ExemptTransferIn';

                -- 撤销 2）新增的 4 个枚举值 + 12 个枚举
                DELETE FROM [EnumDisplayDefinitions]
                WHERE (EnumKey = N'OutboundType' AND Value = N'ExemptTransferOut')
                   OR (EnumKey = N'NotificationType' AND Value IN (N'ExemptTransferInPending', N'PackagingInboundPending'))
                   OR (EnumKey = N'ReportTemplateType' AND Value = N'FinishedPackaging')
                   OR EnumKey IN (
                       N'PricingUnit', N'OutboundUsageDestination', N'CustomerBusinessType', N'EntrustedProcessingStatus',
                       N'MaterialForm', N'QualityStatus', N'OrderMatch', N'NcrPendingSourceType',
                       N'InspectionResultJudgment', N'NcrPendingBucket', N'BatchQuantityBalanceStatus', N'CutLengthMatchType'
                   );

                UPDATE [EnumDisplayDefinitions]
                SET [DisplayOrder] = 9, [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE EnumKey = N'NotificationType' AND Value = N'InboundMismatchAlert';

                -- 撤销 1）回插已删除的 24 行
                INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.EnumKey, v.Value, v.DisplayName, v.DisplayOrder, v.Remark, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                FROM (VALUES
                    (N'FinishedProductType', N'Critical', N'临界成品', 1, N'已废弃：原外购成品计划成品类型-临界成品（FinishedProductType 枚举已删除，仅存量配置保留）'),
                    (N'FinishedProductType', N'Order', N'订单成品', 2, N'已废弃：原外购成品计划成品类型-订单成品（FinishedProductType 枚举已删除，仅存量配置保留）'),
                    (N'InventoryPlanStatus', N'Planned', N'已计划', 1, N'已废弃：原库存计划状态-已计划（InventoryPlanStatus 枚举已删除，仅存量配置保留）'),
                    (N'InventoryPlanStatus', N'Confirmed', N'已确认', 2, N'已废弃：原库存计划状态-已确认（InventoryPlanStatus 枚举已删除，仅存量配置保留）'),
                    (N'InventoryPlanStatus', N'Completed', N'已完成', 3, N'已废弃：原库存计划状态-已完成（InventoryPlanStatus 枚举已删除，仅存量配置保留）'),
                    (N'InventoryPlanStatus', N'Cancelled', N'已取消', 4, N'已废弃：原库存计划状态-已取消（InventoryPlanStatus 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'Finished', N'备料成品', 1, N'已废弃：原物料类型-备料成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'OrderFinished', N'订单成品', 2, N'已废弃：原物料类型-订单成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'CriticalFinished', N'临界成品', 3, N'已废弃：原物料类型-临界成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'Surplus', N'余库料', 4, N'已废弃：原物料类型-余库料（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'SemiFinished', N'半成品', 5, N'已废弃：原物料类型-半成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'DefectSemi', N'次品半成品', 6, N'已废弃：原物料类型-次品半成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'DefectFinished', N'次品成品', 7, N'已废弃：原物料类型-次品成品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'RoughTube', N'荒管', 8, N'已废弃：原物料类型-荒管（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'RoundBar', N'圆棒', 9, N'已废弃：原物料类型-圆棒（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'DefectRoundBar', N'次品圆棒', 10, N'已废弃：原物料类型-次品圆棒（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'DefectRoughTube', N'次品荒管', 11, N'已废弃：原物料类型-次品荒管（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'Scrap', N'报废品', 12, N'已废弃：原物料类型-报废品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'WorkInProgress', N'在制品', 14, N'已废弃：原物料类型-在制品（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'MaterialType', N'DefectWIP', N'次品在制', 15, N'已废弃：原物料类型-次品在制（MaterialType 枚举已删除，仅存量配置保留）'),
                    (N'NotificationType', N'BatchPlanAutoCompleted', N'批次变更自动完成', 8, N'系统通知类型：批次变更自动完成'),
                    (N'TaskOrderStatus', N'Pending', N'待执行', 1, N'已废弃：原订单执行状态-待执行（TaskOrderStatus 枚举已删除，仅存量配置保留）'),
                    (N'TaskOrderStatus', N'Completed', N'已完成', 2, N'已废弃：原订单执行状态-已完成（TaskOrderStatus 枚举已删除，仅存量配置保留）'),
                    (N'TaskOrderStatus', N'Overdue', N'已逾期', 3, N'已废弃：原订单执行状态-已逾期（TaskOrderStatus 枚举已删除，仅存量配置保留）')
                ) v(EnumKey, Value, DisplayName, DisplayOrder, Remark)
                WHERE NOT EXISTS (
                    SELECT 1 FROM [EnumDisplayDefinitions] e WHERE e.EnumKey = v.EnumKey AND e.Value = v.Value
                );
                """);
        }
    }
}
