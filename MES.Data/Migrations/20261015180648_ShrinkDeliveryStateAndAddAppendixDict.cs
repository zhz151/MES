using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 交货状态枚举收窄为 4 档（固溶酸洗/光亮/硬态/固溶矫直），形状类（U型管/外抛光/内抛光/
    /// 内外抛光/盘管等）迁至「交态附录」字典（DictKey=DeliveryStateAppendixKey，9 值，值存中文原文）。
    /// 纯数据迁移：零 DDL、零列变更，幂等可重跑（EF 迁移本身只执行一次）。
    /// 消费方同步：ProductionBatch / QualityProcessTracking 的 7 个组合值归并到基础状态；
    /// StandardWorkDayDeliveryStates 删除 7 条组合行（U型管「+4 天」规则一并取消）。
    /// </summary>
    public partial class ShrinkDeliveryStateAndAddAppendixDict : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1) 交货状态附加天数配置：删 7 条形状组合行（形状已不属于交货状态）=====
            migrationBuilder.Sql("""
                DELETE FROM [StandardWorkDayDeliveryStates]
                 WHERE [DeliveryState] IN (
                     N'SolutionAnnealedAndPickledUTube',
                     N'SolutionAnnealedAndPickledExternalPolished',
                     N'SolutionAnnealedAndPickledInternalPolished',
                     N'SolutionAnnealedAndPickledBothPolished',
                     N'SolutionAnnealedAndPickledCoiled',
                     N'BrightUTube',
                     N'BrightCoiled');
                """);

            // ===== 2) 枚举显示定义：删 7 条形状组合行 =====
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                 WHERE [EnumKey] = N'DeliveryState'
                   AND [Value] IN (
                       N'SolutionAnnealedAndPickledUTube',
                       N'SolutionAnnealedAndPickledExternalPolished',
                       N'SolutionAnnealedAndPickledInternalPolished',
                       N'SolutionAnnealedAndPickledBothPolished',
                       N'SolutionAnnealedAndPickledCoiled',
                       N'BrightUTube',
                       N'BrightCoiled');
                """);

            // ===== 3) 批次：交货状态/制造状态归并基础档，形状写入交态附录 =====
            // 存量：固溶酸洗-外抛光 8 行、固溶酸洗-U型管 5 行（DeliveryState 与 Appendix 原均为空）
            migrationBuilder.Sql("""
                UPDATE [ProductionBatch]
                   SET [DeliveryStateAppendix] = N'外抛光',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [DeliveryState] = N'SolutionAnnealedAndPickledExternalPolished';
                """);
            migrationBuilder.Sql("""
                UPDATE [ProductionBatch]
                   SET [DeliveryState] = N'SolutionAnnealedAndPickled',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [DeliveryState] = N'SolutionAnnealedAndPickledExternalPolished';
                """);
            migrationBuilder.Sql("""
                UPDATE [ProductionBatch]
                   SET [DeliveryStateAppendix] = N'U型管',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [DeliveryState] = N'SolutionAnnealedAndPickledUTube';
                """);
            migrationBuilder.Sql("""
                UPDATE [ProductionBatch]
                   SET [DeliveryState] = N'SolutionAnnealedAndPickled',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [DeliveryState] = N'SolutionAnnealedAndPickledUTube';
                """);
            // 制造状态：存量 固溶酸洗-外抛光 8 行 → 固溶酸洗
            migrationBuilder.Sql("""
                UPDATE [ProductionBatch]
                   SET [ManufacturingStatus] = N'SolutionAnnealedAndPickled',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [ManufacturingStatus] = N'SolutionAnnealedAndPickledExternalPolished';
                """);

            // ===== 4) 质量过程跟踪：无附录列，形状信息作废，仅归并基础档 =====
            // 存量：DeliveryState 外抛光 5 + U型管 2；ManufacturingStatus 外抛光 5
            migrationBuilder.Sql("""
                UPDATE [QualityProcessTracking]
                   SET [DeliveryState] = N'SolutionAnnealedAndPickled',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [DeliveryState] IN (N'SolutionAnnealedAndPickledExternalPolished',
                                           N'SolutionAnnealedAndPickledUTube',
                                           N'SolutionAnnealedAndPickledInternalPolished',
                                           N'SolutionAnnealedAndPickledBothPolished',
                                           N'SolutionAnnealedAndPickledCoiled',
                                           N'BrightUTube', N'BrightCoiled');
                """);
            migrationBuilder.Sql("""
                UPDATE [QualityProcessTracking]
                   SET [ManufacturingStatus] = N'SolutionAnnealedAndPickled',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [ManufacturingStatus] IN (N'SolutionAnnealedAndPickledExternalPolished',
                                                 N'SolutionAnnealedAndPickledUTube',
                                                 N'SolutionAnnealedAndPickledInternalPolished',
                                                 N'SolutionAnnealedAndPickledBothPolished',
                                                 N'SolutionAnnealedAndPickledCoiled',
                                                 N'BrightUTube', N'BrightCoiled');
                """);

            // ===== 5) 交态附录字典默认行（DictKey=DeliveryStateAppendixKey，9 行，值即中文原文）=====
            // ⚠️ 值存中文原文（用户 2026-10-16 拍板）：配置表改 DisplayName 不会改写存量行。
            migrationBuilder.Sql("""
                INSERT INTO [DictValueDefinitions]
                    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.DictKey, v.Value, v.DisplayName, v.DisplayOrder, 1, NULL, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N''
                  FROM (VALUES
                        (N'DeliveryStateAppendixKey', N'U型管',    N'U型管',    1),
                        (N'DeliveryStateAppendixKey', N'外抛光',   N'外抛光',   2),
                        (N'DeliveryStateAppendixKey', N'内抛光',   N'内抛光',   3),
                        (N'DeliveryStateAppendixKey', N'内外抛光', N'内外抛光', 4),
                        (N'DeliveryStateAppendixKey', N'盘管',     N'盘管',     5),
                        (N'DeliveryStateAppendixKey', N'波纹管',   N'波纹管',   6),
                        (N'DeliveryStateAppendixKey', N'异型管',   N'异型管',   7),
                        (N'DeliveryStateAppendixKey', N'方管',     N'方管',     8),
                        (N'DeliveryStateAppendixKey', N'光棒',     N'光棒',     9)
                       ) AS v(DictKey, Value, DisplayName, DisplayOrder)
                 WHERE NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] d
                                    WHERE d.[DictKey] = v.DictKey AND d.[Value] = v.Value);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 数据不可逆恢复：仅删交态附录字典行 + 还原配置表/枚举显示行，业务数据归并不回退。
            migrationBuilder.Sql("""
                DELETE FROM [DictValueDefinitions] WHERE [DictKey] = N'DeliveryStateAppendixKey';
                """);

            migrationBuilder.Sql("""
                INSERT INTO [StandardWorkDayDeliveryStates]
                    ([DeliveryState], [ExtraDays], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.DeliveryState, v.ExtraDays, v.Remark, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N''
                  FROM (VALUES
                        (N'SolutionAnnealedAndPickledUTube',            CAST(0 AS float), N'固溶酸洗-U型管'),
                        (N'SolutionAnnealedAndPickledExternalPolished', CAST(0 AS float), N'固溶酸洗-外抛光'),
                        (N'SolutionAnnealedAndPickledInternalPolished', CAST(0 AS float), N'固溶酸洗-内抛光'),
                        (N'SolutionAnnealedAndPickledBothPolished',     CAST(0 AS float), N'固溶酸洗-内外抛光'),
                        (N'SolutionAnnealedAndPickledCoiled',           CAST(0 AS float), N'固溶酸洗-盘管'),
                        (N'BrightUTube',                                CAST(4 AS float), N'光亮-U型管'),
                        (N'BrightCoiled',                               CAST(4 AS float), N'光亮-盘管')
                       ) AS v(DeliveryState, ExtraDays, Remark)
                 WHERE NOT EXISTS (SELECT 1 FROM [StandardWorkDayDeliveryStates] s
                                    WHERE s.[DeliveryState] = v.DeliveryState);
                """);
        }
    }
}
