using FluentAssertions;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 「已投料总量 / 非批次」口径护栏：
/// 非批次 = 订单成品免检转入重量(OrderExemptTransferWeight) + 委外已发原料(三档 XxxSubMfgRawWeight 之和)。
/// 委外回收成品再投料开卡的部分不计（原料投入已在 SubMfgRaw 计过，避免重复）。
/// </summary>
public class MaterialPlanExecutionExpressionsTests
{
    [Fact]
    public void 非批次_等于免检转入加三档委外已发原料()
    {
        var entity = new WorkOrderExecutionSummary
        {
            OrderExemptTransferWeight = 100m,
            PiercingSubMfgRawWeight = 10m,
            SemiSubMfgRawWeight = 20m,
            FinishSubMfgRawWeight = 30m,
        };

        MaterialPlanExecutionExpressions.NonBatchInputWeightFunc(entity).Should().Be(160m);
    }

    [Fact]
    public void 已投料总量_委外制成工单_取发出原料重而不是回收成品重()
    {
        // 复刻工单 181#:3：采购荒管 3920kg 发出委外制成，回收成品 515 支/3600kg 再投料开卡。
        // 期望：已投料总量 = 3920（发出原料），不是 3600（回收成品重复投料）也不是 13（比率残差）。
        var entity = new WorkOrderExecutionSummary
        {
            TotalQuantity = 500,
            TotalWeight = 3468.3m,
            LengthStatus = "Fixed",
            // 回收完成：E = 515 / 500 × 100 = 103；开卡制成比 102.6 → D = 0.4（旧口径产出侧残差 ≈ 13.98）
            SubProdRecoveredQty = 515,
            SubProdRecoveredWeight = 3600m,
            SubProdTargetWeight = 3620m,
            SubProdOpenedMadeRatio = 102.6m,
            SubProdMadeRatio = 104m,
            // 发出原料重（三档归集）
            SemiSubMfgRawWeight = 3920m,
            // 回收成品再投料走 G4/G7，均不计入已投料总量
            SemiOutSelfUsedWeight = 0m,
            InventoryOutSelfUsedWeight = 0m,
            SplitInputWeight = 0m,
            OrderExemptTransferWeight = 0m,
        };

        MaterialPlanExecutionExpressions.NonBatchInputWeightFunc(entity).Should().Be(3920m);
        MaterialPlanExecutionExpressions.TotalInputWeightFunc(entity).Should().Be(3920m);
    }

    [Fact]
    public void 已投料总量_等于三块之和()
    {
        var entity = new WorkOrderExecutionSummary
        {
            // 有批次计划内
            PiercingOutSelfUsedWeight = 100m,
            // 有批次非计划
            InventoryOutSelfUsedWeight = 50m,
            SplitInputWeight = 20m,
            // 非批次
            OrderExemptTransferWeight = 30m,
            FinishSubMfgRawWeight = 40m,
        };

        // 100 + (50 + 20) + (30 + 40) = 240
        MaterialPlanExecutionExpressions.TotalInputWeightFunc(entity).Should().Be(240m);
    }
}
