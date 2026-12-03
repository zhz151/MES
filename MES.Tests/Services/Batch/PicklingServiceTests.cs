using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Services;
using MES.Services.Batch;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace MES.Tests.Services;

/// <summary>
/// 去油/酸洗服务测试：入缸记录 CRUD、完工记录 CRUD、筛选上下文
/// </summary>
public class PicklingServiceTests : TestBase
{
    private PicklingService CreateService(AppDbContext ctx)
    {
        var prMock = new Mock<Core.Interfaces.Batch.IProductionRecordService>();
        return new(ctx, Microsoft.Extensions.Logging.Abstractions.NullLogger<PicklingService>.Instance, new MemoryCache(new MemoryCacheOptions()), prMock.Object, Mock.Of<Core.Interfaces.Configuration.ISectionNameDisplayService>(), CreateProcessDefinitionServiceMock(), Mock.Of<IOperatorNameValidator>());
    }

    private async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo = "BATCH001")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = "219*8",
            Status = BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = "WO-001",
            SalesOrderNo = "SO-001",
            TagNo = "TAG001",
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            TechnicalRequirements = "NORMAL",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1)
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private async Task<ProcessGroup> SeedProcessGroupAsync(AppDbContext ctx, int batchId,
        string processName = "冷拔", string manufacturingSpec = "219*8")
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            ProcessName = processName,
            ManufacturingSpec = manufacturingSpec,
            SequenceNumber = 1,
            Pickle = 1  // 酸洗工段序号
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    /// <summary>入缸行 = 生产记录（2026-10-18 合表；出缸为同一行的 Completed* 列）</summary>
    private async Task<ProductionRecord> SeedInRecordAsync(AppDbContext ctx,
        string batchNo = "BATCH001", string sectionName = SectionKeys.Pickle)
    {
        var batch = await ctx.ProductionBatches.FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);
        if (batch == null) batch = await SeedBatchAsync(ctx, batchNo);

        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        var record = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec,
            SectionName = sectionName,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        };
        ctx.ProductionRecords.Add(record);
        await ctx.SaveChangesAsync();
        return record;
    }

    // ========== 入缸记录 — GetPagedAsync ==========

    [Fact]
    public async Task GetPagedAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetPagedAsync_按关键字搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedInRecordAsync(ctx, "BATCH001");
        await SeedInRecordAsync(ctx, "BATCH002");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "BATCH001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("BATCH001");
    }

    // ========== 入缸记录 — CreateAsync ==========

    [Fact]
    public async Task CreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        // 先创建冷拔生产记录（酸洗的前置条件：拉机（冷拔）生产模式必须先有「冷拔」工段）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdDraw,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 20,
            Weight = 2000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreatePicklingInRecordRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            InDate = DateTime.Today,
            Quantity = 20,
            Weight = 2000m
        });

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().Be("BATCH001");
        result.Quantity.Should().Be(20);

        var saved = await ctx.ProductionRecords.FirstAsync(r => r.SectionName == SectionKeys.Pickle);
        saved.CompletedDate.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_该工段已登记委外_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        // 前置：冷拔生产记录（酸洗的前置条件）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdDraw,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 20,
            Weight = 2000m
        });
        // 同工段（酸洗）已走委外形态
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 20,
            SendWeight = 2000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 去油/酸洗：本厂入缸与委外两种执行形态二选一，禁止并存
        var act = () => svc.CreateAsync(new CreatePicklingInRecordRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            InDate = DateTime.Today,
            Quantity = 20,
            Weight = 2000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已登记委外*");
    }

    [Fact]
    public async Task CreateAsync_请求牌号空串_回退批次牌号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx); // 批次牌号=304
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        // 先创建冷拔生产记录（酸洗的前置条件：拉机（冷拔）生产模式必须先有「冷拔」工段）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdDraw,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 20,
            Weight = 2000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 桌面端入缸空牌号会序列化成空串（非 null），不得挡住服务端回退到批次牌号
        var result = await svc.CreateAsync(new CreatePicklingInRecordRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            InDate = DateTime.Today,
            PlantGrade = "",
            Quantity = 20,
            Weight = 2000m
        });

        result.Should().NotBeNull();
        var saved = await ctx.ProductionRecords.FirstAsync(r => r.SectionName == SectionKeys.Pickle);
        saved.PlantGrade.Should().Be("304");
    }

    [Fact]
    public async Task CreateAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreatePicklingInRecordRequest
        {
            ProductionBatchNo = "NONEXISTENT",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            InDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task CreateAsync_工段不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreatePicklingInRecordRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = "不存在的工段",
            InDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== 入缸记录 — UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(record.Id, new UpdatePicklingInRecordRequest
        {
            Quantity = 30,
            Weight = 3000m,
            Remark = "更新备注"
        });

        result.Quantity.Should().Be(30);
        result.Weight.Should().Be(3000m);
        result.Remark.Should().Be("更新备注");
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdatePicklingInRecordRequest { InDate = DateTime.Today });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_已完工_入缸字段与完工信息同属一行()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 入缸变更：设备/支数/重量（1:1 合表，无出缸快照需同步）
        await svc.UpdateAsync(record.Id, new UpdatePicklingInRecordRequest
        {
            EquipmentName = "酸洗槽2",
            Quantity = 30,
            Weight = 3000m
        });

        var row = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == record.Id);
        row.EquipmentName.Should().Be("酸洗槽2");
        row.Quantity.Should().Be(30);
        row.Weight.Should().Be(3000m);
        row.CompletedDate.Should().NotBeNull();
    }

    [Fact]
    public async Task UpdateAsync_只变更重量_完工信息保留()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        record.CompletedOperator = "李四";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 仅变更重量，未改设备/支数
        await svc.UpdateAsync(record.Id, new UpdatePicklingInRecordRequest
        {
            Weight = 5000m
        });

        var row = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == record.Id);
        row.Weight.Should().Be(5000m);
        row.Quantity.Should().Be(10);
        row.CompletedOperator.Should().Be("李四");
    }

    // ========== 入缸记录 — DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        var svc = CreateService(ctx);

        await svc.DeleteAsync(record.Id);

        var deleted = await ctx.ProductionRecords.FindAsync(record.Id);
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
    public async Task DeleteAsync_已有完工_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(record.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*完工*");
    }

    // ========== 完工记录 ==========

    [Fact]
    public async Task GetOutRecordsPagedAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetOutRecordsPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task CreateOutRecordAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateOutRecordAsync(new CreatePicklingOutRecordRequest
        {
            PicklingInRecordId = record.Id,
            CompleteDate = DateTime.Today,
            Operator = "姚本军(YG020)、薛本全(YG019)"
        });

        result.Should().NotBeNull();
        result.PicklingInRecordId.Should().Be(record.Id);

        // 入缸行应带完工日期，且多人操作人完整保留
        var inRecord = await ctx.ProductionRecords.FindAsync(record.Id);
        inRecord!.CompletedDate.Should().NotBeNull();
        inRecord.CompletedOperator.Should().Be("姚本军(YG020)、薛本全(YG019)");
    }

    [Fact]
    public async Task CreateOutRecordAsync_未填操作人_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.CreateOutRecordAsync(new CreatePicklingOutRecordRequest
        {
            PicklingInRecordId = record.Id,
            CompleteDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*操作人不能为空*");

        // 不得回退写入入缸操作人
        var inRecord = await ctx.ProductionRecords.FindAsync(record.Id);
        inRecord!.CompletedOperator.Should().BeNull();
    }

    [Fact]
    public async Task CreateOutRecordAsync_已完工_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateOutRecordAsync(new CreatePicklingOutRecordRequest
        {
            PicklingInRecordId = record.Id,
            CompleteDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已完工*");
    }

    [Fact]
    public async Task UpdateOutRecordAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateOutRecordAsync(record.Id, new UpdatePicklingOutRecordRequest
        {
            Remark = "更新完工备注",
            Operator = "谢红林(YG018)、唐国祥(YG017)"
        });

        result.Remark.Should().Be("更新完工备注");
        var row = await ctx.ProductionRecords.FindAsync(record.Id);
        row!.CompletedOperator.Should().Be("谢红林(YG018)、唐国祥(YG017)");
    }

    [Fact]
    public async Task UpdateOutRecordAsync_未填操作人_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        record.CompletedOperator = "姚本军(YG020)";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateOutRecordAsync(record.Id, new UpdatePicklingOutRecordRequest
        {
            Remark = "只改备注"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*操作人不能为空*");

        var row = await ctx.ProductionRecords.FindAsync(record.Id);
        row!.CompletedOperator.Should().Be("姚本军(YG020)");
    }

    [Fact]
    public async Task DeleteOutRecordAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.DeleteOutRecordAsync(record.Id);

        // 1:1 合表：删除完工仅清完工列，入缸行保留并恢复「浸泡中」
        var row = await ctx.ProductionRecords.FindAsync(record.Id);
        row.Should().NotBeNull();
        row!.CompletedDate.Should().BeNull();
    }

    // ========== GetByBatchAsync ==========

    [Fact]
    public async Task GetByBatchAsync_返回对应记录()
    {
        var ctx = CreateDbContext();
        await SeedInRecordAsync(ctx, "BATCH001");
        await SeedInRecordAsync(ctx, "BATCH002");
        var svc = CreateService(ctx);

        var result = await svc.GetByBatchAsync("BATCH001");

        result.Should().HaveCount(1);
        result[0].ProductionBatchNo.Should().Be("BATCH001");
    }

    // ========== 筛选上下文 ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        await SeedInRecordAsync(ctx, "BATCH001");
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProcessName");
        contexts.Should().ContainKey("SectionName");
    }

    [Fact]
    public async Task GetOutRecordFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var record = await SeedInRecordAsync(ctx);
        record.CompletedDate = DateTime.Today;
        record.EquipmentName = "设备A";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetOutRecordFilterContextsAsync();

        contexts.Should().ContainKey("EquipmentName");
        contexts["EquipmentName"].Should().Contain("设备A");
    }
}
