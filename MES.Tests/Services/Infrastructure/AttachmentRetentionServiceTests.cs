using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Equipment;
using MES.Services.Infrastructure;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 附件保留期清理测试：各表按年限独立清理、停用开关、年限 0 防误删、分批循环。
/// </summary>
public class AttachmentRetentionServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();
    private readonly List<string> _deletedFiles = new();

    public AttachmentRetentionServiceTests()
    {
        _storage
            .Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((name, _) => _deletedFiles.Add(name))
            .Returns(Task.CompletedTask);
    }

    private AttachmentRetentionService CreateService(AppDbContext ctx)
        => new(ctx, _storage.Object, NullLogger<AttachmentRetentionService>.Instance);

    /// <summary>
    /// 2026-11-04 起保留期配置由 EAV（ConfigParameters）改为单行配置表（AttachmentRetentionConfigs）。
    /// 保持 overrides 元组签名，调用处零改动。
    /// </summary>
    private static async Task SeedConfigAsync(AppDbContext ctx, params (string Key, decimal Value)[] overrides)
    {
        var config = new AttachmentRetentionConfig
        {
            Enabled = true,
            ProductionRecordYears = 1,
            QualityInspectionYears = 1,
            InspectionPatrolYears = 1,
            NonconformingFeedbackYears = 5,
            BatchWeighingYears = 1,
            RepairOrderYears = 1,
            QualityTestYears = 1,
            ColdRollDrawFirstInspectionYears = 1,
            BatchSize = 200
        };

        foreach (var (key, value) in overrides)
        {
            switch (key)
            {
                case "Enabled": config.Enabled = value != 0; break;
                case "BatchSize": config.BatchSize = (int)value; break;
                case "ProductionRecordYears": config.ProductionRecordYears = (int)value; break;
                case "QualityInspectionYears": config.QualityInspectionYears = (int)value; break;
                case "InspectionPatrolYears": config.InspectionPatrolYears = (int)value; break;
                case "NonconformingFeedbackYears": config.NonconformingFeedbackYears = (int)value; break;
                case "BatchWeighingYears": config.BatchWeighingYears = (int)value; break;
                case "RepairOrderYears": config.RepairOrderYears = (int)value; break;
                case "QualityTestYears": config.QualityTestYears = (int)value; break;
                case "ColdRollDrawFirstInspectionYears": config.ColdRollDrawFirstInspectionYears = (int)value; break;
            }
        }

        ctx.AttachmentRetentionConfigs.Add(config);
        await ctx.SaveChangesAsync();
    }

    /// <summary>
    /// AppDbContext.SaveChangesAsync 会把 Added 实体的 CreatedTime 重置为当前时间，
    /// 故先落库、再把历史时间写回（Modified 路径不改 CreatedTime）。
    /// </summary>
    private static async Task SaveWithBackdatedCreatedTimeAsync(
        AppDbContext ctx,
        params (BaseEntity Entity, DateTimeOffset CreatedTime)[] rows)
    {
        await ctx.SaveChangesAsync();
        foreach (var (entity, createdTime) in rows)
        {
            entity.CreatedTime = createdTime;
        }
        await ctx.SaveChangesAsync();
    }

    private static DateTimeOffset Ago(int years = 0, int months = 0, int days = 0)
        => DateTimeOffset.Now.AddYears(-years).AddMonths(-months).AddDays(-days);

    [Fact]
    public async Task CleanupExpiredAsync_按各表保留期删除行与文件()
    {
        using var ctx = CreateDbContext();
        await SeedConfigAsync(ctx);

        var prodOld = new ProductionRecordAttachment
        {
            ProductionRecordId = 1, FileName = "prod-old.jpg", StoredName = "prod-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 400_000
        };
        var prodNew = new ProductionRecordAttachment
        {
            ProductionRecordId = 2, FileName = "prod-new.jpg", StoredName = "prod-new.jpg",
            ContentType = "image/jpeg", SizeBytes = 100_000
        };
        ctx.ProductionRecordAttachments.AddRange(prodOld, prodNew);

        var qiOld = new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId = 1, FileName = "qi-old.jpg", StoredName = "qi-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 200_000
        };
        var qiNew = new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId = 2, FileName = "qi-new.jpg", StoredName = "qi-new.jpg",
            ContentType = "image/jpeg", SizeBytes = 100_000
        };
        ctx.QualityInspectionRecordAttachments.AddRange(qiOld, qiNew);

        var patrolOld = new InspectionPatrolAttachment
        {
            PatrolId = 1, PhotoType = "Patrol", FileName = "patrol-old.jpg", StoredName = "patrol-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 50_000
        };
        ctx.InspectionPatrolAttachments.Add(patrolOld);

        var fb4y = new NonconformingFeedbackAttachment
        {
            FeedbackId = 1, FileName = "fb-4y.jpg", StoredName = "fb-4y.jpg",
            ContentType = "image/jpeg", SizeBytes = 70_000
        };
        var fb6y = new NonconformingFeedbackAttachment
        {
            FeedbackId = 2, FileName = "fb-6y.jpg", StoredName = "fb-6y.jpg",
            ContentType = "image/jpeg", SizeBytes = 80_000
        };
        ctx.NonconformingFeedbackAttachments.AddRange(fb4y, fb6y);

        var weighOld = new BatchWeighingAttachment
        {
            BatchWeighingId = 1, FileName = "weigh-old.jpg", StoredName = "weigh-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 60_000
        };
        var weighNew = new BatchWeighingAttachment
        {
            BatchWeighingId = 2, FileName = "weigh-new.jpg", StoredName = "weigh-new.jpg",
            ContentType = "image/jpeg", SizeBytes = 30_000
        };
        ctx.BatchWeighingAttachments.AddRange(weighOld, weighNew);

        var repairOld = new RepairOrderAttachment
        {
            RepairOrderId = 1, FileName = "repair-old.jpg", StoredName = "repair-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 40_000
        };
        var repairNew = new RepairOrderAttachment
        {
            RepairOrderId = 2, FileName = "repair-new.jpg", StoredName = "repair-new.jpg",
            ContentType = "image/jpeg", SizeBytes = 20_000
        };
        ctx.RepairOrderAttachments.AddRange(repairOld, repairNew);

        var firstOld = new ColdRollDrawFirstInspectionAttachment
        {
            FirstInspectionId = 1, FileName = "first-old.jpg", StoredName = "first-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 45_000
        };
        var firstNew = new ColdRollDrawFirstInspectionAttachment
        {
            FirstInspectionId = 2, FileName = "first-new.jpg", StoredName = "first-new.jpg",
            ContentType = "image/jpeg", SizeBytes = 25_000
        };
        ctx.ColdRollDrawFirstInspectionAttachments.AddRange(firstOld, firstNew);

        await SaveWithBackdatedCreatedTimeAsync(ctx,
            (prodOld, Ago(years: 1, days: 1)),
            (prodNew, Ago(months: 1)),
            (qiOld, Ago(years: 1, days: 1)),
            (qiNew, Ago(months: 6)),
            (patrolOld, Ago(years: 1, days: 2)),
            (fb4y, Ago(years: 4)),
            (fb6y, Ago(years: 6)),
            (weighOld, Ago(years: 1, days: 3)),
            (weighNew, Ago(months: 2)),
            (repairOld, Ago(years: 1, days: 4)),
            (repairNew, Ago(months: 3)),
            (firstOld, Ago(years: 1, days: 5)),
            (firstNew, Ago(months: 2)));

        var result = await CreateService(ctx).CleanupExpiredAsync();

        result.Enabled.Should().BeTrue();
        result.ProductionRecordDeleted.Should().Be(1);
        result.ProductionRecordBytes.Should().Be(400_000);
        result.QualityInspectionDeleted.Should().Be(1);
        result.QualityInspectionBytes.Should().Be(200_000);
        result.InspectionPatrolDeleted.Should().Be(1);
        result.InspectionPatrolBytes.Should().Be(50_000);
        result.NonconformingFeedbackDeleted.Should().Be(1);   // 只删 6 年那条
        result.NonconformingFeedbackBytes.Should().Be(80_000);
        result.BatchWeighingDeleted.Should().Be(1);           // 只删超 1 年那条
        result.BatchWeighingBytes.Should().Be(60_000);
        result.RepairOrderDeleted.Should().Be(1);             // 2026-12-12 新增第 6 类
        result.RepairOrderBytes.Should().Be(40_000);
        result.ColdRollDrawFirstInspectionDeleted.Should().Be(1); // 2026-12-23 新增第 8 类
        result.ColdRollDrawFirstInspectionBytes.Should().Be(45_000);
        result.TotalDeleted.Should().Be(7);
        result.FileDeleteFailures.Should().Be(0);

        _deletedFiles.Should().BeEquivalentTo(new[]
        {
            "prod-old.jpg", "qi-old.jpg", "patrol-old.jpg", "fb-6y.jpg", "weigh-old.jpg", "repair-old.jpg", "first-old.jpg"
        });

        ctx.ProductionRecordAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "prod-new.jpg" });
        ctx.QualityInspectionRecordAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "qi-new.jpg" });
        ctx.InspectionPatrolAttachments.Should().BeEmpty();
        ctx.NonconformingFeedbackAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "fb-4y.jpg" });
        ctx.BatchWeighingAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "weigh-new.jpg" });
        ctx.RepairOrderAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "repair-new.jpg" });
        ctx.ColdRollDrawFirstInspectionAttachments.Select(a => a.StoredName).Should().BeEquivalentTo(new[] { "first-new.jpg" });
    }

    [Fact]
    public async Task CleanupExpiredAsync_停用时不删除任何附件()
    {
        using var ctx = CreateDbContext();
        await SeedConfigAsync(ctx, ("Enabled", 0));
        var old = new ProductionRecordAttachment
        {
            ProductionRecordId = 1, FileName = "old.jpg", StoredName = "old.jpg",
            ContentType = "image/jpeg", SizeBytes = 1000
        };
        ctx.ProductionRecordAttachments.Add(old);
        await SaveWithBackdatedCreatedTimeAsync(ctx, (old, Ago(years: 2)));

        var result = await CreateService(ctx).CleanupExpiredAsync();

        result.Enabled.Should().BeFalse();
        result.TotalDeleted.Should().Be(0);
        _deletedFiles.Should().BeEmpty();
        ctx.ProductionRecordAttachments.Should().HaveCount(1);
    }

    [Fact]
    public async Task CleanupExpiredAsync_年限为0_跳过该表但其它表照常清理()
    {
        using var ctx = CreateDbContext();
        await SeedConfigAsync(ctx, ("ProductionRecordYears", 0));
        var prodOld = new ProductionRecordAttachment
        {
            ProductionRecordId = 1, FileName = "prod-old.jpg", StoredName = "prod-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 1000
        };
        var qiOld = new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId = 1, FileName = "qi-old.jpg", StoredName = "qi-old.jpg",
            ContentType = "image/jpeg", SizeBytes = 2000
        };
        ctx.ProductionRecordAttachments.Add(prodOld);
        ctx.QualityInspectionRecordAttachments.Add(qiOld);
        await SaveWithBackdatedCreatedTimeAsync(ctx,
            (prodOld, Ago(years: 3)),
            (qiOld, Ago(years: 2)));

        var result = await CreateService(ctx).CleanupExpiredAsync();

        result.ProductionRecordDeleted.Should().Be(0);       // 年限 0 = 不清理，防全表误删
        result.QualityInspectionDeleted.Should().Be(1);
        ctx.ProductionRecordAttachments.Should().HaveCount(1);
        _deletedFiles.Should().BeEquivalentTo(new[] { "qi-old.jpg" });
    }

    [Fact]
    public async Task CleanupExpiredAsync_分批循环_删除全部过期行()
    {
        using var ctx = CreateDbContext();
        await SeedConfigAsync(ctx, ("BatchSize", 1));
        var rows = new List<(BaseEntity, DateTimeOffset)>();
        for (var i = 0; i < 3; i++)
        {
            var row = new ProductionRecordAttachment
            {
                ProductionRecordId = i + 1, FileName = $"old{i}.jpg", StoredName = $"old{i}.jpg",
                ContentType = "image/jpeg", SizeBytes = 1000
            };
            ctx.ProductionRecordAttachments.Add(row);
            rows.Add((row, Ago(years: 1, days: i + 1)));
        }
        await SaveWithBackdatedCreatedTimeAsync(ctx, rows.ToArray());

        var result = await CreateService(ctx).CleanupExpiredAsync();

        result.ProductionRecordDeleted.Should().Be(3);
        ctx.ProductionRecordAttachments.Should().BeEmpty();
        _deletedFiles.Should().BeEquivalentTo(new[] { "old0.jpg", "old1.jpg", "old2.jpg" });
    }
}
