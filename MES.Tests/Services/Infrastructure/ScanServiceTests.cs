using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Data;
using MES.Services.Infrastructure;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;

namespace MES.Tests.Services;

/// <summary>
/// 扫码执行服务测试：批次/生产模式解析、工段列表
/// </summary>
public class ScanServiceTests : TestBase
{
    private ScanService CreateService(AppDbContext ctx) => new(ctx);

    /// <summary>
    /// 种子一个测试批次和生产模式
    /// </summary>
    private async Task<(ProductionBatch batch, ProcessGroup group)> SeedBatchWithGroupAsync(
        AppDbContext ctx,
        BatchStatus status = BatchStatus.None,
        Action<ProcessGroup>? configureGroup = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = $"SCAN-TEST-{Guid.NewGuid():N}"[..15],
            Status = status,
            PlantGrade = "304",
            Specification = "219*8",
            TagNo = "TAG001",
            ProductionType = "InProcess",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = "GD250101001",
            SalesOrderNo = "SO001",
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            DelayPenalty = false,
            MaterialName = "无缝管",
            SettlementMethod = "Theoretical",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            RowVersion = new byte[8]
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();

        var group = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Solution = 2,
            Straighten = 3,
            Inspection = 10
        };
        configureGroup?.Invoke(group);
        ctx.ProcessGroups.Add(group);
        await ctx.SaveChangesAsync();

        return (batch, group);
    }

    [Fact]
    public async Task ResolveAsync_成功返回可用工段()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().Be(batch.ProductionBatchNo);
        result.PlantGrade.Should().Be("304");
        result.ProcessGroupId.Should().Be(group.Id);
        result.ProcessName.Should().Be("60冷轧");
        result.ManufacturingSpec.Should().Be("219*8");
    }

    [Fact]
    public async Task ResolveAsync_批次不存在_抛出BusinessException()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.ResolveAsync("NOT-EXIST-BATCH", 1);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*未找到批次*");
    }

    [Fact]
    public async Task ResolveAsync_生产模式不存在_抛出BusinessException()
    {
        using var ctx = CreateDbContext();
        var batch = new ProductionBatch
        {
            ProductionBatchNo = $"SCAN-NOGROUP-{Guid.NewGuid():N}"[..15],
            Status = BatchStatus.None,
            PlantGrade = "304",
            Specification = "219*8",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = "GD250101002",
            SalesOrderNo = "SO002",
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            MaterialName = "无缝管",
            SettlementMethod = "Theoretical",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            RowVersion = new byte[8]
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.ResolveAsync(batch.ProductionBatchNo, 99999);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*未找到生产模式*");
    }

    [Fact]
    public async Task ResolveAsync_多生产模式段_按序号排序()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        // Modify group sections to have multiple entries with different orders
        group.ColdRolling = 3;
        group.Solution = 1;
        group.Straighten = 2;
        group.Pickle = null; // no pickle
        group.Inspection = null; // not relevant for this test
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.AvailableSections.Should().HaveCount(3);
        result.AvailableSections[0].SequenceNumber.Should().Be(1);
        result.AvailableSections[0].SectionName.Should().Be("固溶");
        result.AvailableSections[1].SequenceNumber.Should().Be(2);
        result.AvailableSections[1].SectionName.Should().Be("矫直");
        result.AvailableSections[2].SequenceNumber.Should().Be(3);
        result.AvailableSections[2].SectionName.Should().Be("冷轧");
    }

    [Fact]
    public async Task ResolveAsync_工段包含表检()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        // Default group: ColdRolling=1, Solution=2, Straighten=3, Inspection=10
        var svc = CreateService(ctx);
        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        // Inspection（表检）should be included along with ColdRolling/Solution/Straighten
        result.AvailableSections.Should().HaveCount(4);
        result.AvailableSections.Should().Contain(s => s.SectionName == "表检");
        result.AvailableSections.Should().Contain(s => s.SectionName == "冷轧");
        result.AvailableSections.Should().Contain(s => s.SectionName == "固溶");
        result.AvailableSections.Should().Contain(s => s.SectionName == "矫直");
    }

    [Fact]
    public async Task ResolveAsync_空工段列表_返回空列表()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        // Clear all sections in the group
        group.ColdRolling = null;
        group.Solution = null;
        group.Straighten = null;
        group.Inspection = null;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.AvailableSections.Should().BeEmpty();
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_成功返回生产模式列表()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetBatchProcessGroupsAsync(batch.ProductionBatchNo);

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().Be(batch.ProductionBatchNo);
        result.ProcessGroups.Should().HaveCount(1);
        result.ProcessGroups[0].Id.Should().Be(group.Id);
        result.ProcessGroups[0].ProcessName.Should().Be("60冷轧");
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_批次不存在_抛出BusinessException()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetBatchProcessGroupsAsync("NOT-EXIST");

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_多生产模式_按序号排序()
    {
        using var ctx = CreateDbContext();
        var (batch, _) = await SeedBatchWithGroupAsync(ctx);
        var group2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "LG60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(group2);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetBatchProcessGroupsAsync(batch.ProductionBatchNo);

        result.ProcessGroups.Should().HaveCount(2);
        result.ProcessGroups[0].SequenceNumber.Should().Be(1);
        result.ProcessGroups[1].SequenceNumber.Should().Be(2);
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_返回单支重量()
    {
        using var ctx = CreateDbContext();
        var (batch, _) = await SeedBatchWithGroupAsync(ctx); // TotalWeight=2500 / TotalQuantity=100 → 25
        var svc = CreateService(ctx);

        var result = await svc.GetBatchProcessGroupsAsync(batch.ProductionBatchNo);

        result.UnitWeight.Should().Be(25m);
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_有效重量优先_计算单支重量()
    {
        using var ctx = CreateDbContext();
        var (batch, _) = await SeedBatchWithGroupAsync(ctx);
        batch.CurrentValidWeight = 2000; // 有效重量优先于总重量（int?）
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetBatchProcessGroupsAsync(batch.ProductionBatchNo);

        result.UnitWeight.Should().Be(20m); // 2000/100
    }

    [Fact]
    public async Task ResolveAsync_新工段包装_命中工段列表()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx, configureGroup: g =>
        {
            g.ColdRolling = null;
            g.Solution = null;
            g.Straighten = null;
            g.Inspection = null;
            g.Packing = 5; // 26 工段补齐后的新工段
        });
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.AvailableSections.Should().HaveCount(1);
        result.AvailableSections[0].SectionName.Should().Be("包装");
        result.AvailableSections[0].SequenceNumber.Should().Be(5);
    }

    [Fact]
    public async Task GetBatchProcessGroupsAsync_新工段包装_返回工段名()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx, configureGroup: g =>
        {
            g.ColdRolling = null;
            g.Solution = null;
            g.Straighten = null;
            g.Inspection = null;
            g.Packing = 1;
        });
        var svc = CreateService(ctx);

        var result = await svc.GetBatchProcessGroupsAsync(batch.ProductionBatchNo);

        result.ProcessGroups[0].SectionNames.Should().Contain("包装");
    }

    // ========== 自动算重取数（2026-12-13 与生产记录新建页统一口径） ==========

    [Fact]
    public async Task ResolveAsync_无称重记录_返回理论支数与理论重量()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        batch.CurrentValidWeight = 2000;
        batch.CurrentValidQty = 100;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.WeighingQuantity.Should().BeNull();
        result.WeighingWeight.Should().BeNull();
        // 首道生产模式：理论支数 = 批次现有效支数；理论重量 = 批次现有效原料重量
        result.TheoreticalSectionQuantity.Should().Be(100);
        result.TheoreticalSectionWeight.Should().Be(2000);
    }

    [Fact]
    public async Task ResolveAsync_多次称重_取最近一次()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        ctx.BatchWeighings.AddRange(
            new BatchWeighing
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = group.Id,
                ProductionBatchNo = batch.ProductionBatchNo,
                ProcessName = group.ProcessName,
                SequenceNumber = group.SequenceNumber,
                Quantity = 90,
                Weight = 1800m,
                WeighDate = DateTime.Today.AddDays(-1)
            },
            new BatchWeighing
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = group.Id,
                ProductionBatchNo = batch.ProductionBatchNo,
                ProcessName = group.ProcessName,
                SequenceNumber = group.SequenceNumber,
                Quantity = 95,
                Weight = 1900m,
                WeighDate = DateTime.Today
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.WeighingQuantity.Should().Be(95);
        result.WeighingWeight.Should().Be(1900m);
    }

    [Fact]
    public async Task ResolveAsync_已有生产记录_返回该生产模式记录条数()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx);
        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = group.Id,
                ProcessName = group.ProcessName,
                ManufacturingSpec = group.ManufacturingSpec,
                SectionName = SectionKeys.ColdRolling,
                SequenceNumber = 1,
                ExecDate = DateTime.Today.AddDays(-1),
                Quantity = 50,
                Weight = 1200m
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = group.Id,
                ProcessName = group.ProcessName,
                ManufacturingSpec = group.ManufacturingSpec,
                SectionName = SectionKeys.ColdRolling,
                SequenceNumber = 1,
                ExecDate = DateTime.Today,
                Quantity = 50,
                Weight = 1250m
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        result.ReportedRecordCount.Should().Be(2);
    }

    [Fact]
    public async Task ResolveAsync_断切倍率_理论支数按前道累乘()
    {
        using var ctx = CreateDbContext();
        var (batch, firstGroup) = await SeedBatchWithGroupAsync(ctx);
        batch.CurrentValidQty = 100;
        firstGroup.CuttingTreatment = 2; // 断切成两支

        var secondGroup = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "50冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(secondGroup);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, secondGroup.Id);

        // 前道断切倍率 2 → 理论投入支数 100 × 2 = 200
        result.TheoreticalSectionQuantity.Should().Be(200);
    }

    [Fact]
    public async Task ResolveAsync_断切之后的下游工段_取断切累计锚点而非称重支数()
    {
        using var ctx = CreateDbContext();
        var (batch, group) = await SeedBatchWithGroupAsync(ctx, configureGroup: g =>
        {
            g.ColdRolling = 1;
            g.OilPipeCut = 2;
            g.Degrease = 3;
            g.CuttingTreatment = 2;
        });
        batch.CurrentValidWeight = 1050;
        batch.CurrentValidQty = 40;
        await ctx.SaveChangesAsync();

        // 轧拉坯称重：断切前 39 支 / 990kg
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = group.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessName = group.ProcessName,
            SequenceNumber = group.SequenceNumber,
            Quantity = 39,
            Weight = 990m,
            WeighDate = DateTime.Today
        });
        // 已登记断切：78 支 / 990kg（质量守恒）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = group.Id,
            ProcessName = group.ProcessName,
            ManufacturingSpec = group.ManufacturingSpec,
            SectionName = SectionKeys.OilPipeCut,
            SequenceNumber = 2,
            Quantity = 78,
            Weight = 990m,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ResolveAsync(batch.ProductionBatchNo, group.Id);

        // 断切前（冷轧）：称重锚点 39 / 990
        result.SectionAutoQuantities[SectionKeys.ColdRolling].Should().Be(39);
        result.SectionAutoWeights[SectionKeys.ColdRolling].Should().Be(990m);
        // 断切本行：默认建议 = 39 × 2 = 78
        result.SectionAutoQuantities[SectionKeys.OilPipeCut].Should().Be(78);
        // 断切之后（去油）：断切累计 78 / 990
        result.SectionAutoQuantities[SectionKeys.Degrease].Should().Be(78);
        result.SectionAutoWeights[SectionKeys.Degrease].Should().Be(990m);
        result.SectionAutoUnitWeights[SectionKeys.Degrease].Should().Be(990m / 78);
    }
}
