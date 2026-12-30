using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Helpers;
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

    // ===== 计划-已购量（2026-12-30 补）：无用料计划置 0 =====

    [Fact]
    public void 计划已购量_无用料计划时置0_有计划时正常求和()
    {
        var expr = MaterialPlanExecutionExpressions.PlanOrderedWeight.Compile();

        // 无计划（三档计划量之和 = 0）：即使有采购/委外下单量也置 0
        var noPlan = new WorkOrderExecutionSummary
        {
            PiercingSubOutWeight = 200m,
            SemiOrderWeight = 1000m,
            FinishOrderWeight = 50m,
        };
        expr(noPlan).Should().Be(0m);

        // 有计划：三档已下单量求和
        var withPlan = new WorkOrderExecutionSummary
        {
            PiercingPlanWeight = 500m, PiercingSubOutWeight = 200m,
            SemiPlanWeight = 1000m, SemiOrderWeight = 1000m,
            FinishOrderWeight = 50m,
        };
        expr(withPlan).Should().Be(1250m);
    }

    // ===== 计划外投料率（2026-12-30 工艺卡倍率口径：未开卡按重量折算成品支数） =====

    [Fact]
    public void 计划外投料率_定尺族_未开卡按重量折算且与Helper同口径()
    {
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalWeight = 10000m,
            InventoryOutSelfUsedQuantity = 10,
            SplitInputQuantity = 5,
            InventoryOutUnopenedWeight = 5000m,
            InventoryOutUnopenedQuantity = 999, // 原始出库支数不参与（重量折算优先）
        };

        // 单支重 = 10000 ÷ 100 = 100kg → 未开卡重 5000 ÷ 100 = 50 支 → 0.9 × 50 = 45
        // ROUND(10 + 5 + 45) = 60 → 60 ÷ 100 × 100 = 60
        MaterialPlanExecutionExpressions.UnplannedInputRate.Compile()(entity).Should().Be(60m);
        MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true, totalQuantity: 100m,
            selfUsedQuantity: 10, splitQuantity: 5, unopenedQuantity: 999,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 5000m)
            .Should().Be(60m);
    }

    [Fact]
    public void 计划外投料率_定尺族_总重为0时未开卡回退出库支数()
    {
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalWeight = 0m,
            InventoryOutUnopenedWeight = 1000m,
            InventoryOutUnopenedQuantity = 10,
        };

        // 总重 ≤ 0 → 回退出库支数 10 → 0.9 × 10 = 9 → 9 ÷ 100 × 100 = 9
        MaterialPlanExecutionExpressions.UnplannedInputRate.Compile()(entity).Should().Be(9m);
    }

    [Fact]
    public void 计划外投料率_非定尺_按重量且与Helper同口径()
    {
        var entity = new WorkOrderExecutionSummary
        {
            LengthStatus = "NonFixed",
            TotalWeight = 10000m,
            InventoryOutSelfUsedWeight = 1000m,
            SplitInputWeight = 500m,
            InventoryOutUnopenedWeight = 1000m,
        };

        // (1000 + 500 + 0.9 × 1000) ÷ 10000 × 100 = 24
        MaterialPlanExecutionExpressions.UnplannedInputRate.Compile()(entity).Should().Be(24m);
        MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false, totalQuantity: 100m,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 1000m, splitInputWeight: 500m, unopenedWeight: 1000m)
            .Should().Be(24m);
    }

    [Fact]
    public void 计划外投料率_定尺族_表达式SQL可翻译()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);

        var sql = ctx.Set<WorkOrderExecutionSummary>()
            .OrderBy(MaterialPlanExecutionExpressions.UnplannedInputRate)
            .ToQueryString();

        sql.Should().NotBeNullOrWhiteSpace();
    }
}
