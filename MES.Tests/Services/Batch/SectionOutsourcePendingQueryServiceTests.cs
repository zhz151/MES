using FluentAssertions;
using Moq;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Batch;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 实时委外在产汇总（批次执行上下文）：2026-12-09 改版为扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序。
/// 口径对齐「月度委外数据」现在产列 = 当前未回收的委外发出记录发出重量（单工段 95% / 多工段 90% 阈值），
/// 含厂内车间（IsInternal=true），末行「合计」。
/// </summary>
public class SectionOutsourcePendingQueryServiceTests : TestBase
{
    private static SectionOutsourcePendingQueryService CreateService(
        AppDbContext ctx, Dictionary<string, decimal>? config = null)
    {
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(config ?? new Dictionary<string, decimal>());
        return new SectionOutsourcePendingQueryService(ctx, configMock.Object);
    }

    /// <summary>创建一条单工段委外发出（起始=截止）。默认非厂内。</summary>
    private static SectionOutsource SeedOutsource(
        AppDbContext ctx, string vendor, decimal? sendWeight,
        string sectionName = SectionKeys.CutToLength, string processName = "RoughTubeProcessing",
        bool isInternal = false, int processGroupId = 1)
    {
        var e = new SectionOutsource
        {
            ProductionBatchId = 1,
            ProcessGroupId = processGroupId,
            ProcessName = processName,
            SectionName = sectionName,
            SequenceNumber = 1,
            EndProcessGroupId = processGroupId,
            EndProcessName = processName,
            EndSectionName = sectionName,
            EndSequenceNumber = 1,
            OutsourceVendor = vendor,
            SendOutDate = DateTime.Today,
            SendQuantity = 1,
            SendWeight = sendWeight,
            IsInternal = isInternal,
            Status = SectionOutsourceStatus.PendingRecovery,
        };
        ctx.SectionOutsources.Add(e);
        return e;
    }

    /// <summary>创建一条多工段区间委外发出（起始工段 → 截止工段单独成行）。</summary>
    private static SectionOutsource SeedMultiOutsource(
        AppDbContext ctx, string vendor, decimal sendWeight,
        string startSection, string startProcess, int startPg,
        string endSection, string endProcess, int endPg)
    {
        var e = new SectionOutsource
        {
            ProductionBatchId = 1,
            ProcessGroupId = startPg,
            ProcessName = startProcess,
            SectionName = startSection,
            SequenceNumber = 1,
            EndProcessGroupId = endPg,
            EndProcessName = endProcess,
            EndSectionName = endSection,
            EndSequenceNumber = 1,
            OutsourceVendor = vendor,
            SendOutDate = DateTime.Today,
            SendQuantity = 1,
            SendWeight = sendWeight,
            IsInternal = false,
            Status = SectionOutsourceStatus.PendingRecovery,
        };
        ctx.SectionOutsources.Add(e);
        return e;
    }

    private static void SeedRecovery(AppDbContext ctx, SectionOutsource o, decimal weight)
        => ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = o.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = weight,
            UnprocessedWeight = 0m,
        });

    [Fact]
    public async Task GetPendingSummaryAsync_按单位工段聚合未回收发出重量_含厂内_末行合计()
    {
        using var ctx = CreateDbContext();
        var a1 = SeedOutsource(ctx, "单位A", 3000m);                       // 定尺，未回收 → 计入
        var a2 = SeedOutsource(ctx, "单位A", 1500m);                       // 定尺，全额回收 → 不计入
        SeedOutsource(ctx, "单位A", 500m, SectionKeys.Pickle);            // 酸洗，未回收 → 计入
        var b1 = SeedOutsource(ctx, "单位B", 2000m);                       // 定尺，部分回收(<95%) → 计入全额
        SeedOutsource(ctx, "车间", 800m, isInternal: true);               // 厂内车间 → 计入
        SeedOutsource(ctx, "单位C", null);                                 // 无发出重量 → 不计入
        await ctx.SaveChangesAsync();
        SeedRecovery(ctx, a2, 1500m);
        SeedRecovery(ctx, b1, 1000m);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        dto.Rows.Count(r => r.OutsourceUnit == "单位A").Should().Be(2);
        dto.Rows.Single(r => r.OutsourceUnit == "单位A" && r.SectionName == "定尺").NowInProduction.Should().Be(3000m);
        dto.Rows.Single(r => r.OutsourceUnit == "单位A" && r.SectionName == "酸洗").NowInProduction.Should().Be(500m);
        dto.Rows.Single(r => r.OutsourceUnit == "单位B").NowInProduction.Should().Be(2000m);
        dto.Rows.Single(r => r.OutsourceUnit == "车间").NowInProduction.Should().Be(800m);
        dto.Rows.Should().NotContain(r => r.OutsourceUnit == "单位C");

        var total = dto.Rows.Single(r => r.OutsourceUnit == "合计");
        total.SectionName.Should().Be("合计");
        total.NowInProduction.Should().Be(6300m);
        dto.Rows.Where(r => r.OutsourceUnit != "合计").Sum(r => r.NowInProduction).Should().Be(6300m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_按工段规范序排序_同工段内按委外单位()
    {
        using var ctx = CreateDbContext();
        // 乱序插入：酸洗先入、定尺后入；定尺下两个单位
        SeedOutsource(ctx, "单位B", 1000m, SectionKeys.Pickle);
        SeedOutsource(ctx, "单位B", 1000m, SectionKeys.CutToLength);
        SeedOutsource(ctx, "单位A", 1000m, SectionKeys.CutToLength);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        var rows = dto.Rows.Where(r => r.OutsourceUnit != "合计").ToList();
        // 主序 = 工段规范序（非单位合计/字母序）
        rows.Select(r => ProductionSummaryHelper.SectionTabIndex(r.SectionName))
            .Should().BeInAscendingOrder();
        // 同工段内按委外单位升序
        rows.Where(r => r.SectionName == "定尺").Select(r => r.OutsourceUnit)
            .Should().ContainInOrder("单位A", "单位B");
    }

    [Fact]
    public async Task GetPendingSummaryAsync_冷轧按生产模式分化_内抛内修磨合并()
    {
        using var ctx = CreateDbContext();
        SeedOutsource(ctx, "车间一", 5000m, SectionKeys.ColdRolling, ProcessKeys.ColdRoll60);
        SeedOutsource(ctx, "车间一", 1000m, SectionKeys.InnerPolish);
        SeedOutsource(ctx, "车间一", 500m, SectionKeys.InnerGrinding);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        dto.Rows.Single(r => r.SectionName == "冷轧-60冷轧").NowInProduction.Should().Be(5000m);
        dto.Rows.Single(r => r.SectionName == "内抛+内修磨").NowInProduction.Should().Be(1500m);
        dto.Rows.Count(r => r.OutsourceUnit == "车间一").Should().Be(2);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_多工段区间_起始到截止单独成行()
    {
        using var ctx = CreateDbContext();
        SeedMultiOutsource(ctx, "二厂", 2000m,
            SectionKeys.CutToLength, "RoughTubeProcessing", 1,
            SectionKeys.Pickle, "RoughTubeProcessing", 2);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        var row = dto.Rows.Single(r => r.OutsourceUnit == "二厂");
        // 区间标签携带起止生产模式 Key（前端翻译为「工段(生产模式) → 工段(生产模式)」）
        row.SectionName.Should().Be("定尺@RoughTubeProcessing → 酸洗@RoughTubeProcessing");
        row.NowInProduction.Should().Be(2000m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_完成阈值分档_单工段95_多工段90()
    {
        using var ctx = CreateDbContext();
        // 单工段：回收 940 < 1000×95%=950 → 计入；回收 950 ≥ 950 → 不计入
        var singleIn = SeedOutsource(ctx, "单A", 1000m);
        var singleOut = SeedOutsource(ctx, "单B", 1000m);
        // 多工段：回收 890 < 1000×90%=900 → 计入；回收 900 ≥ 900 → 不计入
        var multiIn = SeedMultiOutsource(ctx, "多A", 1000m,
            SectionKeys.CutToLength, "RoughTubeProcessing", 1, SectionKeys.Pickle, "RoughTubeProcessing", 2);
        var multiOut = SeedMultiOutsource(ctx, "多B", 1000m,
            SectionKeys.CutToLength, "RoughTubeProcessing", 1, SectionKeys.Pickle, "RoughTubeProcessing", 2);
        await ctx.SaveChangesAsync();
        SeedRecovery(ctx, singleIn, 940m);
        SeedRecovery(ctx, singleOut, 950m);
        SeedRecovery(ctx, multiIn, 890m);
        SeedRecovery(ctx, multiOut, 900m);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        dto.Rows.Should().Contain(r => r.OutsourceUnit == "单A");
        dto.Rows.Should().NotContain(r => r.OutsourceUnit == "单B");
        dto.Rows.Should().Contain(r => r.OutsourceUnit == "多A");
        dto.Rows.Should().NotContain(r => r.OutsourceUnit == "多B");
        dto.Rows.Single(r => r.OutsourceUnit == "合计").NowInProduction.Should().Be(2000m);
    }

    [Fact]
    public async Task GetPendingSummaryAsync_工段无法归列丢弃_合计恒追加()
    {
        using var ctx = CreateDbContext();
        // 冷轧工段的未知生产模式 → ResolveAllSectionTabName 返回 null → 该条丢弃
        SeedOutsource(ctx, "单位A", 1000m, SectionKeys.ColdRolling, "UnknownProcess");
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetPendingSummaryAsync();

        dto.Rows.Should().ContainSingle();
        var total = dto.Rows.Single();
        total.OutsourceUnit.Should().Be("合计");
        total.SectionName.Should().Be("合计");
        total.NowInProduction.Should().Be(0m);
    }
}
