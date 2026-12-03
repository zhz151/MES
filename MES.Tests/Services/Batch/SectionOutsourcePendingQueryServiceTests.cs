using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Batch;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 实时委外在产汇总（批次执行上下文）：2026-11-04 由计划排程上下文整体上收后的行为护栏。
/// 口径：在产/未产批次 + 有当前委外单位，按（在产单位, 工段列）聚合有效投料重量。
/// </summary>
public class SectionOutsourcePendingQueryServiceTests : TestBase
{
    private static SectionOutsourcePendingQueryService CreateService(AppDbContext ctx)
        => new(ctx, CreateProcessDefinitionServiceMock(), CreateStandardWorkDayServiceMock());

    private static SectionOutsourcePendingQueryService CreateService(
        AppDbContext ctx, IStandardWorkDayService standardWorkDayService)
        => new(ctx, CreateProcessDefinitionServiceMock(), standardWorkDayService);

    private ProductionBatch CreateBatch(AppDbContext ctx, string batchNo, string workOrderNo,
        BatchStatus status = BatchStatus.InProgress,
        string? currentGroupName = null, string? currentSectionName = null,
        int currentValidWeight = 1000)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = status,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO001",
            SignDate = DateTime.Today,
            Salesman = "业务员",
            DeliveryDate = DateTime.Today.AddMonths(1),
            MaterialName = "无缝管",
            SettlementMethod = "Theoretical",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "304",
            Specification = "219*8",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = currentValidWeight,
            CurrentGroupName = currentGroupName,
            CurrentSectionName = currentSectionName,
            RowVersion = new byte[8],
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    /// <summary>创建带当前委外单位+有效投料重量的批次（默认在产，需手动 SaveChanges）</summary>
    private ProductionBatch CreateOutsourceBatch(AppDbContext ctx, string batchNo, string unit,
        string? groupName, string? sectionName, int validWeight, BatchStatus status = BatchStatus.InProgress)
    {
        var b = CreateBatch(ctx, batchNo, batchNo, status: status,
            currentGroupName: groupName, currentSectionName: sectionName, currentValidWeight: validWeight);
        b.CurrentOutsource = unit;
        return b;
    }

    [Fact]
    public async Task GetPendingSummaryAsync_按在产单位工段聚合有效投料_无委外不计入_未产也计入()
    {
        using var ctx = CreateDbContext();
        // 单位A·断切：两个在产批次有效投料 1000+2000
        CreateOutsourceBatch(ctx, "B1", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 1000);
        CreateOutsourceBatch(ctx, "B2", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 2000);
        // 单位A·酸洗：未产批次 500（未产也计入）
        CreateOutsourceBatch(ctx, "B3", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.Pickle, 500,
            status: BatchStatus.None);
        // 单位B·断切：1500
        CreateOutsourceBatch(ctx, "B4", "单位B", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 1500);
        // 无当前委外单位（CurrentOutsource=null）：不计入
        CreateBatch(ctx, "B5", "WO5", currentGroupName: ProcessKeys.RoughTubeProcessing, currentSectionName: SectionKeys.CutToLength);
        await ctx.SaveChangesAsync();

        // 断切/酸洗为普通工段，需配置工段工量天数启用工段才归列
        var svc = CreateService(ctx, CreateStandardWorkDayServiceMock(
            new SectionInfoDto { SectionKey = SectionKeys.CutToLength, SectionName = "定尺", DisplayOrder = 1, IsEnabled = true },
            new SectionInfoDto { SectionKey = SectionKeys.Pickle, SectionName = "酸洗", DisplayOrder = 2, IsEnabled = true }));
        var dto = await svc.GetPendingSummaryAsync();

        var rowA = dto.Rows.Single(r => r.OutsourceUnit == "单位A");
        rowA.Cells["定尺"].Total.Should().Be(3000m);             // 1000+2000
        rowA.Cells["酸洗"].Total.Should().Be(500m);              // 未产批次也计入
        rowA.TotalCell.Total.Should().Be(3500m);

        var rowB = dto.Rows.Single(r => r.OutsourceUnit == "单位B");
        rowB.Cells["定尺"].Total.Should().Be(1500m);
        rowB.TotalCell.Total.Should().Be(1500m);

        // 合计行
        var total = dto.Rows.Single(r => r.OutsourceUnit == "合计");
        total.Cells["定尺"].Total.Should().Be(4500m);            // 3000+1500
        total.Cells["酸洗"].Total.Should().Be(500m);
        total.TotalCell.Total.Should().Be(5000m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_冷轧按生产模式分化_内抛内修磨拆分_列配置驱动序()
    {
        using var ctx = CreateDbContext();
        // 60冷轧：车间一两个在产批次 3000+2000 → 列 60冷轧
        CreateOutsourceBatch(ctx, "B1", "车间一", ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, 3000);
        CreateOutsourceBatch(ctx, "B2", "车间一", ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, 2000);
        // 内抛/内修磨：车间二各一批 → 独立列（不再合并）
        CreateOutsourceBatch(ctx, "B3", "车间二", ProcessKeys.RoughTubeProcessing, SectionKeys.InnerPolish, 1000);
        CreateOutsourceBatch(ctx, "B4", "车间二", ProcessKeys.RoughTubeProcessing, SectionKeys.InnerGrinding, 500);
        // 断切：车间一 400
        CreateOutsourceBatch(ctx, "B5", "车间一", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 400);
        await ctx.SaveChangesAsync();

        // 工段工量天数启用工段：断切/内抛/内修磨（配置驱动，普通工段列序按此返回序）
        var svc = CreateService(ctx, CreateStandardWorkDayServiceMock(
            new SectionInfoDto { SectionKey = SectionKeys.CutToLength, SectionName = "定尺", DisplayOrder = 1, IsEnabled = true },
            new SectionInfoDto { SectionKey = SectionKeys.InnerPolish, SectionName = "内抛", DisplayOrder = 2, IsEnabled = true },
            new SectionInfoDto { SectionKey = SectionKeys.InnerGrinding, SectionName = "内修磨", DisplayOrder = 3, IsEnabled = true }));
        var dto = await svc.GetPendingSummaryAsync();

        // 配置驱动列序：冷轧生产模式在前，普通工段按启用顺序在后
        dto.Sections.Should().Equal("60冷轧", "定尺", "内抛", "内修磨");
        var r1 = dto.Rows.Single(r => r.OutsourceUnit == "车间一");
        r1.Cells["60冷轧"].Total.Should().Be(5000m);             // 3000+2000
        r1.Cells["定尺"].Total.Should().Be(400m);
        r1.TotalCell.Total.Should().Be(5400m);
        var r2 = dto.Rows.Single(r => r.OutsourceUnit == "车间二");
        r2.Cells["内抛"].Total.Should().Be(1000m);               // 独立列
        r2.Cells["内修磨"].Total.Should().Be(500m);
        r2.TotalCell.Total.Should().Be(1500m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_完成成检暂停批次不计入()
    {
        using var ctx = CreateDbContext();
        CreateOutsourceBatch(ctx, "B1", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 1000,
            status: BatchStatus.Completed);
        CreateOutsourceBatch(ctx, "B2", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 2000,
            status: BatchStatus.InFinalInspection);
        CreateOutsourceBatch(ctx, "B3", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.CutToLength, 3000,
            status: BatchStatus.Suspended);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var dto = await svc.GetPendingSummaryAsync();

        dto.Sections.Should().BeEmpty();
        dto.Rows.Single(r => r.OutsourceUnit == "合计").TotalCell.Total.Should().Be(0m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_当前工段无对应列丢弃_合计恒追加()
    {
        using var ctx = CreateDbContext();
        // 检验工段无委外归列（8 个检验项一律不产生列）→ ResolveSummaryTabName 归列失败丢弃
        CreateOutsourceBatch(ctx, "B1", "单位A", ProcessKeys.RoughTubeProcessing, SectionKeys.Inspection, 1000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var dto = await svc.GetPendingSummaryAsync();

        dto.Sections.Should().BeEmpty();
        var total = dto.Rows.Single(r => r.OutsourceUnit == "合计");
        total.TotalCell.Total.Should().Be(0m);
    }
}
