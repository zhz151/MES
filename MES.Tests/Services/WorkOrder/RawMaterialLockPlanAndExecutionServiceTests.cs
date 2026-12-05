using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Services.WorkOrder;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests.Services;

/// <summary>
/// 「待投料量汇总」服务测试（标量/矩阵，口径 = 前端 RecalculateSummary）
/// （2026-10-15：原锁计划列表页与其 G3 计算列筛选测试已随页面删除）
/// </summary>
public class RawMaterialLockPlanAndExecutionServiceTests : TestBase
{
    private static RawMaterialLockPlanAndExecutionService CreateService(AppDbContext ctx)
    {
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        return new RawMaterialLockPlanAndExecutionService(ctx, configMock.Object);
    }

    private static RawMaterialLockPlanAndExecutionService CreateService(
        AppDbContext ctx, Dictionary<string, decimal> dateBucketMap, Dictionary<string, decimal> processingDiscountMap)
    {
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync("DateBucket")).ReturnsAsync(dateBucketMap);
        configMock.Setup(x => x.GetConfigMapAsync("ProcessingDiscount")).ReturnsAsync(processingDiscountMap);
        return new RawMaterialLockPlanAndExecutionService(ctx, configMock.Object);
    }

    private void SeedComputedSummary(AppDbContext ctx, string workOrderNo, Action<WorkOrderExecutionSummary> configure)
    {
        var e = new WorkOrderExecutionSummary
        {
            WorkOrderId = Math.Abs(workOrderNo.GetHashCode()),
            WorkOrderNo = workOrderNo,
            Salesman = "测试",
            CustomerShortName = "测试客户",
            SettlementMethod = "Theoretical",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SalesOrderNo = "SO" + workOrderNo,
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TotalQuantity = 100
        };
        configure(e);
        ctx.Set<WorkOrderExecutionSummary>().Add(e);
    }

    // ========== GetPendingSummaryAsync ==========

    [Fact]
    public async Task GetPendingSummaryAsync_空数据_标量矩阵全零()
    {
        using var ctx = CreateDbContext();
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingSummaryAsync();

        r.TotalOrderCount.Should().Be(0);
        r.MatrixDistinctOrderCount.Should().Be(0);
        r.TotalWeight.Should().Be(0m);
        r.PendingWeight.Should().Be(0m);
        r.PurchaseCount.Should().Be(0);
        r.PurchaseWeight.Should().Be(0m);
        r.MatrixRowLabels.Should().HaveCount(RawMaterialLockRemarkKeys.All.Length);
        r.MatrixColumnLabels.Should().HaveCount(UrgencyLevelKeys.All.Length - 1);   // 排除 EPaused
        r.MatrixRows.Should().HaveCount(RawMaterialLockRemarkKeys.All.Length);
        r.MatrixRows.Should().AllSatisfy(row =>
        {
            row.Cells.Should().HaveCount(UrgencyLevelKeys.All.Length - 1);
            row.RowCount.Should().Be(0);
        });
        r.MatrixGrandTotals.Count.Should().Be(0);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_普通分支_倍率折算减已投料()
    {
        using var ctx = CreateDbContext();
        // Total=1000, 成购四阶段合计 = 成品未购 200（已购未至/已至在库/已出库未开卡 均为 0）,
        // base=(1000-100)*1.1=990, pending=990-100(已投)=890
        // 注1：PiercingPlanWeight>0 使其非「单一成品采购」工单（方案 B 待投料排除口径），否则不计入标量
        // 注2：备注=执行用料，成购口径仅统计 ExecutePlan 工单（2026-09-10）；2026-12 起成购拆四阶段，
        //       未购取门控公式 CalcFinishUnpurchasedWeight(200,0)=200
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.TotalWeight = 1000m;
            e.FinishPlanWeight = 200m;
            e.FinishInWeight = 100m;
            e.InputWeight = 100m;
            e.PiercingPlanWeight = 300m;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;   // 需落在矩阵列内（非 EPaused）才会计入「矩阵涉及工单数」
        });
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingSummaryAsync();

        r.TotalOrderCount.Should().Be(1);
        r.MatrixDistinctOrderCount.Should().Be(1);
        r.TotalWeight.Should().Be(1000m);
        r.PendingWeight.Should().Be(890m);
        r.PurchaseCount.Should().Be(1);
        r.PurchaseWeight.Should().Be(200m);   // 成购四阶段合计 = 成品未购 200
    }

    [Fact]
    public async Task GetPendingSummaryAsync_质量补料分支_按流转比缺口折算不减已投料()
    {
        using var ctx = CreateDbContext();
        // Total=1000, 无成购, FlowOutputRatio=50, base=1000*1.1=1100, pending=1100*(1-0.5)=550（不减 Input 100）
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.TotalWeight = 1000m;
            e.FinishPlanWeight = 0m;
            e.FinishInWeight = 0m;
            e.InputWeight = 100m;
            e.FlowOutputRatio = 50m;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
        });
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingSummaryAsync();

        r.PendingWeight.Should().Be(550m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_矩阵归桶_排除EPaused_行列全表合计()
    {
        using var ctx = CreateDbContext();
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.TotalWeight = 500m; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish; e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; });
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.TotalWeight = 600m; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.BOrder; });
        // 暂停工单：不进矩阵（列排除 EPaused），但仍进标量
        SeedComputedSummary(ctx, "WO003", e => { e.ScheduleStage = 2; e.TotalWeight = 300m; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.EPaused; });
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingSummaryAsync();

        r.TotalOrderCount.Should().Be(3);                       // 标量含暂停工单
        r.MatrixDistinctOrderCount.Should().Be(2);              // 矩阵涉及工单去重数：暂停档在矩阵列中不可见，故不计
        var qrRow = r.MatrixRows[Array.IndexOf(RawMaterialLockRemarkKeys.All, RawMaterialLockRemarkKeys.QualityReplenish)];
        qrRow.Cells[0].Count.Should().Be(1);                    // A质量补料 × A+急
        qrRow.RowCount.Should().Be(1);
        var ipRow = r.MatrixRows[Array.IndexOf(RawMaterialLockRemarkKeys.All, RawMaterialLockRemarkKeys.ImprovePlan)];
        ipRow.Cells[Array.IndexOf(UrgencyLevelKeys.All, UrgencyLevelKeys.BOrder)].Count.Should().Be(1);   // D完善计划 × B顺
        ipRow.RowCount.Should().Be(1);                          // EPaused 工单不入矩阵
        r.MatrixGrandTotals.Count.Should().Be(2);               // 仅 2 个非暂停工单入矩阵
        r.MatrixColumnTotals[0].Count.Should().Be(1);
        r.MatrixColumnTotals[2].Count.Should().Be(1);
        r.MatrixRowLabels.Should().NotContain("E停");
        r.MatrixColumnLabels.Should().NotContain("E停");
    }

    [Fact]
    public async Task GetPendingSummaryAsync_倍率配置生效()
    {
        using var ctx = CreateDbContext();
        // 倍率=1.2 → pending=100*1.2=120
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.TotalWeight = 100m;
            e.FinishPlanWeight = 0m;
            e.FinishInWeight = 0m;
            e.InputWeight = 0m;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
        });
        await ctx.SaveChangesAsync();

        var procMap = new Dictionary<string, decimal> { ["RawMaterialRatio"] = 1.2m };
        var r = await CreateService(ctx, new Dictionary<string, decimal>(), procMap).GetPendingSummaryAsync();

        r.PendingWeight.Should().Be(120m);
    }

    // ========== GetPendingOrderDetailsAsync（矩阵单元格下钻，2026-09-17） ==========

    private static int IdOf(string workOrderNo) => Math.Abs(workOrderNo.GetHashCode());

    /// <summary>种一行用料计划总览读模型（下钻的用料计划侧字段来源）</summary>
    private static void SeedListSummary(AppDbContext ctx, string workOrderNo,
        MaterialPlanStatus status, decimal rate, string? proportion = null, DateTime? cutoff = null,
        DateTime? deliveryDate = null)
    {
        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            WorkOrderId = IdOf(workOrderNo),
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO" + workOrderNo,
            Salesman = "测试",
            SettlementMethod = "Theoretical",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TechnicalRequirements = "",
            DeliveryDate = deliveryDate ?? DateTime.Today.AddMonths(1),
            MaterialPlanStatus = (int)status,
            MaterialPlanRate = rate,
            MaterialPlanProportion = proportion,
            TheoreticalCutoffDate = cutoff,
        });
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_待投料格_排除单一成品采购_不按用料计划态过滤()
    {
        using var ctx = CreateDbContext();
        // 完善用料档：
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 1000m; });
        // 「单一成品采购」→ 待投料口径排除
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 2000m; e.FinishPlanWeight = 2000m; });
        // 计划性不符 → 排除
        SeedComputedSummary(ctx, "WO003", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.BOrder; e.TotalWeight = 3000m; });
        // 现用料计划 = 满足 → 2026-12 起完善用料收敛单行、**不再按用料计划态过滤**，仍列入
        SeedComputedSummary(ctx, "WO004", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 4000m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.Partial, 50m, cutoff: new DateTime(2026, 10, 1));
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Partial, 50m);
        SeedListSummary(ctx, "WO003", MaterialPlanStatus.Partial, 50m);
        SeedListSummary(ctx, "WO004", MaterialPlanStatus.Satisfied, 100m);
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.AUrgent, purchaseOnly: false);

        r.Select(x => x.WorkOrderNo).Should().BeEquivalentTo(new[] { "WO001", "WO004" });
        var row = r.Single(x => x.WorkOrderNo == "WO001");
        row.MaterialPlanStatus.Should().Be(MaterialPlanStatus.Partial);
        row.DeliveryState.Should().Be(DeliveryState.SolutionAnnealedAndPickled);
        row.LengthStatus.Should().Be(LengthStatus.Fixed);
        row.TheoreticalCutoffDate.Should().Be(new DateTime(2026, 10, 1));
        // 理论缺少量 = 总重量 × 1.1 × (1 − 满足率/100) = 1000 × 1.1 × 0.5
        row.TheoryMissingWeight.Should().Be(550m);
        // 理论补料量 = 粗略补料量 = 总重 × 1.1 × Max(0, 1.05 − 估算投料总比/100)；本夹具估算比 0 → 1.05
        row.TheoryReplenishWeight.Should().Be(1000m * 1.1m * 1.05m);
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_成购格_含单一成品采购_按成品采购计划量大于零()
    {
        using var ctx = CreateDbContext();
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.CSlow; e.TotalWeight = 1000m; e.FinishPlanWeight = 1000m; });
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.CSlow; e.TotalWeight = 2000m; e.SemiPlanWeight = 2000m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.NotPlanned, 0m, proportion: "成100%");
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Partial, 30m, proportion: "荒100%");
        await ctx.SaveChangesAsync();

        // 成购「未购」行（2026-12 起成购拆 4 阶段：未购 / 已购未至 / 已至在库 / 已出库未开卡）
        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, UrgencyLevelKeys.CSlow, purchaseOnly: true);

        r.Should().HaveCount(1);
        r.Single().WorkOrderNo.Should().Be("WO001");
        r.Single().MaterialPlanProportion.Should().Be("成100%");
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_执行用料五阶段档_不按用料计划状态过滤()
    {
        using var ctx = CreateDbContext();
        // 阶段①「计划料未购」：WO001 穿孔 1000 − 500 = 500；WO002 穿孔 2000 − 1000 = 1000
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 1000m; e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 500m; });
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 2000m; e.PiercingPlanWeight = 2000m; e.PiercingSubOutWeight = 1000m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.Satisfied, 100m);
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Excess, 130m);
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, UrgencyLevelKeys.AUrgent, purchaseOnly: false);

        // ⚠️ 执行用料 5 阶段伪键不按用料计划态过滤（同执行档基础口径）
        r.Should().HaveCount(2);
        r.Select(x => x.MaterialPlanStatus)
            .Should().BeEquivalentTo(new[] { MaterialPlanStatus.Satisfied, MaterialPlanStatus.Excess });
        r.Single(x => x.WorkOrderNo == "WO001").TheoryMissingWeight.Should().Be(0m);   // 满足率 100 → 归零
        // 理论补料量 = 该阶段重量（与矩阵阶段格同源）
        r.Single(x => x.WorkOrderNo == "WO001").TheoryReplenishWeight.Should().Be(500m);
        r.Single(x => x.WorkOrderNo == "WO002").TheoryReplenishWeight.Should().Be(1000m);
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_无总览读模型行_归未计划_满足率按零计()
    {
        using var ctx = CreateDbContext();
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.DSlow; e.TotalWeight = 100m; });
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.DSlow, purchaseOnly: false);

        r.Should().HaveCount(1);
        r.Single().MaterialPlanStatus.Should().Be(MaterialPlanStatus.NotPlanned);
        r.Single().TheoryMissingWeight.Should().Be(110m);   // 100 × 1.1 × (1 − 0)
        r.Single().TheoreticalCutoffDate.Should().BeNull();
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_满足率超一百_理论缺少量归零_并按交货日期升序()
    {
        using var ctx = CreateDbContext();
        // ⚠️ 交货日期取自执行读模型（下钻行的 DeliveryDate 来源）→ 排序断言须在这里区分
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.BOrder; e.TotalWeight = 500m; e.DeliveryDate = new DateTime(2026, 12, 1); });
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.BOrder; e.TotalWeight = 600m; e.DeliveryDate = new DateTime(2026, 11, 1); });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.Partial, 120m, deliveryDate: new DateTime(2026, 12, 1));
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Partial, 60m, deliveryDate: new DateTime(2026, 11, 1));
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.BOrder, purchaseOnly: false);

        // 按交货日期升序 → WO002(11/1) 在前
        r.Select(x => x.WorkOrderNo).Should().Equal("WO002", "WO001");
        r.Single(x => x.WorkOrderNo == "WO001").TheoryMissingWeight.Should().Be(0m);
        r.Single(x => x.WorkOrderNo == "WO002").TheoryMissingWeight.Should().Be(600m * 1.1m * 0.4m);
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_倍率配置生效_并可按计划性过滤()
    {
        using var ctx = CreateDbContext();
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; e.TotalWeight = 100m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.NotPlanned, 0m);
        await ctx.SaveChangesAsync();

        var procMap = new Dictionary<string, decimal> { ["RawMaterialRatio"] = 1.5m };
        var svc = CreateService(ctx, new Dictionary<string, decimal>(), procMap);

        (await svc.GetPendingOrderDetailsAsync(RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.APlusUrgent, false))
            .Single().TheoryMissingWeight.Should().Be(150m);

        // 计划性不符 → 空
        (await svc.GetPendingOrderDetailsAsync(RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.DSlow, false))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_质量补料行_与矩阵格同口径_理论补料量合计等于格重量()
    {
        using var ctx = CreateDbContext();
        // 质量补料口径（2026-12 改版）：粗略补料量 = 总重 × 1.1 × Max(0, 1.05 − 估算投料总比/100)，**不减已投料**
        // 估算投料总比 = 流转比（本夹具无其它分项）→ WO001 = 50 → 系数 0.55；WO002 = 25 → 系数 0.80
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; e.TotalWeight = 1000m;
            e.InputWeight = 300m; e.FlowOutputRatio = 50m;
        });
        SeedComputedSummary(ctx, "WO002", e =>
        {
            e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; e.TotalWeight = 400m; e.FlowOutputRatio = 25m;
        });
        // 「单一成品采购」→ 待投料口径排除（与矩阵格同门控）
        SeedComputedSummary(ctx, "WO003", e =>
        {
            e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; e.TotalWeight = 2000m; e.FinishPlanWeight = 2000m;
        });
        // 非「原料锁定」阶段 → 不入该行
        SeedComputedSummary(ctx, "WO004", e =>
        {
            e.ScheduleStage = 3; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent; e.TotalWeight = 5000m;
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var summary = await svc.GetPendingSummaryAsync(splitRows: true);
        var rowIndex = Array.IndexOf(RawMaterialLockMatrixRows.SplitRows, RawMaterialLockRemarkKeys.QualityReplenish);
        var row = summary.MatrixRows[rowIndex];

        // 质量补料行**不做**「现用料计划」过滤 → 与格计数逐单对齐
        var detail = await svc.GetPendingOrderDetailsAsync(RawMaterialLockRemarkKeys.QualityReplenish, "", false);

        row.RowCount.Should().Be(2);
        detail.Should().HaveCount(2);
        detail.Select(x => x.WorkOrderNo).Should().BeEquivalentTo(new[] { "WO001", "WO002" });
        // 不变式：弹窗「理论补料量」列合计 ≡ 矩阵该行重量
        detail.Sum(x => x.TheoryReplenishWeight).Should().Be(row.RowPendingWeight);
        detail.Single(x => x.WorkOrderNo == "WO001").TheoryReplenishWeight.Should().Be(605m);   // 1000×1.1×0.55
        detail.Single(x => x.WorkOrderNo == "WO002").TheoryReplenishWeight.Should().Be(352m);   // 400×1.1×0.80
    }

    // ========== 完善用料单行（2026-12 改版：待投料收敛 1 行；用料计划态只用于成购「已计划 / 部分采购」分流） ==========

    /// <summary>种一条完善用料工单 + 其用料计划态（成购分流用）；<paramref name="extra"/> 可补计划量等字段</summary>
    private void SeedImprovePlan(AppDbContext ctx, string workOrderNo, decimal totalWeight,
        MaterialPlanStatus planStatus, DateTime? cutoff = null,
        Action<WorkOrderExecutionSummary>? extra = null)
    {
        SeedComputedSummary(ctx, workOrderNo, e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = totalWeight;
            e.TheoreticalCutoffDate = cutoff;
            extra?.Invoke(e);
        });
        SeedListSummary(ctx, workOrderNo, planStatus, 0m, cutoff: cutoff);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_拆行模式_完善用料单行_粗略补料量与成购四行()
    {
        using var ctx = CreateDbContext();
        SeedImprovePlan(ctx, "WO001", 1000m, MaterialPlanStatus.NotPlanned);   // 无计划量
        SeedImprovePlan(ctx, "WO002", 2000m, MaterialPlanStatus.Partial,        // 部分档 + 已发生外购
            extra: e =>
            {
                e.PiercingPlanWeight = 1500m; e.PiercingSubOutWeight = 1500m;   // 穿孔无缺口
                e.FinishPlanWeight = 800m; e.FinishOrderWeight = 300m; e.FinishInWeight = 200m;
            });
        SeedImprovePlan(ctx, "WO003", 3000m, MaterialPlanStatus.Satisfied,      // 满足（原料型）
            extra: e => { e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 900m; });
        SeedImprovePlan(ctx, "WO004", 4000m, MaterialPlanStatus.Excess,         // 满足（单一成品采购）
            extra: e => { e.FinishPlanWeight = 500m; e.FinishOrderWeight = 400m; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);
        var basic = await svc.GetPendingSummaryAsync();

        // 行结构：拆行 11 行（待投料 7 + 成购 4）/ 基础 3 行
        split.MatrixRowLabels.Should().HaveCount(11);
        basic.MatrixRowLabels.Should().HaveCount(3);
        split.MatrixRows.Should().HaveCount(11);
        // 行标签逐行取自单一出口 ToLabel（防行序 / 后缀漂移）
        split.MatrixRowLabels.Should().Equal(
            RawMaterialLockMatrixRows.SplitRows.Select(RawMaterialLockMatrixRows.ToLabel));

        // ① 完善用料（待投料单行）：粗略补料量 = 总重 × 1.1 × Max(0, 1.05 − 估算投料总比/100)
        //    本夹具读模型未填流转比 / 满足率 → 估算投料总比 = 0 → 系数 1.05：
        //    WO001 = 1000×1.1×1.05 = 1155；WO002 = 2000×1.1×1.05 = 2310；WO003 = 3000×1.1×1.05 = 3465；
        //    WO004 是「单一成品采购」（仅成品计划量）→ 剔除待投料行
        var improveRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockRemarkKeys.ImprovePlan)];
        improveRow.RowCount.Should().Be(3);
        improveRow.RowPendingWeight.Should().Be(1155m + 2310m + 3465m);
        improveRow.RowPurchaseCount.Should().Be(0);   // 成购缺口走「已计划 / 部分采购」两行
        improveRow.RowPurchaseWeight.Should().Be(0m);

        // ② 质量补料（待投料单行）：本夹具无该档工单
        var qualityRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockRemarkKeys.QualityReplenish)];
        qualityRow.RowCount.Should().Be(0);
        qualityRow.RowPendingWeight.Should().Be(0m);

        // ③ 执行用料 5 阶段：本夹具无执行档工单
        foreach (var stageKey in RawMaterialLockMatrixRows.SplitRows.Where(RawMaterialLockMatrixRows.IsExecuteStageKey))
        {
            var stageRow = split.MatrixRows[Array.IndexOf(RawMaterialLockMatrixRows.SplitRows, stageKey)];
            stageRow.RowCount.Should().Be(0);
            stageRow.RowPendingWeight.Should().Be(0m);
        }

        // ④ 成购（外购成品）4 行：本夹具 4 单均为完善用料档（成购仅统计执行档 ExecutePlan）
        //    → 未购 / 已购未至 / 已至在库 / 已出库未开卡 四行恒 0（待投料侧亦无该行）
        foreach (var key in RawMaterialLockMatrixRows.PurchaseRows)
        {
            var row = split.MatrixRows[Array.IndexOf(RawMaterialLockMatrixRows.SplitRows, key)];
            row.RowCount.Should().Be(0);
            row.RowPendingWeight.Should().Be(0m);
            row.RowPurchaseCount.Should().Be(0);
            row.RowPurchaseWeight.Should().Be(0m);
        }

        // ⚠️ 工单级标量与基础模式完全一致（该标量未随拆行改变口径）
        split.PendingWeight.Should().Be(basic.PendingWeight);
        split.TotalWeight.Should().Be(basic.TotalWeight);
        split.MatrixGrandTotals.PendingWeight.Should().Be(1155m + 2310m + 3465m);
        split.MatrixGrandTotals.PurchaseWeight.Should().Be(0m);   // 无执行档工单 → 成购 4 行全零
        // 去重工单数：WO004 为「单一成品采购」→ 待投料行剔除、且无成购行 → 不计入（3 单）
        split.MatrixDistinctOrderCount.Should().Be(3);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_拆行模式_执行档拆五阶段_原料表剔除成品档()
    {
        using var ctx = CreateDbContext();
        // WO001：阶段①未购（原料侧）= 荒管 1000 − 900 = 100（不门控）；
        // 成购「已购未至」= 成品采购待回收 600（挂成购行，不落原料行）
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2000m;
            e.SemiPlanWeight = 1000m;
            e.SemiOrderWeight = 900m;
            e.SemiInWeight = 1000m;
            e.FinishPlanWeight = 1000m;
            e.FinishOrderWeight = 1000m;
            e.FinishPendingWeight = 600m;
        });
        // WO002：阶段①未购 = 穿孔 1000 − 999 = 1（**不门控**，故 1 也计）；其余阶段无对应量
        SeedComputedSummary(ctx, "WO002", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 1000m;
            e.PiercingPlanWeight = 1000m;
            e.PiercingSubOutWeight = 999m;
        });
        // WO003：单一成品采购 → 待投料 5 阶段**排除**；仅成购「未购」行 = 500
        SeedComputedSummary(ctx, "WO003", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 500m;
            e.FinishPlanWeight = 500m;
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);

        var stage1Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)];
        var finishUnpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)];
        var finishOrderedPendingRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)];

        // 阶段①「计划料未购」= 穿孔/荒管 Max(0, 计划 − 已下单)，**不门控** → WO001 100 + WO002 1 = 101
        stage1Row.RowCount.Should().Be(2);
        stage1Row.RowPendingWeight.Should().Be(101m);
        // 阶段②~⑤ 本夹具无对应字段 → 0
        foreach (var stageKey in new[]
                 {
                     RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending,
                     RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut,
                     RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened,
                     RawMaterialLockMatrixRows.ExecutePlanUnplanned
                 })
        {
            var row = split.MatrixRows[Array.IndexOf(RawMaterialLockMatrixRows.SplitRows, stageKey)];
            row.RowCount.Should().Be(0);
            row.RowPendingWeight.Should().Be(0m);
        }

        // 成购（外购成品）4 阶段：未购（WO003 500）/ 已购未至（WO001 600）；已至在库、已出库未开卡恒 0；待投料侧恒 0
        finishUnpurchasedRow.RowCount.Should().Be(0);
        finishUnpurchasedRow.RowPendingWeight.Should().Be(0m);
        finishUnpurchasedRow.RowPurchaseCount.Should().Be(1);
        finishUnpurchasedRow.RowPurchaseWeight.Should().Be(500m);
        finishOrderedPendingRow.RowCount.Should().Be(0);
        finishOrderedPendingRow.RowPendingWeight.Should().Be(0m);
        finishOrderedPendingRow.RowPurchaseCount.Should().Be(1);
        finishOrderedPendingRow.RowPurchaseWeight.Should().Be(600m);
        foreach (var key in new[]
                 {
                     RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut,
                     RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened
                 })
        {
            var row = split.MatrixRows[Array.IndexOf(RawMaterialLockMatrixRows.SplitRows, key)];
            row.RowPurchaseCount.Should().Be(0);
            row.RowPurchaseWeight.Should().Be(0m);
        }

        // 基础 3 行模式不受影响：执行档仍是单行、量走 CalcPending
        var basic = await svc.GetPendingSummaryAsync();
        var basicExecRow = basic.MatrixRows[Array.IndexOf(RawMaterialLockRemarkKeys.All, RawMaterialLockRemarkKeys.ExecutePlan)];
        basicExecRow.RowCount.Should().Be(2);                         // WO001 + WO002（WO003「单一成品采购」被排除）
        basicExecRow.RowPendingWeight.Should().Be(
            (2000m - 1000m) * 1.1m + 1000m * 1.1m);

        // 矩阵涉及工单去重数（卡片顶部「工单总数」口径）：本夹具 3 单各有所归 → 3
        split.MatrixDistinctOrderCount.Should().Be(3);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_拆行模式_同一工单落两阶段行_去重工单数只计一次()
    {
        using var ctx = CreateDbContext();
        // 单工单同时落「阶段①计划料未购」（荒管 1000 − 700 = 300）与「阶段②计划料已购未至」（SemiPendingWeight 800）
        // 故格计数之和 = 2，而去重工单数 = 1（卡片顶部按表格口径 + 按工单号去重）
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2000m;
            e.PiercingPlanWeight = 1000m;
            e.PiercingSubOutWeight = 1000m;
            e.SemiPlanWeight = 1000m;
            e.SemiOrderWeight = 700m;          // 阶段①未购 = 300
            e.SemiPendingWeight = 800m;        // 阶段②已购未至 = 800
        });
        await ctx.SaveChangesAsync();

        var split = await CreateService(ctx).GetPendingSummaryAsync(splitRows: true);

        var stage1Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)];
        var stage2Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending)];
        stage1Row.RowCount.Should().Be(1);                   // 阶段①未购
        stage1Row.RowPendingWeight.Should().Be(300m);
        stage2Row.RowCount.Should().Be(1);                   // 阶段②已购未至
        stage2Row.RowPendingWeight.Should().Be(800m);
        split.MatrixGrandTotals.Count.Should().Be(2);             // 格计数之和：同一工单被计两次
        split.MatrixDistinctOrderCount.Should().Be(1);            // 去重工单数：只计一次
        // 矩阵阶段合计 = 1100；工单级标量 CalcPending 仍按旧口径（= 2200，含投料倍率）
        split.MatrixGrandTotals.PendingWeight.Should().Be(1100m);
        split.PendingWeight.Should().Be(2200m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_原料已购未至与成购成品未购在途_分列不同行()
    {
        using var ctx = CreateDbContext();
        // 阶段①未购 = 穿孔 2000 − 2000 = 0、荒管 0；
        // 阶段②已购未至 = 委外待回收 1500（PiercingSubPendingWeight）；
        // 成购侧：成品未购 = 300 − 150 = 150（挂成购未购行）、成品已购未至 = 50（挂成购已购未至行）
        SeedComputedSummary(ctx, "WO010", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2300m;
            e.PiercingPlanWeight = 2000m;
            e.PiercingSubOutWeight = 2000m;
            e.PiercingSubPendingWeight = 1500m;
            e.FinishPlanWeight = 300m;
            e.FinishOrderWeight = 150m;
            e.FinishInWeight = 100m;
            e.FinishPendingWeight = 50m;
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);

        var stage1Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)];
        var stage2Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending)];
        var finishUnpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)];
        var finishOrderedPendingRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)];

        stage1Row.RowCount.Should().Be(0);                      // 阶段①未购 0 → 不计该单
        stage1Row.RowPendingWeight.Should().Be(0m);
        stage2Row.RowCount.Should().Be(1);                      // 阶段②已购未至 1500
        stage2Row.RowPendingWeight.Should().Be(1500m);
        // 成购两行：成品未购 150 / 成品已购未至 50
        finishUnpurchasedRow.RowPurchaseCount.Should().Be(1);
        finishUnpurchasedRow.RowPurchaseWeight.Should().Be(150m);
        finishOrderedPendingRow.RowPurchaseCount.Should().Be(1);
        finishOrderedPendingRow.RowPurchaseWeight.Should().Be(50m);
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_下钻量与矩阵格同源_成购四阶段取成品各阶段量()
    {
        using var ctx = CreateDbContext();
        // 完善档：理论缺少量 = 总重 × 倍率 × (1 − 用料计划满足率) = 1000 × 1.1 × 1 = 1100
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 1000m;
            e.FinishPlanWeight = 200m;
            e.FinishInWeight = 100m;
            e.InputWeight = 100m;
            e.PiercingPlanWeight = 300m;
        });
        // 执行档·成品未购：成品计划 1000 已采购 0 → 成品未购 1000（越过 200kg 下限）→ 落「成购·未购」行
        SeedComputedSummary(ctx, "WO002", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.CSlow;
            e.TotalWeight = 1000m;
            e.FinishPlanWeight = 1000m;
            e.FinishInWeight = 100m;
        });
        // 执行档·成品已购未至：成品计划 = 已采购 500（未购 0）→ 采购待回收 300 落「成购·已购未至」行
        SeedComputedSummary(ctx, "WO003", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.CSlow;
            e.TotalWeight = 500m;
            e.FinishPlanWeight = 500m;
            e.FinishOrderWeight = 500m;
            e.FinishInWeight = 200m;
            e.FinishPendingWeight = 300m;
        });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.NotPlanned, 0m);
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Satisfied, 0m);
        SeedListSummary(ctx, "WO003", MaterialPlanStatus.Satisfied, 0m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // ① 完善用料（单行）：弹窗「理论缺少量」列取 TheoryMissingWeight（原「待投料量」列已删，2026-09-17 用户决策）
        var pendingRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        pendingRows.Single().TheoryMissingWeight.Should().Be(1100m);
        pendingRows.Single().TotalWeight.Should().Be(1000m);   // 总重列口径不变

        // ② 执行档·原料未购行（待投料格）：两单均「单一成品采购」→ 原料侧无缺口 → 空清单
        var unpurchasedRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, UrgencyLevelKeys.CSlow, purchaseOnly: false);
        unpurchasedRows.Should().BeEmpty();

        // ③ 执行档·原料已购未至行（待投料格）：本夹具无原料委外/采购待回收 → 空清单
        var orderedPendingRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending, UrgencyLevelKeys.CSlow, purchaseOnly: false);
        orderedPendingRows.Should().BeEmpty();

        // ④ 成购四阶段（外购成品，purchaseOnly：不过滤「现用料计划」、含单一成品采购）
        var finishUnpurchased = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, UrgencyLevelKeys.CSlow, purchaseOnly: true);
        finishUnpurchased.Select(x => x.WorkOrderNo).Should().Equal("WO002");
        finishUnpurchased.Single().FinishUnpurchasedWeight.Should().Be(1000m);

        var finishOrderedPending = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending, UrgencyLevelKeys.CSlow, purchaseOnly: true);
        finishOrderedPending.Select(x => x.WorkOrderNo).Should().Equal("WO003");
        finishOrderedPending.Single().FinishOrderedPendingWeight.Should().Be(300m);

        // ⑤ 与矩阵格同源：格内量 = 清单同名字段之和（弹窗吨位取本档关键量以保证点开前后一致）
        var summary = await svc.GetPendingSummaryAsync(splitRows: true);
        var finishUnpurchasedRow = summary.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)];
        var finishOrderedPendingRow = summary.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)];

        // 成购未购行 / 已购未至行：与下钻清单同源同量
        finishUnpurchasedRow.RowPurchaseCount.Should().Be(1);
        finishUnpurchasedRow.RowPurchaseWeight.Should().Be(finishUnpurchased.Sum(x => x.FinishUnpurchasedWeight));
        finishOrderedPendingRow.RowPurchaseCount.Should().Be(1);
        finishOrderedPendingRow.RowPurchaseWeight.Should().Be(finishOrderedPending.Sum(x => x.FinishOrderedPendingWeight));
    }

    [Fact]
    public async Task GetPendingSummaryAsync_原料五阶段剔除成品档_成品缺口只由成购块表达()
    {
        using var ctx = CreateDbContext();
        // 混合工单（非单一成品采购）：
        //   阶段①未购（原料侧）= 穿孔 1000 − 800 = 200 + 荒管 500 − 300 = 200 = 400（不门控；成品档**不属于**原料侧）；
        //   成购四阶段（成品侧）：未购 = 600 − 100 = 500（挂成购·未购行）；本夹具未置成品在途/在库/已出库量 → 其余 3 行 0
        SeedComputedSummary(ctx, "WO100", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2100m;
            e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 800m;
            e.SemiPlanWeight = 500m;      e.SemiOrderWeight = 300m;
            e.FinishPlanWeight = 600m;    e.FinishOrderWeight = 100m; e.FinishInWeight = 100m;
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);
        var stage1Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)];
        var stage2Row = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending)];
        var purchaseUnpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)];
        var purchaseOrderedPendingRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)];

        // ① 阶段①「计划料未购」只计**原料侧** 400（成品档 500 由成购块表达）
        stage1Row.RowCount.Should().Be(1);
        stage1Row.RowPendingWeight.Should().Be(400m);
        // ② 阶段②本夹具无「已购未至」字段 → 0
        stage2Row.RowPendingWeight.Should().Be(0m);
        // ③ 成购·未购行 = 成品未购 500；成购·已购未至行 = 0（本夹具未置成品在途量）
        purchaseUnpurchasedRow.RowPurchaseCount.Should().Be(1);
        purchaseUnpurchasedRow.RowPurchaseWeight.Should().Be(500m);
        purchaseOrderedPendingRow.RowPurchaseWeight.Should().Be(0m);

        // ④ 下钻与格同源且互斥：阶段①只列该单（PlanUnpurchasedWeight = 400），成购·未购行 = 成品 500
        var rawRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        rawRows.Select(x => x.WorkOrderNo).Should().Equal("WO100");
        rawRows.Single().PlanUnpurchasedWeight.Should().Be(400m);
        rawRows.Single().UnpurchasedWeight.Should().Be(400m);           // 原料侧（= 三档 900 − 成品档 500）
        rawRows.Single().FinishUnpurchasedWeight.Should().Be(500m);     // 成品档仍随行带出（供弹窗列展示）
        (await svc.GetPendingOrderDetailsAsync(
                RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, UrgencyLevelKeys.APlusUrgent, purchaseOnly: true))
            .Single().FinishUnpurchasedWeight.Should().Be(500m);
    }
}
