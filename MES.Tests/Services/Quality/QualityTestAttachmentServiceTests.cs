using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 理化检验 / 炉号登记照片附件服务测试：通用表归属（TestType + RecordId）、
/// 记录存在校验、张数上限、内容读取、计数批量查询、单张/整组删除、落库失败回收磁盘文件。
/// </summary>
public class QualityTestAttachmentServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();

    public QualityTestAttachmentServiceTests()
    {
        _storage.Setup(s => s.MaxFileSizeBytes).Returns(1_000_000);
        _storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored-file.jpg");
        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
        _storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private QualityTestAttachmentService CreateService(AppDbContext ctx) => new(ctx, _storage.Object);

    private QualityTestAttachmentService CreateService(AppDbContext ctx, IConfigParameterService configService)
        => new(ctx, _storage.Object, configService);

    private static async Task<HardnessTest> SeedHardnessAsync(AppDbContext ctx, string batchNo = "B001")
    {
        var e = new HardnessTest
        {
            InspectionDate = DateTime.Today,
            Inspector = "张三",
            ProductionBatchNo = batchNo,
            Grade = "Q345B",
            Specification = "219*8"
        };
        ctx.HardnessTests.Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    private static async Task<FlaringTest> SeedFlaringAsync(AppDbContext ctx, string batchNo = "B002")
    {
        var e = new FlaringTest
        {
            InspectionDate = DateTime.Today,
            Inspector = "李四",
            ProductionBatchNo = batchNo,
            Grade = "304",
            Specification = "108*4"
        };
        ctx.FlaringTests.Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    private static MemoryStream Bytes(params byte[] content) => new(content);

    [Fact]
    public async Task 照片附件_新增读取删除全链路()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);

        var att = await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(9, 8, 7), "photo.jpg", "image/jpeg");

        att.FileName.Should().Be("photo.jpg");
        att.SizeBytes.Should().Be(3);
        att.SortOrder.Should().Be(0);

        var list = await svc.GetAttachmentsAsync(QualityTestType.HardnessTest, record.Id);
        list.Should().ContainSingle().Which.Id.Should().Be(att.Id);

        var content = await svc.GetAttachmentContentAsync(QualityTestType.HardnessTest, record.Id, att.Id);
        content.Should().NotBeNull();
        content!.ContentType.Should().Be("image/jpeg");
        content.FileName.Should().Be("photo.jpg");
        content.Content.Should().Equal(new byte[] { 1, 2, 3 });

        await svc.DeleteAttachmentAsync(QualityTestType.HardnessTest, record.Id, att.Id);
        (await svc.GetAttachmentsAsync(QualityTestType.HardnessTest, record.Id)).Should().BeEmpty();
        _storage.Verify(s => s.DeleteAsync("stored-file.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task 新增_按已有张数递增排序号()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);

        var first = await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(1), "a.jpg", "image/jpeg");
        var second = await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(2), "b.jpg", "image/jpeg");

        first.SortOrder.Should().Be(0);
        second.SortOrder.Should().Be(1);
    }

    [Fact]
    public async Task 新增_记录不存在_抛业务异常且不落盘()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, 9999, Bytes(1), "a.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*记录不存在*");
        _storage.Verify(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 新增_超过张数上限_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);

        for (var i = 0; i < svc.MaxAttachmentCount; i++)
            await svc.AddAttachmentAsync(QualityTestType.HardnessTest, record.Id, Bytes(1), $"p{i}.jpg", "image/jpeg");

        var act = async () => await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(1), "overflow.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
        (await svc.GetAttachmentsAsync(QualityTestType.HardnessTest, record.Id))
            .Should().HaveCount(svc.MaxAttachmentCount);
    }

    [Fact]
    public async Task 新增_张数上限读配置表()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(s => s.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>
            {
                [QualityThresholdKeys.PhotoMaxPerRecordKey] = 2m
            });
        var svc = CreateService(ctx, configMock.Object);

        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, record.Id, Bytes(1), "p0.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, record.Id, Bytes(1), "p1.jpg", "image/jpeg");
        var act = async () => await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(1), "p2.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限（2 张）*");
    }

    [Fact]
    public async Task 内容读取_类型或记录不匹配返回null()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);
        var att = await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(1), "a.jpg", "image/jpeg");

        (await svc.GetAttachmentContentAsync(QualityTestType.FlaringTest, record.Id, att.Id)).Should().BeNull();
        (await svc.GetAttachmentContentAsync(QualityTestType.HardnessTest, record.Id + 1, att.Id)).Should().BeNull();
    }

    [Fact]
    public async Task 删除单张_不存在抛业务异常()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);

        var act = async () => await svc.DeleteAttachmentAsync(QualityTestType.HardnessTest, record.Id, 12345);

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task 批量计数_按类型与记录归属_无照片记录不出现在字典()
    {
        using var ctx = CreateDbContext();
        var target = await SeedHardnessAsync(ctx, "B001");
        var other = await SeedHardnessAsync(ctx, "B002");
        var flaring = await SeedFlaringAsync(ctx);
        var svc = CreateService(ctx);

        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, target.Id, Bytes(1), "a.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, target.Id, Bytes(2), "b.jpg", "image/jpeg");
        // 不同类型（InMemory 各表 Id 独立从 1 起，与硬度记录同号）不得混入硬度计数
        await svc.AddAttachmentAsync(QualityTestType.FlaringTest, flaring.Id, Bytes(3), "c.jpg", "image/jpeg");

        var counts = await svc.GetAttachmentCountsAsync(
            QualityTestType.HardnessTest, new[] { target.Id, other.Id });

        counts.Should().ContainKey(target.Id);
        counts[target.Id].Should().Be(2);
        counts.Should().NotContainKey(other.Id);
    }

    [Fact]
    public async Task 批量计数_空记录集返回空字典()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.GetAttachmentCountsAsync(QualityTestType.HardnessTest, Array.Empty<int>()))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task 整组删除_移除该记录全部照片并删磁盘文件_其它记录不受影响()
    {
        using var ctx = CreateDbContext();
        var target = await SeedHardnessAsync(ctx, "B001");
        var other = await SeedHardnessAsync(ctx, "B002");
        var svc = CreateService(ctx);

        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, target.Id, Bytes(1), "a.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, target.Id, Bytes(2), "b.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(QualityTestType.HardnessTest, other.Id, Bytes(3), "c.jpg", "image/jpeg");

        await svc.DeleteAllForRecordAsync(QualityTestType.HardnessTest, target.Id);

        (await svc.GetAttachmentsAsync(QualityTestType.HardnessTest, target.Id)).Should().BeEmpty();
        (await svc.GetAttachmentsAsync(QualityTestType.HardnessTest, other.Id)).Should().ContainSingle();
        _storage.Verify(s => s.DeleteAsync("stored-file.jpg", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task 整组删除_无照片时不抛异常()
    {
        using var ctx = CreateDbContext();
        var record = await SeedHardnessAsync(ctx);
        var svc = CreateService(ctx);

        await svc.DeleteAllForRecordAsync(QualityTestType.HardnessTest, record.Id);

        _storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 新增_落库失败_回收已落盘文件且不留下跟踪实体()
    {
        using var ctx = CreateFailingDbContext();
        var record = await SeedHardnessAsync(ctx);
        ctx.FailOnSave = true;
        var svc = CreateService(ctx);

        var act = async () => await svc.AddAttachmentAsync(
            QualityTestType.HardnessTest, record.Id, Bytes(1), "a.jpg", "image/jpeg");

        await act.Should().ThrowAsync<InvalidOperationException>();
        _storage.Verify(s => s.DeleteAsync("stored-file.jpg", It.IsAny<CancellationToken>()), Times.Once);
        ctx.ChangeTracker.Entries<QualityTestAttachment>().Should().BeEmpty();
    }
}
