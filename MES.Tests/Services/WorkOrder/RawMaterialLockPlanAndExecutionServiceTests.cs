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
        // Total=1000, 成购缺口=200-100=100, base=(1000-100)*1.1=990, pending=990-100(已投)=890
        // 注1：PiercingPlanWeight>0 使其非「单一成品采购」工单（方案 B 待投料排除口径），否则不计入标量
        // 注2：备注=执行用料计划，成购口径仅统计 ExecutePlan 工单（2026-09-10）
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
        r.PurchaseWeight.Should().Be(100m);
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
    public async Task GetPendingOrderDetailsAsync_待投料格_排除单一成品采购_且只保留未计划与部分()
    {
        using var ctx = CreateDbContext();
        // 完善用料计划档：
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 1000m; });
        // 「单一成品采购」→ 待投料口径排除
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 2000m; e.FinishPlanWeight = 2000m; });
        // 计划性不符 → 排除
        SeedComputedSummary(ctx, "WO003", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.BOrder; e.TotalWeight = 3000m; });
        // 现用料计划 = 满足 → 清单不列入
        SeedComputedSummary(ctx, "WO004", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 4000m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.Partial, 50m, cutoff: new DateTime(2026, 10, 1));
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Partial, 50m);
        SeedListSummary(ctx, "WO003", MaterialPlanStatus.Partial, 50m);
        SeedListSummary(ctx, "WO004", MaterialPlanStatus.Satisfied, 100m);
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.AUrgent, purchaseOnly: false);

        r.Should().HaveCount(1);
        var row = r.Single();
        row.WorkOrderNo.Should().Be("WO001");
        row.MaterialPlanStatus.Should().Be(MaterialPlanStatus.Partial);
        row.DeliveryState.Should().Be(DeliveryState.SolutionAnnealedAndPickled);
        row.LengthStatus.Should().Be(LengthStatus.Fixed);
        row.TheoreticalCutoffDate.Should().Be(new DateTime(2026, 10, 1));
        // 理论缺少量 = 总重量 × 1.1 × (1 − 满足率/100) = 1000 × 1.1 × 0.5
        row.TheoryMissingWeight.Should().Be(550m);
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

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ExecutePlan, UrgencyLevelKeys.CSlow, purchaseOnly: true);

        r.Should().HaveCount(1);
        r.Single().WorkOrderNo.Should().Be("WO001");
        r.Single().MaterialPlanProportion.Should().Be("成100%");
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_执行用料计划档_不再按用料计划状态过滤()
    {
        using var ctx = CreateDbContext();
        SeedComputedSummary(ctx, "WO001", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 1000m; });
        SeedComputedSummary(ctx, "WO002", e => { e.ScheduleStage = 2; e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan; e.UrgencyLevel = UrgencyLevelKeys.AUrgent; e.TotalWeight = 2000m; });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.Satisfied, 100m);
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Excess, 130m);
        await ctx.SaveChangesAsync();

        var r = await CreateService(ctx).GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ExecutePlan, UrgencyLevelKeys.AUrgent, purchaseOnly: false);

        // ⚠️ 真库 ExecutePlan 档 ScheduleStage=2 工单的用料计划态全为 满足/超量 → 若沿用「未计划+部分」过滤会恒空
        //    （2026-09-17 用户报「执行用料计划显示无数据」）；「现用料计划」过滤只适用于完善用料计划档
        r.Should().HaveCount(2);
        r.Select(x => x.MaterialPlanStatus)
            .Should().BeEquivalentTo(new[] { MaterialPlanStatus.Satisfied, MaterialPlanStatus.Excess });
        r.Single(x => x.WorkOrderNo == "WO001").TheoryMissingWeight.Should().Be(0m);   // 满足率 100 → 归零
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
        // 质量补料口径：pending = TotalWeight × 1.1 × (1 − 流转比/100)，**不减已投料**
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

        // 质量补料行**不做**「现用料计划」过滤（ToPlanStatuses 返回 null）→ 与格计数逐单对齐
        var detail = await svc.GetPendingOrderDetailsAsync(RawMaterialLockRemarkKeys.QualityReplenish, "", false);

        row.RowCount.Should().Be(2);
        detail.Should().HaveCount(2);
        detail.Select(x => x.WorkOrderNo).Should().BeEquivalentTo(new[] { "WO001", "WO002" });
        // 不变式：弹窗「理论补料量」列合计 ≡ 矩阵该行重量
        detail.Sum(x => x.TheoryReplenishWeight).Should().Be(row.RowPendingWeight);
        detail.Single(x => x.WorkOrderNo == "WO001").TheoryReplenishWeight.Should().Be(550m);   // 1000×1.1×(1−50%)
        detail.Single(x => x.WorkOrderNo == "WO002").TheoryReplenishWeight.Should().Be(330m);   // 400×1.1×(1−25%)
    }

    // ========== 完善用料计划档拆行（2026-09-17：未完整 = 未计划+部分 / 已计划 = 满足+超量 / 部分采购 = 部分【仅成购】） ==========

    /// <summary>种一条完善用料计划工单 + 其用料计划态（拆行分流用）；<paramref name="extra"/> 可补计划量等字段</summary>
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
    public async Task GetPendingSummaryAsync_拆行模式_完善档分三行_按量分流与行标签()
    {
        using var ctx = CreateDbContext();
        SeedImprovePlan(ctx, "WO001", 1000m, MaterialPlanStatus.NotPlanned);   // 未完整（无计划量）
        SeedImprovePlan(ctx, "WO002", 2000m, MaterialPlanStatus.Partial,        // 未完整 + 部分采购
            extra: e =>
            {
                e.PiercingPlanWeight = 1500m; e.PiercingSubOutWeight = 1500m;   // 穿孔无缺口
                e.FinishPlanWeight = 800m; e.FinishOrderWeight = 300m; e.FinishInWeight = 200m;
            });
        SeedImprovePlan(ctx, "WO003", 3000m, MaterialPlanStatus.Satisfied,      // 已计划（原料型）
            extra: e => { e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 900m; });
        SeedImprovePlan(ctx, "WO004", 4000m, MaterialPlanStatus.Excess,         // 已计划（外购型）
            extra: e => { e.FinishPlanWeight = 500m; e.FinishOrderWeight = 400m; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);
        var basic = await svc.GetPendingSummaryAsync();

        // 行结构：拆行 7 行（含只出现在成购矩阵的「部分采购」）/ 基础 4 行
        // 行序 = 完善·未完整 → 完善·已计划 → 完善·部分采购 → 执行·未购 → 执行·在途 → 质量补料 → 生产返整补足
        split.MatrixRowLabels.Should().HaveCount(7);
        basic.MatrixRowLabels.Should().HaveCount(4);
        split.MatrixRows.Should().HaveCount(7);
        split.MatrixRowLabels[0].Should().Be("完善用料计划·未完整");
        split.MatrixRowLabels[1].Should().Be("完善用料计划·已计划");
        split.MatrixRowLabels[2].Should().Be("完善用料计划·部分采购");
        split.MatrixRowLabels[3].Should().Be("执行用料计划·未购");
        split.MatrixRowLabels[4].Should().Be("执行用料计划·在途");
        split.MatrixRowLabels[5].Should().Be(
            RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.QualityReplenish));
        split.MatrixRowLabels[6].Should().Be(
            RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.ExecuteRework));

        // ① 未完整（未计划 + 部分）：仍取待投料量 CalcPending
        //    WO001 = 1000×1.1 = 1100；WO002 = (2000 − (800−200))×1.1 = 1540
        split.MatrixRows[0].RowCount.Should().Be(2);
        split.MatrixRows[0].RowPendingWeight.Should().Be(1100m + 1540m);
        split.MatrixRows[0].RowPurchaseCount.Should().Be(0);   // 该行不挂成购
        split.MatrixRows[0].RowPurchaseWeight.Should().Be(0m);

        // ② 已计划（满足 + 超量）：**单行两量之和** —— 待投料格 = 原料侧未购量 + 在途量、成购格 = 成品未购量 + 成品在途量
        //    WO003（原料型）：原料侧未购 1000−900 = 100（> 3% 门槛）、原料未至 1000 → 在途 900 → 待投料格 1000
        //    WO004（外购型）：成品未购 500−400 = 100、原料未至 500、成品在途 400−0 = 400 → 在途 Max(0, 500−100−400) = 0
        //           → 原料侧未购 = 0（缺口全在成品档，2026-09-17 修正后原料表剔除）→ **待投料格 0、不计入本行**；
        //             成购格 = 100 + 400 = 500（成品缺口由成购矩阵单独表达）
        split.MatrixRows[1].RowCount.Should().Be(1);
        split.MatrixRows[1].RowPendingWeight.Should().Be(1000m);
        split.MatrixRows[1].RowPurchaseCount.Should().Be(1);
        split.MatrixRows[1].RowPurchaseWeight.Should().Be(500m);

        // ③ 部分采购（仅成购）：WO002 成品未购 500 + 成品在途 100 = 600；待投料格恒 0
        split.MatrixRows[2].RowCount.Should().Be(0);
        split.MatrixRows[2].RowPendingWeight.Should().Be(0m);
        split.MatrixRows[2].RowPurchaseCount.Should().Be(1);
        split.MatrixRows[2].RowPurchaseWeight.Should().Be(600m);

        // ④ 执行档本夹具无数据
        split.MatrixRows[3].RowCount.Should().Be(0);
        split.MatrixRows[4].RowCount.Should().Be(0);

        // ⚠️ 工单级标量与基础模式完全一致（该标量未随拆行改变口径）
        split.PendingWeight.Should().Be(basic.PendingWeight);
        split.TotalWeight.Should().Be(basic.TotalWeight);
        // ⚠️ 待投料合计 = 未完整 2640（1100 + 1540） + 已计划 1000（WO003；WO004 原料侧未购为 0 已剔除）
        split.MatrixGrandTotals.PendingWeight.Should().Be(2640m + 1000m);
        split.MatrixGrandTotals.PurchaseWeight.Should().Be(500m + 600m);
        // 去重工单数：四单均对矩阵有贡献
        split.MatrixDistinctOrderCount.Should().Be(4);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_拆行模式_执行档拆未购与在途两行_原料表剔除成品档()
    {
        using var ctx = CreateDbContext();
        // WO001：三档缺口中仅荒管档越过 3% 门槛（1000 − 900 = 100 > 30）→ 未购 100；
        //        原料未至 = (1000+1000) − (0+1000) = 1000 > 2000×3% → 1000；
        //        ⚠️ 成品在途量 = 成品已采购 − 成品到货 = 1000 − 0 = 1000（已下单未到货）；
        //        在途 = Max(0, 1000 − 100 − 1000) = 0（外购占比大 → 在途被扣空）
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
        });
        // WO002：小缺口全被 3% 门槛归零（穿孔 1000 − 999 = 1 ≤ 30）→ 未购 0、只落「在途」行
        //        原料未至 = 1000 − 0 = 1000 > 30 → 1000；成品在途量 0；在途 = 1000 − 0 − 0 = 1000
        SeedComputedSummary(ctx, "WO002", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 1000m;
            e.PiercingPlanWeight = 1000m;
            e.PiercingSubOutWeight = 999m;
        });
        // WO003：单一成品采购（其余 6 类计划量全 0）→ 执行档两行**不排除**（成购矩阵仍要它）
        //        原料未至 = 500 − 0 = 500 > 15 → 500；未购 = 500 − 0 = 500 > 15 → 500；
        //        成品未购 = 500（挂「未购」行）、成品在途 = 0 → 在途 = Max(0, 500 − 500 − 0) = 0（纯外购工单在途恒 0）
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

        var unpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanUnpurchased)];
        var transitRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanInTransit)];

        // 「N 工单」= 该格对应口径的条数：未购行只数**原料侧**未购量 > 0 的工单，在途行只数在途量 > 0 的工单
        unpurchasedRow.RowCount.Should().Be(1);                       // 仅 WO001(荒管缺口 100)；WO003 缺口全在成品档 → 只落成购矩阵
        unpurchasedRow.RowPendingWeight.Should().Be(100m);
        transitRow.RowCount.Should().Be(1);                           // 仅 WO002(1000)；WO001/WO003 扣除外购后归 0
        transitRow.RowPendingWeight.Should().Be(1000m);

        // ⚠️ 在途量 = Max(0, 原料未至 − 三档未购量 − 成品在途量)（逐工单、不设门槛，2026-09-17 用户「排除外购」口径）；
        //    缺口被扣光时取 0（故「未购 + 在途 + 成品在途」在扣空场景下 > 原料未至，不构成恒等式）
        (unpurchasedRow.RowPendingWeight + transitRow.RowPendingWeight).Should().Be(100m + 1000m);

        // 成购（外购成品）拆两行、与执行档两行同键（2026-09-17 用户决策）：
        //   · 成品未购（成品计划 − 成品已采购）= WO003 500 → 挂「未购」行 1 工单 500kg；
        //   · 成品在途（成品已采购 − 成品到货）= WO001 1000 → 挂「在途」行 1 工单 1000kg。
        //   ⚠️ 这两行的成品缺口**只在此处计一次**：待投料矩阵已剔除同值成品档（2026-09-17 修正）。
        unpurchasedRow.RowPurchaseCount.Should().Be(1);
        unpurchasedRow.RowPurchaseWeight.Should().Be(500m);
        transitRow.RowPurchaseCount.Should().Be(1);
        transitRow.RowPurchaseWeight.Should().Be(1000m);

        // 基础 4 行模式不受影响：执行档仍是单行、量走 CalcPending
        var basic = await svc.GetPendingSummaryAsync();
        var basicExecRow = basic.MatrixRows[Array.IndexOf(RawMaterialLockRemarkKeys.All, RawMaterialLockRemarkKeys.ExecutePlan)];
        basicExecRow.RowCount.Should().Be(2);                         // WO001 + WO002（WO003「单一成品采购」被排除）
        basicExecRow.RowPendingWeight.Should().Be(
            (2000m - 1000m) * 1.1m + 1000m * 1.1m);

        // 矩阵涉及工单去重数（卡片顶部「工单总数」口径）：本夹具 3 单各有所归 → 3
        split.MatrixDistinctOrderCount.Should().Be(3);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_拆行模式_同一工单落未购与在途两行_去重工单数只计一次()
    {
        using var ctx = CreateDbContext();
        // 单工单：未购量 100（荒管 1000 − 900 = 100 > 1000×3% 门槛）
        //         且在途 1900（原料未至 2000 − 未购 100 − 成品在途量 0）→ 同时落「未购」「在途」两行
        // 故格计数之和 = 2，而去重工单数 = 1（2026-09-17 用户决策：卡片顶部按表格口径 + 按工单号去重）
        SeedComputedSummary(ctx, "WO001", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2000m;
            e.PiercingPlanWeight = 1000m;
            e.PiercingSubOutWeight = 1000m;
            e.SemiPlanWeight = 1000m;
            e.SemiOrderWeight = 900m;
        });
        await ctx.SaveChangesAsync();

        var split = await CreateService(ctx).GetPendingSummaryAsync(splitRows: true);

        var unpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanUnpurchased)];
        var transitRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanInTransit)];
        unpurchasedRow.RowCount.Should().Be(1);              // 执行·未购
        unpurchasedRow.RowPendingWeight.Should().Be(100m);
        transitRow.RowCount.Should().Be(1);                  // 执行·在途
        transitRow.RowPendingWeight.Should().Be(1900m);
        split.MatrixGrandTotals.Count.Should().Be(2);             // 格计数之和：同一工单被计两次
        split.MatrixDistinctOrderCount.Should().Be(1);            // 去重工单数：只计一次
        // 卡片顶部「待投料」取矩阵合计（= 2000），与工单级标量 CalcPending（= 2200，含投料倍率、减已投料）不再同值
        split.MatrixGrandTotals.PendingWeight.Should().Be(2000m);
        split.PendingWeight.Should().Be(2200m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_在途行扣除未购量与成品在途量()
    {
        using var ctx = CreateDbContext();
        // 混合工单（非单一成品采购）：原料类未到货 + 成品外购未到货并存
        //   计划合计 = 穿孔 2000 + 成品 300 = 2300；到货合计 = 穿孔 500 + 成品 100 = 600
        //   → 原料未至 = 1700 > 2300×3%;
        //   ⚠️ 未购是**下单口径**（计划 − 已委外/已采购），与到货无关：
        //      穿孔 2000 − 2000 = 0 不超门槛、荒管 0；成品 300 − 150 = 150 > 300×3% → 三档未购量 = 150
        //      （**全部落在成品档** → 原料侧未购量 = 150 − 150 = 0，2026-09-17 修正：原料表剔除成品档）；
        //   成品在途 = 成品已采购 − 成品到货 = 150 − 100 = 50（挂「在途」行）；
        //   → 在途 = Max(0, 1700 − 150 − 50) = 1500（外购部分被扣除，不与成购矩阵重复计入）
        SeedComputedSummary(ctx, "WO010", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            e.TotalWeight = 2300m;
            e.PiercingPlanWeight = 2000m;
            e.PiercingSubOutWeight = 2000m;
            e.PiercingSubInWeight = 500m;
            e.FinishPlanWeight = 300m;
            e.FinishOrderWeight = 150m;
            e.FinishInWeight = 100m;
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var split = await svc.GetPendingSummaryAsync(splitRows: true);

        var unpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanUnpurchased)];
        var transitRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanInTransit)];
        unpurchasedRow.RowCount.Should().Be(0);                 // 原料侧未购 0 → 本行（原料表）不计该单
        unpurchasedRow.RowPendingWeight.Should().Be(0m);
        transitRow.RowCount.Should().Be(1);
        transitRow.RowPendingWeight.Should().Be(1500m);         // 在途行 = 1700 − 150 − 50
        // 成购矩阵拆两行、与执行档两行同键：成品未购 150 挂未购行 / 成品在途 50 挂在途行
        unpurchasedRow.RowPurchaseCount.Should().Be(1);
        unpurchasedRow.RowPurchaseWeight.Should().Be(150m);
        transitRow.RowPurchaseCount.Should().Be(1);
        transitRow.RowPurchaseWeight.Should().Be(50m);
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_拆行伪键_未完整与已计划互斥且部分采购仅成购侧()
    {
        using var ctx = CreateDbContext();
        SeedImprovePlan(ctx, "WO001", 1000m, MaterialPlanStatus.NotPlanned);
        SeedImprovePlan(ctx, "WO002", 2000m, MaterialPlanStatus.Partial);
        SeedImprovePlan(ctx, "WO003", 3000m, MaterialPlanStatus.Satisfied,
            extra: e => { e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 900m; });
        SeedImprovePlan(ctx, "WO004", 4000m, MaterialPlanStatus.Excess,
            extra: e => { e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 900m; });
        // WO005：「部分」档 + 已发生部分外购 → 待投料侧落「未完整」、成购侧落「部分采购」
        SeedImprovePlan(ctx, "WO005", 5000m, MaterialPlanStatus.Partial,
            extra: e =>
            {
                e.PiercingPlanWeight = 1000m; e.PiercingSubOutWeight = 1000m;
                e.FinishPlanWeight = 600m; e.FinishOrderWeight = 200m; e.FinishInWeight = 100m;
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var incomplete = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ImprovePlanIncomplete, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        var planned = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ImprovePlanPlanned, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        var basic = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockRemarkKeys.ImprovePlan, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);

        incomplete.Select(x => x.WorkOrderNo).Should().Equal("WO001", "WO002", "WO005");
        planned.Select(x => x.WorkOrderNo).Should().Equal("WO003", "WO004");
        // 两行互斥、并集 = 完善档全量（各单均有计划量 → 已计划行的「未购 + 在途」> 0 成立）
        incomplete.Select(x => x.WorkOrderNo).Should().NotIntersectWith(planned.Select(x => x.WorkOrderNo));
        incomplete.Concat(planned).Select(x => x.WorkOrderNo)
            .Should().BeEquivalentTo("WO001", "WO002", "WO003", "WO004", "WO005");

        // 「部分采购」行 = 「部分」档中已发生外购的工单，**只在成购侧存在**；待投料侧恒空（矩阵不渲染该行）
        (await svc.GetPendingOrderDetailsAsync(
                RawMaterialLockMatrixRows.ImprovePlanPartialPurchase, UrgencyLevelKeys.APlusUrgent, purchaseOnly: true))
            .Select(x => x.WorkOrderNo).Should().Equal("WO005");
        (await svc.GetPendingOrderDetailsAsync(
                RawMaterialLockMatrixRows.ImprovePlanPartialPurchase, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false))
            .Should().BeEmpty();

        // 基础 ImprovePlan 行键仍保持拆行前语义（= 未完整）
        basic.Select(x => x.WorkOrderNo).Should().Equal(incomplete.Select(x => x.WorkOrderNo));
    }

    [Fact]
    public async Task GetPendingOrderDetailsAsync_下钻量与矩阵格同源_成购拆两行取成品未购与成品在途()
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
        // 执行档·成品未购：成品计划 1000 已采购 0 → 成品未购 1000（越过 200kg 下限）→ 同时构成未购量 1000；
        //  原料未至 = 1000 − 100 = 900 → 在途 = Max(0, 900 − 1000 − 0) = 0（未购 > 原料未至时在途归 0）
        SeedComputedSummary(ctx, "WO002", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.CSlow;
            e.TotalWeight = 1000m;
            e.FinishPlanWeight = 1000m;
            e.FinishInWeight = 100m;
        });
        // 执行档·成品在途：成品计划 500 = 已采购 500（未购 0）→ 只落「成品在途」= 500 − 200 = 300
        SeedComputedSummary(ctx, "WO003", e =>
        {
            e.ScheduleStage = 2;
            e.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            e.UrgencyLevel = UrgencyLevelKeys.CSlow;
            e.TotalWeight = 500m;
            e.FinishPlanWeight = 500m;
            e.FinishOrderWeight = 500m;
            e.FinishInWeight = 200m;
        });
        SeedListSummary(ctx, "WO001", MaterialPlanStatus.NotPlanned, 0m);
        SeedListSummary(ctx, "WO002", MaterialPlanStatus.Satisfied, 0m);
        SeedListSummary(ctx, "WO003", MaterialPlanStatus.Satisfied, 0m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // ① 完善档：弹窗「理论缺少量」列取 TheoryMissingWeight（原「待投料量」列已删，2026-09-17 用户决策）
        var pendingRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ImprovePlanIncomplete, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        pendingRows.Single().TheoryMissingWeight.Should().Be(1100m);
        pendingRows.Single().TotalWeight.Should().Be(1000m);   // 总重列口径不变

        // ② 执行档·未购行（待投料格）：只列**原料侧**未购量 > 0 的工单。
        //    WO002 是「单一成品采购」，其缺口 1000 全在成品档 → 原料侧未购 0 → 原料表不列（2026-09-17 修正）
        var unpurchasedRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased, UrgencyLevelKeys.CSlow, purchaseOnly: false);
        unpurchasedRows.Should().BeEmpty();

        // ③ 执行档·在途行（待投料格）：本夹具两单在途均被扣空 → 空清单
        var transitRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanInTransit, UrgencyLevelKeys.CSlow, purchaseOnly: false);
        transitRows.Should().BeEmpty();

        // ④ 成购拆两行（外购成品，purchaseOnly：不过滤「现用料计划」、含单一成品采购）
        var purchaseUnpurchased = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased, UrgencyLevelKeys.CSlow, purchaseOnly: true);
        purchaseUnpurchased.Select(x => x.WorkOrderNo).Should().Equal("WO002");
        purchaseUnpurchased.Single().FinishUnpurchasedWeight.Should().Be(1000m);

        var purchaseInTransit = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanInTransit, UrgencyLevelKeys.CSlow, purchaseOnly: true);
        purchaseInTransit.Select(x => x.WorkOrderNo).Should().Equal("WO003");
        purchaseInTransit.Single().FinishInTransitWeight.Should().Be(300m);

        // ⑤ 与矩阵格同源：格内量 = 清单同名字段之和（弹窗吨位取本档关键量以保证点开前后一致）
        var summary = await svc.GetPendingSummaryAsync(splitRows: true);
        var unpurchasedRow = summary.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanUnpurchased)];
        var transitRow = summary.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanInTransit)];

        // ⚠️ 待投料未购格 = 原料侧未购之和 = 0（本夹具两单缺口均在成品档，见 ②）；成品缺口只由下一行的成购格表达
        unpurchasedRow.RowPendingWeight.Should().Be(unpurchasedRows.Sum(x => x.UnpurchasedWeight));
        unpurchasedRow.RowPendingWeight.Should().Be(0m);
        unpurchasedRow.RowPurchaseWeight.Should().Be(purchaseUnpurchased.Sum(x => x.FinishUnpurchasedWeight));
        transitRow.RowPendingWeight.Should().Be(transitRows.Sum(x => x.InTransitWeight));
        transitRow.RowPurchaseWeight.Should().Be(purchaseInTransit.Sum(x => x.FinishInTransitWeight));

        // 成购两行计数同为 1（WO002 成品未购 / WO003 成品在途）
        unpurchasedRow.RowPurchaseCount.Should().Be(1);
        transitRow.RowPurchaseCount.Should().Be(1);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_原料表剔除成品档_两矩阵之和等于原料未至()
    {
        using var ctx = CreateDbContext();
        // 混合工单（非单一成品采购）：原料侧缺口与成品缺口并存 →
        //   穿孔 1000 − 800 = 200（> 1000×3% = 30）→ 原料侧档；
        //   荒管 500 − 300 = 200（> 500×3% = 15）→ 原料侧档；
        //   成品 600 − 100 = 500（> 600×3% = 18）→ 成品档（**不属于原料侧**）；
        //   三档未购量 = 200 + 200 + 500 = 900；成品未购量 = 500 → **原料侧未购量 = 900 − 500 = 400**。
        //   原料未至 = (1000+500+600) − (0+0+100) = 2000（> 2100×3% = 63）；
        //   成品在途量 = 成品已采购 100 − 成品到货 100 = 0 → 在途 = Max(0, 2000 − 900 − 0) = 1100。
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
        var unpurchasedRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanUnpurchased)];
        var transitRow = split.MatrixRows[Array.IndexOf(
            RawMaterialLockMatrixRows.SplitRows, RawMaterialLockMatrixRows.ExecutePlanInTransit)];

        // ① 原料表（待投料）：未购行只计**原料侧** 400（成品档 500 已剔除）、在途行 1100 —— 两行之和 = 1500 ≠ 原料未至 2000
        unpurchasedRow.RowPendingWeight.Should().Be(400m);
        transitRow.RowPendingWeight.Should().Be(1100m);
        // ② 成购表同键两行：成品未购 500 / 成品在途 0（本夹具成品已全部下单且已到货）
        unpurchasedRow.RowPurchaseWeight.Should().Be(500m);
        transitRow.RowPurchaseWeight.Should().Be(0m);
        // ③ 守恒：原料侧未购 400 + 在途 1100 + 成品未购 500 + 成品在途 0 ≡ 原料未至 2000
        (unpurchasedRow.RowPendingWeight + transitRow.RowPendingWeight
            + unpurchasedRow.RowPurchaseWeight + transitRow.RowPurchaseWeight).Should().Be(2000m);

        // ④ 下钻与格同源且互斥：原料侧未购行只列该单（其 UnpurchasedWeight = 原料侧 400），成购未购行 = 成品 500
        var rawRows = await svc.GetPendingOrderDetailsAsync(
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased, UrgencyLevelKeys.APlusUrgent, purchaseOnly: false);
        rawRows.Select(x => x.WorkOrderNo).Should().Equal("WO100");
        rawRows.Single().UnpurchasedWeight.Should().Be(400m);           // 原料侧（= 三档 900 − 成品档 500）
        rawRows.Single().FinishUnpurchasedWeight.Should().Be(500m);     // 成品档仍随行带出（供成购弹窗列展示）
        (await svc.GetPendingOrderDetailsAsync(
                RawMaterialLockMatrixRows.ExecutePlanUnpurchased, UrgencyLevelKeys.APlusUrgent, purchaseOnly: true))
            .Single().FinishUnpurchasedWeight.Should().Be(500m);
    }
}
