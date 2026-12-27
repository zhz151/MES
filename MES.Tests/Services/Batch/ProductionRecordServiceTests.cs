using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.WorkOrder;
using MES.Services.Batch;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;

namespace MES.Tests.Services;

/// <summary>
/// 生产记录服务测试：生产记录、工段委外、委外回收
/// </summary>
public class ProductionRecordServiceTests : TestBase
{
    /// <summary>
    /// 本类测试专用：不模拟工序前置配置（<c>GetSectionPrerequisiteMapAsync</c> 返回空）。
    /// 生产记录 CRUD / 定尺校验的用例不关心「冷轧类必须先录冷轧」，否则每个用例都要先造前置工段记录；
    /// 前置工段规则由 <c>CreateProductionRecordAsync_前置工段未记录_抛出BusinessException</c> 单独覆盖。
    /// </summary>
    private static IProcessDefinitionService CreateProcessDefSvcWithoutPrerequisite()
    {
        var mock = new Mock<IProcessDefinitionService>();
        mock.Setup(x => x.GetSectionPrerequisiteMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
        mock.Setup(x => x.GetProcessNameMapAsync()).ReturnsAsync(ProcessKeys.KeyToChinese);
        mock.Setup(x => x.ToDisplayAsync(It.IsAny<string?>()))
            .ReturnsAsync((string? v) => ProcessKeys.ToChinese(v));
        return mock.Object;
    }

    private ProductionRecordService CreateService(
        AppDbContext ctx,
        IFixedLengthWorkOrderService? fixedLengthSvc = null,
        IProcessDefinitionService? processDefSvc = null,
        IOperatorNameValidator? operatorValidator = null,
        IConfigParameterService? configSvc = null,
        Dictionary<string, double>? standardDays = null)
    {
        var mockDaySvc = new Mock<IStandardWorkDayService>();
        mockDaySvc.Setup(s => s.GetStandardDaysMapAsync())
            .ReturnsAsync(standardDays ?? new Dictionary<string, double>());
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        // 默认操作人校验：启用员工集合含测试常用姓名（张三/李四），避免「操作人必填」改造后
        // 大批量请求的默认 Operator 触发 FindUnmatched 空引用或未命中。
        var defaultOperatorMock = new Mock<IOperatorNameValidator>();
        var defaultActiveSet = new ActiveEmployeeSet();
        defaultActiveSet.Names.Add("张三");
        defaultActiveSet.Names.Add("李四");
        defaultOperatorMock.Setup(s => s.LoadActiveAsync()).ReturnsAsync(defaultActiveSet);
        defaultOperatorMock
            .Setup(s => s.EnsureValidOrThrowAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string>()))
            .Returns(Task.CompletedTask);
        return new(ctx,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ProductionRecordService>.Instance,
            mockDaySvc.Object,
            configSvc ?? configMock.Object,
            Mock.Of<IWorkOrderExecutionService>(),
            fixedLengthSvc ?? Mock.Of<IFixedLengthWorkOrderService>(),
            Mock.Of<ISectionNameDisplayService>(),
            processDefSvc ?? CreateProcessDefSvcWithoutPrerequisite(),
            new MemoryCache(new MemoryCacheOptions()),
            operatorValidator ?? defaultOperatorMock.Object,
            Mock.Of<IAttachmentStorage>());
    }

    /// <summary>
    /// 构造一个定尺长度集合可配置的 IFixedLengthWorkOrderService Mock。
    /// 默认返回空集合（等价于非定尺工单，跳过校验）。
    /// </summary>
    private static IFixedLengthWorkOrderService CreateFixedLengthSvcMock(params decimal[] lengths)
    {
        var mock = new Mock<IFixedLengthWorkOrderService>();
        mock.Setup(s => s.GetLengthsByWorkOrderNoAsync(It.IsAny<string>()))
            .ReturnsAsync(new HashSet<decimal>(lengths));
        return mock.Object;
    }

    /// <summary>
    /// 构造支持「定尺切割长度匹配标识」判定的 IFixedLengthWorkOrderService Mock。
    /// mock 工单号级长度集合与批量映射（GetLengthMapsAsync）。
    /// 约定批次 WorkOrderNo=WO-001。
    /// </summary>
    private static IFixedLengthWorkOrderService CreateCutMatchSvcMock(decimal[]? woLengths = null)
    {
        var mock = new Mock<IFixedLengthWorkOrderService>();
        var woSet = new HashSet<decimal>(woLengths ?? Array.Empty<decimal>());
        mock.Setup(s => s.GetLengthsByWorkOrderNoAsync(It.IsAny<string>()))
            .ReturnsAsync(woSet);
        var maps = new FixedLengthLengthMaps
        {
            ByWorkOrderNo = new Dictionary<string, HashSet<decimal>>(StringComparer.OrdinalIgnoreCase)
            {
                ["WO-001"] = woSet
            }
        };
        mock.Setup(s => s.GetLengthMapsAsync()).ReturnsAsync(maps);
        return mock.Object;
    }

    /// <summary>
    /// 构造「定尺 + 成品生产模式」的批次（LengthStatus=Fixed，生产模式 Spec==批次 Specification → 断切成品可判标识）。
    /// </summary>
    private async Task<ProductionBatch> SeedCutMatchBatchAsync(AppDbContext ctx, string batchNo = "BATCH-MATCH")
    {
        var batch = await SeedBatchAsync(ctx, batchNo);
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        await ctx.SaveChangesAsync();
        // 定尺长度校验只认工单：该夹具默认工单定尺集合 = 4000/8000（由 CreateCutMatchSvcMock 提供）。
        await SeedProcessGroupAsync(ctx, batch.Id);
        return batch;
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
        string processName = "60冷轧", string mfgSpec = "219*8", int sequenceNumber = 1)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = sequenceNumber,
            ProcessName = processName,
            ManufacturingSpec = mfgSpec,
            ColdRolling = 1,
            // 扫码报工/单条创建已补齐「工段必须存在于生产模式」校验，
            // 本类用例大量以「定尺」工段为被测对象 → 默认生产模式同时挂定尺工段。
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    // ========== 内部生产记录 ==========

    [Fact]
    public async Task GetProductionRecordsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetProductionRecordsAsync(batch.Id, pageIndex: 1, pageSize: 20);

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });

        result.Should().NotBeNull();
        result.Quantity.Should().Be(10);
        // 验证数据库已保存
        var saved = await ctx.ProductionRecords.FirstAsync(r => r.Id == result.Id);
        saved.Quantity.Should().Be(10);
    }

    [Theory]
    [InlineData(null, "MANUAL")]
    [InlineData("", "MANUAL")]
    [InlineData(" scan ", "SCAN")]
    public async Task CreateProductionRecordAsync_数据来源归一(string? requestSource, string expected)
    {
        // 手工路径不传来源 → 服务端兜底 MANUAL；扫码通道显式传 SCAN（去空格转大写）
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            DataSource = requestSource
        });

        var saved = await ctx.ProductionRecords.FirstAsync(r => r.Id == result.Id);
        saved.DataSource.Should().Be(expected);
        result.DataSource.Should().Be(expected);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_前端传非0序号_仍按工段步骤号对齐()
    {
        // 语义A：序号=工段步骤号，新增记录一旦定位生产模式即强制对齐，忽略前端传入的 SequenceNumber
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);  // 冷轧拔=1
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 99,  // 前端错误值，应被生产模式步骤号覆盖
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });

        result.SequenceNumber.Should().Be(1);
        var saved = await ctx.ProductionRecords.FirstAsync(r => r.Id == result.Id);
        saved.SequenceNumber.Should().Be(1);
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_生产模式工段步骤号变更后_重对齐序号()
    {
        // 语义A：更新时序号 = 工段步骤号（生产模式编辑后纠正漂移）
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);  // 冷轧拔=1
        var svc = CreateService(ctx);

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        created.SequenceNumber.Should().Be(1);

        // 生产模式被编辑：冷轧拔从 1 改为 2（前面插入工段）
        pg.ColdRolling = 2;
        await ctx.SaveChangesAsync();

        var updated = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            Quantity = 20
        });

        updated.SequenceNumber.Should().Be(2);
        var saved = await ctx.ProductionRecords.FirstAsync(r => r.Id == created.Id);
        saved.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "NONEXISTENT",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    /// <summary>
    /// 2026-11-06：单条创建（扫码报工主入口）补齐批量路径的「工段必须存在于生产模式」校验。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_工段不存在于生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,  // 生产模式未挂「酸洗」工段
            ExecDate = DateTime.Today,
            Quantity = 5,
            Weight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不存在于生产模式*");
    }

    /// <summary>
    /// 2026-11-06：单条创建补齐批量路径的「前置工段」校验
    /// （冷轧类生产模式必须先记录「冷轧」工段，才能记录其它工段）。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_前置工段未记录_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        // 前置工段规则由本用例专门覆盖 → 显式传入带前置映射的 mock
        var svc = CreateService(ctx, processDefSvc: CreateProcessDefinitionServiceMock());

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            ExecDate = DateTime.Today,
            Quantity = 5
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*必须首先记录「冷轧」工段*");
    }

    // ========== 生产模式顺序（跳模式）门 ==========

    /// <summary>
    /// 2026-12-14 用户拍板：模式级门 —— 记录后序生产模式前，前序模式须有
    /// 「生产记录 / 检验记录（含过程检）/ 委外区间覆盖」任一已执行证据。
    /// 夹具：模式1（序号1，规格 219*8）、模式2（序号2，规格 273*10）。
    /// </summary>
    private static CreateProductionRecordRequest BuildMode2RecordRequest() => new()
    { Operator = "张三",
        ProductionBatchNo = "BATCH001",
        ProcessName = "60冷轧",
        ManufacturingSpec = "273*10",
        SectionName = SectionKeys.ColdRolling,
        ExecDate = DateTime.Today,
        Quantity = 10,
        Weight = 1000m
    };

    private static void AddMode1ProductionRecord(AppDbContext ctx, ProductionBatch batch, ProcessGroup mode1)
    {
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = mode1.Id,
            ProcessName = mode1.ProcessName,
            ManufacturingSpec = mode1.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
    }

    private static void AddMode1InspectionRecord(AppDbContext ctx, ProductionBatch batch, ProcessGroup mode1)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = mode1.Id,
            ProcessName = mode1.ProcessName,
            ManufacturingSpec = mode1.ManufacturingSpec,
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0
        });
    }

    [Fact]
    public async Task CreateProductionRecordAsync_跳过前序生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        var svc = CreateService(ctx);

        var act = () => svc.CreateProductionRecordAsync(BuildMode2RecordRequest());

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*生产模式第1道*尚未执行*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_前序模式有生产记录_允许提交()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var mode1 = await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        AddMode1ProductionRecord(ctx, batch, mode1);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(BuildMode2RecordRequest());

        result.ProcessGroupId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_前序模式有检验记录_允许提交()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var mode1 = await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        AddMode1InspectionRecord(ctx, batch, mode1);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(BuildMode2RecordRequest());

        result.ProcessGroupId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_前序模式有委外记录_允许提交()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var mode1 = await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = mode1.Id,
            ProcessName = mode1.ProcessName,
            ManufacturingSpec = mode1.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外单位X",
            SendOutDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(BuildMode2RecordRequest());

        result.ProcessGroupId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_该工段已登记外协委外_抛出BusinessException并给出原因()
    {
        // 外协（非厂内虚拟发外）与生产记录同一「批次+生产模式+工段」互斥
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Straighten = 2;
        await ctx.SaveChangesAsync();
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        {
            Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            ExecDate = DateTime.Today,
            Weight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*已登记外协委外*")
            .WithMessage("*委外厂A*")
            .WithMessage("*请先删除该委外记录*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_同次提交含前序模式_允许提交()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        var svc = CreateService(ctx);

        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new()
            { Operator = "张三",
                ProductionBatchNo = "BATCH001",
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.ColdRolling,
                ExecDate = DateTime.Today,
                Quantity = 10,
                Weight = 1000m
            },
            BuildMode2RecordRequest()
        });

        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_跳过前序生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10", sequenceNumber: 2);
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            BuildMode2RecordRequest()
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*第1行*尚未执行*");
    }

    /// <summary>
    /// 2026-11-06：单条创建补齐批量路径的「同批次+同生产模式+同工段只允许一条」校验
    /// （去油属简单工段，不走变形三工段的宽松口径）。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_同生产模式同工段重复_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            ExecDate = DateTime.Today,
            Quantity = 5
        });

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            ExecDate = DateTime.Today.AddDays(1),
            Quantity = 5
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*已存在记录*");
    }

    /// <summary>
    /// 2026-11-06：明确指定生产模式 Id 时，生产模式名称与制造规格以生产模式配置为准，
    /// 不采信请求里的前端值（原直接采信，写错会连带把产类算错）。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_传生产模式Id_名称与规格以生产模式配置为准()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = pg.Id,
            ProcessName = "前端写错的生产模式",
            ManufacturingSpec = "999*9",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });

        result.ProcessName.Should().Be("60冷轧");
        result.ManufacturingSpec.Should().Be("219*8");
        var saved = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == result.Id);
        saved.ProcessName.Should().Be("60冷轧");
        saved.ManufacturingSpec.Should().Be("219*8");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10
        });

        var result = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            Quantity = 15,
            Weight = 1500m
        });

        result.Quantity.Should().Be(15);
        result.Weight.Should().Be(1500m);
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateProductionRecordAsync(999, new UpdateProductionRecordRequest { ExecDate = DateTime.Today });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_定尺切割长度不在集合_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        // 工单定尺集合 = 4000/8000，提交 6000 → 不符合工单（硬阻断）
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*成品切割长度(6000mm)不符合工单(WO-001)的定尺长度*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_定尺切割长度在集合_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        result.Should().NotBeNull();
        result.CutLines.Should().ContainSingle();
        result.CutLines[0].FinishedCutLength.Should().Be(4000m);
        // 定尺父记录支数 = 切后支数合计
        result.Quantity.Should().Be(10);

        // 子表查询冗余字段：写入时快照父记录的生产模式ID/名称 + 制造规格
        result.CutLines[0].ProcessGroupId.Should().Be(pg.Id);
        result.CutLines[0].ProcessName.Should().Be("60冷轧");
        result.CutLines[0].ManufacturingSpec.Should().Be("219*8");

        var persisted = await ctx.ProductionRecordCutLines.SingleAsync();
        persisted.ProcessGroupId.Should().Be(pg.Id);
        persisted.ProcessName.Should().Be("60冷轧");
        persisted.ManufacturingSpec.Should().Be("219*8");
    }

    /// <summary>
    /// 2026-12-07：定尺长度校验只认「工单」—— 工单无定尺长度明细时硬阻断。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_工单无定尺明细_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock()); // 工单无定尺明细

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*工单(WO-001)无定尺长度明细*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_非工单批次无订单_不阻断()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.WorkOrderNo = WorkOrderNoSentinel.NotWorkOrder;
        batch.SalesOrderNo = ""; // 非工单批次既无工单也无订单 → 无可比对源
        await ctx.SaveChangesAsync();
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            }
        });

        result.CutLines.Should().ContainSingle();
        result.CutLines[0].FinishedCutLength.Should().Be(6000m);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_工单无定尺明细_整批拒绝()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        await ctx.SaveChangesAsync();
        await SeedProcessGroupAsync(ctx, batch.Id);
        var activeEmployees = new ActiveEmployeeSet();
        activeEmployees.Names.Add("张三");
        var operatorValidator = new Mock<IOperatorNameValidator>();
        operatorValidator.Setup(s => s.LoadActiveAsync()).ReturnsAsync(activeEmployees);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(), operatorValidator: operatorValidator.Object);

        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new()
            {
                ProductionBatchNo = "BATCH001",
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.CutToLength,
                ExecDate = DateTime.Today,
                Operator = "张三",
                Weight = 100m,
                CutLines = new List<SaveProductionRecordCutLineRequest>
                {
                    new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
                }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*工单(WO-001)无定尺长度明细*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_定尺切割长度不在集合_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        // 工单定尺集合 = 4000/8000，提交 6000 → 不符合工单
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var act = () => svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*成品切割长度(6000mm)不符合工单(WO-001)的定尺长度*");
    }

    [Fact]
    public async Task UpdateCutLinesAsync_定尺切割长度不在集合_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var act = () => svc.UpdateCutLinesAsync(created.Id, new List<SaveProductionRecordCutLineRequest>
        {
            new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*成品切割长度(6000mm)不符合工单(WO-001)的定尺长度*");
    }

    /// <summary>
    /// 2026-12-14：定尺明细变更后，除「支数合计回写」外，重量也须按「整数倍切分」重算
    /// （切前锚点取支数锚点解析器，与新建页 / 扫码报工同口径）。
    /// </summary>
    [Fact]
    public async Task UpdateCutLinesAsync_明细变更_支数合计回写且重量按切前锚点重算()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 投料锚点：10 支 / 1000kg（单支 100kg）；本批无称重/断切锚点 → 定尺行切前锚点回落到投料
        batch.InputQuantity = 10;
        batch.InputWeight = 1000m;
        await ctx.SaveChangesAsync();
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var result = await svc.UpdateCutLinesAsync(created.Id, new List<SaveProductionRecordCutLineRequest>
        {
            new() { FinishedCutLength = 4000m, PostCutQuantity = 10 },
            new() { FinishedCutLength = 8000m, PostCutQuantity = 15 }
        });

        // 支数 = 各长度行切后支数合计 25
        result.Quantity.Should().Be(25);
        // 整数倍切分：N = round(25 ÷ 10) = 3，切后重量 = 25 × (1000 ÷ 10 ÷ 3) ≈ 833.3
        result.Weight.Should().Be(833.3m);

        var persisted = await ctx.ProductionRecords.SingleAsync(r => r.Id == created.Id);
        persisted.Quantity.Should().Be(25);
        persisted.Weight.Should().Be(833.3m);
    }

    /// <summary>
    /// 2026-11-13：预成切不参与定尺长度归属校验（预成切只是断切分段，不是正式成品长度），
    /// 即使长度恰好落在工单定尺集合内也放行。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_预成切长度属于定尺集合_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
        result.CutLines[0].FinishedCutLength.Should().Be(4000m);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_工单无定尺明细_定尺工段硬阻断()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        await ctx.SaveChangesAsync();
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*工单(WO-001)无定尺长度明细*");
    }

    [Fact]
    public async Task GetWorkOrderFixedLengthsAsync_返回升序长度集合()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(8000m, 4000m, 6000m));

        var result = await svc.GetWorkOrderFixedLengthsAsync("WO-001");

        result.Should().Equal(4000m, 6000m, 8000m);
    }

    [Fact]
    public async Task GetWorkOrderFixedLengthsAsync_空工单号_返回空集()
    {
        var ctx = CreateDbContext();
        var mock = new Mock<IFixedLengthWorkOrderService>(MockBehavior.Strict);
        var svc = CreateService(ctx, mock.Object);

        var result = await svc.GetWorkOrderFixedLengthsAsync("");

        result.Should().BeEmpty();
        mock.Verify(s => s.GetLengthsByWorkOrderNoAsync(It.IsAny<string>()), Times.Never);
    }

    // ========== 预成切 ==========

    /// <summary>
    /// 2026-11-13：预成切不做定尺长度归属校验 —— 长度恰为正式定尺长度也放行。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_预成切长度属于定尺集合_也放行()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
        result.CutLines[0].FinishedCutLength.Should().Be(4000m);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_预成切长度不在定尺集合_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.Should().NotBeNull();
        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
        result.CutLines[0].FinishedCutLength.Should().Be(6000m);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_预成切非定尺工单_跳过校验()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock()); // 空集合 = 非定尺，跳过校验

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.Should().NotBeNull();
        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_改为预成切且长度属于定尺集合_也放行()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var result = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_改为预成切且长度不在定尺集合_成功()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var result = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        result.CutLines.Should().ContainSingle();
        result.CutLines[0].IsPreCut.Should().BeTrue();
        result.CutLines[0].FinishedCutLength.Should().Be(6000m);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_预成切非断切工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling, // 非断切工段
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*仅「定尺」工段可填写定尺切割明细*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_定尺明细长度为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 0m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*成品切割长度必须大于 0*");
    }

    /// <summary>
    /// 2026-11-06：父记录支数 = 明细各行切后支数合计，切后支数留空会被 <c>?? 0</c> 静默清零
    /// → 有明细行时每行必填且 &gt; 0。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task CreateProductionRecordAsync_定尺明细切后支数缺失_抛出BusinessException(int? postCutQuantity)
    {
        var ctx = CreateDbContext();
        await SeedCutMatchBatchAsync(ctx);
        var svc = CreateService(ctx, CreateCutMatchSvcMock(woLengths: new[] { 4000m, 8000m }));

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            Quantity = 100,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = postCutQuantity }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*切后支数必须大于 0*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_定尺明细切后支数缺失_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        // 创建定尺记录（带一条合法明细，满足创建路径「定尺父记录支数由明细汇总」的必填口径）
        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var act = () => svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = null }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*切后支数必须大于 0*");
    }

    [Fact]
    public async Task UpdateCutLinesAsync_切后支数缺失_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var act = () => svc.UpdateCutLinesAsync(created.Id, new List<SaveProductionRecordCutLineRequest>
        {
            new() { FinishedCutLength = 4000m, PostCutQuantity = null }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*切后支数必须大于 0*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_定尺明细长度为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        // 创建定尺记录（带一条合法明细，满足创建路径的必填口径）
        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var act = () => svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 0m, PostCutQuantity = 10, IsPreCut = true }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*成品切割长度必须大于 0*");
    }

    // ========== 定尺明细读写 ==========

    [Fact]
    public async Task CreateProductionRecordAsync_多长度明细_父记录支数取切后支数合计()
    {
        var ctx = CreateDbContext();
        await SeedCutMatchBatchAsync(ctx);
        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            Quantity = 999, // 定尺父记录支数不接受手工值
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 12 },
                new() { FinishedCutLength = 8000m, PostCutQuantity = 8 }
            }
        });

        result.CutLines.Should().HaveCount(2);
        result.Quantity.Should().Be(20);
        // 生产批号快照落库（工单号/订单号不落库，查询时实时 join 批次）
        var saved = await ctx.ProductionRecordCutLines.AsNoTracking()
            .Where(c => c.ProductionRecordId == result.Id).ToListAsync();
        saved.Should().HaveCount(2);
        saved.Should().OnlyContain(c => c.ProductionBatchNo == "BATCH-MATCH");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_明细整组替换_父记录支数重算()
    {
        var ctx = CreateDbContext();
        await SeedCutMatchBatchAsync(ctx);
        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var result = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 5 },
                new() { FinishedCutLength = 8000m, PostCutQuantity = 7 }
            }
        });

        result.CutLines.Should().HaveCount(2);
        result.Quantity.Should().Be(12);
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_明细传null_不动明细()
    {
        var ctx = CreateDbContext();
        await SeedCutMatchBatchAsync(ctx);
        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        var result = await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            CutLines = null
        });

        result.CutLines.Should().ContainSingle();
        result.Quantity.Should().Be(10);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_非成品切割_产类非成品()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutMatchBatchAsync(ctx);
        // 制造规格 273*10 须有对应生产模式行（2026-11-03 起解析不到生产模式会抛错，不再静默兜底 0）
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10");
        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "273*10", // ≠ 批次 Specification → 非成品
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 4000m, PostCutQuantity = 10 }
            }
        });

        result.ProductStatus.Should().NotBe(ProductStatuses.Finished);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_断切聚合重量超限_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutMatchBatchAsync(ctx);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        pg.CutToLength = 5;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        // 定尺父记录承载多长度明细（一个父记录），其加工重量 1200 > 现有效 1000 → 抛错
        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Quantity = 10 },
            new()
            { Operator = "张三",
                ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.CutToLength, ExecDate = DateTime.Today, Weight = 1200m,
                CutLines = new List<SaveProductionRecordCutLineRequest>
                {
                    new() { FinishedCutLength = 4000m, PostCutQuantity = 10 },
                    new() { FinishedCutLength = 8000m, PostCutQuantity = 10 }
                }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺总加工重量(1200)*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_断切聚合含DB已有重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutMatchBatchAsync(ctx);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        pg.CutToLength = 5;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        // DB 已有断切 700（单条路径仅单条 ≤ 校验，700 ≤ 1000 通过）
        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-MATCH",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            CutLines = new List<SaveProductionRecordCutLineRequest> { new() { FinishedCutLength = 4000m, PostCutQuantity = 10 } },
            Weight = 700m
        });

        // 本次再提交断切 400 → 700+400=1100 > 1000 → 抛错
        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Quantity = 10 },
            new() { Operator = "张三", ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.CutToLength, ExecDate = DateTime.Today, CutLines = new List<SaveProductionRecordCutLineRequest> { new() { FinishedCutLength = 8000m, PostCutQuantity = 10 } }, Weight = 400m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺总加工重量(1100)*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_断切聚合重量未超限_创建成功()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutMatchBatchAsync(ctx);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        pg.CutToLength = 5;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, CreateCutMatchSvcMock(
            woLengths: new[] { 4000m, 8000m }));

        // 定尺父记录加工重量 800 ≤ 1000 → 通过（多长度明细同一父记录承载）
        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Quantity = 10 },
            new()
            { Operator = "张三",
                ProductionBatchNo = "BATCH-MATCH", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.CutToLength, ExecDate = DateTime.Today, Weight = 800m,
                CutLines = new List<SaveProductionRecordCutLineRequest>
                {
                    new() { FinishedCutLength = 4000m, PostCutQuantity = 10 },
                    new() { FinishedCutLength = 8000m, PostCutQuantity = 10 }
                }
            }
        });

        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task DeleteProductionRecordAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today
        });

        await svc.DeleteProductionRecordAsync(created.Id);

        var deleted = await ctx.ProductionRecords.FindAsync(created.Id);
        deleted.Should().BeNull();
    }

    [Fact]
    public async Task DeleteProductionRecordAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteProductionRecordAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== 跨批次查询 ==========

    [Fact]
    public async Task GetAllProductionRecordsAsync_无数据_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
    }

    // ========== 委外回收 ==========

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetAllProductionRecordsAsync_关键词搜索制造规格_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-REC-SPEC");
        await SeedProcessGroupAsync(ctx, batch.Id);
        // 制造规格 273*10 须有对应生产模式行（2026-11-03 起解析不到生产模式会抛错，不再静默兜底 0）
        await SeedProcessGroupAsync(ctx, batch.Id, mfgSpec: "273*10");
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-REC-SPEC",
            ProcessName = "60冷轧",
            ManufacturingSpec = "273*10",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "273*10" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ManufacturingSpec.Should().Be("273*10");
    }

    [Fact]
    public async Task GetAllProductionRecordsAsync_关键词搜索备注_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-REC-REM");
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH-REC-REM",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            Remark = "生产记录备注测试"
        });

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "生产记录备注" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Remark.Should().Be("生产记录备注测试");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetAllProductionRecordsAsync_Filters_ProcessNameContains_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedProcessGroupAsync(ctx, batch.Id);
        // 生产模式「冷拔」须有对应行（2026-11-03 起解析不到生产模式会抛错，不再静默兜底 0）
        await SeedProcessGroupAsync(ctx, batch.Id, processName: "冷拔");
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10
        });
        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 20
        });

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProcessName", Operator = "contains", Value = "冷轧" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProcessName.Should().Be("60冷轧");
    }

    [Fact]
    public async Task GetAllProductionRecordsAsync_Filters_SectionNameIn_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10
        });

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "in", Values = new List<string> { SectionKeys.ColdRolling } }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllProductionRecordsAsync_Filters_NoMatch_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10
        });

        var result = await svc.GetAllProductionRecordsAsync(new QueryParams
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
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10
        });

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProductionBatchNo");
        contexts["ProductionBatchNo"].Should().Contain("BATCH001");
        contexts.Should().ContainKey("ProcessName");
        contexts["ProcessName"].Should().Contain("60冷轧");
        contexts["SectionName"].Should().Contain(SectionKeys.ColdRolling);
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
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        // 创建一条只有必要字段的记录，可选字段为 null（操作人自 2026-12-14 起必填）
        await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            EquipmentName = null,
            Operator = "张三",
            Shift = null
        });

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().HaveCount(1);
        contexts["Shift"].Should().BeEmpty();
    }

    // ========== 成切跟踪四字段 ==========

    /// <summary>
    /// 构造：批次 + 成品生产模式（ManufacturingSpec==批次Specification 且含断切工段）+ 可选断切生产记录
    /// </summary>
    private async Task<ProductionBatch> SeedCutBatchAsync(AppDbContext ctx, int? cutQty = 100,
        int? processQty = null, bool withCutRecord = true, bool addAdditionalInspection = false,
        string batchNo = "BATCH-CUT", string lengthStatus = "Fixed")
    {
        var batch = await SeedBatchAsync(ctx, batchNo);
        batch.ProductionRatio = 1;
        batch.CurrentValidQty = 100;
        batch.LengthStatus = lengthStatus;
        await ctx.SaveChangesAsync();

        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8", // == batch.Specification
            CutToLength = 5,
            Inspection = 6 // 表检（检验项紧随全部生产工段之后；到料取消后靠它判定「到达成检门」）
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        if (addAdditionalInspection)
        {
            // 附加成检：末位生产模式（Spec 相同但无断切工段），不得误导成切需求判定
            ctx.ProcessGroups.Add(new ProcessGroup
            {
                ProductionBatchId = batch.Id,
                SequenceNumber = 2,
                ProcessName = ProcessKeys.AdditionalFinalInspection, // DB 存英文 Key
                ManufacturingSpec = "219*8",
                Inspection = 8
            });
            await ctx.SaveChangesAsync();
        }

        if (withCutRecord)
        {
            var rec = new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pg.Id,
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.CutToLength,
                SequenceNumber = 5,
                ExecDate = DateTime.Today,
                ProductStatus = ProductStatuses.Finished,
                Quantity = processQty
            };
            rec.CutLines.Add(new ProductionRecordCutLine
            {
                FinishedCutLength = 4000m,
                PostCutQuantity = cutQty,
                SortOrder = 1,
                ProcessGroupId = pg.Id,
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8"
            });
            ctx.ProductionRecords.Add(rec);
            await ctx.SaveChangesAsync();
        }

        return batch;
    }

    [Fact]
    public async Task RefreshCutTracking_成切需求是_有断切记录_偏差0_正常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, cutQty: 100);
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(100);
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal); // |100-100|/100 = 0% ≤ 5% → 正常
    }

    // ========== 余料未切量（2026-11-12，纯展示文本，不参与任何判定） ==========

    [Fact]
    public async Task RefreshCutTracking_余料未切量_去重拼接_空白忽略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false);
        var pgId = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id).Select(p => p.Id).FirstAsync();

        void AddCutRecord(string? remark, int seq, int postCut)
        {
            var rec = new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pgId,
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.CutToLength,
                SequenceNumber = seq,
                ExecDate = DateTime.Today,
                ProductStatus = ProductStatuses.Finished,
                Quantity = postCut,
                UncutRemainderRemark = remark
            };
            rec.CutLines.Add(new ProductionRecordCutLine
            {
                FinishedCutLength = 6000m,
                PostCutQuantity = postCut,
                SortOrder = 1,
                ProcessGroupId = pgId,
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8"
            });
            ctx.ProductionRecords.Add(rec);
        }

        AddCutRecord("约 120kg 未切", 5, 50);
        AddCutRecord("  约 120kg 未切 ", 6, 30); // 仅首尾空格不同 → 去重
        AddCutRecord("约 80kg 未切", 7, 20);
        AddCutRecord("   ", 8, 0);              // 空白 → 忽略
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.UncutRemainderRemark.Should().Be("约 120kg 未切；约 80kg 未切");
        // 纯标识：既有判定口径完全不变（合计 100 == 有效支数 100 → 正常）
        refreshed.CutQuantity.Should().Be(100);
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal);
    }

    [Fact]
    public async Task RefreshCutTracking_定尺记录均未填余料未切量_批次为null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, cutQty: 100);
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.UncutRemainderRemark.Should().BeNull();
    }

    // ========== 成品包装 → 「包装入库」工位（2026-11-15） ==========

    private static FinishedPackagingRecord NewPackagingRecord(
        string packagingNo, string productionBatchNo, DateTime packagingDate,
        string? additionalBatchNos = null)
        => new()
        {
            PackagingNo = packagingNo,
            ProductionBatchNo = productionBatchNo,
            AdditionalBatchNos = additionalBatchNos,
            PackagingDate = packagingDate,
            Weight = 1000m
        };

    /// <summary>批次 + 一条含「包装入库」工段的生产模式（包装为末站，无普通入库）。</summary>
    private async Task<ProductionBatch> SeedPackingBatchAsync(AppDbContext ctx, string batchNo)
    {
        var batch = await SeedBatchAsync(ctx, batchNo);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "包装入库",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Packing = 2
        });
        await ctx.SaveChangesAsync();
        return batch;
    }

    /// <summary>
    /// 种一条成品入库记录（实物确已入库）—— 用于验证「路线已无普通入库工段时，
    /// 实物入库记录不得再把批次拉回『普通入库/已完成』」。
    /// </summary>
    private static async Task SeedInventoryBatchAsync(
        AppDbContext ctx, string productionBatchNo,
        string inventoryBatchNo = "CK-TEST-001")
    {
        var wh = new Warehouse { Code = "FG", Name = "成品库" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = inventoryBatchNo,
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = "Production",
            SourceName = "生产入库",
            InboundDate = DateTime.Today,
            InitialQuantity = 100,
            InitialWeight = 5000m,
            RemainingQuantity = 100,
            RemainingWeight = 5000m,
            ProductionBatchNo = productionBatchNo
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_主批包装记录_包装入库计为当前工位且批次完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedPackingBatchAsync(ctx, "BATCH-PACK");

        var earliest = DateTime.Today.AddDays(-5);
        var latest = DateTime.Today.AddDays(-1);
        ctx.FinishedPackagingRecords.AddRange(
            NewPackagingRecord("P-PACK-1", "BATCH-PACK", earliest),
            NewPackagingRecord("P-PACK-2", "BATCH-PACK", latest));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionName.Should().Be(SectionKeys.Packing);
        refreshed.CurrentGroupName.Should().Be("包装入库");
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        // 批次 CurrentExecDate 取包装的「最晚」日期（工位显示日期由 GetTrackingVisualAsync 取最早）
        refreshed.CurrentExecDate.Should().Be(latest);
        refreshed.NextSectionName.Should().BeNull();
        // 无「普通入库」工位：走到末站并完工 → 批次直接完成
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    [Fact]
    public async Task GetTrackingVisualAsync_包装工位_显示最早包装日期且已完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedPackingBatchAsync(ctx, "BATCH-PACK");

        var earliest = DateTime.Today.AddDays(-5);
        var latest = DateTime.Today.AddDays(-1);
        ctx.FinishedPackagingRecords.AddRange(
            NewPackagingRecord("P-PACK-1", "BATCH-PACK", earliest),
            NewPackagingRecord("P-PACK-2", "BATCH-PACK", latest));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var packing = visual.ProcessGroups
            .SelectMany(g => g.Sections)
            .Single(s => s.SectionName == SectionDefs.Packing);
        packing.Status.Should().Be(SectionStatus.Completed);
        // 工位显示该批次的最早包装日期
        packing.ExecDate.Should().Be(earliest);
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_附加批次命中包装记录_附加批次一并计入()
    {
        var ctx = CreateDbContext();
        var batchMain = await SeedPackingBatchAsync(ctx, "BATCH-MAIN");
        var batchAdd = await SeedPackingBatchAsync(ctx, "BATCH-ADD");
        // 与 BATCH-ADD 前缀相同但不在附加批次列表中 → 不得误命中
        var batchPrefix = await SeedPackingBatchAsync(ctx, "BATCH-AD");

        var packagingDate = DateTime.Today.AddDays(-3);
        ctx.FinishedPackagingRecords.Add(NewPackagingRecord(
            "P-MAIN-1", "BATCH-MAIN", packagingDate, "BATCH-ADD"));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batchMain.Id);
        await svc.RefreshBatchTrackingFieldsAsync(batchAdd.Id);
        await svc.RefreshBatchTrackingFieldsAsync(batchPrefix.Id);

        var refreshedMain = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batchMain.Id);
        refreshedMain.CurrentSectionName.Should().Be(SectionKeys.Packing);
        refreshedMain.CurrentExecDate.Should().Be(packagingDate);

        var refreshedAdd = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batchAdd.Id);
        refreshedAdd.CurrentSectionName.Should().Be(SectionKeys.Packing);
        refreshedAdd.CurrentExecDate.Should().Be(packagingDate);

        // 前缀相同但未出现在附加批次列表 → 忽略（避免 2601-52 误命中 2601-523）
        var refreshedPrefix = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batchPrefix.Id);
        refreshedPrefix.CurrentSectionName.Should().BeNull();
        refreshedPrefix.CurrentExecDate.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_批次无包装入库工段_忽略包装记录()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOPACK");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        ctx.FinishedPackagingRecords.Add(NewPackagingRecord(
            "P-NOPACK-1", "BATCH-NOPACK", DateTime.Today.AddDays(-1)));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 批次生产模式无「包装」工段 → 包装记录不参与进度
        refreshed.CurrentSectionName.Should().BeNull();
        refreshed.CurrentExecDate.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_路线已无普通入库工段_实物入库记录不再拉回普通入库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedPackingBatchAsync(ctx, "BATCH-PACK-WH");
        await SeedInventoryBatchAsync(ctx, "BATCH-PACK-WH", "CK-PACK-WH-1");
        var packagingDate = DateTime.Today.AddDays(-2);
        ctx.FinishedPackagingRecords.Add(
            NewPackagingRecord("P-PACK-WH-1", "BATCH-PACK-WH", packagingDate));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 有实物入库，但路线（生产模式）已无「普通入库」工段 → 应按「包装入库」归因
        refreshed.CurrentSectionName.Should().Be(SectionKeys.Packing);
        refreshed.CurrentExecDate.Should().Be(packagingDate);
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_路线仍有普通入库工段_实物入库仍判定普通入库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-LEGACY-WH");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "成检",
            ManufacturingSpec = "219*8",
            Warehouse = 1
        });
        await ctx.SaveChangesAsync();
        await SeedInventoryBatchAsync(ctx, "BATCH-LEGACY-WH", "CK-LEGACY-WH-1");

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 路线仍含普通入库工段 → 保持原有口径（入库覆盖）
        refreshed.CurrentSectionName.Should().Be(SectionKeys.Warehouse);
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    [Fact]
    public async Task RefreshBatchTrackingFieldsAsync_对外加工批次_普通入库记录不置完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-ENTRUSTED-WH");
        // 有加工单号 = 对外加工批次：其成品走 EntrustedInventoryBatch，普通入库台账不应置完成
        batch.ProcessingOrderNo = "JG26112801-01";
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "成检",
            ManufacturingSpec = "219*8",
            Warehouse = 1
        });
        await ctx.SaveChangesAsync();
        await SeedInventoryBatchAsync(ctx, "BATCH-ENTRUSTED-WH", "CK-ENTRUSTED-WH-1");

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().NotBe(BatchStatus.Completed);
        refreshed.CurrentSectionName.Should().NotBe(SectionKeys.Warehouse);
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_路线已无普通入库工段_实物入库记录不再拉回普通入库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedPackingBatchAsync(ctx, "BATCH-PACK-BATCH");
        await SeedInventoryBatchAsync(ctx, "BATCH-PACK-BATCH", "CK-PACK-BATCH-1");
        var packagingDate = DateTime.Today.AddDays(-4);
        ctx.FinishedPackagingRecords.Add(
            NewPackagingRecord("P-PACK-BATCH-1", "BATCH-PACK-BATCH", packagingDate));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.BatchUpdateBatchTrackingAsync(new List<int> { batch.Id });

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionName.Should().Be(SectionKeys.Packing);
        refreshed.CurrentExecDate.Should().Be(packagingDate);
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    [Fact]
    public async Task CreateProductionRecordAsync_定尺工段_余料未切量入库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            Quantity = 10,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            },
            UncutRemainderRemark = "约 120kg 未切"
        });

        result.UncutRemainderRemark.Should().Be("约 120kg 未切");
        var saved = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == result.Id);
        saved.UncutRemainderRemark.Should().Be("约 120kg 未切");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_非定尺工段_余料未切量不入库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            UncutRemainderRemark = "约 120kg 未切" // 非定尺工段传值 → 静默丢弃
        });

        result.UncutRemainderRemark.Should().BeNull();
        var saved = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == result.Id);
        saved.UncutRemainderRemark.Should().BeNull();
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_余料未切量_null不改_空串清空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        var created = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            ExecDate = DateTime.Today,
            Quantity = 10,
            CutLines = new List<SaveProductionRecordCutLineRequest>
            {
                new() { FinishedCutLength = 6000m, PostCutQuantity = 10 }
            },
            UncutRemainderRemark = "约 120kg 未切"
        });

        // null = 本次不修改
        await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today
        });
        var afterNull = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == created.Id);
        afterNull.UncutRemainderRemark.Should().Be("约 120kg 未切");

        // 空串 = 清空
        await svc.UpdateProductionRecordAsync(created.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            UncutRemainderRemark = ""
        });
        var afterEmpty = await ctx.ProductionRecords.AsNoTracking().FirstAsync(r => r.Id == created.Id);
        afterEmpty.UncutRemainderRemark.Should().Be("");
    }

    [Fact]
    public async Task RefreshCutTracking_预成切记录不计入成切支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, cutQty: 100); // 正式断切记录 PostCutQuantity=100

        // 再添加一条预成切断切记录（成品，子表 PostCutQuantity=50，IsPreCut=true）
        var pgId = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id).Select(p => p.Id).FirstAsync();
        var preCutMix = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pgId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 6,
            ExecDate = DateTime.Today,
            ProductStatus = "成品",
            Quantity = 10
        };
        preCutMix.CutLines.Add(new ProductionRecordCutLine
        {
            FinishedCutLength = 4000m,
            PostCutQuantity = 50,
            IsPreCut = true,
            SortOrder = 1,
            ProcessGroupId = pgId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8"
        });
        ctx.ProductionRecords.Add(preCutMix);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue(); // 有正式断切记录 → 已执行成切
        refreshed.CutQuantity.Should().Be(100);   // 只计正式断切 100，预成切 50 不计入
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal);
    }

    [Fact]
    public async Task RefreshCutTracking_仅有预成切记录_不算已成切()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false); // 无正式断切记录
        var pgId = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id).Select(p => p.Id).FirstAsync();
        var preCut = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pgId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 5,
            ExecDate = DateTime.Today,
            ProductStatus = "成品",
            Quantity = 10
        };
        preCut.CutLines.Add(new ProductionRecordCutLine
        {
            FinishedCutLength = 4000m,
            PostCutQuantity = 50,
            IsPreCut = true,
            SortOrder = 1,
            ProcessGroupId = pgId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8"
        });
        ctx.ProductionRecords.Add(preCut);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse(); // 仅有预成切，不算已成切
        refreshed.CutQuantity.Should().BeNull();   // 预成切不计入成切支数
        // 2026-11-01：状态按「生产模式」判定 —— 批次无「成检」生产模式，其内嵌的表检属过程检验 → 不进成检
        refreshed.Status.Should().Be(BatchStatus.InProgress);
        // 未到成检/完成 → 成切疑问略
        refreshed.CutDoubt.Should().BeNull();
    }

    [Fact]
    public async Task RefreshCutTracking_仅有预成切记录到正式成检_判疑问缺少()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-PRECUT-FORMAL",
            addAdditionalInspection: true); // 含「成检」生产模式 → 正式成检
        // 预成切断切记录（成品，IsPreCut=true）
        var pg = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        var preCutFormal = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 5,
            ExecDate = DateTime.Today,
            ProductStatus = "成品",
            Quantity = 10
        };
        preCutFormal.CutLines.Add(new ProductionRecordCutLine
        {
            FinishedCutLength = 4000m,
            PostCutQuantity = 50,
            IsPreCut = true,
            SortOrder = 1,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8"
        });
        ctx.ProductionRecords.Add(preCutFormal);

        // 2026-11-01：状态按「生产模式」判定，需真正推进到成检组首工位 —— 补第 1 组的「表检」记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 6,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse(); // 仅有预成切 → 不算已成切
        refreshed.CutQuantity.Should().BeNull();   // 预成切不计入成切支数
        // 预成切批次但已到正式成检：缺正式成切仍属"缺失" → 疑问-缺少
        refreshed.CutDoubt.Should().Be(CutDoubtType.MissingRecords);
    }

    [Fact]
    public async Task RefreshCutTracking_成切支数偏差超5_存疑_疑问()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, cutQty: 90);
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(90);
        refreshed.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch); // |90-100|/100 = 10% > 5% → 疑问-数量
    }

    [Fact]
    public async Task RefreshCutTracking_成切需求否_四字段全部略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOCUT");
        batch.ProductionRatio = 1;
        batch.CurrentValidQty = 100;
        await ctx.SaveChangesAsync();
        // 生产模式内不含「定尺」工段 → 定尺需求=否
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "OTHER-SPEC",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeFalse();
        refreshed.CutExecution.Should().BeNull();
        refreshed.CutQuantity.Should().BeNull();
        refreshed.CutDoubt.Should().BeNull();
    }

    [Fact]
    public async Task RefreshCutTracking_成切执行否_状态在产_未到成检完成_略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false);
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse();
        refreshed.CutQuantity.Should().BeNull();
        // 需求=是、执行=否，但状态仍在产（未到成检/完成）→ 略
        refreshed.CutDoubt.Should().BeNull();
    }

    [Fact]
    public async Task RefreshCutTracking_执行否已完成_疑问缺少()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-CUT-DONE");
        // 2026-11-15：入库完成判定新增前置「路线含普通入库工段」（包装入库/普通入库二选一）
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "成检",
            ManufacturingSpec = "219*8",
            Warehouse = 7
        });
        await ctx.SaveChangesAsync();
        // 仓库：InventoryBatch.Warehouse 为 required 导航，InMemory 下 Include 需有对应记录
        var warehouse = new Warehouse
        {
            Code = "WH-01",
            Name = "成品库",
            SortOrder = 1,
            IsActive = true
        };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-CUT-DONE",
            ProductionBatchNo = batch.ProductionBatchNo,
            InboundSource = "生产",
            SourceName = "内部",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            InitialQuantity = 100,
            InitialWeight = 5000m,
            RemainingQuantity = 100,
            RemainingWeight = 5000m,
            WarehouseId = warehouse.Id,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.Completed);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse();
        refreshed.CutQuantity.Should().BeNull();
        // 需求=是、执行=否、已完成且非强制完成 → 疑问-缺少
        refreshed.CutDoubt.Should().Be(CutDoubtType.MissingRecords);
    }

    [Fact]
    public async Task RefreshCutTracking_附加批号命中_主批号不同也判完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-MIX");
        var warehouse = new Warehouse
        {
            Code = "FG",
            Name = "成品库",
            SortOrder = 1,
            IsActive = true
        };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();
        // 2026-11-15：入库完成判定新增前置「路线含普通入库工段」（包装入库/普通入库二选一）
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "成检",
            ManufacturingSpec = "219*8",
            Warehouse = 7
        });
        await ctx.SaveChangesAsync();
        // 混包入库：主批号为其它批号，本批次只出现在附加批号明细中
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-MIX-001",
            ProductionBatchNo = "BATCH-MAIN",
            AdditionalBatchEntries = ",BATCH-MIX:100,",
            InboundSource = "生产",
            SourceName = "内部",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            InitialQuantity = 200,
            InitialWeight = 10000m,
            RemainingQuantity = 200,
            RemainingWeight = 10000m,
            WarehouseId = warehouse.Id,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    [Fact]
    public async Task RefreshCutTracking_附加批号前缀相仿_不误判完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-MIX");
        var warehouse = new Warehouse
        {
            Code = "FG",
            Name = "成品库",
            SortOrder = 1,
            IsActive = true
        };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();
        // 附加批号为 BATCH-MIX01，与 BATCH-MIX 前缀相同但并非同一批次
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-MIX-002",
            ProductionBatchNo = "BATCH-MAIN",
            AdditionalBatchEntries = ",BATCH-MIX01:100,",
            InboundSource = "生产",
            SourceName = "内部",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            InitialQuantity = 200,
            InitialWeight = 10000m,
            RemainingQuantity = 200,
            RemainingWeight = 10000m,
            WarehouseId = warehouse.Id,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().NotBe(BatchStatus.Completed);
    }

    [Fact]
    public async Task RefreshCutTracking_附加成检末位_不误导成切需求判定()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, addAdditionalInspection: true);
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 60冷轧 生产模式（Spec=成品规格 含断切）即使不是 SequenceNumber 最大，也应判定成切需求=是
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(100);
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal);
    }

    [Fact]
    public async Task RefreshCutTracking_定尺_按切后支数汇总()
    {
        var ctx = CreateDbContext();
        // 定尺：即使加工支数(90)与切后支数(80)不同，也应汇总切后支数
        var batch = await SeedCutBatchAsync(ctx, cutQty: 80, processQty: 90, lengthStatus: "Fixed");
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(80); // 定尺 → 切后支数 PostCutQuantity
        refreshed.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch); // |80-100|/100 = 20% > 5% → 疑问-数量
    }

    [Fact]
    public async Task RefreshCutTracking_非定尺批次_同样按切后支数汇总()
    {
        var ctx = CreateDbContext();
        // 2026-11-12 口径：一律按定尺记录明细行 PostCutQuantity 汇总（不再区分定尺/非定尺）
        var batch = await SeedCutBatchAsync(ctx, cutQty: 80, processQty: 90, lengthStatus: "NonFixed");
        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(80); // 切后支数 PostCutQuantity
        refreshed.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch); // |80-100|/100 = 20% > 5% → 疑问-数量
    }

    /// <summary>
    /// 两个定尺工段：第一个（预成切）与第二个（成品定尺）都有正式记录时，只取最后一个生产模式。
    /// </summary>
    [Fact]
    public async Task RefreshCutTracking_两个定尺生产模式_只看最后一个()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-CUT-TWO");

        // 第一个定尺生产模式（预成切工段）：正式记录 100 支
        var pg1 = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        AddCutRecord(ctx, batch.Id, pg1.Id, 100, isPreCut: false);
        // 第二个定尺生产模式（真正的成品定尺）：正式记录 95 支
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();
        AddCutRecord(ctx, batch.Id, pg2.Id, 95, isPreCut: false);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeTrue();
        refreshed.CutQuantity.Should().Be(95); // 只取最后一个定尺生产模式
    }

    /// <summary>
    /// 最后一个定尺生产模式内只有预成切明细行：不算已执行定尺（前面生产模式的正式记录不参与）。
    /// </summary>
    [Fact]
    public async Task RefreshCutTracking_最后一个定尺生产模式仅预成切_执行否()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-CUT-LASTPRE");

        var pg1 = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id);
        AddCutRecord(ctx, batch.Id, pg1.Id, 100, isPreCut: false);
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();
        AddCutRecord(ctx, batch.Id, pg2.Id, 50, isPreCut: true);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        (refreshed.Status is BatchStatus.InFinalInspection or BatchStatus.Completed).Should().BeTrue();
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse();
        refreshed.CutQuantity.Should().BeNull();
        refreshed.CutDoubt.Should().Be(CutDoubtType.MissingRecords); // 已到成检/完成仍无正式定尺 → 疑问-缺少
    }

    /// <summary>
    /// 最后定尺工段位于「附加成检」生产模式内，批次刚到成检门（真正成切尚未开工）：
    /// 不能仅凭「状态=成检」提前报疑问-缺少，应略。
    /// </summary>
    [Fact]
    public async Task RefreshCutTracking_最后定尺在附加成检_尚未走到_不提前判缺少()
    {
        var ctx = CreateDbContext();
        var batch = await SeedCutBatchAsync(ctx, withCutRecord: false, batchNo: "BATCH-CUT-GATE");

        // 第 2 个生产模式「附加成检」：定尺工段为首位，尚未开工
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            CutToLength = 1,
            HydrostaticPressure = 2
        });
        await ctx.SaveChangesAsync();

        // 第 1 个生产模式（60冷轧）：仅有预成切明细行 + 其后「表检」已完工 → 下一工位正是附加成检定尺
        var pg1 = await ctx.ProcessGroups.FirstAsync(p => p.ProductionBatchId == batch.Id && p.SequenceNumber == 1);
        AddCutRecord(ctx, batch.Id, pg1.Id, 50, isPreCut: true);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 6,
            ExecDate = DateTime.Today,
            CompletedDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse(); // 附加成检内的真正成切尚未执行
        refreshed.CutQuantity.Should().BeNull();
        refreshed.CutDoubt.Should().BeNull(); // 尚未越过该定尺工位 → 不提前报缺少
    }

    private static void AddCutRecord(AppDbContext ctx, int batchId, int processGroupId, int postCutQty, bool isPreCut)
    {
        var rec = new ProductionRecord
        {
            ProductionBatchId = batchId,
            ProcessGroupId = processGroupId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        };
        rec.CutLines.Add(new ProductionRecordCutLine
        {
            FinishedCutLength = 4000m,
            PostCutQuantity = postCutQty,
            IsPreCut = isPreCut,
            SortOrder = 1,
            ProcessGroupId = processGroupId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8"
        });
        ctx.ProductionRecords.Add(rec);
    }

    // ========== 过程检次成支（定尺判定补入项，2026-11-12） ==========

    /// <summary>
    /// 构造：批次（有效投料 100 支 / 10000kg，单生产模式无损耗 → 投料理论单支重 = 100 ÷ 制成倍率）
    /// + 单生产模式（冷轧 1 → 检验项 inspectionSeq → 定尺 cutSeq）+ 正式定尺记录（切后 cutQty）。
    /// </summary>
    private async Task<(ProductionBatch Batch, ProcessGroup Pg)> SeedProcessInspectionCutBatchAsync(
        AppDbContext ctx, string batchNo, int? inspectionSeq, int cutSeq, int cutQty,
        int productionRatio = 1)
    {
        var batch = await SeedRealtimeBatchAsync(ctx, batchNo, productionRatio);
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Inspection = inspectionSeq,
            CutToLength = cutSeq
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        AddCutRecord(ctx, batch.Id, pg.Id, cutQty, isPreCut: false);
        await ctx.SaveChangesAsync();

        return (batch, pg);
    }

    private static void AddProcessInspectionRecord(
        AppDbContext ctx, int batchId, int processGroupId, string processName,
        int quantity, decimal weight, int defectQty)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batchId,
            ProcessGroupId = processGroupId,
            ProcessName = processName,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = quantity,
            Weight = weight,
            QualifiedQuantity = quantity,
            DefectTotalQuantity = defectQty
        });
    }

    [Fact]
    public async Task RefreshCutTracking_过程检次品补入后数量偏差转正常()
    {
        var ctx = CreateDbContext();
        // 定尺工位 3 之前的「表检」= 2；定尺 90 支 + 过程检次成 10 支 = 100 = 投料理论成品支
        var (batch, pg) = await SeedProcessInspectionCutBatchAsync(
            ctx, "BATCH-CUT-PI-OK", inspectionSeq: 2, cutSeq: 3, cutQty: 90);
        AddProcessInspectionRecord(ctx, batch.Id, pg.Id, "60冷轧", quantity: 10, weight: 1000m, defectQty: 10);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.ProcessInspectionDefectQty.Should().Be(10); // 倍数 1 × 10
        refreshed.CutQuantity.Should().Be(90);
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal); // |90+10−100|/100 = 0%
    }

    [Fact]
    public async Task RefreshCutTracking_定尺之后的过程检不计入()
    {
        var ctx = CreateDbContext();
        // 定尺工位 3，检验项排在 4（定尺之后）→ 不计入
        var (batch, pg) = await SeedProcessInspectionCutBatchAsync(
            ctx, "BATCH-CUT-PI-AFTER", inspectionSeq: 4, cutSeq: 3, cutQty: 90);
        AddProcessInspectionRecord(ctx, batch.Id, pg.Id, "60冷轧", quantity: 10, weight: 1000m, defectQty: 10);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.ProcessInspectionDefectQty.Should().Be(0);
        refreshed.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch); // |90−100|/100 = 10% > 5%
    }

    [Fact]
    public async Task RefreshCutTracking_成检模式的检验记录不计入过程检次品()
    {
        var ctx = CreateDbContext();
        var (batch, pg) = await SeedProcessInspectionCutBatchAsync(
            ctx, "BATCH-CUT-PI-FINAL", inspectionSeq: 2, cutSeq: 3, cutQty: 90);

        // 附加成检生产模式行上的次品记录 —— 属成品检验，不得计入过程检
        var finalPg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        };
        ctx.ProcessGroups.Add(finalPg);
        await ctx.SaveChangesAsync();
        AddProcessInspectionRecord(ctx, batch.Id, finalPg.Id, ProcessKeys.AdditionalFinalInspection,
            quantity: 10, weight: 1000m, defectQty: 10);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.ProcessInspectionDefectQty.Should().Be(0);
        refreshed.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch);
    }

    [Fact]
    public async Task RefreshCutTracking_无定尺工段_过程检次成支为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-CUT-PI-NONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Inspection = 2 // 无定尺工段
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        AddProcessInspectionRecord(ctx, batch.Id, pg.Id, "60冷轧", quantity: 10, weight: 1000m, defectQty: 10);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeFalse();
        refreshed.ProcessInspectionDefectQty.Should().BeNull();
    }

    [Fact]
    public async Task RefreshCutTracking_有定尺工段但无正式定尺记录_过程检次成支仍显示数值()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-CUT-PI-NOREC");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Inspection = 2,
            CutToLength = 3 // 有定尺工段，但不录入定尺记录
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        AddProcessInspectionRecord(ctx, batch.Id, pg.Id, "60冷轧", quantity: 10, weight: 1000m, defectQty: 10);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CutRequirement.Should().BeTrue();
        refreshed.CutExecution.Should().BeFalse();
        refreshed.CutQuantity.Should().BeNull();
        refreshed.ProcessInspectionDefectQty.Should().Be(10); // 只要有定尺工段即显示数值（倍数 1 × 10）
        refreshed.CutDoubt.Should().BeNull(); // 未成品定尺 → 不定「疑问-数量」；尚未越过定尺工位，也不判缺少
    }

    [Fact]
    public async Task RefreshCutTracking_过程检倍数吸附到制成倍率约数()
    {
        var ctx = CreateDbContext();
        // 制成倍率 4 → 理论成品支 400、单支重 25；实测单支重 700÷10 = 70 → 70÷25 = 2.8
        // → 四舍五入 3 → 吸附到约数（1/2/4），1 与 4 距离分别为 2/1，2 与 4 同为 1 → 平局取小 = 2
        var (batch, pg) = await SeedProcessInspectionCutBatchAsync(
            ctx, "BATCH-CUT-PI-SNAP", inspectionSeq: 2, cutSeq: 3, cutQty: 396, productionRatio: 4);
        AddProcessInspectionRecord(ctx, batch.Id, pg.Id, "60冷轧", quantity: 10, weight: 700m, defectQty: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.ProcessInspectionDefectQty.Should().Be(4); // 2 × 2，而非 3 × 2 = 6
        refreshed.CutDoubt.Should().Be(CutDoubtType.Normal); // |396+4−400|/400 = 0%
    }

    // ========== 实时理论成品支/重（定尺记录 / 检验记录 / 轧拉坯称重） ==========

    /// <summary>
    /// 投料理论基准：ProductionRatio=1、有效投料 100 支 / 10000kg（单生产模式无损耗）
    /// → 投料理论成品支 100、投料理论成品重 10000、投料理论单支重 100.0。
    /// </summary>
    private async Task<ProductionBatch> SeedRealtimeBatchAsync(AppDbContext ctx, string batchNo, int productionRatio = 1)
    {
        var batch = await SeedBatchAsync(ctx, batchNo);
        batch.ProductionRatio = productionRatio;
        batch.CurrentValidQty = 100;
        batch.CurrentValidWeight = 10000;
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_定尺记录_含预成切行_累计全部切后支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-CUT");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        var rec = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        };
        rec.CutLines.Add(new ProductionRecordCutLine { FinishedCutLength = 4000m, PostCutQuantity = 40, SortOrder = 1, ProcessGroupId = pg.Id, ProcessName = "60冷轧", ManufacturingSpec = "219*8" });
        rec.CutLines.Add(new ProductionRecordCutLine { FinishedCutLength = 5000m, PostCutQuantity = 60, SortOrder = 2, ProcessGroupId = pg.Id, ProcessName = "60冷轧", ManufacturingSpec = "219*8" });
        rec.CutLines.Add(new ProductionRecordCutLine { FinishedCutLength = 6000m, PostCutQuantity = 20, IsPreCut = true, SortOrder = 3, ProcessGroupId = pg.Id, ProcessName = "60冷轧", ManufacturingSpec = "219*8" });
        ctx.ProductionRecords.Add(rec);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 实时口径含预成切行：40 + 60 + 20 = 120
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(120);
        // 重量按比例：120 ÷ 100 × 10000 = 12000
        refreshed.RealtimeTheoreticalOutputWeight.Should().Be(12000);
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_检验记录_倍数法_且工序序更靠后胜出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-INSP", productionRatio: 2);

        // 生产模式 1：定尺记录（切后 100 支）
        var pg1 = await SeedProcessGroupAsync(ctx, batch.Id);
        AddCutRecord(ctx, batch.Id, pg1.Id, 100, isPreCut: false);

        // 生产模式 2：表检记录 —— 实测单支重 97.6kg（4880 ÷ 50）；
        // 理论单支重 = 9750 ÷ (100 × 2) = 48.8 → 倍数 Round(97.6/48.8)=2（2 整除制成倍率 2，不吸附）
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Inspection = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 50,
            Weight = 4880m,
            QualifiedQuantity = 45
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(90); // 倍数 2 × 合格 45
        // 两个生产模式 → 理论成品重按 1 道 2.5% 损耗递减：10000 → 9750
        refreshed.RealtimeTheoreticalOutputWeight.Should().Be(4388); // 90 ÷ 200 × 9750
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_轧拉坯称重_取最近一条_且胜过早先定尺()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-WEIGH", productionRatio: 2);

        var pg1 = await SeedProcessGroupAsync(ctx, batch.Id);
        AddCutRecord(ctx, batch.Id, pg1.Id, 100, isPreCut: false);

        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();

        // 同生产模式两条称重：理论单支重 = 9750 ÷ (100 × 2) = 48.8
        // 旧的一条单支重 48.8（倍数 1），最近一条单支重 97.6（倍数 2，整除制成倍率 2）
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SequenceNumber = 2,
            Quantity = 10,
            Weight = 488m,
            WeighDate = DateTime.Today.AddDays(-1)
        });
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SequenceNumber = 2,
            Quantity = 10,
            Weight = 976m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(20); // 最近一条：倍数 2 × 10
        // 两个生产模式 → 理论成品重按 1 道 2.5% 损耗递减：10000 → 9750
        refreshed.RealtimeTheoreticalOutputWeight.Should().Be(975); // 20 ÷ 200 × 9750
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_检验记录_倍数吸附到制成倍率约数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-SNAP", productionRatio: 8);
        batch.CurrentValidQty = 56;
        batch.CurrentValidWeight = 1478;
        await ctx.SaveChangesAsync();

        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Inspection = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 实测单支重 1608 ÷ 56 = 28.71；理论单支重 ≈ 1478 ÷ (56 × 8) ≈ 3.3
        // 原始倍数 Round(28.71 / 3.3) = 9 —— 9 不是制成倍率 8 的约数 → 吸附为 8
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 56,
            Weight = 1608m,
            QualifiedQuantity = 56
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.TheoreticalOutputQty.Should().Be(448);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(448); // 8 × 56，而非 9 × 56 = 504
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_实时理论次成_按严重次品支推算_且数量均衡正常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-DEFECT-OK");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        // 生产模式须挂「表检」工段，检验记录才能匹配到全局工序序
        pg.Inspection = 1;
        await ctx.SaveChangesAsync();

        // 投料理论：100 支 / 10000kg，单生产模式无损耗 → 单支重 100.0
        // 检验记录实测单支重 1000 ÷ 10 = 100 → 倍数 1；合格 90 支、严重次品 6 支
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            QualifiedQuantity = 90,
            DefectTotalQuantity = 6
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(90);
        refreshed.RealtimeTheoreticalDefectQty.Should().Be(6);
        // 次成重 = 6 ÷ 100 × 10000 = 600
        refreshed.RealtimeTheoreticalDefectWeight.Should().Be(600);
        // (6 + 90) ÷ 100 = 0.96，落在 0.94~1.06 内 → 正常
        refreshed.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Normal);
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_次成累计跨组相加_超上限判疑问()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-DEFECT-DOUBT", productionRatio: 2);

        // 理论成品支 200；两个生产模式 → 理论成品重 10000 → 9750，单支重 97.5
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Inspection = 1
        };
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "50冷轧",
            ManufacturingSpec = "219*8",
            Inspection = 1
        };
        ctx.ProcessGroups.AddRange(pg1, pg2);
        await ctx.SaveChangesAsync();

        // 组 1：实测单支重 40 ÷ 10 = 4 —— 远小于理论 48.75 → 倍数吸附为最小值 1；次成 3
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 40m,
            QualifiedQuantity = 70,
            DefectTotalQuantity = 3
        });
        // 组 2：实测单支重 975 ÷ 10 = 97.5 → 倍数 2（整除制成倍率 2）；次成 2 × 2 = 4
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "50冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 2,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 975m,
            QualifiedQuantity = 40,
            DefectTotalQuantity = 2
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimeTheoreticalDefectQty.Should().Be(7); // 1×3 + 2×2
        // 次成重 = 7 ÷ 200 × 9750 = 341.25 → 341
        refreshed.RealtimeTheoreticalDefectWeight.Should().Be(341);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(80); // 靠后组：2 × 40
        // (7 + 80) ÷ 200 = 0.435 → 低于下限 → 疑问
        refreshed.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Doubt);
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_数量均衡_取配置表阈值()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-DEFECT-CFG");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Inspection = 1;
        await ctx.SaveChangesAsync();

        // 实测倍数 1、合格 95 支、无次品 → 比值 0.95，低于自定义下限 0.99 → 疑问
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync("ProductionThreshold"))
            .ReturnsAsync(new Dictionary<string, decimal>
            {
                ["QuantityBalanceMinRatio"] = 0.99m,
                ["QuantityBalanceMaxRatio"] = 1.01m
            });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m,
            QualifiedQuantity = 95,
            DefectTotalQuantity = 0
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, configSvc: configMock.Object);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimeTheoreticalDefectQty.Should().Be(0);
        refreshed.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Doubt);
    }

    [Fact]
    public async Task RefreshRealtimeTheoretical_三类均不可用_回落投料理论()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RT-NONE");
        await SeedProcessGroupAsync(ctx, batch.Id);

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.TheoreticalOutputQty.Should().Be(100);
        refreshed.TheoreticalOutputWeight.Should().Be(10000);
        refreshed.RealtimeTheoreticalOutputQty.Should().Be(100);
        refreshed.RealtimeTheoreticalOutputWeight.Should().Be(10000);
        // 无检验记录 → 次成 0；比值 100 ÷ 100 = 1 → 正常
        refreshed.RealtimeTheoreticalDefectQty.Should().Be(0);
        refreshed.RealtimeTheoreticalDefectWeight.Should().Be(0);
        refreshed.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Normal);
    }

    // ========== 投料预损成支（2026-11-13） ==========

    [Fact]
    public async Task RefreshBatchTracking_定尺族_冷轧冷拔成检逐模式累加预损()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-PRELOSS-MULTI");
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.ProductionType = ProductionTypeKeys.InProcess; // 非外购 → 成检取 0.5%
        batch.CurrentValidQty = 1000;                        // 理论成品支 = 1000 × 1
        ctx.ProcessGroups.AddRange(
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219*8", ColdRolling = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 2, ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", ColdDraw = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 3, ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219*8", Inspection = 1 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.TheoreticalOutputQty.Should().Be(1000);
        // 冷轧 0.5% + 冷拔 0.5% + 成检(非外购) 0.5% = 1.5% → floor(1000 × 0.015) = 15
        refreshed.PreLossOutputQty.Should().Be(15);
    }

    [Fact]
    public async Task RefreshBatchTracking_非定尺族_预损为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-PRELOSS-NONFIXED");
        batch.LengthStatus = nameof(LengthStatus.NonFixed);
        await SeedProcessGroupAsync(ctx, batch.Id); // 60冷轧

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 非定尺交货时拉断管仍可作成品交付 → 不计预损
        refreshed.PreLossOutputQty.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchTracking_定尺族_无冷轧拔成检_预损为0()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-PRELOSS-ZERO");
        batch.LengthStatus = nameof(LengthStatus.MultiFixed);
        batch.CurrentValidQty = 1000;
        ctx.ProcessGroups.AddRange(
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = ProcessKeys.RoughTubeProcessing, ManufacturingSpec = "219*8", Pickle = 1 },
            // 自定义生产模式：ProcessKeys.ToKey 返回 null → 不计入
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 2, ProcessName = "自定义工序", ManufacturingSpec = "219*8", Straighten = 1 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.PreLossOutputQty.Should().Be(0);
    }

    [Fact]
    public async Task RefreshBatchTracking_定尺族_外购批次成检不扣预损()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-PRELOSS-PURCHASE");
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.ProductionType = ProductionTypeKeys.OutsourcedPurchased; // 外购 → 成检系数默认 0（不扣预损）
        batch.CurrentValidQty = 1000;
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 成检(外购) 默认 0% → floor(1000 × 0) = 0
        refreshed.PreLossOutputQty.Should().Be(0);
    }

    // ========== 实时预损成支（2026-11-13，只累计尚未报工的道次） ==========

    [Fact]
    public async Task RefreshBatchTracking_定尺族_全部道次未报工_实时预损等于投料预损()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RTPRELOSS-NONE");
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.ProductionType = ProductionTypeKeys.InProcess;
        batch.CurrentValidQty = 1000;
        ctx.ProcessGroups.AddRange(
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219*8", ColdRolling = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 2, ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", ColdDraw = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 3, ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219*8", Inspection = 1 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.PreLossOutputQty.Should().Be(15);
        // 三个道次均无报工 → 与投料预损成支相等
        refreshed.RealtimePreLossOutputQty.Should().Be(15);
    }

    [Fact]
    public async Task RefreshBatchTracking_定尺族_部分道次已报工_实时预损只累计剩余道次()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RTPRELOSS-PART");
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.ProductionType = ProductionTypeKeys.InProcess;
        batch.CurrentValidQty = 1000;
        var coldRoll = new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219*8", ColdRolling = 1 };
        ctx.ProcessGroups.AddRange(
            coldRoll,
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 2, ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", ColdDraw = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 3, ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219*8", Inspection = 1 });
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = coldRoll.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 100m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.PreLossOutputQty.Should().Be(15);
        // 冷轧已报工不计，剩冷拔 0.5% + 成检 0.5% = 1% → floor(1000 × 0.01) = 10
        refreshed.RealtimePreLossOutputQty.Should().Be(10);
    }

    [Fact]
    public async Task RefreshBatchTracking_定尺族_全部道次已报工_实时预损为0()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RTPRELOSS-ALL");
        batch.LengthStatus = nameof(LengthStatus.Fixed);
        batch.ProductionType = ProductionTypeKeys.InProcess;
        batch.CurrentValidQty = 1000;
        var pgs = new[]
        {
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219*8", ColdRolling = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 2, ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", ColdDraw = 1 },
            new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 3, ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219*8", Inspection = 1 }
        };
        ctx.ProcessGroups.AddRange(pgs);
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.AddRange(
            new ProductionRecord { ProductionBatchId = batch.Id, ProcessGroupId = pgs[0].Id, ProcessName = pgs[0].ProcessName, ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, SequenceNumber = 1, ExecDate = DateTime.Today, Quantity = 10, Weight = 100m },
            new ProductionRecord { ProductionBatchId = batch.Id, ProcessGroupId = pgs[1].Id, ProcessName = pgs[1].ProcessName, ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, SequenceNumber = 2, ExecDate = DateTime.Today, Quantity = 10, Weight = 100m },
            new ProductionRecord { ProductionBatchId = batch.Id, ProcessGroupId = pgs[2].Id, ProcessName = pgs[2].ProcessName, ManufacturingSpec = "219*8", SectionName = SectionKeys.Inspection, SequenceNumber = 3, ExecDate = DateTime.Today, Quantity = 10, Weight = 100m });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.PreLossOutputQty.Should().Be(15);
        refreshed.RealtimePreLossOutputQty.Should().Be(0);
    }

    [Fact]
    public async Task RefreshBatchTracking_非定尺族_实时预损为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedRealtimeBatchAsync(ctx, "BATCH-RTPRELOSS-NONFIXED");
        batch.LengthStatus = nameof(LengthStatus.NonFixed);
        await SeedProcessGroupAsync(ctx, batch.Id);

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.RealtimePreLossOutputQty.Should().BeNull();
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_人工暂停批次状态不被覆盖()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-SUSP");
        batch.Status = BatchStatus.Suspended;
        await ctx.SaveChangesAsync();

        // 有一条生产记录：若状态被覆盖，会被改为"在产"
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.Suspended);
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_返回真实变更数_无变化复跑为0()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CHANGECOUNT");
        await SeedProcessGroupAsync(ctx, batch.Id);

        var svc = CreateService(ctx);
        await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });

        // 首次刷新已收敛 → 复跑无真实变更，计数应为 0（不是处理的批次数）
        var second = await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });
        second.Should().Be(0);

        // 人为把状态改错 → 刷新回正并计 1
        var tracked = await ctx.ProductionBatches.FirstAsync(b => b.Id == batch.Id);
        tracked.Status = BatchStatus.Completed;
        await ctx.SaveChangesAsync();

        var third = await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });
        third.Should().Be(1);
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_并发令牌RowVersion内容相同不同实例_不计数为变更()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-ROWVERSION");
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });

        // 模拟 SQL Server rowversion：CurrentValue 与 OriginalValue 是内容相同、实例不同的 byte[]
        var tracked = await ctx.ProductionBatches.FirstAsync(b => b.Id == batch.Id);
        var entry = ctx.Entry(tracked);
        entry.Property(b => b.RowVersion).CurrentValue = new byte[] { 1, 2, 3, 4 };
        entry.Property(b => b.RowVersion).OriginalValue = new byte[] { 1, 2, 3, 4 };
        entry.State = EntityState.Unchanged;

        var again = await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });
        again.Should().Be(0);
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_混合场景_强制完成批次理论成品被回填()
    {
        var ctx = CreateDbContext();
        var activeBatch = await SeedBatchAsync(ctx, "BATCH-ACTIVE");
        var fcBatch = await SeedBatchAsync(ctx, "BATCH-FC");
        fcBatch.IsForceCompleted = true;
        fcBatch.ProductionRatio = 1;
        fcBatch.CurrentValidQty = 100;
        await ctx.SaveChangesAsync();
        await SeedProcessGroupAsync(ctx, fcBatch.Id);

        var svc = CreateService(ctx);
        // 活跃批次 + 强制完成批次混合：修复前强制完成批次会被主分支跳过
        await svc.BatchUpdateBatchTrackingAsync(new[] { activeBatch.Id, fcBatch.Id });

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == fcBatch.Id);
        // 强制完成批次仅重算理论成品/全工量/成切跟踪：理论成品应按 100×1 回填
        refreshed.TheoreticalOutputQty.Should().Be(100);
    }

    [Fact]
    public async Task RefreshBatchTracking_首组即成检生产模式_无记录_状态归为成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INSP-FIRST");
        // 无任何生产记录/检验到料/入库，首组即「成检」生产模式（2026-11-01：状态按生产模式判定）
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
    }

    [Fact]
    public async Task BatchUpdateBatchTracking_首组即成检生产模式_无记录_状态归为成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INSP-BATCH");
        // 无任何生产记录/检验到料/入库，首组即「成检」生产模式（批量刷新路径）
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.BatchUpdateBatchTrackingAsync(new[] { batch.Id });

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
    }

    [Fact]
    public async Task RefreshBatchTracking_下组即成检生产模式_前工段完工_状态归为成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-GATE-DONE");
        // 生产模式1 生产工段（矫直）完工 → 下一组即「成检」生产模式（2026-11-01：按生产模式判定到达）
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 1
        };
        ctx.ProcessGroups.Add(pg1);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 2
        });
        await ctx.SaveChangesAsync();
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten, // 英文 Key
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        // 表检工段标准天数 1 天：成检阶段的剩余工量应累加尚未完成的检验工段，而非强制归零
        var svc = CreateService(ctx, standardDays: new() { [SectionKeys.Inspection] = 1.0 });
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
        refreshed.RemainingWorkDays.Should().Be(1);
    }

    /// <summary>
    /// 2026-11-01：成检生产模式不要求排在末端 —— 已推进到「成检」之后的生产模式，
    /// 只要未入库，状态仍定性为「成检」（2610-0001 场景：成检 → 弯管）。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_已越过成检生产模式_未入库_状态归为成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-AFTER-FINAL");
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 1
        };
        ctx.ProcessGroups.Add(pg1);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        var pg3 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 3,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            Pickle = 1
        };
        ctx.ProcessGroups.Add(pg3);
        await ctx.SaveChangesAsync();

        // 只记录「成检」之后的生产模式（弯管·酸洗）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg3.Id,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection);
        refreshed.RemainingWorkDays.Should().Be(0);
    }

    /// <summary>
    /// 2026-11-01：生产模式内的检验工段（表检/内窥…）属过程检验，不代表进入成检阶段。
    /// 只到「60冷轧」组的表检、尚未走到「成检」生产模式 → 保持「在产」。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_到生产模式内检验工段_未到成检生产模式_保持在产()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PRE-FINAL");
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1,
            Inspection = 2 // 组内表检（过程检验）
        };
        ctx.ProcessGroups.Add(pg1);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();

        // 断切记录已完工 → 下一工位是「60冷轧」组内的表检，不是「成检」生产模式
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InProgress);
    }

    /// <summary>
    /// 2026-11-02（P3 进度口径统一）：成品检验记录与过程检验记录同口径参与批次进度，
    /// 不再只取过程检记录 —— 成检模式内的成品检验项记录同样能把批次推进到「成检」。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_成品检验记录参与进度_到达成检门归为成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-FINAL-PROGRESS");
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg1);
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1,
            PMIInspection = 2,
            // 2026-11-03：含「入库」工位的批次走第 2 类完成口径（匹配入库才完成），
            // 未入库时到达成检门仍归「成检」——本用例保持原断言语义
            Warehouse = 3
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m
        });
        // 成品检验项（PMI）记录：全工位号 3 ≥ 成检门首工位号 2
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.PMIInspection,
            SequenceNumber = 3,
            InspectionDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InFinalInspection,
            "成品检验记录与生产记录/委外同口径参与取最大工位号");
    }


    [Fact]
    public async Task RefreshBatchTracking_下工段检验属半成品组_不归成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-GATE-SEMI");
        // 生产模式1（半成品规格，≠批次规格）内嵌过程检验：下工段虽为检验但不属成品规格组 → 不判成检
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "圆管坯",
            ColdRolling = 1,
            Inspection = 2
        };
        ctx.ProcessGroups.Add(pg1);
        await ctx.SaveChangesAsync();
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "圆管坯",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m // 完工量足够，仅用于排除"冷轧拔未完工"干扰
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InProgress); // 下工段检验属半成品组，仍在产
    }

    [Fact]
    public async Task RefreshBatchTracking_当前工段未完工_下工段检验_不归成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-GATE-UNFINISHED");
        // 生产模式1 冷轧拔未达完工重量（95%）→ 当前工段未完工，下工段虽为检验但不判成检
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Inspection = 2
        };
        ctx.ProcessGroups.Add(pg1);
        await ctx.SaveChangesAsync();
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today
            // 无 Weight → 完工量 0 < 阈值 95
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 100; // 完工阈值 = 100 × 0.95 = 95
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InProgress); // 冷轧拔未完工，仍在产
    }


    [Fact]
    public async Task RefreshBatchTracking_首工段非检验_无记录_状态归为未产()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOINSP-FIRST");
        // 首工段为冷轧拔（非检验），无记录 → 未产
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.None);
    }


    [Fact]
    public async Task GetTrackingVisual_工段执行日期正确回填()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-VISUAL");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling = 1（仅一个工段）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling, // 存储为英文 Key
            SequenceNumber = 1,
            ExecDate = DateTime.Today.AddDays(-1)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.ColdRolling).Subject;
        // 修复前：中文显示名与英文 Key 记录失配 → ExecDate 恒空
        section.ExecDate.Should().Be(DateTime.Today.AddDays(-1));
        section.Status.Should().Be(SectionStatus.Completed);
    }

    /// <summary>
    /// 2026-12-09：批次详情进度卡的每个生产模式显示「最近一次」轧拉坯称重。
    /// 同一生产模式跨天多次称重 → 取 WeighDate 最近的一条（同日按 Id 倒序）；各生产模式互不串。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_轧拉坯称重_按称重记录的生产模式归组且取最近一次()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-WEIGH-VISUAL");
        var pg1 = await SeedProcessGroupAsync(ctx, batch.Id); // 冷轧 + 定尺
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "30冷拔",
            ManufacturingSpec = "89*4",
            ColdDraw = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();

        // 归属口径（2026-12-09）：按「轧拉坯称重」页的「生产模式」WeighProcessName 归组，
        // 而非记录 FK ProcessGroupId（= 下生产模式）。故这两条称重 FK 故意指向 pg2，
        // 但「生产模式」是 pg1 的「60冷轧」→ 必须显示在 pg1 卡片上。
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            WeighProcessName = "60冷轧",
            WeighProcessSpec = "219*8",
            ProcessName = "30冷拔",
            ManufacturingSpec = "89*4",
            SequenceNumber = 2,
            Quantity = 10,
            Weight = 500m,
            WeighDate = DateTime.Today.AddDays(-3),
            WeighMan = "张三(YG001)"
        });
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            WeighProcessName = "60冷轧",
            WeighProcessSpec = "219*8",
            ProcessName = "30冷拔",
            ManufacturingSpec = "89*4",
            SequenceNumber = 2,
            Quantity = 20,
            Weight = 1000m,
            WeighDate = DateTime.Today.AddDays(-1),
            WeighMan = "李四(YG002)"
        });
        // 历史数据 WeighProcessName 为空 → 回退按 ProcessGroupId 归属到 pg2
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "30冷拔",
            ManufacturingSpec = "89*4",
            SequenceNumber = 2,
            Quantity = 12,
            Weight = 620m,
            WeighDate = DateTime.Today.AddDays(-2)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        // 生产模式一：FK 指向 pg2，但「生产模式」= 60冷轧 → 归 pg1；两条取更近的一次
        var g1 = visual.ProcessGroups.Single(g => g.Id == pg1.Id);
        g1.LatestWeighing.Should().NotBeNull();
        g1.LatestWeighing!.Quantity.Should().Be(20);
        g1.LatestWeighing.Weight.Should().Be(1000m);
        g1.LatestWeighing.WeighDate.Should().Be(DateTime.Today.AddDays(-1));
        g1.LatestWeighing.WeighMan.Should().Be("李四(YG002)");

        // 生产模式二：只命中「生产模式为空」的存量记录（按 FK 回退），不被 pg1 的称重污染
        var g2 = visual.ProcessGroups.Single(g => g.Id == pg2.Id);
        g2.LatestWeighing.Should().NotBeNull();
        g2.LatestWeighing!.Quantity.Should().Be(12);
        g2.LatestWeighing.Weight.Should().Be(620m);
    }

    /// <summary>
    /// 2026-11-02：存量检验记录 SectionName 存的是老枚举名 VisualInspection，
    /// 而进度卡按工段 Key（Inspection）查格子 —— 归一后「表检」格应被点亮。
    /// 修复前该格恒为 Pending，表现为「有检验记录但进度卡看不到」。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_存量成品检验记录老枚举名_归一后点亮表检格()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-LEGACY-INSP");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            SectionName = "VisualInspection", // 存量老枚举名，非工段 Key
            SequenceNumber = 1,
            InspectionDate = new DateTime(2026, 8, 3),
            Inspector = "李四",
            QualifiedQuantity = 10,
            Weight = 500m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Inspection).Subject;
        section.Status.Should().Be(SectionStatus.Completed);
        section.ExecDate.Should().Be(new DateTime(2026, 8, 3));
        section.Operator.Should().Be("李四");
        section.QualifiedQuantity.Should().Be(10);
    }

    /// <summary>
    /// 2026-12-13：进度卡流转/次品重量按「合格支 / 次品支 ÷ 检验支数」从记录总重拆分。
    /// 修复前流转重量直接取整条记录重量（含次品那部分）、次品重量恒空显示 0kg —— 有次品时两值均失真。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_检验有次品_流转与次品重量按支数占比拆分()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INSP-SPLIT");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = new DateTime(2026, 12, 13),
            Inspector = "王五",
            Quantity = 40,
            QualifiedQuantity = 39,
            DefectTotalQuantity = 1,
            Weight = 1024m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Inspection).Subject;
        section.QualifiedQuantity.Should().Be(39);
        section.QualifiedWeight.Should().Be(998.4m);
        section.DefectQuantity.Should().Be(1);
        section.DefectWeight.Should().Be(25.6m);
    }

    /// <summary>
    /// 2026-11-02：同上归一口径在批次跟踪字段上的体现 ——
    /// 当前工段取检验记录时须归一为工段 Key，不能把老枚举名 VisualInspection 写回列表。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_存量成品检验记录老枚举名_当前工段归一为表检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-LEGACY-CUR");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Inspection = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            SectionName = "VisualInspection",
            SequenceNumber = 1,
            InspectionDate = new DateTime(2026, 8, 3)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionName.Should().Be(SectionKeys.Inspection);
        refreshed.CurrentSectionName.Should().NotBe("VisualInspection");
    }

    /// <summary>
    /// 2026-11-02：进度卡顶部「当前工段」须按**全局工位号**取 ——
    /// 组1 局部序号 2（矫直）与组2 局部序号 1（其他变形）按组内序号排序会错取矫直，
    /// 按全局工号（组2 = 3）才对应真实进度。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_多生产模式_当前工段按全局工位号取()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-GLOBAL-SEQ");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Straighten = 2
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "拉机",
            ManufacturingSpec = "219*8",
            OtherDeformation = 1
        });
        await ctx.SaveChangesAsync();

        var pgs = await ctx.ProcessGroups.AsNoTracking()
            .Where(p => p.ProductionBatchId == batch.Id)
            .OrderBy(p => p.SequenceNumber)
            .ToListAsync();
        var pg1 = pgs[0];
        var pg2 = pgs[1];

        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pg1.Id,
                ProcessName = "60冷轧",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Straighten, // 组1 局部序号 2
                SequenceNumber = 2,
                ExecDate = DateTime.Today.AddDays(-2)
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pg2.Id,
                ProcessName = "拉机",
                ManufacturingSpec = "219*8",
                SectionName = SectionKeys.OtherDeformation, // 组2 局部序号 1 → 全局工号 3
                SequenceNumber = 1,
                ExecDate = DateTime.Today.AddDays(-1)
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        visual.CurrentSectionName.Should().Be(SectionDefs.OtherDeformation);
        visual.CurrentGroupName.Should().Be("拉机");
    }

    // ========== 当前设备 / 当前委外并存（2026-08-20） ==========

    [Fact]
    public async Task RefreshBatchTracking_设备与委外并存_未完工_互不覆盖()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-DEV-OUT");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 5
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 生产记录（矫直 seq=5，设备A）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 5,
            ExecDate = new DateTime(2026, 8, 1),
            EquipmentName = "设备A"
        });
        // 工段委外（seq=8，委外单位X，未回收）
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 8,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 委外未回收 → 当前工段未完工 → 设备/委外并存互不覆盖
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentEquipmentName.Should().Be("设备A");
        refreshed.CurrentOutsource.Should().Be("委外单位X");
        // 截止执行日 = 生产/委外两路日期取最大
        refreshed.CurrentExecDate.Should().Be(new DateTime(2026, 8, 2));
    }

    [Fact]
    public async Task RefreshBatchTracking_生产工段完工_设备委外均清空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-DONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1,
            Straighten = 2
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 生产记录（矫直 seq=2，设备A）为最大序号 → 非冷轧拔工段 → 有记录即完工
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            ExecDate = new DateTime(2026, 8, 1),
            EquipmentName = "设备A"
        });
        // 工段委外（切管 seq=1，未回收）
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 生产工段完工 → 当前设备/委外均清空
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        refreshed.CurrentEquipmentName.Should().BeNull();
        refreshed.CurrentOutsource.Should().BeNull();
        // 截止执行日不被清空，仍取五路最大
        refreshed.CurrentExecDate.Should().Be(new DateTime(2026, 8, 2));
    }

    [Fact]
    public async Task RefreshBatchTracking_委外已回收_设备委外均清空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-RECOVER");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 3
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 生产记录（矫直 seq=3，设备A）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 3,
            ExecDate = new DateTime(2026, 8, 1),
            EquipmentName = "设备A"
        });
        // 工段委外（seq=8，委外单位X，已回收）
        var outsource = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 8,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.Recovered
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = new DateTime(2026, 8, 3),
            RecoveryWeight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 委外已回收（达阈值）→ 当前工段完工 → 设备/委外均清空
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        refreshed.CurrentEquipmentName.Should().BeNull();
        refreshed.CurrentOutsource.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchTracking_委外部分回收未达95_当前工段未完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-PARTIAL");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 3
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 发出 1000，仅回收 500（50%）→ 未达 95% → 工段仍在生产中
        var outsource = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 3,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = new DateTime(2026, 8, 3),
            RecoveryWeight = 500m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 2026-11-03：完工判据改为「回收重量达发出重量 × 95%」，与进度卡 SectionStatus 同口径
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentOutsource.Should().Be("委外单位X");
    }

    [Fact]
    public async Task RefreshBatchTracking_委外有效回收加未加工退回达95_当前工段完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-UNPROCESSED");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 3
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 发出 1000；正常回收 800 + 未加工退回 150 = 950（= 95%）→ 达阈值 → 完工
        var outsource = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 3,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.Recovered
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = new DateTime(2026, 8, 3),
            RecoveryWeight = 800m,
            UnprocessedWeight = 150m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 未加工退回重量计入分母（有效 + 无效），950 ≥ 1000 × 95% → 完工
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        refreshed.CurrentOutsource.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchTracking_委外取序号最大者_未回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-MAXOUT");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1,
            Straighten = 2
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 委外A(切管 seq=1)、委外B(矫直 seq=2)（均未回收）→ 取序号最大的委外B
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            OutsourceVendor = "委外A",
            SendOutDate = new DateTime(2026, 8, 1)
        });
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外B",
            SendOutDate = new DateTime(2026, 8, 2)
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentOutsource.Should().Be("委外B");
        refreshed.CurrentExecDate.Should().Be(new DateTime(2026, 8, 2));
    }

    [Fact]
    public async Task RefreshBatchTracking_同工段多家委外_取发出日期最新的一条()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-SAMESEC");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 2
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 同一工段（矫直 seq=2）分包两家：A 较早且已回收、B 较晚未回收 → 完工判据与当前委外均以 B 为准
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外A",
            SendOutDate = new DateTime(2026, 8, 1),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.Recovered
        });
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外B",
            SendOutDate = new DateTime(2026, 8, 5),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 最新一条（委外B）未回收 → 该工段未完工
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentOutsource.Should().Be("委外B");
        refreshed.CurrentExecDate.Should().Be(new DateTime(2026, 8, 5));
    }

    [Fact]
    public async Task GetTrackingVisual_同工段多家委外_显示发出日期最新的一条()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-VISUAL-SAMESEC");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 2
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var outsourceA = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外A",
            SendOutDate = new DateTime(2026, 8, 1),
            SendWeight = 500m,
            Status = SectionOutsourceStatus.Recovered
        };
        var outsourceB = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 2,
            OutsourceVendor = "委外B",
            SendOutDate = new DateTime(2026, 8, 5),
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.AddRange(outsourceA, outsourceB);
        await ctx.SaveChangesAsync();

        // 最新一条（委外B）已回收 200kg / 1000kg → 进度 20%
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsourceB.Id,
            RecoveryDate = new DateTime(2026, 8, 6),
            RecoveryWeight = 200m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Straighten).Subject;
        section.OutsourceVendor.Should().Be("委外B");
        section.OutsourceProgress.Should().Be(20m);
        section.ExecDate.Should().Be(new DateTime(2026, 8, 5));
    }

    /// <summary>
    /// 2026-12-16：已回收（Recovered）的委外记录，卡片不再显示「委外」标签/「委外中」，
    /// 但发出/回收历史节点与数量保留（此前 5c 分支无条件回填 OutsourceVendor，覆盖了初始的 Recovered 过滤）。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisualAsync_已回收委外_不显示委外标签与委外中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-VISUAL-RECOVERED");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var outsource = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            OutsourceVendor = "委外A",
            SendOutDate = new DateTime(2026, 8, 1),
            SendWeight = 500m,
            Status = SectionOutsourceStatus.Recovered
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = new DateTime(2026, 8, 6),
            RecoveryWeight = 500m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Straighten).Subject;
        section.OutsourceVendor.Should().BeNull();
        visual.CurrentOutsource.Should().BeNull();
        // 发出/回收历史仍保留
        section.DateLabel.Should().Be("发出");
        section.ExecDate.Should().Be(new DateTime(2026, 8, 1));
        section.DateLabel2.Should().Be("回收");
        section.ExecDate2.Should().Be(new DateTime(2026, 8, 6));
    }

    [Fact]
    public async Task RefreshBatchTracking_截止执行日_四路日期取最大()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PARA-FIVEMAX");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Straighten = 1,
            Inspection = 2,
            Pickle = 3
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // ① 生产记录（矫直 seq=1，设备A，8/1）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 4,
            ExecDate = new DateTime(2026, 8, 1),
            EquipmentName = "设备A"
        });
        // ② 工段委外（矫直 seq=1，未回收，8/2）
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            OutsourceVendor = "委外单位X",
            SendOutDate = new DateTime(2026, 8, 2)
        });
        // ③ 过程检验（表检 seq=2，8/3）
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 2,
            InspectionDate = new DateTime(2026, 8, 3)
        });
        // ④ 入缸（酸洗 seq=3，浸泡中，设备C，8/5）—— 2026-10-18 合表后即生产记录行
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 3,
            ExecDate = new DateTime(2026, 8, 5),
            EquipmentName = "设备C"
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 四路日期取最大 = 入缸 8/5
        refreshed.CurrentExecDate.Should().Be(new DateTime(2026, 8, 5));
        // 入缸浸泡中 → 未完工 → 设备/委外并存：设备取序号最大且非空 = 设备C，委外未回收保留
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentEquipmentName.Should().Be("设备C");
        refreshed.CurrentOutsource.Should().Be("委外单位X");
    }

    [Fact]
    public async Task RefreshBatchTracking_冷轧拔完工_生产记录加纯合格回收_达标()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CRD-RECOVERED");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling=1
        // 生产记录 500（单凭生产记录不足 950 阈值）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m
        });
        // 委外冷轧拔 + 纯合格回收 500 → 500 + 500 = 1000 ≥ 950
        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.Add(os);
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsource = os,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 500m
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000; // 阈值 950
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task RefreshBatchTracking_冷轧拔完工_不含未加工退回()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CRD-UNPROCESSED");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        // 生产 500 + 纯合格 400 = 900 < 950 → 未完工；
        // 若错误计入未加工退回 100 → 1000 会误判完工，故断言 false 证明未加工退回未计入
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m
        });
        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.Add(os);
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsource = os,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 400m,
            UnprocessedWeight = 100m // 未加工退回，不计入完工
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000; // 阈值 950
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeFalse();
    }

    /// <summary>
    /// 2026-11-03：冷拔（ColdDraw）与冷轧同口径 —— 生产记录重量 + 纯合格回收重量
    /// ≥ 有效投料重量 × ColdRollCompleteRatio（95%）才算完工。修复前冷拔「有记录即完工」。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_冷拔完工_未达95_当前工段未完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CDRAW-PARTIAL");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            ColdDraw = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdDraw,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m // 500 < 1000 × 95% = 950
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentSectionName.Should().Be(SectionKeys.ColdDraw);
    }

    /// <summary>
    /// 2026-11-03：进度卡工段格子对冷轧/冷拔同样按数量判完工。
    /// 有生产记录但未达 95% → 显示「进行中」（InProgress），而非 Completed。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_冷轧完工数量未达标_工段卡显示进行中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CROLL-VISUAL-PARTIAL");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling = 1

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m // 500 < 950
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.ColdRolling).Subject;
        section.Status.Should().Be(SectionStatus.InProgress);
    }

    /// <summary>
    /// 2026-12-14：变形工段完工基准重量改用「支数锚点」——轧拉坯称重实测 990kg 低于
    /// 有效投料重量 1050kg 时，冷轧产出 990kg 应判完工（阈值 = 990 × 95% = 940.5，
    /// 而非 1050 × 95% = 997.5）。进度卡与落库跟踪字段两处同口径。
    /// </summary>
    [Fact]
    public async Task 变形工段完工_按支数锚点重量95_称重低于有效投料仍判完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CROLL-ANCHOR-WEIGH");
        batch.InputQuantity = 40;
        batch.InputWeight = 1050m;
        batch.CurrentValidWeight = 1050;
        await ctx.SaveChangesAsync();
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling = 1

        // 轧拉坯称重挂在该生产模式（= 本模式入口锚点）：39 支 / 990kg
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SequenceNumber = 1,
            WeighProcessName = "60冷轧",
            WeighProcessSpec = "219*8",
            Quantity = 39,
            Weight = 990m,
            WeighDate = DateTime.Today
        });
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 39,
            Weight = 990m // 990 ≥ 990 × 95% = 940.5；旧口径 990 < 1050 × 95% = 997.5
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);
        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.ColdRolling).Subject;
        section.Status.Should().Be(SectionStatus.Completed);

        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);
        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeTrue();
    }

    /// <summary>
    /// 2026-11-06：去油/酸洗未出缸（CompletedDate 为空）在进度卡上必须显示「进行中」。
    /// 与产量统计口径一致（ProductionSummaryQueryService 只按出缸完工日归行，未出缸不计）；
    /// 修复前只要入缸有记录就置 Completed，形成「进度已完成、产量为 0」两处口径打架。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_酸洗未出缸_工段卡显示进行中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PICKLE-SOAKING");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Pickle = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        // 入缸：ExecDate 有值、CompletedDate 为空 = 仍在浸泡中
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 1,
            ExecDate = new DateTime(2026, 11, 5),
            Weight = 1200m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Pickle).Subject;
        section.Status.Should().Be(SectionStatus.InProgress);
        visual.CompletedSectionCount.Should().Be(0);
    }

    /// <summary>
    /// 2026-11-06：去油/酸洗已出缸（CompletedDate 有值）照常显示「已完成」——
    /// 防止上面的修正把正常完工的酸洗格一并降级。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_酸洗已出缸_工段卡显示已完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-PICKLE-DONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Pickle = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 1,
            ExecDate = new DateTime(2026, 11, 5),
            CompletedDate = new DateTime(2026, 11, 6),
            CompletedOperator = "李四",
            Weight = 1200m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Pickle).Subject;
        section.Status.Should().Be(SectionStatus.Completed);
        visual.CompletedSectionCount.Should().Be(1);
    }

    /// <summary>
    /// 2026-11-03：其它变形（弯管/打波/打翅等，整批全量经过）与冷轧/冷拔同口径 ——
    /// 生产记录重量未达有效投料 × 95% 不算完工。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_其它变形_未达95_当前工段未完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-ODEF-PARTIAL");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            OtherDeformation = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.OtherDeformation,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m // 500 < 950
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentSectionName.Should().Be(SectionKeys.OtherDeformation);
    }

    /// <summary>
    /// 2026-11-03：进度卡「其它变形」格子达标（≥ 95%）时显示已完成。
    /// </summary>
    [Fact]
    public async Task GetTrackingVisual_其它变形达标_工段卡显示已完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-ODEF-VISUAL-DONE");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            OtherDeformation = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.OtherDeformation,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 950m // 950 ≥ 1000 × 95%
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.OtherDeformation).Subject;
        section.Status.Should().Be(SectionStatus.Completed);
    }

    /// <summary>
    /// 2026-11-03：第 1 类完成口径 —— 整批所有生产模式都没有「入库」工位时，
    /// 走完最后一个工位并判定完工即视为批次完成。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_整批无入库工位_末工位完工_批次完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOWH-DONE");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id, "包装");
        pg.ColdRolling = null;
        pg.Packing = 1;
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "包装",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Packing,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.Completed);
        refreshed.RemainingWorkDays.Should().Be(0);
    }

    /// <summary>
    /// 2026-11-03：整批无入库工位时，末工位未判定完工（变形三工段未达 95%）不算批次完成。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_整批无入库工位_末工位未完工_批次不完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOWH-PARTIAL");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling = 1

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m // 500 < 1000 × 95%
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.InProgress);
    }

    /// <summary>
    /// 2026-11-03：只要有任一生产模式含「入库」工位（历史中间入库配置），
    /// 即使末工位已完工也不能自动完成 —— 完成信号仍必须是匹配的入库记录。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_有入库工位但未入库_末工位完工_批次不完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-WH-NOINBOUND");

        // 历史配置：入库不在末位（新校验只拦新建/保存，存量数据仍可能存在）
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "包装一",
            ManufacturingSpec = "219*8",
            Packing = 1,
            Warehouse = 2
        };
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "包装二",
            ManufacturingSpec = "219*8",
            Packing = 1
        };
        ctx.ProcessGroups.AddRange(pg1, pg2);
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = "包装二",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Packing,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().NotBe(BatchStatus.Completed);
    }

    /// <summary>
    /// 2026-11-03：有「成检」生产模式但没有入库工位的成品批次，
    /// 走完最后一个工位直接完成，不再停留在成检状态。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_成检生产模式无入库工位_末工位完工_直接完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-FI-NOWH-DONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            Packing = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Packing,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.Status.Should().Be(BatchStatus.Completed);
    }

    /// <summary>
    /// 2026-12-03：厂内虚拟发外（IsInternal=true）也显示为「当前委外」（用户要求列表可见）；
    /// 但完工判定仍不采信厂内委外的回收状态 —— 实际进度以生产记录为准。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_厂内虚拟发外_显示当前委外但不按委外判完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-VIRTUAL");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id); // ColdRolling = 1

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentOutsource.Should().Be("三厂");
        refreshed.CurrentSectionCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshBatchTracking_厂内虚拟发外_已上设备轧制_转为当前设备不再显示委外()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-ROLLING");
        batch.CurrentValidWeight = 1000; // 轧制中：产出 100kg 未达 95% 阈值 → 当前工段未完工
        await ctx.SaveChangesAsync();
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "四厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        // 同一工位已产生生产记录（料已上设备轧制）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            EquipmentName = "1#轧机",
            Weight = 100
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        // 位置已转到设备：当前委外不再显示厂内单位
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentOutsource.Should().BeNull();
        refreshed.CurrentEquipmentName.Should().Be("1#轧机");
    }

    [Fact]
    public async Task RefreshBatchTracking_厂内虚拟发外_同工位已有生产记录_不再显示厂内单位()
    {
        // 2026-12-16：厂内虚拟发外与生产记录放开并存后，同工位已有生产记录即不再显示厂内单位
        //（即使记录未填设备名）；位置归因改按生产记录口径。
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-NO-EQUIP");
        batch.CurrentValidWeight = 1000; // 轧制中未达阈值 → 当前工段未完工
        await ctx.SaveChangesAsync();
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "四厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        // 同工位生产记录存在，未填设备名 → 仍按记录口径，不再显示厂内单位
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            EquipmentName = null,
            Weight = 100
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeFalse();
        refreshed.CurrentEquipmentName.Should().BeNull();
        refreshed.CurrentOutsource.Should().BeNull();
    }

    /// <summary>
    /// 2026-12-16：厂内虚拟发外（IsInternal）与非变形工段同工位生产记录并存时，
    /// 完工判定按生产记录口径（有记录即完工），不再落入委外分支被误判未完工。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_厂内虚拟发外_非变形工段已有生产记录_判完工且不显示委外()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-RECORD-DONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.CutToLength,
            EndProcessName = "60冷轧",
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        refreshed.CurrentOutsource.Should().BeNull();
        refreshed.CurrentSectionName.Should().Be(SectionKeys.CutToLength);
    }

    /// <summary>
    /// 2026-12-16：厂内虚拟发外 + 同工位检验记录（检验项）并存入库跟踪：
    /// 按检验记录口径判完工，不显示委外。
    /// </summary>
    [Fact]
    public async Task RefreshBatchTracking_厂内虚拟发外_检验项已有检验记录_判完工且不显示委外()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-INSP-DONE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Inspection = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.Inspection,
            EndProcessName = "60冷轧",
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = DateTime.Today,
            Quantity = 12,
            Weight = 120m,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 2
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshBatchTrackingFieldsAsync(batch.Id);

        var refreshed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        refreshed.CurrentSectionCompleted.Should().BeTrue();
        refreshed.CurrentOutsource.Should().BeNull();
    }

    // ========== 厂内虚拟发外 × 进度卡显示口径（2026-12-16） ==========

    /// <summary>厂内虚拟发外无同工位记录：工段卡作为「当前位置」标记显示委外。</summary>
    [Fact]
    public async Task GetTrackingVisual_厂内虚拟发外_无记录_工段卡显示委外位置标记()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-VIS-OUT");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.CutToLength,
            EndProcessName = "60冷轧",
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.CutToLength).Subject;
        section.Status.Should().Be(SectionStatus.Outsource);
        section.OutsourceVendor.Should().Be("三厂");
        section.DateLabel.Should().Be("发出");
        visual.CurrentOutsource.Should().Be("三厂");
    }

    /// <summary>厂内虚拟发外 + 同工位生产记录：卡片按生产记录展示，不再显示「委外」。</summary>
    [Fact]
    public async Task GetTrackingVisual_厂内虚拟发外_同工位生产记录_不显示委外按生产记录展示()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-VIS-REC");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.CutToLength,
            EndProcessName = "60冷轧",
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Operator = "张三",
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.CutToLength).Subject;
        section.Status.Should().Be(SectionStatus.Completed);
        section.OutsourceVendor.Should().BeNull();
        section.OutsourceProgress.Should().BeNull();
        section.DateLabel.Should().BeNull();
        section.Quantity.Should().Be(10);
        section.Weight.Should().Be(1000m);
        visual.CurrentOutsource.Should().BeNull();
    }

    /// <summary>厂内虚拟发外 + 同工位检验记录：卡片按过程检验展示（流转/次品），不再显示「委外」。</summary>
    [Fact]
    public async Task GetTrackingVisual_厂内虚拟发外_同工位检验记录_不显示委外按检验展示()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-VIS-INSP");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            Inspection = 2
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.Inspection,
            EndProcessName = "60冷轧",
            SequenceNumber = 2,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendQuantity = 12,
            SendWeight = 120m,
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 2,
            InspectionDate = DateTime.Today,
            Inspector = "李四",
            Quantity = 12,
            Weight = 120m,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 2
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        var section = visual.ProcessGroups.Should().ContainSingle().Subject
            .Sections.Should().ContainSingle(s => s.SectionName == SectionDefs.Inspection).Subject;
        section.Status.Should().Be(SectionStatus.Completed);
        section.OutsourceVendor.Should().BeNull();
        section.OutsourceProgress.Should().BeNull();
        section.QualifiedQuantity.Should().Be(10);
        section.DefectQuantity.Should().Be(2);
        visual.CurrentOutsource.Should().BeNull();
    }

    // ========== 进度卡「当前工段完工」显示（2026-12-16，对齐 ProductionBatch.CurrentSectionCompleted） ==========

    /// <summary>普通工段有生产记录即完工 → CurrentSectionCompleted = true。</summary>
    [Fact]
    public async Task GetTrackingVisual_当前工段完工状态_普通工段有记录为完工()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CUR-DONE");
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        visual.CurrentSectionName.Should().Be(SectionDefs.ColdRolling);
        visual.CurrentSectionCompleted.Should().BeTrue();
    }

    /// <summary>变形三工段有记录但未达 95% 阈值 → 当前工段仍算生产中（false）。</summary>
    [Fact]
    public async Task GetTrackingVisual_当前工段完工状态_变形工段未达标为生产中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CUR-DEFORM-WIP");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            OtherDeformation = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "弯管",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.OtherDeformation,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            Weight = 500m // 500 < 1000 × 95%
        });
        await ctx.SaveChangesAsync();
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        visual.CurrentSectionName.Should().Be(SectionDefs.OtherDeformation);
        visual.CurrentSectionCompleted.Should().BeFalse();
    }

    /// <summary>委外未回收（Outsource 状态）→ 当前工段生产中（false）。</summary>
    [Fact]
    public async Task GetTrackingVisual_当前工段完工状态_委外未回收为生产中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CUR-OUTSOURCE");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            CutToLength = 1
        });
        await ctx.SaveChangesAsync();
        var pg = await ctx.ProcessGroups.AsNoTracking().FirstAsync(p => p.ProductionBatchId == batch.Id);
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            EndProcessGroupId = pg.Id,
            EndSectionName = SectionKeys.CutToLength,
            EndProcessName = "60冷轧",
            SequenceNumber = 1,
            OutsourceVendor = "三厂",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        visual.CurrentSectionName.Should().Be(SectionDefs.CutToLength);
        visual.CurrentSectionCompleted.Should().BeFalse();
    }

    /// <summary>批次未开始（无当前工段）→ CurrentSectionCompleted = null。</summary>
    [Fact]
    public async Task GetTrackingVisual_当前工段完工状态_无当前工段为null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CUR-NONE");
        await SeedProcessGroupAsync(ctx, batch.Id);

        var svc = CreateService(ctx);
        var visual = await svc.GetTrackingVisualAsync(batch.Id);

        visual.CurrentSectionName.Should().BeNull();
        visual.CurrentSectionCompleted.Should().BeNull();
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_空集合_直接返回不抛异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 空集合触发新增的空集保护（防分片前空集也走一遍空查询），应直接返回
        await svc.BatchUpdateBatchTrackingAsync(new List<int>());
    }

    [Fact]
    public async Task BatchUpdateBatchTrackingAsync_超过1000批次_分片处理不抛异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 传 1005 个不存在的批次 ID（跨过 1000 分片边界）：分片循环正常执行，
        // batchDict 为空快速返回，验证 Chunk 分片后查询不因大 IN 列表抛异常
        var fakeIds = Enumerable.Range(900_000, 1005).ToList();
        await svc.BatchUpdateBatchTrackingAsync(fakeIds);
    }

    // ========== 加工重量自动填充取数 ==========

    [Fact]
    public async Task GetInspectionDefaultsAsync_有称重记录_带出称重支数与重量()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.CurrentValidWeight = 10000;
        batch.CurrentValidQty = 100;
        await ctx.SaveChangesAsync();

        var prev = await SeedProcessGroupAsync(ctx, batch.Id); // 序号 1
        prev.CuttingTreatment = 2;
        var current = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(current);
        await ctx.SaveChangesAsync();

        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = current.Id,
            ProcessName = current.ProcessName,
            ManufacturingSpec = current.ManufacturingSpec,
            SequenceNumber = current.SequenceNumber,
            Quantity = 198,
            Weight = 9700m,
            WeighDate = DateTime.Today,
            WeighMan = "李四"
        });
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetInspectionDefaultsAsync(batch.Id, current.Id);

        // A 分支：有称重记录直接带出
        result.WeighingQuantity.Should().Be(198);
        result.WeighingWeight.Should().Be(9700m);
        result.WeighingDate.Should().Be(DateTime.Today);
        // 并行的理论值仍照常返回（第 2 道 = 10000 × (1 − 1 × 0.025)）
        result.BatchCurrentValidWeight.Should().Be(10000);
        result.TheoreticalSectionWeight.Should().Be(9750);
        // 理论支数 = 现有效支数 100 × 前道断切倍率 2
        result.TheoreticalSectionQuantity.Should().Be(200);
    }

    [Fact]
    public async Task GetInspectionDefaultsAsync_无称重记录_按断切倍率推算理论支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.CurrentValidWeight = 10000;
        batch.CurrentValidQty = 100;
        await ctx.SaveChangesAsync();

        var prev = await SeedProcessGroupAsync(ctx, batch.Id); // 序号 1
        prev.CuttingTreatment = 3;
        var current = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        ctx.ProcessGroups.Add(current);
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetInspectionDefaultsAsync(batch.Id, current.Id);

        // B 分支：无称重记录 → 理论值兜底
        result.WeighingQuantity.Should().BeNull();
        result.WeighingWeight.Should().BeNull();
        result.WeighingDate.Should().BeNull();
        result.TheoreticalSectionQuantity.Should().Be(300);
        result.TheoreticalSectionWeight.Should().Be(9750);
    }

    [Fact]
    public async Task GetInspectionDefaultsAsync_首个生产模式_理论支数等于现有效支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.CurrentValidWeight = 8000;
        batch.CurrentValidQty = 60;
        await ctx.SaveChangesAsync();
        var first = await SeedProcessGroupAsync(ctx, batch.Id); // 序号 1

        var result = await CreateService(ctx).GetInspectionDefaultsAsync(batch.Id, first.Id);

        result.WeighingQuantity.Should().BeNull();
        result.BatchCurrentValidWeight.Should().Be(8000);
        // C 分支：第一个生产模式无前置断切倍率，理论支数 = 现有效支数
        result.TheoreticalSectionQuantity.Should().Be(60);
        // 第 1 道不扣减
        result.TheoreticalSectionWeight.Should().Be(8000);
    }

    [Fact]
    public async Task GetInspectionDefaultsAsync_批次无现有效重量或支数_理论值均为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var first = await SeedProcessGroupAsync(ctx, batch.Id);

        var result = await CreateService(ctx).GetInspectionDefaultsAsync(batch.Id, first.Id);

        result.BatchCurrentValidWeight.Should().BeNull();
        result.TheoreticalSectionWeight.Should().BeNull();
        result.TheoreticalSectionQuantity.Should().BeNull();
        result.WeighingQuantity.Should().BeNull();
        result.WeighingWeight.Should().BeNull();
    }

    [Fact]
    public async Task GetInspectionDefaultsAsync_指定工段_断切之后的工段按断切倍率放大支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.CurrentValidWeight = 1050;
        batch.CurrentValidQty = 40;
        await ctx.SaveChangesAsync();

        var group = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "50冷轧",
            ManufacturingSpec = "89*4",
            CuttingTreatment = 2,
            ColdRolling = 1,
            OilPipeCut = 2,
            Degrease = 3
        };
        ctx.ProcessGroups.Add(group);
        await ctx.SaveChangesAsync();

        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = group.Id,
            ProcessName = group.ProcessName,
            ManufacturingSpec = group.ManufacturingSpec,
            SequenceNumber = group.SequenceNumber,
            Quantity = 39,
            Weight = 990m,
            WeighDate = DateTime.Today,
            WeighMan = "李四"
        });

        // 已登记的断切记录（78 支 / 990kg）：断切之后的下游工段应取此锚点，而非称重 39 支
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

        // 断切前（冷轧 1）：取称重锚点 39 支 / 990kg
        var coldRolling = await svc.GetInspectionDefaultsAsync(batch.Id, group.Id, "ColdRolling");
        coldRolling.SectionAutoQuantity.Should().Be(39);
        coldRolling.SectionAutoWeight.Should().Be(990m);

        // 断切本行：默认建议 = 前序锚点 39 × 断切倍率 2 = 78（用户须按实际切后支数修正）
        (await svc.GetInspectionDefaultsAsync(batch.Id, group.Id, "OilPipeCut"))
            .SectionAutoQuantity.Should().Be(78);

        // 断切之后（去油 3）：取断切累计锚点 78 支 / 990kg（质量守恒，不随支数放大）
        var degrease = await svc.GetInspectionDefaultsAsync(batch.Id, group.Id, "Degrease");
        degrease.SectionAutoQuantity.Should().Be(78);
        degrease.SectionAutoWeight.Should().Be(990m);
        degrease.SectionAutoSource.Should().Be("断切");
        degrease.IsTheoreticalFallback.Should().BeFalse();

        // 未指定工段：null
        (await svc.GetInspectionDefaultsAsync(batch.Id, group.Id))
            .SectionAutoQuantity.Should().BeNull();
    }

    // ========== 变形三工段：同生产模式允许多条 + 合计 ≤ 有效投料重量 × 1.1 ==========

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_变形工段同生产模式多条_创建成功()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 两条冷轧记录（不同执行日期），合计 500+600=1100 = 1000×1.1 上限（边界允许）
        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today.AddDays(-1), Quantity = 5, Weight = 500m },
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Quantity = 6, Weight = 600m }
        });

        results.Should().HaveCount(2);
        (await ctx.ProductionRecords.CountAsync(r =>
            r.ProductionBatchId == batch.Id && r.SectionName == SectionKeys.ColdRolling)).Should().Be(2);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_变形工段合计超1_1倍_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 500+601=1101 > 1000×1.1=1100
        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today.AddDays(-1), Weight = 500m },
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Weight = 601m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*变形工段（冷轧/冷拔/其它变形）总生产重量(1101)*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_变形工段倍率取配置表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();

        // 自定义 1.2 倍：1150 超过默认 1.1（1100），但未超 1200 → 允许
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        configMock.Setup(x => x.GetConfigMapAsync("ProductionThreshold"))
            .ReturnsAsync(new Dictionary<string, decimal> { ["DeformationWeightMaxRatio"] = 1.2m });
        var svc = CreateService(ctx, configSvc: configMock.Object);

        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Quantity = 5, Weight = 1150m }
        });

        results.Should().HaveCount(1);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_变形工段合计含DB已有重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today.AddDays(-2),
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // DB 已有 1000 + 本次 200 = 1200 > 1100
        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Weight = 200m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*总生产重量(1200)*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_其它工段同生产模式重复_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        batch.CurrentValidWeight = 1000;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 去油为非变形工段，同生产模式仍只允许一条
        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, ExecDate = DateTime.Today, Weight = 100m },
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.Degrease, ExecDate = DateTime.Today },
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.Degrease, ExecDate = DateTime.Today }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*在该批次该生产模式中已存在记录*");
    }

    [Fact]
    public async Task CreateProductionRecordAsync_变形工段合计超1_1倍_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today.AddDays(-1),
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        { Operator = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Weight = 200m
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*总生产重量(1200)*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_变形工段合计排除自身后超1_1倍_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        var recordA = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            Operator = "张三",
            ExecDate = DateTime.Today.AddDays(-2),
            Weight = 900m
        };
        var recordB = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            Operator = "张三",
            ExecDate = DateTime.Today.AddDays(-1),
            Weight = 100m
        };
        ctx.ProductionRecords.AddRange(recordA, recordB);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 排除自身后其它变形记录 = 100，100 + 1100 = 1200 > 1100
        var act = () => svc.UpdateProductionRecordAsync(recordA.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            Weight = 1100m
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*总生产重量(1200)*");
    }

    /// <summary>
    /// 2026-12-16：厂内虚拟发外（IsInternal=true）只作位置标记，不参与变形三工段
    /// 「合计 ≤ 有效投料重量 × 1.1」的重量基数（否则与该工段生产记录重复计入，导致无法报工）。
    /// </summary>
    [Fact]
    public async Task CreateProductionRecordAsync_厂内虚拟发外不参与变形工段重量上限基数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = pg.Id,
            EndProcessName = "60冷轧",
            EndSectionName = SectionKeys.ColdRolling,
            EndSequenceNumber = 1,
            OutsourceVendor = "厂内车间",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 950m,
            OutsourceSpec = "φ219×8",
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 若计入厂内委外 950：950 + 1000 = 1950 > 1100 会被拦；不参与基数 → 1000 ≤ 1100 允许
        var result = await svc.CreateProductionRecordAsync(new CreateProductionRecordRequest
        {
            Operator = "张三",
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });

        result.SectionName.Should().Be(SectionKeys.ColdRolling);
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_厂内虚拟发外不参与变形工段重量上限基数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentValidWeight = 1000;
        var record = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            Operator = "张三",
            ExecDate = DateTime.Today.AddDays(-1),
            Weight = 500m
        };
        ctx.ProductionRecords.Add(record);
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = pg.Id,
            EndProcessName = "60冷轧",
            EndSectionName = SectionKeys.ColdRolling,
            EndSequenceNumber = 1,
            OutsourceVendor = "厂内车间",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 950m,
            OutsourceSpec = "φ219×8",
            IsInternal = true,
            Status = SectionOutsourceStatus.Virtual
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 若计入厂内委外 950：950 + 1000 = 1950 > 1100 会被拦；不参与基数 → 1000 ≤ 1100 允许
        var result = await svc.UpdateProductionRecordAsync(record.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            Weight = 1000m
        });

        result.Weight.Should().Be(1000m);
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_非变形工段仍按单条不超有效原料重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        batch.CurrentValidWeight = 1000;
        var record = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            SequenceNumber = 2,
            Operator = "张三",
            ExecDate = DateTime.Today.AddDays(-1),
            Weight = 500m
        };
        ctx.ProductionRecords.Add(record);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateProductionRecordAsync(record.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today,
            Weight = 1500m
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不能大于有效原料重量*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_变形工段改为同日同设备同操作人_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var recordA = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today.AddDays(-1),
            EquipmentName = "LG50",
            Operator = "张三",
            Weight = 100m
        };
        var recordB = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            EquipmentName = "LG50",
            Operator = "张三",
            Weight = 100m
        };
        ctx.ProductionRecords.AddRange(recordA, recordB);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 把 A 改到今天：同批次 + 同生产模式 + 同工段 + 同日期 + 同设备 + 同操作人 → 与创建路径同口径判重复
        var act = () => svc.UpdateProductionRecordAsync(recordA.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*该日期/设备/操作人下已存在记录*");
    }

    [Fact]
    public async Task UpdateProductionRecordAsync_变形工段同日不同设备_允许更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var recordA = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today.AddDays(-1),
            EquipmentName = "LG50",
            Operator = "张三",
            Weight = 100m
        };
        var recordB = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            EquipmentName = "LG60",
            Operator = "张三",
            Weight = 100m
        };
        ctx.ProductionRecords.AddRange(recordA, recordB);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateProductionRecordAsync(recordA.Id, new UpdateProductionRecordRequest
        {
            ExecDate = DateTime.Today
        });

        result.ExecDate.Date.Should().Be(DateTime.Today);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_冷轧生产模式缺冷轧工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        // 前置工段规则由本用例专门覆盖 → 显式传入带前置映射的 mock
        var svc = CreateService(ctx, processDefSvc: CreateProcessDefinitionServiceMock());

        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8", SectionName = SectionKeys.Degrease, SequenceNumber = 2, ExecDate = DateTime.Today, Weight = 100m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*必须首先记录「冷轧」工段*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_拉机生产模式缺冷拔工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id, ProcessKeys.ColdDraw);
        pg.ColdRolling = null;
        pg.ColdDraw = 1;
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        // 前置工段规则由本用例专门覆盖 → 显式传入带前置映射的 mock
        var svc = CreateService(ctx, processDefSvc: CreateProcessDefinitionServiceMock());

        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", SectionName = SectionKeys.Degrease, SequenceNumber = 2, ExecDate = DateTime.Today, Weight = 100m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*必须首先记录「冷拔」工段*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_多工段委外覆盖冷拔_后续工段不被误拦()
    {
        // 场景：跨生产模式多工段委外「60冷轧/冷轧 → 冷拔/冷拔」，
        // 冷拔位于区间中途（非起始工段）、回收也不单独登记冷拔。
        // 修复前仅按起始工段判定前置 → 冷拔模式后续内部录「矫直」会被误拦
        //（用户实际报障：「第1行（2601-747／矫直）：生产模式「拉机」必须首先记录「冷拔」工段」）。
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);

        var pgRoll = await SeedProcessGroupAsync(ctx, batch.Id);
        pgRoll.SequenceNumber = 1;

        var pgDraw = await SeedProcessGroupAsync(ctx, batch.Id, ProcessKeys.ColdDraw);
        pgDraw.SequenceNumber = 2;
        pgDraw.ColdRolling = null;
        pgDraw.CutToLength = null;
        pgDraw.ColdDraw = 1;
        pgDraw.Straighten = 2;
        await ctx.SaveChangesAsync();

        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessGroupId = pgRoll.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = pgDraw.Id,
            EndProcessName = ProcessKeys.ColdDraw,
            EndSectionName = SectionKeys.ColdDraw,
            EndSequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8",
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefSvc: CreateProcessDefinitionServiceMock());

        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219*8", SectionName = SectionKeys.Straighten, ExecDate = DateTime.Today, Weight = 100m }
        });

        results.Should().HaveCount(1);
        results[0].SectionName.Should().Be(SectionKeys.Straighten);
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_其它变形生产模式缺其它变形工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id, "PipeBending");
        pg.ColdRolling = null;
        pg.OtherDeformation = 1;
        pg.Pickle = 2;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx, processDefSvc: CreatePipeBendingProcessDefMock());

        var act = () => svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "PipeBending", ManufacturingSpec = "219*8", SectionName = SectionKeys.Pickle, SequenceNumber = 2, ExecDate = DateTime.Today, Weight = 100m }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*必须首先记录「其他变形」工段*");
    }

    [Fact]
    public async Task BatchCreateProductionRecordsAsync_其它变形生产模式先录其它变形工段_创建成功()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id, "PipeBending");
        pg.ColdRolling = null;
        pg.OtherDeformation = 1;
        pg.Pickle = 2;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx, processDefSvc: CreatePipeBendingProcessDefMock());

        var results = await svc.BatchCreateProductionRecordsAsync(new List<CreateProductionRecordRequest>
        {
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "PipeBending", ManufacturingSpec = "219*8", SectionName = SectionKeys.OtherDeformation, SequenceNumber = 1, ExecDate = DateTime.Today, Weight = 100m },
            new() { Operator = "张三", ProductionBatchNo = "BATCH001", ProcessName = "PipeBending", ManufacturingSpec = "219*8", SectionName = SectionKeys.Pickle, SequenceNumber = 2, ExecDate = DateTime.Today, Weight = 100m }
        });

        results.Should().HaveCount(2);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == batch.Id)).Should().Be(2);
    }

    /// <summary>「其它变形」类生产模式（弯管）的 IProcessDefinitionService Mock</summary>
    private static IProcessDefinitionService CreatePipeBendingProcessDefMock()
    {
        var mock = new Mock<IProcessDefinitionService>();
        mock.Setup(x => x.GetSectionPrerequisiteMapAsync())
            .ReturnsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PipeBending"] = SectionKeys.OtherDeformation
            });
        mock.Setup(x => x.GetProcessNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PipeBending"] = "弯管"
            });
        return mock.Object;
    }

    // ========== 定尺数据跨批次查询（定尺数据独立页） ==========

    /// <summary>构造一条「定尺」生产记录 + 指定长度的若干定尺行</summary>
    private async Task<ProductionRecord> SeedCutLineRecordAsync(
        AppDbContext ctx, int batchId, string batchNo, DateTime execDate,
        decimal[] cutLengths, string? workOrderNo = "WO-001", string? salesOrderNo = "SO-001",
        string? operatorName = "李四", string? equipmentName = "2#切管机")
    {
        var pg = await SeedProcessGroupAsync(ctx, batchId);
        // 工单号/订单号不落定尺行（已改为实时 join 批次），此处改写到批次上
        var batch = await ctx.ProductionBatches.FirstAsync(b => b.Id == batchId);
        if (workOrderNo != null) batch.WorkOrderNo = workOrderNo;
        if (salesOrderNo != null) batch.SalesOrderNo = salesOrderNo;
        await ctx.SaveChangesAsync();
        var record = new ProductionRecord
        {
            ProductionBatchId = batchId,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec,
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 5,
            ExecDate = execDate,
            EquipmentName = equipmentName,
            Operator = operatorName,
            Shift = nameof(ShiftType.DayShift),
            Quantity = cutLengths.Length * 10,
            Weight = 1000m,
            ProductStatus = ProductStatuses.Finished,
            ProductionBatchNo = batchNo,
            TagNo = "TAG-1",
            PlantGrade = "304"
        };
        ctx.ProductionRecords.Add(record);
        await ctx.SaveChangesAsync();

        for (var i = 0; i < cutLengths.Length; i++)
        {
            ctx.ProductionRecordCutLines.Add(new ProductionRecordCutLine
            {
                ProductionRecordId = record.Id,
                FinishedCutLength = cutLengths[i],
                PostCutQuantity = 10,
                IsPreCut = false,
                SortOrder = i + 1,
                Remark = $"行{i + 1}",
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                ProductionBatchNo = batchNo
            });
        }
        await ctx.SaveChangesAsync();
        return record;
    }

    [Fact]
    public async Task GetAllCutLinesAsync_跨批次_返回全部定尺行并带父记录上下文()
    {
        var ctx = CreateDbContext();
        var batchA = await SeedBatchAsync(ctx, "BATCH-A");
        var batchB = await SeedBatchAsync(ctx, "BATCH-B");
        await SeedCutLineRecordAsync(ctx, batchA.Id, "BATCH-A", new DateTime(2026, 5, 1), [4000m, 6000m]);
        await SeedCutLineRecordAsync(ctx, batchB.Id, "BATCH-B", new DateTime(2026, 5, 2), [5000m]);
        var svc = CreateService(ctx);

        var result = await svc.GetAllCutLinesAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.TotalCount.Should().Be(3);
        result.Items.Should().HaveCount(3);

        var row = result.Items.Single(i => i.ProductionBatchNo == "BATCH-A" && i.FinishedCutLength == 4000m);
        row.ExecDate.Should().Be(new DateTime(2026, 5, 1));
        row.SectionName.Should().Be(SectionKeys.CutToLength);
        row.Operator.Should().Be("李四");
        row.EquipmentName.Should().Be("2#切管机");
        row.Shift.Should().Be(ShiftType.DayShift);
        row.WorkOrderNo.Should().Be("WO-001");
        row.SalesOrderNo.Should().Be("SO-001");
        row.ProductStatus.Should().Be(ProductStatuses.Finished);
        row.ProductionBatchId.Should().Be(batchA.Id);
    }

    [Fact]
    public async Task GetAllCutLinesAsync_关键词命中生产批号或工单号()
    {
        var ctx = CreateDbContext();
        var batchA = await SeedBatchAsync(ctx, "BATCH-A");
        var batchB = await SeedBatchAsync(ctx, "BATCH-B");
        await SeedCutLineRecordAsync(ctx, batchA.Id, "BATCH-A", DateTime.Today, [4000m], workOrderNo: "WO-AAA");
        await SeedCutLineRecordAsync(ctx, batchB.Id, "BATCH-B", DateTime.Today, [5000m], workOrderNo: "WO-BBB");
        var svc = CreateService(ctx);

        var byBatchNo = await svc.GetAllCutLinesAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "BATCH-B" });
        byBatchNo.TotalCount.Should().Be(1);
        byBatchNo.Items[0].WorkOrderNo.Should().Be("WO-BBB");

        var byWorkOrderNo = await svc.GetAllCutLinesAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "WO-AAA" });
        byWorkOrderNo.TotalCount.Should().Be(1);
        byWorkOrderNo.Items[0].ProductionBatchNo.Should().Be("BATCH-A");
    }

    [Fact]
    public async Task GetAllCutLinesAsync_执行日期区间过滤生效()
    {
        var ctx = CreateDbContext();
        var batchA = await SeedBatchAsync(ctx, "BATCH-A");
        var batchB = await SeedBatchAsync(ctx, "BATCH-B");
        await SeedCutLineRecordAsync(ctx, batchA.Id, "BATCH-A", new DateTime(2026, 5, 1), [4000m]);
        await SeedCutLineRecordAsync(ctx, batchB.Id, "BATCH-B", new DateTime(2026, 5, 20), [5000m]);
        var svc = CreateService(ctx);

        var result = await svc.GetAllCutLinesAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            ExecDateFrom = new DateTime(2026, 5, 10),
            ExecDateTo = new DateTime(2026, 5, 20)
        });

        result.TotalCount.Should().Be(1);
        result.Items[0].ProductionBatchNo.Should().Be("BATCH-B");
    }

    [Fact]
    public async Task GetAllCutLinesAsync_按成品切割长度排序_升降序()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-A");
        await SeedCutLineRecordAsync(ctx, batch.Id, "BATCH-A", DateTime.Today, [6000m, 4000m, 5000m]);
        var svc = CreateService(ctx);

        var asc = await svc.GetAllCutLinesAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            SortBy = "finishedcutlength",
            IsDescending = false
        });
        asc.Items.Select(i => i.FinishedCutLength).Should().Equal(4000m, 5000m, 6000m);

        var desc = await svc.GetAllCutLinesAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            SortBy = "finishedcutlength",
            IsDescending = true
        });
        desc.Items.Select(i => i.FinishedCutLength).Should().Equal(6000m, 5000m, 4000m);
    }

    [Fact]
    public async Task GetAllCutLinesAsync_成品切割长度区间过滤生效()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-A");
        await SeedCutLineRecordAsync(ctx, batch.Id, "BATCH-A", DateTime.Today, [4000m, 5000m, 6000m]);
        var svc = CreateService(ctx);

        var result = await svc.GetAllCutLinesAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            CutLengthFrom = 4500m,
            CutLengthTo = 5500m
        });

        result.TotalCount.Should().Be(1);
        result.Items[0].FinishedCutLength.Should().Be(5000m);
    }
}
