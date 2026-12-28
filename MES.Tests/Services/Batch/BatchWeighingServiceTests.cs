using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Batch;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 轧拉坯称重服务测试：下生产模式推导（严格「其后」第一个含变形工段）、批量创建快照与校验、照片附件。
/// </summary>
public class BatchWeighingServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();
    private readonly Mock<IProductionRecordService> _records = new();

    public BatchWeighingServiceTests()
    {
        _storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored-file.jpg");
        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
        _storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _records.Setup(r => r.RefreshBatchTrackingFieldsAsync(It.IsAny<int>()))
            .Returns(Task.CompletedTask);
        _records.Setup(r => r.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .ReturnsAsync(0);
    }

    private BatchWeighingService CreateService(AppDbContext ctx)
        => new(ctx, _storage.Object, _records.Object, CreateConfigSvc(), NullLogger<BatchWeighingService>.Instance);

    /// <summary>配置服务 Mock：默认返回空映射（各消费点回落到代码默认值）。</summary>
    private static IConfigParameterService CreateConfigSvc(Dictionary<string, decimal>? map = null)
    {
        var mock = new Mock<IConfigParameterService>();
        mock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(map ?? new Dictionary<string, decimal>());
        return mock.Object;
    }

    private static async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo = "BATCH001")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = "219*8",
            TagNo = "TAG-001",
            WorkOrderNo = "WO-001",
            SalesOrderNo = "SO-001",
            TheoreticalUnitWeight = 36.5m,
            Status = Core.Enums.BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = OrderMatch.Order,
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "无",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.3m,
            TotalQuantity = 100,
            TotalMeters = 1000m,
            TotalWeight = 5000m,
            TotalItemCount = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private static async Task<ProcessGroup> SeedProcessGroupAsync(
        AppDbContext ctx, int batchId, int seq, string processName,
        int? coldRolling = null, int? coldDraw = null, int? degrease = null)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = seq,
            ProcessName = processName,
            ManufacturingSpec = $"SPEC-{seq}",
            ColdRolling = coldRolling,
            ColdDraw = coldDraw,
            Degrease = degrease
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    /// <summary>
    /// 批次结构：① 去油（无变形）→ ② 表检（无变形）→ ③ 60冷轧（变形）→ ④ 30冷轧（变形）→ ⑤ 成品检（无变形）
    /// </summary>
    private static async Task<(ProductionBatch Batch, ProcessGroup Pg1, ProcessGroup Pg2, ProcessGroup Pg3, ProcessGroup Pg4, ProcessGroup Pg5)>
        SeedChainAsync(AppDbContext ctx)
    {
        var batch = await SeedBatchAsync(ctx);
        var pg1 = await SeedProcessGroupAsync(ctx, batch.Id, 1, "去油", degrease: 1);
        var pg2 = await SeedProcessGroupAsync(ctx, batch.Id, 2, "表检");
        var pg3 = await SeedProcessGroupAsync(ctx, batch.Id, 3, "60冷轧", coldRolling: 1);
        var pg4 = await SeedProcessGroupAsync(ctx, batch.Id, 4, "30冷轧", coldRolling: 2);
        var pg5 = await SeedProcessGroupAsync(ctx, batch.Id, 5, "成品检");
        return (batch, pg1, pg2, pg3, pg4, pg5);
    }

    [Fact]
    public async Task GetBatchInfoAsync_下生产模式取严格其后第一个含变形工段的模式()
    {
        using var ctx = CreateDbContext();
        var (_, pg1, pg2, pg3, pg4, pg5) = await SeedChainAsync(ctx);

        var info = await CreateService(ctx).GetBatchInfoAsync("BATCH001");

        info.ProductionBatchNo.Should().Be("BATCH001");
        info.TagNo.Should().Be("TAG-001");
        info.ProcessGroups.Should().HaveCount(5);

        // ① 去油 → 跨过 ② 表检 → ③ 60冷轧
        info.ProcessGroups.Single(o => o.ProcessGroupId == pg1.Id).NextProcessGroupId.Should().Be(pg3.Id);
        // ② 表检 → ③ 60冷轧
        info.ProcessGroups.Single(o => o.ProcessGroupId == pg2.Id).NextProcessGroupId.Should().Be(pg3.Id);
        // ③ 60冷轧 → ④ 30冷轧（不含自身，多道变形必须能各称一次）
        info.ProcessGroups.Single(o => o.ProcessGroupId == pg3.Id).NextProcessGroupId.Should().Be(pg4.Id);
        // ⑤ 成品检之后无变形工段
        info.ProcessGroups.Single(o => o.ProcessGroupId == pg5.Id).NextProcessGroupId.Should().BeNull();
    }

    [Fact]
    public async Task GetBatchInfoAsync_目标模式已称重_标记HasWeighing()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg3.Id,
            ProcessName = pg3.ProcessName,
            Quantity = 10,
            Weight = 500m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var info = await CreateService(ctx).GetBatchInfoAsync("BATCH001");

        info.ProcessGroups.Single(o => o.ProcessGroupId == pg1.Id).HasWeighing.Should().BeTrue();
        info.ProcessGroups.Single(o => o.ProcessGroupId == pg3.Id).HasWeighing.Should().BeFalse();
    }

    [Fact]
    public async Task CreateManyAsync_快照当前模式_记录挂到下生产模式()
    {
        using var ctx = CreateDbContext();
        var (_, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);

        var created = await CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001",
                    WeighProcessGroupId = pg1.Id,
                    Quantity = 12,
                    Weight = 638.5m,
                    WeighDate = new DateTime(2026, 11, 6),
                    WeighMan = "张三"
                }
            ]
        });

        created.Should().HaveCount(1);
        var dto = created[0];
        dto.ProcessGroupId.Should().Be(pg3.Id);                 // 挂到下生产模式
        dto.ProcessName.Should().Be("60冷轧");
        dto.WeighProcessName.Should().Be(pg1.ProcessName);      // 当前状态快照
        dto.WeighProcessSpec.Should().Be(pg1.ManufacturingSpec);
        dto.Quantity.Should().Be(12);
        dto.Weight.Should().Be(638.5m);
        // 理论单重 = 本次称重重量 ÷ 本次点支数（实测值派生，不取批次成品理论单重）
        dto.UnitWeight.Should().Be(638.5m / 12m);
        dto.WeighDate.Should().Be(new DateTime(2026, 11, 6));
        dto.TagNo.Should().Be("TAG-001");                       // 未填时回落批次值
        dto.PlantGrade.Should().Be("304");
    }

    [Fact]
    public async Task CreateManyAsync_所选模式之后无变形工段_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var (_, _, _, _, _, pg5) = await SeedChainAsync(ctx);

        var act = () => CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001",
                    WeighProcessGroupId = pg5.Id,
                    Quantity = 1,
                    Weight = 10m
                }
            ]
        });

        var ex = await act.Should().ThrowAsync<BusinessException>();
        ex.Which.Message.Should().Contain("之后没有含变形工段的生产模式");
    }

    [Fact]
    public async Task CreateManyAsync_同日同下生产模式重复_删旧建新覆盖()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);
        var old = new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg3.Id,
            ProcessName = pg3.ProcessName,
            Quantity = 10,
            Weight = 500m,
            WeighDate = DateTime.Today
        };
        ctx.BatchWeighings.Add(old);
        await ctx.SaveChangesAsync();
        ctx.BatchWeighingAttachments.Add(new BatchWeighingAttachment
        {
            BatchWeighingId = old.Id,
            FileName = "old.jpg",
            StoredName = "old-file.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 10
        });
        await ctx.SaveChangesAsync();
        var oldId = old.Id;

        var created = await CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001",
                    WeighProcessGroupId = pg1.Id,
                    Quantity = 8,
                    Weight = 450m,
                    WeighMan = "张三"
                }
            ]
        });

        created.Should().HaveCount(1);
        created[0].Id.Should().NotBe(oldId);
        created[0].Quantity.Should().Be(8);
        created[0].Weight.Should().Be(450m);
        created[0].ProcessGroupId.Should().Be(pg3.Id);

        var all = await ctx.BatchWeighings.AsNoTracking().ToListAsync();
        all.Should().ContainSingle();
        all[0].Id.Should().Be(created[0].Id);
        all[0].Weight.Should().Be(450m);
        (await ctx.BatchWeighingAttachments.AsNoTracking().CountAsync()).Should().Be(0);
        _storage.Verify(s => s.DeleteAsync("old-file.jpg", It.IsAny<CancellationToken>()), Times.Once);
        _records.Verify(r => r.BatchUpdateBatchTrackingAsync(
            It.Is<ICollection<int>>(ids => ids.Contains(batch.Id))), Times.Once);
    }

    [Fact]
    public async Task CreateManyAsync_本次提交内同键重复_后者覆盖前者()
    {
        using var ctx = CreateDbContext();
        var (_, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);

        var created = await CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest { ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id, Quantity = 1, Weight = 10m, WeighMan = "张三" },
                new CreateBatchWeighingRequest { ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id, Quantity = 2, Weight = 20m, WeighMan = "张三" }
            ]
        });

        created.Should().ContainSingle();
        created[0].ProcessGroupId.Should().Be(pg3.Id);
        created[0].Quantity.Should().Be(2);
        created[0].Weight.Should().Be(20m);
        (await ctx.BatchWeighings.AsNoTracking().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task CreateManyAsync_同批次同下生产模式跨天_允许各称一次()
    {
        using var ctx = CreateDbContext();
        var (_, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);

        var created = await CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id,
                    Quantity = 10, Weight = 500m, WeighDate = new DateTime(2026, 11, 5), WeighMan = "张三"
                },
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id,
                    Quantity = 12, Weight = 480m, WeighDate = new DateTime(2026, 11, 6), WeighMan = "张三"
                }
            ]
        });

        created.Should().HaveCount(2);
        created.Should().OnlyContain(d => d.ProcessGroupId == pg3.Id);
        created.Select(d => d.WeighDate)
            .Should().Equal(new DateTime(2026, 11, 5), new DateTime(2026, 11, 6));
    }

    [Fact]
    public async Task CreateManyAsync_称重重量等于领料重量105_通过()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, _, _, _) = await SeedChainAsync(ctx);
        batch.InputWeight = 1000m;
        await ctx.SaveChangesAsync();

        var created = await CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id,
                    Quantity = 20, Weight = 1050m, WeighDate = new DateTime(2026, 11, 6),
                    WeighMan = "张三"
                }
            ]
        });

        created.Should().HaveCount(1);
        created[0].Weight.Should().Be(1050m);
    }

    [Fact]
    public async Task CreateManyAsync_称重重量超领料重量105_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, _, _, _) = await SeedChainAsync(ctx);
        batch.InputWeight = 1000m;
        await ctx.SaveChangesAsync();

        var act = () => CreateService(ctx).CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items =
            [
                new CreateBatchWeighingRequest
                {
                    ProductionBatchNo = "BATCH001", WeighProcessGroupId = pg1.Id,
                    Quantity = 20, Weight = 1050.5m, WeighDate = new DateTime(2026, 11, 6),
                    WeighMan = "张三"
                }
            ]
        });

        var ex = await act.Should().ThrowAsync<BusinessException>();
        ex.Which.Message.Should().Contain("105%").And.Contain("上限");
    }

    [Fact]
    public async Task UpdateAsync_称重重量超领料重量105_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var (batch, _, _, pg3, _, _) = await SeedChainAsync(ctx);
        batch.InputWeight = 1000m;
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
            Quantity = 10, Weight = 500m, WeighDate = new DateTime(2026, 11, 5)
        });
        await ctx.SaveChangesAsync();
        var id = ctx.BatchWeighings.Single().Id;

        var act = () => CreateService(ctx).UpdateAsync(id, new UpdateBatchWeighingRequest
        {
            Quantity = 20, Weight = 1051m
        });

        var ex = await act.Should().ThrowAsync<BusinessException>();
        ex.Which.Message.Should().Contain("105%").And.Contain("上限");
    }

    [Fact]
    public async Task GetBatchInfoAsync_昨日已称_今天不置灰()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg3.Id,
            ProcessName = pg3.ProcessName,
            Quantity = 10,
            Weight = 500m,
            WeighDate = DateTime.Today.AddDays(-1)
        });
        await ctx.SaveChangesAsync();

        var info = await CreateService(ctx).GetBatchInfoAsync("BATCH001");

        info.ProcessGroups.Single(o => o.ProcessGroupId == pg1.Id).HasWeighing.Should().BeFalse();
    }

    [Fact]
    public async Task GetByBatchProcessGroupAsync_多次称重_返回最近一次()
    {
        using var ctx = CreateDbContext();
        var (batch, _, _, pg3, _, _) = await SeedChainAsync(ctx);
        ctx.BatchWeighings.AddRange(
            new BatchWeighing
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
                Quantity = 10, Weight = 500m, WeighDate = new DateTime(2026, 11, 5)
            },
            new BatchWeighing
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
                Quantity = 11, Weight = 480m, WeighDate = new DateTime(2026, 11, 6)
            });
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByBatchProcessGroupAsync(batch.Id, pg3.Id);

        dto.Should().NotBeNull();
        dto!.WeighDate.Should().Be(new DateTime(2026, 11, 6));
        dto.Weight.Should().Be(480m);
    }

    [Fact]
    public async Task UpdateAsync_改到已称同日_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var (batch, _, _, pg3, _, _) = await SeedChainAsync(ctx);
        var d1 = new DateTime(2026, 11, 5);
        var d2 = new DateTime(2026, 11, 6);
        ctx.BatchWeighings.AddRange(
            new BatchWeighing
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
                Quantity = 10, Weight = 500m, WeighDate = d1
            },
            new BatchWeighing
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
                Quantity = 11, Weight = 510m, WeighDate = d2
            });
        await ctx.SaveChangesAsync();
        var id = ctx.BatchWeighings.Single(w => w.WeighDate == d2).Id;

        var act = () => CreateService(ctx).UpdateAsync(id, new UpdateBatchWeighingRequest
        {
            Quantity = 11, Weight = 510m, WeighDate = d1
        });

        var ex = await act.Should().ThrowAsync<BusinessException>();
        ex.Which.Message.Should().Contain("同一天不能重复");
    }

    [Fact]
    public async Task UpdateAsync_转移到无冲突日期_成功()
    {
        using var ctx = CreateDbContext();
        var (batch, _, _, pg3, _, _) = await SeedChainAsync(ctx);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg3.Id, ProcessName = pg3.ProcessName,
            Quantity = 10, Weight = 500m, WeighDate = new DateTime(2026, 11, 5), WeighMan = "张三"
        });
        await ctx.SaveChangesAsync();
        var id = ctx.BatchWeighings.Single().Id;

        var updated = await CreateService(ctx).UpdateAsync(id, new UpdateBatchWeighingRequest
        {
            Quantity = 10, Weight = 500m, WeighDate = new DateTime(2026, 11, 7)
        });

        updated.WeighDate.Should().Be(new DateTime(2026, 11, 7));
    }

    [Fact]
    public async Task 照片附件_新增读取删除全链路()
    {
        using var ctx = CreateDbContext();
        var (batch, pg1, _, pg3, _, _) = await SeedChainAsync(ctx);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg3.Id,
            ProcessName = pg3.ProcessName,
            Quantity = 10,
            Weight = 500m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var recordId = ctx.BatchWeighings.Single().Id;
        var svc = CreateService(ctx);

        using var ms = new MemoryStream(new byte[] { 9, 8, 7 });
        var att = await svc.AddAttachmentAsync(recordId, ms, "photo.jpg", "image/jpeg");

        att.FileName.Should().Be("photo.jpg");
        att.SizeBytes.Should().Be(3);
        (await svc.GetAttachmentsAsync(recordId)).Should().HaveCount(1);

        var content = await svc.GetAttachmentContentAsync(recordId, att.Id);
        content.Should().NotBeNull();
        content!.ContentType.Should().Be("image/jpeg");
        content.Content.Should().Equal(new byte[] { 1, 2, 3 });   // 桩约定返回的字节

        await svc.DeleteAttachmentAsync(recordId, att.Id);
        (await svc.GetAttachmentsAsync(recordId)).Should().BeEmpty();
    }
}
