using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;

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
            // 回收完成：委外制成比单值 = 实际回收合格量 515 / 工单支数 500 × 100 = 103
            SubProdRecoveredQty = 515,
            SubProdRecoveredWeight = 3600m,
            SubProdTargetWeight = 3620m,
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

    // ===== 估算投料总比 R（未投料·计划内）：2026-12-30 起读服务端落库两率之和 =====

    [Fact]
    public void 估算投料总比_定尺族_未投料读落库两率之和()
    {
        // R = 未购料成品比(落库) 25 + 已购未投料成品比(落库) 0 = 25，F 75 → 总比 100。
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "Fixed",
            TotalQuantity = 8,
            TotalWeight = 678m,
            FlowOutputRatio = 75m,
            MaterialPlanRate = 100m,
            UnpurchasedMaterialPlanRate = 25m,
        };

        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(entity).Should().Be(100m);
        // 待投料流转比 = R + U = 25 + 0
        MaterialPlanExecutionExpressions.PendingFlowRatioFunc(entity).Should().Be(25m);
    }

    [Fact]
    public void 估算投料总比_非定尺_未投料读落库两率之和()
    {
        // R = 未购料成品比 40 + 已购未投料成品比 0 = 40，F 40 → 总比 80
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "NonFixed",
            TotalWeight = 2000m,
            FlowOutputRatio = 40m,
            MaterialPlanRate = 100m,
            UnpurchasedMaterialPlanRate = 40m,
        };

        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(entity).Should().Be(80m);
    }

    [Fact]
    public void 估算投料总比_定尺族_剩余计划归零时不按支数份额外推()
    {
        // 超投场景（D26Z2117001:21~24,26）：计划 375kg、已投 404kg → 剩余计划 ≤ 0，R 保持 0，不外推
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "Fixed",
            TotalQuantity = 94,
            FlowOutputRatio = 34m,
            MaterialPlanRate = 31m,
            SemiPlanWeight = 375m,
            SemiOutSelfUsedWeight = 404m,
        };

        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(entity).Should().Be(34m);
    }

    [Fact]
    public void 估算投料总比_定尺族_表达式SQL可翻译()
    {
        // 回归：估算投料总比表达式含 长度状态字符串比较 / 各子表达式拼接，必须能被 SQL Server provider 翻译
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);

        var sql = ctx.Set<WorkOrderExecutionSummary>()
            .OrderBy(MaterialPlanExecutionExpressions.EstimatedInputRatio)
            .ToQueryString();

        sql.Should().NotBeNullOrWhiteSpace();
        sql.Should().Contain("CASE");
    }

    // ===== 未投料·计划外 U（2026-12：无计划工单含库料本工单使用） =====

    [Fact]
    public void 未投料计划外_有计划工单_不计已开卡()
    {
        // 仅 U = 库料未开卡 × 0.9 ÷ 总重 × 100 = 100 × 0.9 ÷ 1000 × 100 = 9
        var entity = new WorkOrderExecutionSummary
        {
            TotalWeight = 1000m,
            InventoryOutUnopenedWeight = 100m,
            InventoryOutSelfUsedWeight = 500m,
            SemiPlanWeight = 1000m,
        };

        MaterialPlanExecutionExpressions.PendingFlowRatioFunc(entity).Should().Be(9m);
    }

    [Fact]
    public void 未投料计划外_无计划工单_只计库料未开卡()
    {
        // U = 100 × 0.9 ÷ 1000 × 100 = 9（已开卡 500 属已投料，不重复计入未投料）
        var entity = new WorkOrderExecutionSummary
        {
            TotalWeight = 1000m,
            InventoryOutUnopenedWeight = 100m,
            InventoryOutSelfUsedWeight = 500m,
        };

        MaterialPlanExecutionExpressions.PendingFlowRatioFunc(entity).Should().Be(9m);
        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(entity).Should().Be(9m);
    }

    [Fact]
    public void 阶段五非计划料_等于库料未开卡加本工单使用()
    {
        var entity = new WorkOrderExecutionSummary
        {
            InventoryOutUnopenedWeight = 100m,
            InventoryOutSelfUsedWeight = 500m,
        };

        MaterialPlanExecutionExpressions.ExecutePlanUnplannedWeightFunc(entity).Should().Be(600m);
    }
}
