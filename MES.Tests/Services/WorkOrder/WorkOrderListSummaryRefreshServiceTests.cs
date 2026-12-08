using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.WorkOrder;
using MES.Services.WorkOrder;
using MES.Tests.Tests;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Tests.Services;

/// <summary>
/// 用料计划总览读模型刷新服务测试：按订单重建行快照（工单/主号/订单三级字段）、
/// 各计划聚合重量支数、空工单清行、全量刷新清理孤儿行。
/// </summary>
public class WorkOrderListSummaryRefreshServiceTests : TestBase
{
    private WorkOrderListSummaryRefreshService CreateService(AppDbContext ctx)
    {
        // 配置表类别返回空字典（GetConfig 走默认阈值/默认周期 22 天），日产估算返回空
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        var dailyMock = new Mock<IDailyOutputEstimateService>();
        dailyMock.Setup(x => x.GetAllAsync())
            .ReturnsAsync(new List<DailyOutputEstimateDto>());
        var cycleMock = new Mock<IProcessCycleDefaultService>();
        cycleMock.Setup(x => x.GetAsync())
            .ReturnsAsync(new ProcessCycleDefaultDto { StandardCycle = 3, DefaultProcessCycle = 22 });
        return new WorkOrderListSummaryRefreshService(
            ctx, NullLogger<WorkOrderListSummaryRefreshService>.Instance,
            configMock.Object, cycleMock.Object, dailyMock.Object);
    }

    private async Task<WoEntity> SeedWorkOrderAsync(AppDbContext ctx, string salesOrderNo = "SO-1",
        string workOrderNo = "WO-1", string mainNo = "X01", int quantity = 10, decimal weight = 2500m,
        DateTime? deliveryDate = null)
    {
        var wo = new WoEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = "1",
            SignDate = new DateTime(2026, 1, 1),
            Salesman = "测试业务员",
            CustomerShortName = null,
            DeliveryDate = deliveryDate ?? new DateTime(2026, 3, 1),
            DelayPenalty = false,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            TotalQuantity = quantity,
            TotalMeters = 0m,
            TotalWeight = weight,
            TotalItemCount = 1,
            ItemDetails = "1项,6000mm,10支;",
            Status = WorkOrderStatus.Pending,
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();
        return wo;
    }

    private async Task AddSummaryRowAsync(AppDbContext ctx, string salesOrderNo)
    {
        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            WorkOrderNo = "X",
            SalesOrderNo = salesOrderNo,
            DeliveryState = "None",
            LengthStatus = "None",
            MaterialName = "None",
            PlantGrade = "X",
            Salesman = "X",
            SettlementMethod = "None",
            Specification = "X",
            TechnicalRequirements = "None"
        });
        await ctx.SaveChangesAsync();
    }

    // ========== 无工单订单 → 清空该订单读模型行 ==========

    [Fact]
    public async Task RefreshBySalesOrder_订单无工单_清空已有读模型行()
    {
        var ctx = CreateDbContext();
        await AddSummaryRowAsync(ctx, "SO-GHOST");
        var svc = CreateService(ctx);

        await svc.RefreshBySalesOrderAsync("SO-GHOST");

        ctx.Set<WorkOrderListSummary>().Should().BeEmpty();
    }

    // ========== 有工单无计划 → 重建单行快照 + 工单级字段默认口径 ==========

    [Fact]
    public async Task RefreshBySalesOrder_有工单无计划_重建行快照()
    {
        var ctx = CreateDbContext();
        var wo = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        await svc.RefreshBySalesOrderAsync("SO-1");

        var row = await ctx.Set<WorkOrderListSummary>().SingleAsync();
        row.WorkOrderId.Should().Be(wo.Id);
        row.WorkOrderNo.Should().Be("WO-1");
        row.SalesOrderNo.Should().Be("SO-1");
        row.PlantGrade.Should().Be("Q345B");
        row.Specification.Should().Be("219*8");
        row.TotalQuantity.Should().Be(10);
        row.TotalWeight.Should().Be(2500m);
        // 无任何计划：满足率 0、NotPlanned、无聚合
        row.MaterialPlanRate.Should().Be(0);
        row.MaterialPlanStatus.Should().Be((int)MaterialPlanStatus.NotPlanned);
        row.SemiPlanTotalWeight.Should().BeNull();
        row.MaxStandardCycle.Should().Be(0);
        row.LatestPlanDate.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBySalesOrder_未满足主号_默认周期22天且截止日可算()
    {
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, deliveryDate: new DateTime(2026, 3, 1));
        var svc = CreateService(ctx);

        await svc.RefreshBySalesOrderAsync("SO-1");

        var row = await ctx.Set<WorkOrderListSummary>().SingleAsync();
        row.WorkOrderMaxStandardCycle.Should().Be(22); // NotPlanned → 默认工艺周期
        row.CapacityWorkDays.Should().BeNull();      // 无日产估算 → 无法折算
        // 2026-12-09：理论截止投料日改按工作日回退（无日历配置 → 回落周日休息），
        // 2026-03-01 为周日，回退 22 个工作日（跳过 2/22、2/15、2/8 三个周日）落到 2026-02-04
        row.TheoreticalCutoffDate.Should().Be(new DateTime(2026, 2, 4));
    }

    // ========== 有半成品计划 → 聚合重量/支数 + 满足率 ==========

    [Fact]
    public async Task RefreshBySalesOrder_半成品计划_聚合重量支数与满足率()
    {
        var ctx = CreateDbContext();
        var wo = await SeedWorkOrderAsync(ctx);
        ctx.PurchaseSemiPlans.Add(new PurchaseSemiPlan
        {
            WorkOrderId = wo.Id,
            PlanDate = new DateTime(2026, 2, 1),
            InputMultiple = 1,
            RequiredPieces = 20,
            RequiredWeight = 1000m,
            RequiredDate = new DateTime(2026, 2, 10),
            StandardCycle = 5,
            PlantGrade = "Q345B",
            RawMaterialSpec = "230*9"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.RefreshBySalesOrderAsync("SO-1");

        var row = await ctx.Set<WorkOrderListSummary>().SingleAsync();
        row.SemiPlanTotalWeight.Should().Be(1000m);
        row.SemiPlanTotalPieces.Should().Be(20);
        row.MaterialPlanRate.Should().Be(200); // 20 支 / 需求 10 支
        row.LatestPlanDate.Should().Be(new DateTime(2026, 2, 1));
        row.LatestRequiredDate.Should().Be(new DateTime(2026, 2, 10));
        row.MaxStandardCycle.Should().Be(5);
        row.MaterialPlanProportion.Should().Be("荒200%");
    }

    // ========== 工单用料计划（求和式；原主号级折算式聚合与关联用料态冗余列已于 2026-10-13 删除） ==========

    [Fact]
    public async Task RefreshBySalesOrder_成品采购计划_工单满足率按求和式()
    {
        var ctx = CreateDbContext();
        var wo = await SeedWorkOrderAsync(ctx); // 定尺，需求 10 支
        ctx.PurchaseFinishedPlans.Add(new PurchaseFinishedPlan
        {
            WorkOrderId = wo.Id,
            PlanDate = new DateTime(2026, 2, 1),
            RequiredPiece = 10,   // 旧折算式会乘 1.02 得 102；现口径（求和式）为 100
            RequiredWeight = 900m,
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            StandardCycle = 3
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.RefreshBySalesOrderAsync("SO-1");

        var row = await ctx.Set<WorkOrderListSummary>().SingleAsync();
        row.MaterialPlanRate.Should().Be(100);                          // 10 支 / 需求 10 支（不再乘成品系数）
        row.MaterialPlanStatus.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    // ========== 全量刷新 → 清理孤儿残留行，工单行保留重建 ==========

    [Fact]
    public async Task RefreshAll_清理孤儿读模型行_重建有效工单行()
    {
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx);
        await AddSummaryRowAsync(ctx, "SO-ORPHAN"); // 无对应工单的残留行
        var svc = CreateService(ctx);

        await svc.RefreshAllAsync();

        var salesOrders = await ctx.Set<WorkOrderListSummary>()
            .Select(s => s.SalesOrderNo)
            .ToListAsync();
        salesOrders.Should().Contain("SO-1");
        salesOrders.Should().NotContain("SO-ORPHAN");
    }
}
