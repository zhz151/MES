using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Data.Entities;
using MES.Services.Equipment;
using MES.Tests.Tests;
using MES.Data.Entities.Equipment;
using MES.Core.DTOs.Equipment;
using MES.Core.Enums;

namespace MES.Tests.Services;

public class RepairOrderServiceTests : TestBase
{
    private RepairOrderService CreateService(AppDbContext ctx, IAttachmentStorage? storage = null)
        => new(ctx, storage ?? CreateStorage().Object);

    /// <summary>附件存储 mock：SaveAsync 恒返回固定存储名，ReadAsync 默认返回一段假图字节</summary>
    private static Mock<IAttachmentStorage> CreateStorage(byte[]? fileBytes = null)
    {
        var mock = new Mock<IAttachmentStorage>();
        // ⚠️ 表达式树不能省略可选参数（CS0854），CancellationToken 必须显式给出
        mock.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored-test.jpg");
        mock.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(fileBytes ?? new byte[] { 0xFF, 0xD8, 0xFF });
        return mock;
    }

    private async Task<Equipment> SeedEquipmentAsync(AppDbContext ctx,
        string name = "测试设备", string code = "EQ001", string location = "车间A")
    {
        var eq = new Equipment
        {
            EquipmentName = name,
            EquipmentCode = code,
            Location = location,
            LifecycleStatus = "Active",
            UsageType = "Primary"
        };
        ctx.Equipment.Add(eq);
        await ctx.SaveChangesAsync();
        return eq;
    }

    // ========== GetPagedAsync ==========

    [Fact]
    public async Task GetPagedAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new RepairOrderQueryParams
        { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetPagedAsync_关键词搜索工单编号_返回匹配()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-002");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new RepairOrderQueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "WX-001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].RepairOrderNo.Should().Be("WX-001");
    }

    [Fact]
    public async Task GetPagedAsync_关键词无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new RepairOrderQueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_按工单编号排序_成功()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "B-001");
        await SeedRepairOrderAsync(ctx, eq.Id, "A-001");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new RepairOrderQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "repairorderno", IsDescending = false });

        result.Items[0].RepairOrderNo.Should().Be("A-001");
        result.Items[1].RepairOrderNo.Should().Be("B-001");
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(id);

        result.Should().NotBeNull();
        result!.RepairOrderNo.Should().Be("WX-001");
        result.EquipmentName.Should().Be(eq.EquipmentName);
    }

    [Fact]
    public async Task GetByIdAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetByIdAsync(999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== CreateBatchAsync ==========

    [Fact]
    public async Task CreateBatchAsync_批量创建成功()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        var svc = CreateService(ctx);

        var requests = new List<CreateRepairOrderRequest>
        {
            new() { EquipmentId = eq.Id, FaultDescription = "故障1", ReportPerson = "张三" },
            new() { EquipmentId = eq.Id, FaultDescription = "故障2", ReportPerson = "李四" }
        };

        var results = await svc.CreateBatchAsync(requests);

        results.Should().HaveCount(2);
        results[0].FaultDescription.Should().Be("故障1");
        results[1].FaultDescription.Should().Be("故障2");
        results[0].RepairOrderNo.Should().StartWith("WX-");
        results[1].RepairOrderNo.Should().StartWith("WX-");
    }

    [Fact]
    public async Task CreateBatchAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var results = await svc.CreateBatchAsync(new List<CreateRepairOrderRequest>());

        results.Should().BeEmpty();
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_创建成功()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateRepairOrderRequest
        {
            EquipmentId = eq.Id,
            FaultDescription = "设备异响",
            ReportPerson = "王五",
            ReportTime = DateTime.Now,
            AcceptPerson = "李四(YG002)",
            RepairPerson = "赵六",
            RepairContent = "更换轴承"
        });

        result.Should().NotBeNull();
        result.RepairOrderNo.Should().StartWith("WX-");
        result.FaultDescription.Should().Be("设备异响");
        result.ReportPerson.Should().Be("王五");
        result.AcceptPerson.Should().Be("李四(YG002)");
        result.RepairStatus.Should().Be(RepairOrderStatus.Pending);
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_更新成功()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateRepairOrderRequest
        {
            RepairContent = "更换完毕，测试正常",
            AcceptPerson = "李四(YG002)",
            RepairStartTime = DateTime.Now,
            RepairEndTime = DateTime.Now.AddHours(2)
        });

        result.RepairContent.Should().Be("更换完毕，测试正常");
        result.AcceptPerson.Should().Be("李四(YG002)");
        result.RepairStatus.Should().Be(RepairOrderStatus.Completed);
    }

    [Fact]
    public async Task UpdateAsync_维修信息字段传null_应清空()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var svc = CreateService(ctx);

        // 先写入维修信息
        await svc.UpdateAsync(id, new UpdateRepairOrderRequest
        {
            FaultDescription = "设备异响",
            Priority = RepairPriority.Normal,
            ReportPerson = "王五",
            ReportTime = DateTime.Now,
            AcceptPerson = "李四(YG002)",
            RepairPerson = "赵六(YG003)",
            RepairStartTime = DateTime.Now,
            RepairEndTime = DateTime.Now.AddHours(2),
            RepairContent = "已修好"
        });

        // 再整行提交并清空维修信息（列表页内联编辑的「手动更改」场景）
        var result = await svc.UpdateAsync(id, new UpdateRepairOrderRequest
        {
            FaultDescription = "设备异响",
            Priority = RepairPriority.Normal,
            ReportPerson = "王五",
            ReportTime = DateTime.Now,
            AcceptPerson = null,
            RepairPerson = null,
            RepairStartTime = null,
            RepairEndTime = null,
            RepairContent = null
        });

        result.AcceptPerson.Should().BeNull();
        result.RepairPerson.Should().BeNull();
        result.RepairStartTime.Should().BeNull();
        result.RepairEndTime.Should().BeNull();
        result.RepairContent.Should().BeNull();
        result.RepairStatus.Should().Be(RepairOrderStatus.Pending);
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_删除成功()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var deleted = await ctx.RepairOrders.FindAsync(id);
        deleted.Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateRepairOrderRequest());

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== 照片附件（2026-12-12） ==========

    [Fact]
    public async Task AddAttachmentAsync_保存成功_返回Dto并落库()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var storage = CreateStorage();
        var svc = CreateService(ctx, storage.Object);
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        var dto = await svc.AddAttachmentAsync(id, stream, "fault.jpg", "image/jpeg");

        dto.FileName.Should().Be("fault.jpg");
        dto.ContentType.Should().Be("image/jpeg");
        dto.SizeBytes.Should().Be(3);
        (await ctx.RepairOrderAttachments.CountAsync(a => a.RepairOrderId == id)).Should().Be(1);
        storage.Verify(s => s.SaveAsync(It.IsAny<Stream>(), "fault.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddAttachmentAsync_达到上限_抛出BusinessException且不落文件()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        for (var i = 0; i < RepairOrderPhotoLimits.PerRecord; i++)
        {
            ctx.RepairOrderAttachments.Add(new RepairOrderAttachment
            {
                RepairOrderId = id,
                FileName = $"p{i}.jpg",
                StoredName = $"stored-{i}.jpg",
                ContentType = "image/jpeg",
                SizeBytes = 1,
                SortOrder = i
            });
        }
        await ctx.SaveChangesAsync();
        var storage = CreateStorage();
        var svc = CreateService(ctx, storage.Object);
        using var stream = new MemoryStream(new byte[] { 9 });

        var act = () => svc.AddAttachmentAsync(id, stream, "overflow.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
        storage.Verify(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddAttachmentAsync_维修单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        using var stream = new MemoryStream(new byte[] { 1 });

        var act = () => svc.AddAttachmentAsync(999, stream, "fault.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeleteAttachmentAsync_存在_删行并删文件()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var att = new RepairOrderAttachment
        {
            RepairOrderId = id,
            FileName = "a.jpg",
            StoredName = "stored-test.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 3,
            SortOrder = 0
        };
        ctx.RepairOrderAttachments.Add(att);
        await ctx.SaveChangesAsync();
        var storage = CreateStorage();
        var svc = CreateService(ctx, storage.Object);

        await svc.DeleteAttachmentAsync(id, att.Id);

        (await ctx.RepairOrderAttachments.CountAsync(a => a.RepairOrderId == id)).Should().Be(0);
        storage.Verify(s => s.DeleteAsync("stored-test.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetAttachmentContentAsync_附件不存在_返回null()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        var id = await ctx.RepairOrders.Select(r => r.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAttachmentContentAsync(id, 999);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetPagedAsync_按维修单归集照片张数()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-001");
        await SeedRepairOrderAsync(ctx, eq.Id, "WX-002");
        var firstId = await ctx.RepairOrders.Where(r => r.RepairOrderNo == "WX-001").Select(r => r.Id).FirstAsync();
        ctx.RepairOrderAttachments.Add(new RepairOrderAttachment
        {
            RepairOrderId = firstId,
            FileName = "a.jpg",
            StoredName = "s1.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 1,
            SortOrder = 0
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new RepairOrderQueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Single(i => i.RepairOrderNo == "WX-001").AttachmentCount.Should().Be(1);
        result.Items.Single(i => i.RepairOrderNo == "WX-002").AttachmentCount.Should().Be(0);
    }

    // ========== Helpers ==========

    private async Task SeedRepairOrderAsync(AppDbContext ctx, int equipmentId, string orderNo)
    {
        ctx.RepairOrders.Add(new RepairOrder
        {
            RepairOrderNo = orderNo,
            EquipmentId = equipmentId,
            FaultDescription = "设备异响",
            ReportPerson = "王五",
            ReportTime = DateTime.Now,
            Priority = "Normal",
            RepairStatus = "Pending"
        });
        await ctx.SaveChangesAsync();
    }
}
