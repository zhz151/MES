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
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Services.Quality;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
// ⚠️ 命名空间 MES.Data.Entities.WorkOrder 与实体 WorkOrder 同名 → 用别名引用
using WorkOrderEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Tests.Services;

/// <summary>
/// 成品检验服务测试：CRUD、关键字搜索、日期筛选、批次调取、批量创建
/// </summary>
public class QualityInspectionRecordServiceTests : TestBase
{
    private QualityInspectionRecordService CreateService(AppDbContext ctx, IFixedLengthWorkOrderService? fixedLengthSvc = null)
        => CreateService(ctx, Mock.Of<IAttachmentStorage>(), fixedLengthSvc);

    private QualityInspectionRecordService CreateService(AppDbContext ctx, IAttachmentStorage storage,
        IFixedLengthWorkOrderService? fixedLengthSvc = null)
    {
        var workOrderExecMock = new Mock<IWorkOrderExecutionService>();
        var productionRecordMock = new Mock<IProductionRecordService>();
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(s => s.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        var processDefMock = new Mock<IProcessDefinitionService>();
        // 过程检验分支：冷轧/冷拔前置校验需返回键集合（默认空 = 不做前置校验）
        processDefMock.Setup(s => s.GetColdRollOrDrawKeysAsync())
            .ReturnsAsync(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        processDefMock.Setup(s => s.GetProcessNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
        // 2026-11-06 检验员必填后，批量创建会走「启用员工」校验；预置「张三」为有效操作人
        var operatorValidatorMock = new Mock<IOperatorNameValidator>();
        var activeEmployees = new ActiveEmployeeSet();
        activeEmployees.Names.Add("张三");
        operatorValidatorMock.Setup(s => s.LoadActiveAsync()).ReturnsAsync(activeEmployees);
        return new(ctx, Microsoft.Extensions.Logging.Abstractions.NullLogger<QualityInspectionRecordService>.Instance, workOrderExecMock.Object, fixedLengthSvc ?? CreateFixedLengthSvcMock(), new MemoryCache(new MemoryCacheOptions()), operatorValidatorMock.Object, storage, productionRecordMock.Object, configMock.Object, processDefMock.Object);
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

    /// <summary>
    /// 构造一个定尺长度集合可配置的 IFixedLengthWorkOrderService Mock。
    /// 默认返回空集合（等价于非定尺工单，跳过校验）。
    /// GetLengthsByWorkOrderNoAsync/GetLengthMapsAsync 用于「符合工单长度」匹配标识计算（WorkOrderNo=WO-001）。
    /// </summary>
    private static IFixedLengthWorkOrderService CreateFixedLengthSvcMock(params decimal[] lengths)
    {
        var set = new HashSet<decimal>(lengths);
        var mock = new Mock<IFixedLengthWorkOrderService>();
        mock.Setup(s => s.GetLengthsByWorkOrderNoAsync(It.IsAny<string>()))
            .ReturnsAsync(new HashSet<decimal>(set));
        mock.Setup(s => s.GetLengthMapsAsync())
            .ReturnsAsync(new FixedLengthLengthMaps
            {
                ByWorkOrderNo = { ["WO-001"] = new HashSet<decimal>(set) }
            });
        return mock.Object;
    }

    private async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo = "BATCH001", string lengthStatus = "NonFixed",
        int? currentValidQty = null, int? currentValidWeight = null,
        decimal? productUnitWeight = null, decimal? theoreticalUnitWeight = null,
        int? theoreticalOutputQty = null)
    {
        var batch = new ProductionBatch
        {
            TheoreticalOutputQty = theoreticalOutputQty,
            CurrentValidQty = currentValidQty,
            CurrentValidWeight = currentValidWeight,
            ProductUnitWeight = productUnitWeight,
            TheoreticalUnitWeight = theoreticalUnitWeight,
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
            LengthStatus = lengthStatus,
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

    private async Task<QualityInspectionRecord> SeedInspectionAsync(AppDbContext ctx, string batchNo = "BATCH001",
        string sectionKey = SectionKeys.Inspection, DateTime? date = null, string? processName = null)
    {
        var batch = await ctx.ProductionBatches.FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);
        if (batch == null) batch = await SeedBatchAsync(ctx, batchNo);

        var entity = new QualityInspectionRecord
        {
            SectionName = sectionKey,
            InspectionDate = date ?? DateTime.Today,
            ProductionBatchNo = batchNo,
            ProductionBatchId = batch.Id,
            ProcessName = processName, // 空=成检（保守口径）
            Quantity = 10,
            Weight = 1000,
            QualifiedQuantity = 9,
            DefectTotalQuantity = 1
        };
        ctx.QualityInspectionRecords.Add(entity);
        await ctx.SaveChangesAsync();
        return entity;
    }

    /// <summary>
    /// 为订单种下「定尺」项次（2026-11-13，B/C 档校验用）。
    /// InMemory 不校验外键，无需先建 SalesOrder；唯一索引 (SalesOrderId, Sequence) 用递增序号避开。
    /// </summary>
    private static async Task SeedOrderFixedLengthsAsync(AppDbContext ctx, string orderNumber = "SO-001",
        params decimal[] lengths)
    {
        var seq = 1;
        foreach (var len in lengths)
        {
            ctx.OrderItems.Add(new OrderItem
            {
                SalesOrderId = 0,
                OrderNumber = orderNumber,
                Sequence = seq++,
                DeliveryDate = DateTime.Today,
                SettlementMethod = SettlementMethod.Weighing,
                PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                StandardGrade = "304",
                PlantGrade = "304",
                Density = 7.93m,
                OuterDiameter = 89m,
                WallThickness = 5m,
                Specification = "89x5",
                LengthStatus = LengthStatus.Fixed,
                MaxLength = len
            });
        }
        await ctx.SaveChangesAsync();
    }

    /// <summary>种子一个工单（2026-11-13，仅用于推导「定尺」默认值）</summary>
    private static async Task SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo = "WO-001",
        LengthStatus lengthStatus = LengthStatus.Fixed)
    {
        ctx.WorkOrders.Add(new WorkOrderEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-001",
            OrderItemIds = "1",
            CombinedItemNos = "1",
            Salesman = "张三",
            StandardCode = "GB/T 14976",
            PlantGrade = "304",
            Specification = "219*8",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            LengthStatus = lengthStatus,
            RowVersion = new byte[8]
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>「成检」生产模式名称（成检判定的唯一依据）</summary>
    private const string FormalProcessName = ProcessKeys.AdditionalFinalInspection;

    /// <summary>非「成检」生产模式名称（2026-11-01「预检」删除后，非成检行无成检类型）</summary>
    private const string NonFinalProcessName = ProcessKeys.RoughTubeProcessing;

    private static string ProcessNameOf(InspectionStage stage)
        => stage == InspectionStage.FormalInspection ? FormalProcessName : NonFinalProcessName;

    /// <summary>
    /// 构造批次的生产模式行（2026-10-18 起成品检验记录的唯一归属；成检由生产模式名称推导）
    /// </summary>
    private async Task<ProcessGroup> SeedProcessModeAsync(AppDbContext ctx, ProductionBatch batch, InspectionStage stage = InspectionStage.FormalInspection)
        => await SeedProcessGroupAsync(ctx, batch, ProcessNameOf(stage));

    /// <summary>构造一条生产模式行（2026-10-18 起成品检验记录的唯一归属）</summary>
    private static async Task<ProcessGroup> SeedProcessGroupAsync(AppDbContext ctx, ProductionBatch batch, string processName,
        int sequenceNumber = 1, int? cuttingTreatment = null, bool withSection = false)
    {
        var group = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessName = processName,
            SequenceNumber = sequenceNumber,
            CuttingTreatment = cuttingTreatment,
            // 工段全空的生产模式不参与递减道次计算
            ColdRolling = withSection ? 1 : null
        };
        ctx.ProcessGroups.Add(group);
        await ctx.SaveChangesAsync();
        return group;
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
        result.Items[0].ProductionBatchNo.Should().Be("BATCH001");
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
        await SeedInspectionAsync(ctx, date: new DateTime(2024, 1, 15));
        await SeedInspectionAsync(ctx, date: new DateTime(2024, 2, 20));
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            InspectionDateFrom = new DateTime(2024, 2, 1),
            InspectionDateTo = new DateTime(2024, 2, 28)
        });

        result.Items.Should().HaveCount(1);
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(id);

        result.Should().NotBeNull();
        result!.ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task GetByIdAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(999);

        result.Should().BeNull();
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            Weight = 2000,
            QualifiedQuantity = 18,
            DefectTotalQuantity = 2
        });

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().Be("BATCH001");
        result.Quantity.Should().Be(20);

        var saved = await ctx.QualityInspectionRecords.FirstAsync();
        saved.Quantity.Should().Be(20);
    }

    [Fact]
    public async Task CreateAsync_成品检验_执行序号取生产模式检验项步骤号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var mode = await SeedProcessModeAsync(ctx, batch);
        mode.HydrostaticPressure = 3;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.HydrostaticPressure),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 10,
            QualifiedQuantity = 10
        });

        // 检验项已与生产工段并级：不限过程检验，成品检验同样取生产模式行内的步骤号
        result.SequenceNumber.Should().Be(3);
        var saved = await ctx.QualityInspectionRecords.FirstAsync();
        saved.SequenceNumber.Should().Be(3);
    }

    [Fact]
    public async Task CreateAsync_成品检验_制造规格与产类按生产模式填充()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);              // Specification = "219*8"
        var mode = await SeedProcessModeAsync(ctx, batch);  // 成检行
        mode.ManufacturingSpec = "219*8";                   // 成检制造规格 == 批次成品规格
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = "VisualInspection",   // 成品检验项枚举名（工段键同名常量仅存在于 InspectionItem 侧）
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 10,
            QualifiedQuantity = 10
        });

        // 2026-11-03：成品检验不再是 null，制造规格取生产模式快照、产类判为「成品」
        result.ManufacturingSpec.Should().Be("219*8");
        result.ProductStatus.Should().Be(ProductStatuses.Finished);

        var saved = await ctx.QualityInspectionRecords.FirstAsync();
        saved.ManufacturingSpec.Should().Be("219*8");
        saved.ProductStatus.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public async Task CreateAsync_定尺长度_既不属于工单也不属于订单_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m); // 订单定尺族（不含 6000）
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000"
        });

        // C 档：不符合批次所属订单的定尺长度 → 未强制提交时阻断
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度(6000)不符合批次所属订单(SO-001)的定尺长度，请确认后强制提交*");
    }

    [Fact]
    public async Task CreateAsync_定尺长度在集合_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "4000"
        });

        // A 档：属于该批次工单的定尺长度 → 直接放行
        result.Should().NotBeNull();
        result.IsFixedLength.Should().BeTrue();
        result.FixedLength.Should().Be("4000");
    }

    [Fact]
    public async Task CreateAsync_订单非定尺_不允许提交定尺长度()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "NonFixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock()); // 订单下无定尺族项次

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task CreateAsync_订单非定尺_强制提交也阻断()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "NonFixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000",
            ForceSubmit = true
        });

        // 订单非定尺属硬阻断，ForceSubmit 不豁免（Q6）
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task CreateAsync_定尺工单未填定尺长度_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺为「是」，定尺长度不能为空*");
    }

    [Fact]
    public async Task CreateAsync_定尺为是未填定尺长度_强制提交也阻断()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            ForceSubmit = true
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺为「是」，定尺长度不能为空*");
    }

    [Fact]
    public async Task CreateAsync_定尺长度_既不属于工单也不属于订单_强制提交_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000",
            ForceSubmit = true
        });

        result.FixedLength.Should().Be("6000");
    }

    [Fact]
    public async Task CreateAsync_定尺长度属订单不属工单_未强制提交_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 6000m); // 订单含 6000
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m)); // 工单不含 6000

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000"
        });

        // B 档：属于订单、不属于工单 → 提醒后可强制提交
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度(6000)不属于该工单(WO-001)的定尺长度（属于订单定尺长度），请确认后强制提交*");
    }

    [Fact]
    public async Task CreateAsync_定尺长度属订单不属工单_强制提交_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 6000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000",
            ForceSubmit = true
        });

        result.FixedLength.Should().Be("6000");
    }

    [Fact]
    public async Task CreateAsync_检验项挂非成检生产模式_定尺为否时定尺长度置空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        var group = await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            // 水压虽为检验项，但记录类型只看生产模式：挂在非成检行即过程检验（2026-11-03）
            SectionName = nameof(SectionKeys.HydrostaticPressure),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = group.Id,
            ManufacturingSpec = "219*8",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = false,
            FixedLength = "6000" // 定尺 = 否 → 写入侧清空
        });

        result.Should().NotBeNull();
        result.ProcessName.Should().Be(NonFinalProcessName);
        result.IsFixedLength.Should().BeFalse();
        result.FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_过程检验定尺为是_保存定尺长度且不做归属校验()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        var group = await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        // 工单 / 订单均给不出 5000，过程检验不做 A/B/C 归属校验 → 仍应保存成功
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.HydrostaticPressure),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = group.Id,
            ManufacturingSpec = "219*8",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "5000"
        });

        result.ProcessName.Should().Be(NonFinalProcessName);
        result.IsFixedLength.Should().BeTrue();
        result.FixedLength.Should().Be("5000");
    }

    [Fact]
    public async Task CreateAsync_定尺长度格式不正确_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "abc"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度格式不正确(abc)*");
    }

    [Fact]
    public async Task CreateAsync_批号不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "NOT-EXIST-001",
            Quantity = 10,
            QualifiedQuantity = 10,
            Inspector = "张三"
        });

        // 2026-11-06：批号不存在一律硬阻断，不再静默建出孤儿记录
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*生产批号 NOT-EXIST-001 不存在*");
    }

    [Fact]
    public async Task CreateAsync_检验员为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 10,
            QualifiedQuantity = 10,
            Inspector = "  "
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*检验员不能为空*");
    }

    [Fact]
    public async Task CreateAsync_成检支数超过理论成品支3倍_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, theoreticalOutputQty: 10);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 31,
            QualifiedQuantity = 31,
            Inspector = "张三"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*检验支数(31)不能大于本批次理论成品支(10)的3倍(30)*");
    }

    [Fact]
    public async Task CreateAsync_成检支数等于理论成品支3倍_允许提交()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, theoreticalOutputQty: 10);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 30,
            QualifiedQuantity = 30,
            Inspector = "张三"
        });

        result.Quantity.Should().Be(30);
    }

    [Fact]
    public async Task CreateAsync_工单及订单均无定尺长度明细_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        // 批次既无源订单、工单也查不到定尺明细 → 判据不可用，硬阻断
        var batch = await SeedBatchAsync(ctx, lengthStatus: "MultiFixed");
        await SeedProcessModeAsync(ctx, batch);
        batch.SalesOrderNo = "";
        batch.WorkOrderNo = WorkOrderNoSentinel.NotWorkOrder;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 10,
            QualifiedQuantity = 10,
            IsFixedLength = true,
            FixedLength = "6000",
            Inspector = "张三"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*工单与订单均无定尺长度明细，不允许提交定尺长度*");
    }

    [Fact]
    public async Task CreateAsync_工单有定尺明细但订单非定尺_仍硬阻断()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        // 订单下无定尺族项次（⑤ 先于 A/B/C 生效，工单有长度也不放行）
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 10,
            QualifiedQuantity = 10,
            IsFixedLength = true,
            FixedLength = "6000",
            Inspector = "张三"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task CreateAsync_批次无生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx); // 批次无生产模式行
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*无生产模式*");
    }

    [Fact]
    public async Task CreateAsync_支数不平衡_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 18
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*检验支数(20) ≠ 流转支数(18) + 严重次品支(0) = 18*");
    }

    [Fact]
    public async Task CreateAsync_严重次品支与让步支数_平衡校验通过并落库()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        // 检验支数 20 = 流转 18（含让步 1）+ 严重次品支 2
        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 18,
            ConcessionQuantity = 1,
            ConcessionDescription = "客户同意让步接收",
            DefectTotalQuantity = 2,
            DefectDescription = "表面划伤",
            Remark = "首检验证"
        });

        result.Should().NotBeNull();
        var entity = await ctx.QualityInspectionRecords.FirstAsync();
        entity.QualifiedQuantity.Should().Be(18);
        entity.ConcessionQuantity.Should().Be(1);
        entity.ConcessionDescription.Should().Be("客户同意让步接收");
        entity.DefectTotalQuantity.Should().Be(2);
        entity.DefectDescription.Should().Be("表面划伤");
        entity.Remark.Should().Be("首检验证");
    }

    [Fact]
    public async Task CreateAsync_让步支数大于流转支数_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 18,
            ConcessionQuantity = 19,
            DefectTotalQuantity = 2
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*让步支数(19)不能大于流转支数(18)*");
    }

    [Fact]
    public async Task CreateAsync_指定生产模式行不属于该批次_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch); // 生产模式只有「成检」行
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            ProcessGroupId = 9999 // 该批次下不存在
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*生产模式行不存在或不属于该批次*");
    }

    [Fact]
    public async Task CreateAsync_指定生产模式行_成功挂载()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var mode = await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            ManufacturingSpec = "219*8", // 表检挂非成检行 = 过程检验，制造规格必填
            ProcessGroupId = mode.Id // 指定非「成检」行 → 过程检验
        });

        result.ProcessGroupId.Should().Be(mode.Id);
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 15,
            QualifiedQuantity = 14,
            DefectTotalQuantity = 1
        });

        result.Quantity.Should().Be(15);
        result.QualifiedQuantity.Should().Be(14);
        result.DefectTotalQuantity.Should().Be(1);
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateQualityInspectionRecordRequest { InspectionDate = DateTime.Today });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_定尺长度_既不属于工单也不属于订单_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedInspectionAsync(ctx);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0, // 支数平衡：检验支数 = 流转支数 + 严重次品支
            IsFixedLength = true,
            FixedLength = "6000"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度(6000)不符合批次所属订单(SO-001)的定尺长度，请确认后强制提交*");
    }

    [Fact]
    public async Task UpdateAsync_定尺为是未填定尺长度_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺为「是」，定尺长度不能为空*");
    }

    [Fact]
    public async Task UpdateAsync_定尺为是未填定尺长度_强制提交也阻断()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            ForceSubmit = true
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺为「是」，定尺长度不能为空*");
    }

    [Fact]
    public async Task UpdateAsync_定尺长度不符合订单_强制提交_成功更新()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedInspectionAsync(ctx);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "6000",
            ForceSubmit = true
        });

        result.FixedLength.Should().Be("6000");
    }

    [Fact]
    public async Task UpdateAsync_定尺长度属订单不属工单_未强制提交_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedInspectionAsync(ctx);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 6000m);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "6000"
        });

        // B 档：属于订单、不属于工单 → 提醒后可强制提交
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度(6000)不属于该工单(WO-001)的定尺长度（属于订单定尺长度），请确认后强制提交*");
    }

    [Fact]
    public async Task UpdateAsync_订单非定尺_不允许提交定尺长度()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx); // 非定尺批次，订单下无定尺族项次
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "6000"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task UpdateAsync_订单非定尺_强制提交也阻断()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "6000",
            ForceSubmit = true
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task UpdateAsync_存量定尺长度带mm_编辑时归一为纯数值()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 6000m);
        var existing = await SeedInspectionAsync(ctx);
        existing.IsFixedLength = true;
        existing.FixedLength = "6000mm"; // 存量历史值（2026-11-06 之前允许带单位）
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        // 未显式传 FixedLength → 沿用存量值，先归一（"6000mm" → "6000"）再校验，不应被格式校验拦下
        var result = await svc.UpdateAsync(existing.Id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0
        });

        result.FixedLength.Should().Be("6000");
    }

    [Fact]
    public async Task UpdateAsync_定尺长度传mm后缀_视为格式不正确()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        var existing = await SeedInspectionAsync(ctx);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        var act = () => svc.UpdateAsync(existing.Id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "6000mm"
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度格式不正确(6000mm)*");
    }

    [Fact]
    public async Task UpdateAsync_检验项挂非成检生产模式_定尺为否时定尺长度置空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        // 记录类型只看生产模式：检验项挂非成检行即过程检验（2026-11-03）
        await SeedInspectionAsync(ctx, sectionKey: SectionKeys.HydrostaticPressure, processName: NonFinalProcessName);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0, // 支数平衡：检验支数 = 流转支数 + 严重次品支
            IsFixedLength = false,
            FixedLength = "6000" // 定尺 = 否 → 写入侧清空
        });

        result.Should().NotBeNull();
        result.IsFixedLength.Should().BeFalse();
        result.FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_过程检验定尺为是_保存定尺长度且不做归属校验()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        await SeedInspectionAsync(ctx, sectionKey: SectionKeys.HydrostaticPressure, processName: NonFinalProcessName);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        // 5000 既不在工单也不在订单，过程检验不做 A/B/C 归属校验 → 直接保存
        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = true,
            FixedLength = "5000"
        });

        result.IsFixedLength.Should().BeTrue();
        result.FixedLength.Should().Be("5000");
    }

    [Fact]
    public async Task UpdateAsync_定尺由是改为否_定尺长度被清空()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 6000m);
        var existing = await SeedInspectionAsync(ctx);
        existing.IsFixedLength = true;
        existing.FixedLength = "6000";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(6000m));

        var result = await svc.UpdateAsync(existing.Id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0,
            IsFixedLength = false,
            FixedLength = "6000" // 定尺 = 否 → 忽略并清空
        });

        result.IsFixedLength.Should().BeFalse();
        result.FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_不改生产模式_保持正式成检()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        await SeedInspectionAsync(ctx); // 生产模式名称为空 → 正式成检（保守口径）
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0 // 支数平衡：检验支数 = 流转支数 + 严重次品支
        });

        result.ProcessName.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_指定生产模式行不属于该批次_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10,
            DefectTotalQuantity = 0, // 支数平衡：检验支数 = 流转支数 + 严重次品支
            ProcessGroupId = 9999
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*生产模式行不存在或不属于该批次*");
    }

    [Fact]
    public async Task UpdateAsync_不传生产模式_保留原值()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = FormalProcessName,
            Quantity = 10,
            QualifiedQuantity = 10
        });
        await ctx.SaveChangesAsync();
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateQualityInspectionRecordRequest
        {
            InspectionDate = DateTime.Today,
            Quantity = 10,
            QualifiedQuantity = 10
        });

        result.ProcessName.Should().Be(FormalProcessName);
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_成功批量创建()
    {
        var ctx = CreateDbContext();
        var b1 = await SeedBatchAsync(ctx, "BATCH001");
        var b2 = await SeedBatchAsync(ctx, "BATCH002");
        await SeedProcessModeAsync(ctx,b1);
        await SeedProcessModeAsync(ctx,b2);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10 },
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.HydrostaticPressure), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH002", Quantity = 20, QualifiedQuantity = 20 }
        });

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task BatchCreateAsync_同日期同项目同操作人_不同定尺长度_允许并存()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "4000" },
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "8000" }
        });

        result.Should().HaveCount(2);
        (await ctx.QualityInspectionRecords.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task BatchCreateAsync_同日期同项目同操作人_相同定尺长度_报重复()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "4000" },
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "4000" }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*与本次提交中其他行的日期/批次/检验项目/操作人/定尺长度重复*");
    }

    [Fact]
    public async Task BatchCreateAsync_成品检验_执行序号取生产模式检验项步骤号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        var mode = await SeedProcessModeAsync(ctx, batch);
        mode.Endoscopy = 2;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Endoscopy), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10 }
        });

        result.Should().HaveCount(1);
        result[0].SequenceNumber.Should().Be(2);
        var saved = await ctx.QualityInspectionRecords.FirstAsync();
        saved.SequenceNumber.Should().Be(2);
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
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "NONEXISTENT" }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task BatchCreateAsync_定尺长度_既不属于工单也不属于订单_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        await SeedProcessModeAsync(ctx, batch); // 正式成检生产模式行
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "6000" }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*第1行：定尺长度(6000)不符合批次所属订单(SO-001)的定尺长度，请确认后强制提交*");
    }

    [Fact]
    public async Task BatchCreateAsync_定尺为是未填定尺长度_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*第1行：定尺为「是」，定尺长度不能为空*");
    }

    [Fact]
    public async Task BatchCreateAsync_订单非定尺_不允许提交定尺长度()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "NonFixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock()); // 订单下无定尺族项次

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "6000" }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*第1行：订单(SO-001)非定尺，不允许提交定尺长度*");
    }

    [Fact]
    public async Task BatchCreateAsync_定尺长度不符合订单_强制提交_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = true, FixedLength = "6000", ForceSubmit = true }
        });

        result.Should().HaveCount(1);
        result[0].FixedLength.Should().Be("6000");
    }

    [Fact]
    public async Task BatchCreateAsync_检验项挂非成检生产模式_定尺为否时定尺长度置空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001", "Fixed");
        var group = await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            // 记录类型只看生产模式：检验项挂非成检行即过程检验（2026-11-03）
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.HydrostaticPressure), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", ProcessGroupId = group.Id, ManufacturingSpec = "219*8", Quantity = 10, QualifiedQuantity = 10, IsFixedLength = false, FixedLength = "6000" }
        });

        result.Should().HaveCount(1);
        result[0].ProcessName.Should().Be(NonFinalProcessName);
        result[0].IsFixedLength.Should().BeFalse();
        result[0].FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task BatchCreateAsync_批次无生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "BATCH001"); // 批次无生产模式行
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10 }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*无生产模式*");
    }

    [Fact]
    public async Task BatchCreateAsync_指定生产模式行不属于该批次_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.Inspection), InspectionDate = DateTime.Today, ProductionBatchNo = "BATCH001", Quantity = 10, QualifiedQuantity = 10, ProcessGroupId = 9999 }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*第1行：生产模式行不存在或不属于批次*");
    }

    // ========== LookupBatchAsync ==========

    [Fact]
    public async Task LookupBatchAsync_存在_返回批次信息()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.ProductionBatchId.Should().Be(batch.Id);
        result.ProcessModes.Should().ContainSingle(m => m.IsFinalInspectionMode);
    }

    [Fact]
    public async Task LookupBatchAsync_无生产模式_可选列表为空()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx); // 批次无生产模式行
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.ProcessModes.Should().BeEmpty();
    }

    [Fact]
    public async Task LookupBatchAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("NONEXISTENT");

        result.Should().BeNull();
    }

    [Fact]
    public async Task LookupBatchAsync_带出工单定尺长度集合_升序()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "MultiFixed");
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(8000m, 4000m));

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        // 集合非空 = 工单为「定尺 / 多种定尺」；升序下发供前端展示与校验
        result!.FixedLengths.Should().Equal(4000m, 8000m);
    }

    [Fact]
    public async Task LookupBatchAsync_非定尺工单_定尺长度集合为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock());

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.FixedLengths.Should().BeEmpty();
    }

    [Fact]
    public async Task LookupBatchAsync_带出订单定尺长度集合_去重升序()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 8000m, 4000m, 8000m);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.OrderFixedLengths.Should().Equal(4000m, 8000m);
    }

    [Fact]
    public async Task LookupBatchAsync_定尺族工单_默认定尺为是()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "MultiFixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedWorkOrderAsync(ctx, "WO-001", LengthStatus.MultiFixed);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.IsFixedLengthDefault.Should().BeTrue();
    }

    [Fact]
    public async Task LookupBatchAsync_非定尺工单_默认定尺为否()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessModeAsync(ctx, batch);
        await SeedWorkOrderAsync(ctx, "WO-001", LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.IsFixedLengthDefault.Should().BeFalse();
    }

    [Fact]
    public async Task LookupBatchAsync_空参数_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("");

        result.Should().BeNull();
    }

    // ========== 本道次单支重（2026-11-06） ==========
    // 口径：非成检 = 本道次做完后理论重量 ÷ 本道次支数（含本模式断切倍率）；
    //       成检 = 成品单支重（ProductUnitWeight ?? TheoreticalUnitWeight）。
    //       损耗率取默认 0.025（config mock 返回空字典）。

    [Fact]
    public async Task LookupBatchAsync_非成检模式_单支重取本道次做完后重量除本道次支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, currentValidQty: 100, currentValidWeight: 10000);
        await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName, sequenceNumber: 1, withSection: true);
        // 冷轧带断切倍率 2：支数 100×2=200，做完后重量 10000×(1−2×0.025)=9500 → 47.5
        await SeedProcessGroupAsync(ctx, batch, ProcessKeys.ColdRoll60,
            sequenceNumber: 2, cuttingTreatment: 2, withSection: true);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        var modes = result!.ProcessModes.OrderBy(m => m.ProcessGroupId).ToList();
        modes.Should().HaveCount(2);
        modes[0].SectionUnitWeight.Should().Be(97.5m);  // 9750 ÷ 100（做完后已扣本道损耗）
        modes[1].SectionUnitWeight.Should().Be(47.5m);  // 9500 ÷ 200
    }

    [Fact]
    public async Task LookupBatchAsync_成检模式_单支重取成品单支重并回落理论单支重()
    {
        var ctx = CreateDbContext();
        var b1 = await SeedBatchAsync(ctx, "BATCH001", productUnitWeight: 12.5m, theoreticalUnitWeight: 11m);
        await SeedProcessGroupAsync(ctx, b1, FormalProcessName, withSection: true);
        var b2 = await SeedBatchAsync(ctx, "BATCH002", theoreticalUnitWeight: 11m);
        await SeedProcessGroupAsync(ctx, b2, FormalProcessName, withSection: true);
        var svc = CreateService(ctx);

        var r1 = await svc.LookupBatchAsync("BATCH001");
        var r2 = await svc.LookupBatchAsync("BATCH002");

        r1!.ProcessModes.Single().IsFinalInspectionMode.Should().BeTrue();
        r1.ProcessModes.Single().SectionUnitWeight.Should().Be(12.5m); // 优先成品单支重
        r2!.ProcessModes.Single().SectionUnitWeight.Should().Be(11m);  // 回落理论单支重
    }

    [Fact]
    public async Task CreateAsync_未传重量_按本模式单支重乘检验支数兜底()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, currentValidQty: 100, currentValidWeight: 10000);
        // 冷拔：断切倍率 2 → 200 支；做完后 10000×(1−0.025)=9750 → 单支重 48.75
        var group = await SeedProcessGroupAsync(ctx, batch, ProcessKeys.ColdDraw,
            sequenceNumber: 1, cuttingTreatment: 2, withSection: true);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.HydrostaticPressure),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = group.Id,
            ManufacturingSpec = "219*8",
            Quantity = 20,
            QualifiedQuantity = 20
        });

        result.Weight.Should().Be(975m); // 48.75 × 20
    }

    [Fact]
    public async Task BatchCreateAsync_多行不同模式_各按本模式单支重折算重量()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, currentValidQty: 100, currentValidWeight: 10000);
        var m1 = await SeedProcessGroupAsync(ctx, batch, NonFinalProcessName, sequenceNumber: 1, withSection: true);
        var m2 = await SeedProcessGroupAsync(ctx, batch, ProcessKeys.ColdDraw,
            sequenceNumber: 2, cuttingTreatment: 2, withSection: true);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateQualityInspectionRecordRequest>
        {
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.HydrostaticPressure), InspectionDate = DateTime.Today,
                ProductionBatchNo = "BATCH001", ProcessGroupId = m1.Id, ManufacturingSpec = "219*8",
                Quantity = 10, QualifiedQuantity = 10 },
            new() { Inspector = "张三", SectionName = nameof(SectionKeys.HydrostaticPressure), InspectionDate = DateTime.Today,
                ProductionBatchNo = "BATCH001", ProcessGroupId = m2.Id, ManufacturingSpec = "219*8",
                Quantity = 10, QualifiedQuantity = 10 }
        });

        result.Should().HaveCount(2);
        result.Single(r => r.ProcessGroupId == m1.Id).Weight.Should().Be(975m);  // 97.5 × 10
        result.Single(r => r.ProcessGroupId == m2.Id).Weight.Should().Be(475m);  // 47.5 × 10
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        await SeedInspectionAsync(ctx);
        var id = await ctx.QualityInspectionRecords.Select(f => f.Id).FirstAsync();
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

    // ========== B10/B11 专项测试 ==========

    [Fact]
    public async Task GetAllAsync_按更新时间排序_成功()
    {
        var ctx = CreateDbContext();
        // 第一条记录的 UpdatedTime 默认会被设为当前时间
        var i1 = await SeedInspectionAsync(ctx, batchNo: "BATCH001");
        // 等待短暂时间再创建第二条，确保 UpdatedTime 不同
        await Task.Delay(100);
        await SeedInspectionAsync(ctx, batchNo: "BATCH002");
        var svc = CreateService(ctx);

        // 降序：最新的在前
        var resultAsc = await svc.GetAllAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "updatedtime", IsDescending = false });

        resultAsc.Items.Should().HaveCount(2);
        resultAsc.Items[0].Id.Should().Be(i1.Id);
    }

    [Fact]
    public async Task GetAllAsync_关键词搜索炉号_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        batch.SourceHeatNo = "FUR-001";
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch.Id,
            Quantity = 10,
            Weight = 1000
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "FUR-001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].FurnaceNo.Should().Be("FUR-001");
    }

    [Fact]
    public async Task GetAllAsync_关键词搜索不合格描述_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch.Id,
            Quantity = 10,
            Weight = 1000,
            DefectDescription = "测试备注"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "测试备注" });

        result.Items.Should().HaveCount(1);
        result.Items[0].DefectDescription.Should().Be("测试备注");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetAllAsync_Filters_BatchNoContains_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch1 = await SeedBatchAsync(ctx, "BATCH001");
        var batch2 = await SeedBatchAsync(ctx, "BATCH002");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch1.Id,
            Quantity = 10
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH002",
            ProductionBatchId = batch2.Id,
            Quantity = 20
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProductionBatchNo", Operator = "contains", Value = "BATCH001" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task GetAllAsync_Filters_Keyword_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch.Id,
            Quantity = 10,
            Inspector = "操作员A"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Keyword = "操作员A"
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].Inspector.Should().Be("操作员A");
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
                new() { Field = "ProductionBatchNo", Operator = "contains", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var batch1 = await SeedBatchAsync(ctx, "BATCH001");
        var batch2 = await SeedBatchAsync(ctx, "BATCH002");
        batch2.PlantGrade = "316L";
        // 2026-11-01：工厂牌号为记录自身快照列（不再 join 生产批次）→ 筛选上下文取自快照
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch1.Id,
            PlantGrade = batch1.PlantGrade,
            Quantity = 10
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH002",
            ProductionBatchId = batch2.Id,
            PlantGrade = batch2.PlantGrade,
            Quantity = 20
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProductionBatchNo");
        contexts["ProductionBatchNo"].Should().BeEquivalentTo(new[] { "BATCH001", "BATCH002" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("PlantGrade");
        contexts["PlantGrade"].Should().BeEquivalentTo(new[] { "304", "316L" }, opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().BeEmpty();
        contexts["PlantGrade"].Should().BeEmpty();
        contexts.Should().NotContainKey("ManufacturingItem");
    }

    [Fact]
    public async Task GetFilterContextsAsync_Nullable字段排除null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            ProductionBatchId = batch.Id,
            Quantity = 10
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().HaveCount(1);
        contexts["TagNo"].Should().BeEmpty();
    }

    // ========== GetHealthSummaryAsync ==========

    [Fact]
    public async Task GetHealthSummaryAsync_未挂生产模式_列出生产批号()
    {
        var ctx = CreateDbContext();

        // 批次1：一条挂生产模式行（正常），一条未挂（未关联生产模式）
        var batch1 = await SeedBatchAsync(ctx, "BATCH001");
        var mode1 = await SeedProcessModeAsync(ctx, batch1);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch1.ProductionBatchNo,
            ProductionBatchId = batch1.Id,
            ProcessGroupId = mode1.Id,
            ProcessName = mode1.ProcessName,
            Quantity = 10
        });
        await ctx.SaveChangesAsync();
        await AddQualityInspectionRecord(ctx, batch1, (InspectionStage?)null); // 未挂生产模式行

        // 批次2：正常挂生产模式行
        var batch2 = await SeedBatchAsync(ctx, "BATCH002");
        var mode2 = await SeedProcessModeAsync(ctx, batch2);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch2.ProductionBatchNo,
            ProductionBatchId = batch2.Id,
            ProcessGroupId = mode2.Id,
            ProcessName = mode2.ProcessName,
            Quantity = 10
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var summary = await svc.GetHealthSummaryAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        summary.TotalCount.Should().Be(3);
        summary.MissingProcessModeBatchNos.Should().Contain("BATCH001");
        summary.MissingProcessModeCount.Should().Be(1);
        summary.NormalCount.Should().Be(2);
    }

    [Fact]
    public async Task CreateAsync_正式成检定尺_长度不属本工单号也不属订单_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, lengthStatus: "Fixed");
        await SeedProcessModeAsync(ctx, batch);
        await SeedOrderFixedLengthsAsync(ctx, "SO-001", 4000m, 8000m);
        var svc = CreateService(ctx, CreateFixedLengthSvcMock(4000m, 8000m));

        var act = () => svc.CreateAsync(new CreateQualityInspectionRecordRequest
        {
            Inspector = "张三",
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Quantity = 20,
            QualifiedQuantity = 20,
            IsFixedLength = true,
            FixedLength = "6000" // 工单与订单定尺集合均不含 → C 档提示
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺长度(6000)不符合批次所属订单(SO-001)的定尺长度，请确认后强制提交*");
    }

    // ========== 成检量汇总（近日/月度，按检验项目统计，全部成品检验记录合并） ==========

    private static QualityInspectionRecentSummaryRowDto Row(List<QualityInspectionRecentSummaryRowDto> rows, string item)
        => rows.Single(r => r.InspectionItem == item);

    private static QualityInspectionMonthlySummaryRowDto Row(List<QualityInspectionMonthlySummaryRowDto> rows, string item)
        => rows.Single(r => r.InspectionItem == item);

    [Fact]
    public async Task GetRecentSummaryAsync_按检验项目聚合_今日前3日前6日_合计_全部合并()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var today = DateTime.Today;
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.PMIInspection, today, 1000m, InspectionStage.FormalInspection);         // 今日 PMI 成检
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.Inspection, today.AddDays(-1), 2000m, null);                      // 昨天 表检（前3日+前6日窗口）
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.Inspection, today.AddDays(-4), 3000m, null);                              // 今天-4 表检（前6日窗口，非前3日）

        var svc = CreateService(ctx);
        var rows = await svc.GetRecentSummaryAsync();

        Row(rows, "PMI").TodayWeight.Should().Be(1000m);
        Row(rows, "表检").Last3DaysWeight.Should().Be(2000m);
        Row(rows, "表检").Last7DaysWeight.Should().Be(5000m);
        Row(rows, "合计").TodayWeight.Should().Be(1000m);
        Row(rows, "合计").Last3DaysWeight.Should().Be(2000m);
        Row(rows, "合计").Last7DaysWeight.Should().Be(5000m);
    }

    [Fact]
    public async Task GetRecentSummaryAsync_整行全0检验项目隐藏_仅保留合计()
    {
        var ctx = CreateDbContext();
        // 无任何成品检验记录 → 全部检验项目行全 0，应默认隐藏，仅保留合计行
        var svc = CreateService(ctx);
        var rows = await svc.GetRecentSummaryAsync();

        rows.Count.Should().Be(1);
        rows[0].InspectionItem.Should().Be("合计");
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_按本年月份聚合_全部合并_合计()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var year = DateTime.Today.Year;
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.PMIInspection, new DateTime(year, 1, 15), 1000m, InspectionStage.FormalInspection);
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.Inspection, new DateTime(year, 6, 10), 2000m, null);
        await AddQualityInspectionRecord(ctx, batch, SectionKeys.Inspection, new DateTime(year, 12, 5), 3000m, null);

        var svc = CreateService(ctx);
        var rows = await svc.GetMonthlySummaryAsync();

        Row(rows, "PMI").MonthlyWeights[0].Should().Be(1000m);   // 1月
        Row(rows, "表检").MonthlyWeights[5].Should().Be(2000m);      // 6月
        Row(rows, "表检").MonthlyWeights[11].Should().Be(3000m);     // 12月
        Row(rows, "合计").MonthlyWeights[0].Should().Be(1000m);
        Row(rows, "合计").MonthlyWeights[5].Should().Be(2000m);
        Row(rows, "合计").MonthlyWeights[11].Should().Be(3000m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_整行全0检验项目隐藏_仅保留合计()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var rows = await svc.GetMonthlySummaryAsync();

        rows.Count.Should().Be(1);
        rows[0].InspectionItem.Should().Be("合计");
    }

    private async Task AddQualityInspectionRecord(AppDbContext ctx, ProductionBatch batch, string sectionKey,
        DateTime inspectionDate, decimal weight, InspectionStage? stage)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = sectionKey,
            InspectionDate = inspectionDate,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = stage.HasValue ? ProcessNameOf(stage.Value) : null,
            Weight = (int)weight,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AddQualityInspectionRecord(AppDbContext ctx, ProductionBatch batch, InspectionStage? stage)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = stage.HasValue ? ProcessNameOf(stage.Value) : null,
            Quantity = 10
        });
        await ctx.SaveChangesAsync();
    }

    // ========== 照片附件 ==========

    /// <summary>播种一条成品检验记录并返回其 Id</summary>
    private async Task<int> SeedQualityInspectionRecordIdAsync(AppDbContext ctx)
    {
        var batch = await SeedBatchAsync(ctx);
        await AddQualityInspectionRecord(ctx, batch, null);
        return await ctx.QualityInspectionRecords.AsNoTracking().Select(r => r.Id).FirstAsync();
    }

    [Fact]
    public async Task AddAttachmentAsync_落库并记录大小()
    {
        var ctx = CreateDbContext();
        var storage = CreateStorageMock();
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
        var id = await SeedQualityInspectionRecordIdAsync(ctx);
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
