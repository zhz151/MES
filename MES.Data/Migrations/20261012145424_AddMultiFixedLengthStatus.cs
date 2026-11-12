using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 长度状态新增「多种定尺」(<c>LengthStatus.MultiFixed</c>) —— 原「定尺（多）」是前端由
    /// (Fixed 且 最小长度≠最大长度) 派生的显示文本，改为独立落库枚举值（用户 2026-10-12 拍板方案 A）。
    /// <para>⚠️ 纯数据迁移，不改表结构。改造后工单侧「是否定尺族」判定统一收口到
    /// <c>LengthStatusExtensions.IsFixedFamily</c>，MultiFixed 与 Fixed 在所有业务判定上完全一致 → 零行为差异，
    /// 仅显示名由「定尺（多）」变为「多种定尺」。</para>
    /// <para>⚠️ 工单层快照/读模型三张必须同步转换（否则列表/执行页读的是旧快照，会显示回「定尺」）：
    /// WorkOrder / WorkOrderListSummary / WorkOrderExecutionSummary，各 54 行。</para>
    /// <para>⚠️ 有意不动的表：OrderItem（订单项次侧不产生 MultiFixed）；ProductionBatch / ProductionRecord /
    /// QualityProcessTracking / InventoryBatch / InProcessReworkPlan / PurchaseFinishedPlan ——
    /// 这些表的 LengthStatus 一律经 <c>DisplayHelper.GetLengthStatusText</c> 直出、原就不做 Min≠Max 派生
    /// （改造前显示的也是「定尺」），转换反而会改变显示 → 保持原值。</para>
    /// </summary>
    public partial class AddMultiFixedLengthStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- 1) 存量派生值落库：Fixed 且 Min≠Max → MultiFixed（工单本体 + 两张读模型快照）----
            migrationBuilder.Sql("""
                UPDATE [WorkOrder]
                   SET [LengthStatus] = N'MultiFixed'
                 WHERE [LengthStatus] = N'Fixed'
                   AND [MinLength] IS NOT NULL AND [MaxLength] IS NOT NULL AND [MinLength] <> [MaxLength];

                UPDATE [WorkOrderListSummary]
                   SET [LengthStatus] = N'MultiFixed'
                 WHERE [LengthStatus] = N'Fixed'
                   AND [MinLength] IS NOT NULL AND [MaxLength] IS NOT NULL AND [MinLength] <> [MaxLength];

                UPDATE [WorkOrderExecutionSummary]
                   SET [LengthStatus] = N'MultiFixed'
                 WHERE [LengthStatus] = N'Fixed'
                   AND [MinLength] IS NOT NULL AND [MaxLength] IS NOT NULL AND [MinLength] <> [MaxLength];
                """);

            // ---- 2) 枚举显示配置幂等补行（DbInitializer 的 !Any() 种子不会补存量库）----
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'LengthStatus' AND [Value] = N'MultiFixed')
                BEGIN
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'LengthStatus', N'MultiFixed', N'多种定尺', 4, N'工单层专用：组内均为定尺但各支长度不一致', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 仅回退枚举显示配置行；数据不回退（Fixed/MultiFixed 业务判定等价，回退还需读长度差，风险大于收益）
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                 WHERE [EnumKey] = N'LengthStatus' AND [Value] = N'MultiFixed';
                """);
        }
    }
}
