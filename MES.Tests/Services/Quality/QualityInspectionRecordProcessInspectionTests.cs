using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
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
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Services.Quality;
using MES.Tests.Tests;
using System.Reflection;


using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Tests.Services;

/// <summary>
/// 过程检验服务测试：CRUD、关键字搜索、日期筛选、批量创建
/// </summary>
public class QualityInspectionRecordProcessInspectionTests : TestBase
{
    private QualityInspectionRecordService CreateService(AppDbContext ctx)
        => CreateService(ctx, Mock.Of<IAttachmentStorage>());

    private QualityInspectionRecordService CreateService(AppDbContext ctx, IAttachmentStorage storage)
    {
        var mockProductionRecordService = new Mock<IProductionRecordService>();
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        // 2026-11-06 检验员必填后，批量创建会走「启用员工」校验；预置「张三」为有效操作人
        var operatorValidatorMock = new Mock<IOperatorNameValidator>();
        var activeEmployees = new ActiveEmployeeSet();
        activeEmployees.Names.Add("张三");
        operatorValidatorMock.Setup(x => x.LoadActiveAsync()).ReturnsAsync(activeEmployees);
        return new QualityInspectionRecordService(ctx,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<QualityInspectionRecordService>.Instance,
            new Mock<IWorkOrderExecutionService>().Object,
            new Mock<IFixedLengthWorkOrderService>().Object,
            new MemoryCache(new MemoryCacheOptions()),
            operatorValidatorMock.Object,
            storage,
            mockProductionRecordService.Object,
            configMock.Object,
            CreateProcessDefinitionServiceMock());
    }

    /// <summary>附件存储 mock（上限 5MB；保存返回固定 StoredName，读取返回 3 字节）</summary>
    private static Mock<IAttachmentStorage> CreateStorageMock()
    {
        var storage = new Mock<IAttachmentStorage>();
        storage.SetupGet(s => s.MaxFileSizeBytes).Returns(5 * 1024 * 1024);
        storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored.jpg");
        storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
        storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return storage;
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

    private async Task<ProcessGroup> SeedProcessGroupAsync(AppDbContext ctx, int batchId,
        string processName = "60冷轧", string mfgSpec = "219*8")
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = 1,
            ProcessName = processName,
            ManufacturingSpec = mfgSpec,
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    private async Task SeedInspectionAsync(AppDbContext ctx, string batchNo = "BATCH001",
        string processName = "60冷轧", string sectionName = SectionKeys.Inspection)
    {
        var batch = await ctx.ProductionBatches.FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);
        if (batch == null) batch = await SeedBatchAsync(ctx, batchNo);

        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batchNo,
            ProcessName = processName,
            ManufacturingSpec = "219*8",
            SectionName = sectionName,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
    }

    // ========== GetAllAsync ==========

    [Fact]
    public async Task GetAllAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_按批次号搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx, batchNo: "BATCH001");
        await SeedInspectionAsync(ctx, batchNo: "BATCH002");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "BATCH001" });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllAsync_关键字无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAllAsync_按日期筛选_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx, batchNo: "BATCH001");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            InspectionDateFrom = DateTime.Today.AddDays(-1),
            InspectionDateTo = DateTime.Today.AddDays(1)
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllAsync_WorkOrderNo投影搜索筛选排序()
    {
        var ctx = CreateDbContext();
        var batch1 = await SeedBatchAsync(ctx, batchNo: "B001");
        batch1.WorkOrderNo = "WO-AAA";
        var batch2 = await SeedBatchAsync(ctx, batchNo: "B002");
        batch2.WorkOrderNo = "WO-BBB";
        await ctx.SaveChangesAsync();
        await SeedInspectionAsync(ctx, batchNo: "B001");
        await SeedInspectionAsync(ctx, batchNo: "B002");
        var svc = CreateService(ctx);

        // 投影：列表返回 DTO 的 WorkOrderNo 取自批次导航属性
        var all = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        all.Items.Select(i => i.WorkOrderNo).Should().BeEquivalentTo(new[] { "WO-AAA", "WO-BBB" });

        // 关键字搜索命中工单号
        var kw = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "WO-AAA" });
        kw.Items.Should().ContainSingle(i => i.ProductionBatchNo == "B001");

        // WorkOrderNo 列筛选
        var filtered = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "WorkOrderNo", Operator = "in", Values = new List<string> { "WO-BBB" } }
            }
        });
        filtered.Items.Should().ContainSingle(i => i.ProductionBatchNo == "B002");

        // 升序/降序排序
        var asc = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, SortBy = "workorderno", IsDescending = false });
        asc.Items.First().WorkOrderNo.Should().Be("WO-AAA");
        var desc = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, SortBy = "workorderno", IsDescending = true });
        desc.Items.First().WorkOrderNo.Should().Be("WO-BBB");
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        // 冷轧/冷拔前置校验：先创建一条冷轧拔生产记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            SectionName = SectionKeys.ColdRolling,
            ProductStatus = ProductStatuses.Finished
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new()
            { Inspector = "张三",
                ProductionBatchNo = "BATCH001",
                ProcessGroupId = pg.Id,
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Inspection,
                InspectionDate = DateTime.Today,
                Quantity = 10,
                QualifiedQuantity = 10,
                Weight = 1000
            }
        });

        result.Should().HaveCount(1);
        result[0].Quantity.Should().Be(10);
    }

    [Fact]
    public async Task BatchCreateAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>());

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task BatchCreateAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new()
            { Inspector = "张三",
                ProductionBatchNo = "NONEXISTENT",
                ManufacturingSpec = "219*8", SectionName = SectionKeys.Inspection,
                InspectionDate = DateTime.Today
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task BatchCreateAsync_同生产模式同工段_判重复_抛出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        // 冷轧/冷拔前置校验：先创建一条冷轧拔生产记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            SectionName = SectionKeys.ColdRolling,
            ProductStatus = ProductStatuses.Finished
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 先落库一条「表检」过程检验
        var first = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new()
            { Inspector = "张三",
                ProductionBatchNo = "BATCH001",
                ProcessGroupId = pg.Id,
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Inspection,
                InspectionDate = DateTime.Today,
                Quantity = 10,
                QualifiedQuantity = 10,
                Weight = 1000
            }
        });
        first.Should().HaveCount(1);

        // 同生产模式同工段再次提交 → 判重
        var actDup = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new()
            { Inspector = "张三",
                ProductionBatchNo = "BATCH001",
                ProcessGroupId = pg.Id,
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Inspection,
                InspectionDate = DateTime.Today,
                Quantity = 10,
                QualifiedQuantity = 10,
                Weight = 1000
            }
        });
        await actDup.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    /// <summary>
    /// 2026-11-02：存量记录 SectionName 存老枚举名（VisualInspection）时，
    /// 批量创建同一「表检」工段的新记录仍须判重（比较前先归一为工段 Key）。
    /// </summary>
    [Fact]
    public async Task BatchCreateAsync_存量老枚举名记录_同生产模式同工段_判重_抛出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        // 存量老枚举名记录（成品检验历史写法，此处落在非成检模式 = 过程表检）
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = "VisualInspection",
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new()
            { Inspector = "张三",
                ProductionBatchNo = "BATCH001",
                ProcessGroupId = pg.Id,
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Inspection,
                InspectionDate = DateTime.Today,
                Quantity = 10,
                QualifiedQuantity = 10,
                Weight = 1000
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在过程检验记录*");
    }

    /// <summary>
    /// 2026-11-02：单条创建走同一归一口径 —— 存量老枚举名记录同样要拦住重复提交。
    /// </summary>
    [Fact]
    public async Task CreateAsync_存量老枚举名记录_同生产模式同工段_判重_抛出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = "VisualInspection",
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = pg.Id,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            Weight = 1000
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在过程检验记录*");
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(p => p.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 14,
            QualifiedQuantity = 14
        });

        result.Quantity.Should().Be(14);
        result.QualifiedQuantity.Should().Be(14);
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateQualityInspectionRecordRequest { InspectionDate = DateTime.Today });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(p => p.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var deleted = await ctx.QualityInspectionRecords.FindAsync(id);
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

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetAllAsync_关键词搜索规格_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "273*10",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "273" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ManufacturingSpec.Should().Be("273*10");
    }

    [Fact]
    public async Task GetAllAsync_关键词搜索不合格描述_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            DefectDescription = "过程备注测试"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "过程备注" });

        result.Items.Should().HaveCount(1);
        result.Items[0].DefectDescription.Should().Be("过程备注测试");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetAllAsync_Filters_BatchNoIn_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx, batchNo: "BATCH001");
        await SeedInspectionAsync(ctx, batchNo: "BATCH002");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProductionBatchNo", Operator = "in", Values = new List<string> { "BATCH001" } }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllAsync_Filters_ProcessNameContains_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx, batchNo: "BATCH001", processName: "60冷轧");
        await SeedInspectionAsync(ctx, batchNo: "BATCH002", processName: "冷拔");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProcessName", Operator = "contains", Value = "冷轧" }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllAsync_Filters_NoMatch_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProcessName", Operator = "contains", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx, batchNo: "BATCH001", processName: "60冷轧");
        await SeedInspectionAsync(ctx, batchNo: "BATCH002", processName: "冷拔");
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProductionBatchNo");
        contexts["ProductionBatchNo"].Should().BeEquivalentTo(new[] { "BATCH001", "BATCH002" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("ProcessName");
        contexts["ProcessName"].Should().BeEquivalentTo(new[] { "60冷轧", "冷拔" }, opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().BeEmpty();
        contexts["ProcessName"].Should().BeEmpty();
        contexts["SectionName"].Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilterContextsAsync_Nullable字段排除null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            SectionName = SectionKeys.Inspection,
            ProductionBatchNo = "BATCH001",
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Inspector = null,
            DefectDescription = null
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().HaveCount(1);
        contexts["Inspector"].Should().BeEmpty();
        contexts["DefectDescription"].Should().BeEmpty();
    }

    // ========== 照片附件 ==========

    /// <summary>播种一条过程检验记录并返回其 Id</summary>
    private async Task<int> SeedInspectionIdAsync(AppDbContext ctx, string batchNo = "BATCH001")
    {
        await SeedInspectionAsync(ctx, batchNo);
        var entity = await ctx.QualityInspectionRecords.AsNoTracking().FirstAsync(r => r.ProductionBatchNo == batchNo);
        return entity.Id;
    }

    [Fact]
    public async Task AddAttachmentAsync_落库并记录大小()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);
        using var ms = new MemoryStream(new byte[42]);

        var att = await svc.AddAttachmentAsync(id, ms, "photo.jpg", "image/jpeg");

        att.FileName.Should().Be("photo.jpg");
        att.ContentType.Should().Be("image/jpeg");
        att.SizeBytes.Should().Be(42);
        att.SortOrder.Should().Be(0);
        (await svc.GetAttachmentsAsync(id)).Should().HaveCount(1);
        storage.Verify(s => s.SaveAsync(It.IsAny<Stream>(), "photo.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddAttachmentAsync_超过张数上限_抛业务异常()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);

        for (var i = 0; i < QualityPhotoLimits.PerRecord; i++)
            await svc.AddAttachmentAsync(id, new MemoryStream(new byte[1]), $"{i}.jpg", "image/jpeg");

        var act = () => svc.AddAttachmentAsync(id, new MemoryStream(new byte[1]), "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
    }

    [Fact]
    public async Task AddAttachmentAsync_记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx, CreateStorageMock().Object);

        var act = () => svc.AddAttachmentAsync(999, new MemoryStream(new byte[1]), "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task AddAttachmentAsync_落库失败_回收已写盘文件且不留跟踪实体()
    {
        var ctx = CreateFailingDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);

        ctx.FailOnSave = true;

        var act = () => svc.AddAttachmentAsync(id, new MemoryStream(new byte[1]), "orphan.jpg", "image/jpeg");

        await act.Should().ThrowAsync<InvalidOperationException>();
        // 文件已落盘但落库失败 → 必须回收磁盘文件，且不残留被跟踪实体（否则下次 SaveChanges 会重试插入）
        storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.Once);
        ctx.ChangeTracker.Entries<QualityInspectionRecordAttachment>().Should().BeEmpty();
        (await ctx.QualityInspectionRecordAttachments.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task GetAttachmentContentAsync_返回文件内容_不存在返回null()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);
        var att = await svc.AddAttachmentAsync(id, new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        var content = await svc.GetAttachmentContentAsync(id, att.Id);

        content.Should().NotBeNull();
        content!.Content.Should().Equal(1, 2, 3);
        content.ContentType.Should().Be("image/jpeg");
        (await svc.GetAttachmentContentAsync(id, 9999)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAttachmentAsync_删除记录与磁盘文件()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);
        var att = await svc.AddAttachmentAsync(id, new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        await svc.DeleteAttachmentAsync(id, att.Id);

        (await svc.GetAttachmentsAsync(id)).Should().BeEmpty();
        storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task DeleteAsync_连同照片删除磁盘文件()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);
        await svc.AddAttachmentAsync(id, new MemoryStream(new byte[1]), "a.jpg", "image/jpeg");

        await svc.DeleteAsync(id);

        storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.Once);
        (await ctx.QualityInspectionRecordAttachments.CountAsync()).Should().Be(0);
    }

    // ========== 单据式打印（A4 竖版每条一页） ==========

    /// <summary>1×1 PNG（最小合法图片，用于验证照片嵌入渲染路径）</summary>
    private const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public async Task PrintSelectedDocAsync_无照片_生成PDF()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx);

        var pdf = await svc.PrintSelectedDocAsync(new[] { id });

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task PrintSelectedDocAsync_含照片_嵌入图片不抛异常()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedInspectionIdAsync(ctx);
        var svc = CreateService(ctx, storage.Object);
        await svc.AddAttachmentAsync(id, new MemoryStream(new byte[1]), "a.jpg", "image/jpeg");
        storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Convert.FromBase64String(TinyPngBase64));

        var pdf = await svc.PrintSelectedDocAsync(new[] { id });

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task PrintSelectedDocAsync_未选记录_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintSelectedDocAsync(Array.Empty<int>());

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task PrintSelectedDocAsync_记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintSelectedDocAsync(new[] { 9999 });

        await act.Should().ThrowAsync<BusinessException>();
    }
}
