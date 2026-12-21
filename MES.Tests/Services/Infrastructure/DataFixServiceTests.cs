using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Data;
using MES.Services.DataFix;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.WorkOrder;

namespace MES.Tests.Services;

/// <summary>
/// 数据修复服务测试：验证 FixAllAsync 各修复逻辑正确执行
/// </summary>
public class DataFixServiceTests : TestBase
{
    private DataFixService CreateService(AppDbContext ctx,
        IProductionRecordService? prodRecordMock = null,
        IPurchaseOrderService? purchaseMock = null,
        ISubcontractOrderService? subcontractMock = null,
        IWorkOrderExecutionService? workOrderExecutionMock = null)
    {
        prodRecordMock ??= new Mock<IProductionRecordService>().Object;
        purchaseMock ??= new Mock<IPurchaseOrderService>().Object;
        subcontractMock ??= new Mock<ISubcontractOrderService>().Object;
        workOrderExecutionMock ??= new Mock<IWorkOrderExecutionService>().Object;
        var loggerMock = new Mock<ILogger<DataFixService>>().Object;
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        return new DataFixService(ctx, prodRecordMock, purchaseMock, subcontractMock, loggerMock, configMock.Object,
            workOrderExecutionMock);
    }

    /// <summary>
    /// 种子一个最小 ProductionBatch（仅填必要字段）
    /// </summary>
    private async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo = "TEST-001")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = "WO-TEST",
            SalesOrderNo = "SO-TEST",
            ManufacturingItem = OrderMatch.Order,
            MaterialName = "无缝管",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TechnicalRequirements = "按标准",
            Salesman = "测试",
            CreatedBy = "tester",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            ProductionRatio = 1,
            TotalQuantity = 1,
            TotalMeters = 10m,
            TotalWeight = 100m,
            TotalItemCount = 1,
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.5m,
            WallThicknessPositive = 0.5m,
            IsForceCompleted = false,
        };
        ctx.Set<ProductionBatch>().Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    /// <summary>
    /// 种子一个最小 ProcessGroup
    /// </summary>
    private async Task<ProcessGroup> SeedProcessGroupAsync(AppDbContext ctx,
        ProductionBatch batch, string processName = "60冷轧",
        int? coldRollDraw = 2, int? inspection = null)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = processName,
            ManufacturingSpec = "219*8",
            ColdRolling = coldRollDraw,
            Inspection = inspection,
            OilPipeCut = null,
            Degrease = null,
            Solution = null,
            Straighten = null,
            CutToLength = null,
            ThicknessMeasure = null,
            Pickle = null,
            OuterPolish = null,
            InnerGrinding = null,
            OuterSpotGrinding = null,
            WeldingHead = null,
            Lubrication = null,
            Warehouse = null,
        };
        ctx.Set<ProcessGroup>().Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    // ========== 测试 ==========

    [Fact]
    public async Task FixAllAsync_空数据库_各计数为0()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var report = await svc.FixAllAsync();

        report.SequenceNumbersFixed.Should().Be(0);
        report.OutsourceStatusFixed.Should().Be(0);
        report.BatchTrackingFixed.Should().Be(0);
        report.EquipmentFixed.Should().Be(0);
        report.Total.Should().Be(0);
    }

    [Fact]
    public async Task FixAllAsync_生产模式连续化_中间缺号压缩为连续()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);

        // 冷轧拔=1、矫直=3（缺 2）→ 连续化后矫直压缩为 2
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Straighten = 3
        };
        ctx.Set<ProcessGroup>().Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.ProcessGroupSectionNumbersFixed.Should().Be(1);

        var fixedPg = await ctx.Set<ProcessGroup>().FirstAsync();
        fixedPg.ColdRolling.Should().Be(1);
        fixedPg.Straighten.Should().Be(2);
    }

    [Fact]
    public async Task FixAllAsync_生产模式连续化_已连续不改变()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);

        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1,
            Straighten = 2
        };
        ctx.Set<ProcessGroup>().Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.ProcessGroupSectionNumbersFixed.Should().Be(0);

        var fixedPg = await ctx.Set<ProcessGroup>().FirstAsync();
        fixedPg.ColdRolling.Should().Be(1);
        fixedPg.Straighten.Should().Be(2);
    }

    [Fact]
    public async Task FixSequenceNumbersAsync_修复ProductionRecord序号和ProcessGroupId()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);

        // 创建两个生产模式：一个冷轧拔=2，一个冷轧拔=5（缺 1/3/4 → 连续化压缩为 1/2）
        var pg1 = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: 2);
        var pg2 = await SeedProcessGroupAsync(ctx, batch, "60冷轧2", coldRollDraw: 5);

        // ProductionRecord：指向 pg2，SectionName="冷轧拔"，SequenceNumber=0（错误值）
        var record = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg2.Id,
            ProcessName = pg1.ProcessName,
            ManufacturingSpec = pg1.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 0,
            CreatedBy = "tester",
        };
        ctx.Set<ProductionRecord>().Add(record);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.SequenceNumbersFixed.Should().Be(1);
        // 连续化：批次内两工段步骤号 2/5 → 1/2，共 2 处变更
        report.ProcessGroupSectionNumbersFixed.Should().Be(2);

        // 验证：记录被修复 → 指向 pg1（按 ProcessName|ManufacturingSpec 匹配），序号 = 连续化后 pg1 的冷轧拔步骤号 1
        var fixedRecord = await ctx.Set<ProductionRecord>().FirstAsync();
        fixedRecord.ProcessGroupId.Should().Be(pg1.Id);
        fixedRecord.SequenceNumber.Should().Be(1);
    }

    [Fact]
    public async Task FixSequenceNumbersAsync_修复ProcessInspection序号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 连续化：批次唯一工段「表检」=3（首号非1）→ 压缩为 1
        var pg = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: null, inspection: 3);

        var inspection = new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec ?? "",
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 0,
            CreatedBy = "tester",
        };
        ctx.Set<QualityInspectionRecord>().Add(inspection);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedInsp = await ctx.Set<QualityInspectionRecord>().FirstAsync();
        fixedInsp.SequenceNumber.Should().Be(1);
    }

    [Fact]
    public async Task FixSequenceNumbersAsync_修复SectionOutsource序号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 连续化：批次唯一工段冷轧拔=4（首号非1）→ 压缩为 1
        var pg = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: 4);

        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 0,
            OutsourceVendor = "测试委外厂",
            SendOutDate = DateTime.Today,
            CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(os);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedOs = await ctx.Set<SectionOutsource>().FirstAsync();
        fixedOs.SequenceNumber.Should().Be(1);
    }

    [Fact]
    public async Task FixSectionOutsourceStatusAsync_修复为Recovered()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch);

        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "测试委外厂",
            SendOutDate = DateTime.Today,
            SendWeight = 100m,  // 发出 100kg
            Status = Core.Enums.SectionOutsourceStatus.PendingRecovery,
            CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(os);
        await ctx.SaveChangesAsync();

        // 回收 100kg → 达到 99% 阈值 → 应变为 Recovered
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = os.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 100m,
            UnprocessedWeight = 0m,
            CreatedBy = "tester",
        };
        ctx.Set<OutsourceRecovery>().Add(recovery);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedOs = await ctx.Set<SectionOutsource>().FirstAsync();
        fixedOs.Status.Should().Be(Core.Enums.SectionOutsourceStatus.Recovered);
    }

    [Fact]
    public async Task FixSectionOutsourceStatusAsync_未达阈值_修复为PartialRecovery()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch);

        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "测试委外厂",
            SendOutDate = DateTime.Today,
            SendWeight = 100m,
            Status = Core.Enums.SectionOutsourceStatus.PendingRecovery,
            CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(os);
        await ctx.SaveChangesAsync();

        // 仅回收 50kg → 未达 95%
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = os.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 50m,
            UnprocessedWeight = 0m,
            CreatedBy = "tester",
        };
        ctx.Set<OutsourceRecovery>().Add(recovery);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedOs = await ctx.Set<SectionOutsource>().FirstAsync();
        fixedOs.Status.Should().Be(Core.Enums.SectionOutsourceStatus.PartialRecovery);
    }

    [Fact]
    public async Task FixSectionOutsourceStatusAsync_外协无回收_修复为PendingRecovery_厂内有回收未达阈值_修复为PartialRecovery()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch);

        var ext = new SectionOutsource
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = "60冷轧",
            ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, SequenceNumber = 1,
            OutsourceVendor = "测试委外厂", SendOutDate = DateTime.Today, SendWeight = 100m,
            Status = Core.Enums.SectionOutsourceStatus.Recovered, CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(ext);
        await ctx.SaveChangesAsync();

        var inner = new SectionOutsource
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = "60冷轧",
            ManufacturingSpec = "219*8", SectionName = SectionKeys.ColdRolling, SequenceNumber = 1,
            OutsourceVendor = "本厂-一车间", SendOutDate = DateTime.Today, SendWeight = 100m,
            IsInternal = true, Status = Core.Enums.SectionOutsourceStatus.Virtual, CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(inner);
        await ctx.SaveChangesAsync();

        ctx.Set<OutsourceRecovery>().Add(new OutsourceRecovery
        {
            SectionOutsourceId = inner.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 50m,
            UnprocessedWeight = 0m, CreatedBy = "tester",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        (await ctx.Set<SectionOutsource>().FirstAsync(s => s.Id == ext.Id)).Status
            .Should().Be(Core.Enums.SectionOutsourceStatus.PendingRecovery);
        (await ctx.Set<SectionOutsource>().FirstAsync(s => s.Id == inner.Id)).Status
            .Should().Be(Core.Enums.SectionOutsourceStatus.PartialRecovery);
    }

    [Fact]
    public async Task FixSectionOutsourceStatusAsync_厂内未回收_修复为Virtual()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch);

        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "本厂-一车间",
            SendOutDate = DateTime.Today,
            SendWeight = 100m,
            IsInternal = true,
            Status = Core.Enums.SectionOutsourceStatus.PendingRecovery,
            CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(os);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedOs = await ctx.Set<SectionOutsource>().FirstAsync();
        fixedOs.Status.Should().Be(Core.Enums.SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task FixBatchTrackingAsync_调用BatchUpdateBatchTrackingAsync()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "TEST-001");

        var prodRecordMock = new Mock<IProductionRecordService>();
        prodRecordMock.Setup(x => x.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .Returns(Task.CompletedTask);

        var svc = CreateService(ctx, prodRecordMock: prodRecordMock.Object);
        var report = await svc.FixAllAsync();

        report.BatchTrackingFixed.Should().Be(1);
        prodRecordMock.Verify(x => x.BatchUpdateBatchTrackingAsync(
            It.Is<ICollection<int>>(ids => ids.Contains(batch.Id))), Times.Once);
    }

    [Fact]
    public async Task FixEquipmentTrackingAsync_修复设备日期字段()
    {
        var ctx = CreateDbContext();

        var equipment = new Equipment
        {
            EquipmentCode = "EQ001",
            EquipmentName = "测试设备",
            Location = "车间A",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active),
            UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7,
            MaintCycleDays = 30,
            CreatedBy = "tester",
        };
        ctx.Set<Equipment>().Add(equipment);
        await ctx.SaveChangesAsync();

        var inspectionDate = new DateTime(2026, 5, 1);
        var inspection = new InspectionRecord
        {
            EquipmentId = equipment.Id,
            ActualDate = inspectionDate,
            RecordNo = "IR001",
            Inspector = "张三",
            CreatedBy = "tester",
        };
        ctx.Set<InspectionRecord>().Add(inspection);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedEq = await ctx.Set<Equipment>().FirstAsync();
        fixedEq.LastInspectionDate.Should().Be(inspectionDate);
    }

    [Fact]
    public async Task FixEquipmentTrackingAsync_维修结束时间含时分秒_LastRepairDate截断到日零点()
    {
        var ctx = CreateDbContext();

        var equipment = new Equipment
        {
            EquipmentCode = "EQ003",
            EquipmentName = "测试设备3",
            Location = "车间C",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active),
            UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7,
            MaintCycleDays = 30,
            CreatedBy = "tester",
        };
        ctx.Set<Equipment>().Add(equipment);
        await ctx.SaveChangesAsync();

        // 维修结束时间带时分秒；三列在库内均为 date 类型，写入必须截断到日期，否则每次修复都重复命中
        ctx.Set<RepairOrder>().Add(new RepairOrder
        {
            EquipmentId = equipment.Id,
            RepairOrderNo = "WX-TEST-001",
            FaultDescription = "测试故障",
            ReportPerson = "张三",
            ReportTime = new DateTime(2026, 5, 1, 8, 0, 0),
            RepairStartTime = new DateTime(2026, 5, 1, 9, 0, 0),
            RepairEndTime = new DateTime(2026, 5, 1, 14, 30, 45),
            CreatedBy = "tester",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedEq = await ctx.Set<Equipment>().FirstAsync();
        fixedEq.LastRepairDate.Should().Be(new DateTime(2026, 5, 1));
    }

    [Fact]
    public async Task FixPurchaseOrdersAsync_调用SyncAllAsync()
    {
        var ctx = CreateDbContext();

        var purchaseMock = new Mock<IPurchaseOrderService>();
        purchaseMock.Setup(x => x.SyncAllAsync()).Returns(Task.CompletedTask);

        var svc = CreateService(ctx, purchaseMock: purchaseMock.Object);
        await svc.FixAllAsync();

        purchaseMock.Verify(x => x.SyncAllAsync(), Times.Once);
    }

    [Fact]
    public async Task FixSubcontractOrdersAsync_调用SyncAllAsync()
    {
        var ctx = CreateDbContext();

        var subcontractMock = new Mock<ISubcontractOrderService>();
        subcontractMock.Setup(x => x.SyncAllAsync()).Returns(Task.CompletedTask);

        var svc = CreateService(ctx, subcontractMock: subcontractMock.Object);
        await svc.FixAllAsync();

        subcontractMock.Verify(x => x.SyncAllAsync(), Times.Once);
    }

    [Fact]
    public async Task FixAllAsync_完整链路_各模块均执行()
    {
        var ctx = CreateDbContext();

        // ===== Seed 数据供 FixSequenceNumbers 和 FixEquipmentTracking =====
        var batch = await SeedBatchAsync(ctx);
        // 连续化：批次唯一工段冷轧拔=7（首号非1）→ 压缩为 1
        var pg = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: 7);

        var record = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 0,
            CreatedBy = "tester",
        };
        ctx.Set<ProductionRecord>().Add(record);

        var equipment = new Equipment
        {
            EquipmentCode = "EQ002",
            EquipmentName = "测试设备2",
            Location = "车间B",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active),
            UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7,
            MaintCycleDays = 30,
            CreatedBy = "tester",
        };
        ctx.Set<Equipment>().Add(equipment);

        var inspection = new InspectionRecord
        {
            EquipmentId = equipment.Id,
            ActualDate = new DateTime(2026, 5, 15),
            RecordNo = "IR002",
            Inspector = "李四",
            CreatedBy = "tester",
        };
        ctx.Set<InspectionRecord>().Add(inspection);
        await ctx.SaveChangesAsync();

        // ===== Mocks =====
        var prodRecordMock = new Mock<IProductionRecordService>();
        prodRecordMock.Setup(x => x.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .Returns(Task.CompletedTask);
        var purchaseMock = new Mock<IPurchaseOrderService>();
        purchaseMock.Setup(x => x.SyncAllAsync()).Returns(Task.CompletedTask);
        var subcontractMock = new Mock<ISubcontractOrderService>();
        subcontractMock.Setup(x => x.SyncAllAsync()).Returns(Task.CompletedTask);

        var svc = CreateService(ctx,
            prodRecordMock: prodRecordMock.Object,
            purchaseMock: purchaseMock.Object,
            subcontractMock: subcontractMock.Object);

        // ===== 执行 =====
        var report = await svc.FixAllAsync();

        // ===== 验证 =====
        report.ProcessGroupSectionNumbersFixed.Should().Be(1);  // 连续化：唯一工段 7 → 1
        report.SequenceNumbersFixed.Should().Be(1);
        report.BatchTrackingFixed.Should().Be(1);
        report.EquipmentFixed.Should().Be(1);

        var fixedRecord = await ctx.Set<ProductionRecord>().FirstAsync();
        fixedRecord.SequenceNumber.Should().Be(1);

        var fixedEq = await ctx.Set<Equipment>().FirstAsync();
        fixedEq.LastInspectionDate.Should().Be(new DateTime(2026, 5, 15));

        prodRecordMock.Verify(x => x.BatchUpdateBatchTrackingAsync(
            It.Is<List<int>>(ids => ids.Contains(batch.Id))), Times.Once);
        purchaseMock.Verify(x => x.SyncAllAsync(), Times.Once);
        subcontractMock.Verify(x => x.SyncAllAsync(), Times.Once);
    }

    [Fact]
    public async Task FixSalesOrderSnapshotsAsync_仅实际修改字段计数且CustomerShortName被填充()
    {
        var ctx = CreateDbContext();

        // SO-A：Salesman 有值、CustomerShortName 空 → 仅需补 CustomerShortName
        var soA = new SalesOrder
        {
            OrderNumber = "SO-A",
            SignDate = DateTime.Today,
            Status = Core.Enums.SalesOrderStatus.Confirmed,
            RowVersion = new byte[8],
            Salesman = "业务A",
        };
        // SO-B：两字段均非空 → 不进修复列表，不应被触碰
        var soB = new SalesOrder
        {
            OrderNumber = "SO-B",
            SignDate = DateTime.Today,
            Status = Core.Enums.SalesOrderStatus.Confirmed,
            RowVersion = new byte[8],
            CustomerShortName = "客户B",
            Salesman = "业务B",
        };
        ctx.SalesOrders.AddRange(soA, soB);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.SalesOrderSnapshotFixed.Should().Be(1);

        var fixedA = await ctx.SalesOrders.FirstAsync(so => so.OrderNumber == "SO-A");
        fixedA.CustomerShortName.Should().Be("未知客户");
        // 原有非空字段不被覆盖
        fixedA.Salesman.Should().Be("业务A");

        var untouchedB = await ctx.SalesOrders.FirstAsync(so => so.OrderNumber == "SO-B");
        untouchedB.CustomerShortName.Should().Be("客户B");
    }

    [Fact]
    public async Task FixEquipmentTrackingAsync_按未完工维修单重算运行状态()
    {
        var ctx = CreateDbContext();

        var eqNormal = new Equipment
        {
            EquipmentCode = "EQ-N", EquipmentName = "无维修设备", Location = "车间A",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active), UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7, MaintCycleDays = 30,
            RunningStatus = nameof(RunningStatus.InProgress), CreatedBy = "tester",
        };
        var eqInProgress = new Equipment
        {
            EquipmentCode = "EQ-I", EquipmentName = "维修中设备", Location = "车间A",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active), UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7, MaintCycleDays = 30, CreatedBy = "tester",
        };
        var eqPending = new Equipment
        {
            EquipmentCode = "EQ-P", EquipmentName = "待维修设备", Location = "车间A",
            LifecycleStatus = nameof(Core.Enums.LifecycleStatus.Active), UsageType = nameof(Core.Enums.UsageType.Primary),
            InspectionCycleDays = 7, MaintCycleDays = 30, CreatedBy = "tester",
        };
        ctx.Set<Equipment>().AddRange(eqNormal, eqInProgress, eqPending);
        await ctx.SaveChangesAsync();

        ctx.Set<RepairOrder>().Add(new RepairOrder
        {
            EquipmentId = eqInProgress.Id, RepairOrderNo = "WX001", FaultDescription = "故障",
            ReportPerson = "张三", ReportTime = DateTime.Today, RepairStartTime = DateTime.Today,
            RepairStatus = nameof(RepairOrderStatus.InProgress), CreatedBy = "tester",
        });
        ctx.Set<RepairOrder>().Add(new RepairOrder
        {
            EquipmentId = eqPending.Id, RepairOrderNo = "WX002", FaultDescription = "故障",
            ReportPerson = "李四", ReportTime = DateTime.Today,
            RepairStatus = nameof(RepairOrderStatus.Pending), CreatedBy = "tester",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.EquipmentFixed.Should().Be(3);
        (await ctx.Set<Equipment>().FirstAsync(e => e.Id == eqNormal.Id)).RunningStatus
            .Should().Be(nameof(RunningStatus.Normal));
        (await ctx.Set<Equipment>().FirstAsync(e => e.Id == eqInProgress.Id)).RunningStatus
            .Should().Be(nameof(RunningStatus.InProgress));
        (await ctx.Set<Equipment>().FirstAsync(e => e.Id == eqPending.Id)).RunningStatus
            .Should().Be(nameof(RunningStatus.Pending));
    }

    [Fact]
    public async Task FixSequenceNumbersAsync_检验项存量枚举名归一后再匹配序号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 连续化：批次唯一工段表检=3（首号非1）→ 压缩为 1
        var pg = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: null, inspection: 3);

        var inspection = new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec ?? "",
            SectionName = "VisualInspection", // 存量旧枚举名，须先归一为 SectionKeys.Inspection
            SequenceNumber = 0,
            CreatedBy = "tester",
        };
        ctx.Set<QualityInspectionRecord>().Add(inspection);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.ProcessGroupSectionNumbersFixed.Should().Be(1);
        report.SequenceNumbersFixed.Should().Be(1);
        var fixedInsp = await ctx.Set<QualityInspectionRecord>().FirstAsync();
        fixedInsp.SequenceNumber.Should().Be(1);
    }

    [Fact]
    public async Task FixSectionOutsourceStatusAsync_起止工段同义写法_按单工段口径判定()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch, "60冷轧", coldRollDraw: 1);

        var os = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            EndProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            EndProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = "冷轧拔",                     // 旧别名
            EndSectionName = SectionKeys.ColdRolling,  // 规范 Key（同义）
            SequenceNumber = 1,
            EndSequenceNumber = 1,
            OutsourceVendor = "测试委外厂",
            SendOutDate = DateTime.Today,
            SendWeight = 100m,
            Status = SectionOutsourceStatus.Recovered,
            CreatedBy = "tester",
        };
        ctx.Set<SectionOutsource>().Add(os);
        await ctx.SaveChangesAsync();

        // 回收 92%：≥ 多工段 90% 但 < 单工段 95% → 同义写法应判单工段 → 部分回收
        ctx.Set<OutsourceRecovery>().Add(new OutsourceRecovery
        {
            SectionOutsourceId = os.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 92m,
            UnprocessedWeight = 0m,
            CreatedBy = "tester",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedOs = await ctx.Set<SectionOutsource>().FirstAsync();
        fixedOs.Status.Should().Be(SectionOutsourceStatus.PartialRecovery);
    }

    [Fact]
    public async Task FixSequenceNumbersAsync_孤儿记录_不抛异常并跳过()
    {
        var ctx = CreateDbContext();

        // 孤儿生产记录：ProductionBatchId 指向不存在的批次（导入禁 FK 约束时可能产生）
        var orphan = new ProductionRecord
        {
            ProductionBatchId = 999999,
            ProcessGroupId = 999999,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 0,
            CreatedBy = "tester",
        };
        ctx.Set<ProductionRecord>().Add(orphan);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        // 孤儿被跳过：不抛异常、不计入修复
        report.SequenceNumbersFixed.Should().Be(0);
        var stillThere = await ctx.Set<ProductionRecord>().FirstAsync();
        stillThere.SequenceNumber.Should().Be(0);
    }

    // ========== 订单项次系统派生字段 ==========

    [Fact]
    public async Task FixAllAsync_订单项次派生字段_重算规格牌号密度理算重量并幂等()
    {
        var ctx = CreateDbContext();
        await SeedGradeMappingAsync(ctx, standardGrade: "304", plantGrade: "SUS304", density: 7.93m);

        var item = new OrderItem
        {
            SalesOrderId = 1,
            Sequence = 1,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SettlementMethod = SettlementMethod.Weighing,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            StandardGrade = "304",
            PlantGrade = "",                 // 应回填为牌号对照表的工厂牌号
            Specification = "错误规格",       // 应重算
            Density = 0m,
            OuterDiameter = 219m,
            WallThickness = 8m,
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.5m,
            WallThicknessPositive = 0.5m,
            WallThicknessType = WallThicknessType.Positive,  // 应重算为「均」
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            Quantity = 10,
            Meters = 0m,
            TheoreticalWeight = 0m,
            ContractWeight = 1000m,
            TotalPrice = 1000m,
        };
        ctx.OrderItems.Add(item);
        await ctx.SaveChangesAsync();

        var expectedSpec = OrderItemDerivationHelper.ComputeSpecification(
            PipeManufacturingType.SeamlessPipe, 219m, 8m);
        var expectedWeight = OrderItemDerivationHelper.ComputeTheoreticalWeight(
            7.93m, 219m, 8m, 0.5m, 0.5m, 0.5m, 0.5m, 60m);

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.OrderItemDerivedFixed.Should().Be(1);
        var fixedItem = await ctx.OrderItems.FirstAsync(i => i.Id == item.Id);
        fixedItem.WallThicknessType.Should().Be(WallThicknessType.Bilateral);
        fixedItem.Specification.Should().Be(expectedSpec);
        fixedItem.PlantGrade.Should().Be("SUS304");
        fixedItem.Density.Should().Be(7.93m);
        // 米数为用户录入字段（非 isSystem），不覆写；但理算重量按推算米数 60 计算
        fixedItem.Meters.Should().Be(0m);
        fixedItem.TheoreticalWeight.Should().Be(expectedWeight);

        // 幂等：再次执行无改动
        var second = await svc.FixAllAsync();
        second.OrderItemDerivedFixed.Should().Be(0);
    }

    // ========== 工单系统派生字段 ==========

    [Fact]
    public async Task FixAllAsync_工单派生字段_按项次序号汇总壁厚类型总项次与定尺明细()
    {
        var ctx = CreateDbContext();
        var so = new SalesOrder
        {
            OrderNumber = "SO-FIX-WO",
            SignDate = DateTime.Today,
            Status = SalesOrderStatus.Confirmed,
            Salesman = "测试业务员",
            CustomerShortName = "测试客户",
        };
        ctx.SalesOrders.Add(so);
        await ctx.SaveChangesAsync();

        OrderItem NewItem(int seq, PipeManufacturingType type, decimal maxLen, int qty) => new()
        {
            SalesOrderId = so.Id,
            Sequence = seq,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SettlementMethod = SettlementMethod.Weighing,
            PipeManufacturingType = type,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            StandardGrade = "未登记牌号",   // 不命中牌号对照表，不影响工单汇总断言
            PlantGrade = "未登记牌号",
            Specification = "219*8",
            OuterDiameter = 219m,
            WallThickness = 8m,
            WallThicknessNegative = seq == 1 ? 0m : 0.5m,
            WallThicknessPositive = seq == 1 ? 0.5m : 0m,
            LengthStatus = LengthStatus.Fixed,
            MaxLength = maxLen,
            Quantity = qty,
            ContractWeight = 1000m,
            TotalPrice = 1000m,
        };

        ctx.OrderItems.AddRange(
            NewItem(1, PipeManufacturingType.SeamlessPipe, 6000m, 10),
            NewItem(2, PipeManufacturingType.SeamlessPipe, 5000m, 20),
            NewItem(3, PipeManufacturingType.RoundBar, 6000m, 5));  // 圆棒不参与工单汇总
        await ctx.SaveChangesAsync();

        var wo = new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "SO-FIX-WO:1-2",
            SalesOrderNo = so.OrderNumber,
            OrderItemIds = "1,2,3",
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            Salesman = "测试业务员",
            DeliveryDate = DateTime.Today.AddMonths(1),
            StandardCode = "GB/T 8163",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            TotalItemCount = 99,
            ItemDetails = "旧明细",
            WallThicknessType = WallThicknessType.Bilateral,
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.WorkOrderDerivedFixed.Should().Be(1);
        var fixedWo = await ctx.WorkOrders.FirstAsync(w => w.Id == wo.Id);
        fixedWo.WallThicknessType.Should().Be(WallThicknessType.Positive);
        fixedWo.TotalItemCount.Should().Be(2);
        fixedWo.ItemDetails.Should().Be("#1-6000mm,10支；#2-5000mm,20支；");

        var second = await svc.FixAllAsync();
        second.WorkOrderDerivedFixed.Should().Be(0);
    }

    // ========== 委外制成品单状态 ==========

    [Fact]
    public async Task FixAllAsync_委外制成品单状态_按入库与出库重量重算()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);

        SubcontractFinishedOrder NewOrder(string orderNo, SubcontractOrderStatus status, bool force = false) => new()
        {
            OrderNo = orderNo,
            SupplierId = 1,
            SupplierName = "委外单位甲",
            OrderDate = DateTime.Today,
            OutMaterialForm = MaterialForm.SemiFinished,
            OutSpecification = "Φ108×6",
            OutQuantity = 100,
            OutWeight = 1000m,
            TargetQuantity = 100,
            TargetWeight = 1000m,
            RequiredRecoveryRate = 96.5m,
            Status = status,
            IsForceCompleted = force,
        };

        var partialOrder = NewOrder("WZ-FIX-1", SubcontractOrderStatus.Sent);     // 应改 PartialReturned
        var completedOrder = NewOrder("WZ-FIX-2", SubcontractOrderStatus.Sent);   // 应改 Completed
        var sentOrder = NewOrder("WZ-FIX-3", SubcontractOrderStatus.Completed);   // 无出库 → Sent
        ctx.SubcontractFinishedOrders.AddRange(partialOrder, completedOrder, sentOrder);
        await ctx.SaveChangesAsync();

        // 出库（实发）各 1000；入库（回收）：WZ-FIX-1 = 800（<965 → 部分回收），WZ-FIX-2 = 970（≥965 → 已完成）
        ctx.OutboundRecords.AddRange(
            new OutboundRecord
            {
                InventoryBatchId = 0, InventoryBatchNo = "OUT-1",
                OutboundType = OutboundType.SubcontractManufacturingOut,
                SourceOrderNo = "WZ-FIX-1", OutboundQuantity = 100, OutboundWeight = 1000m,
                OutboundDate = DateTime.Today,
            },
            new OutboundRecord
            {
                InventoryBatchId = 0, InventoryBatchNo = "OUT-2",
                OutboundType = OutboundType.SubcontractManufacturingOut,
                SourceOrderNo = "WZ-FIX-2", OutboundQuantity = 100, OutboundWeight = 1000m,
                OutboundDate = DateTime.Today,
            });

        InventoryBatch NewInbound(string batchNo, string sourceOrderNo, decimal weight) => new()
        {
            InventoryBatchNo = batchNo,
            WarehouseId = wh.Id,
            PlantGrade = "304",
            Specification = "Φ108×6",
            InboundSource = "委外制成品入库",
            SourceName = "委外单位甲",
            SourceOrderNo = sourceOrderNo,
            InboundDate = DateTime.Today,
            InitialQuantity = 100,
            InitialWeight = weight,
            RemainingQuantity = 100,
            RemainingWeight = weight,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
        };
        ctx.InventoryBatches.AddRange(
            NewInbound("IN-1", "WZ-FIX-1", 800m),
            NewInbound("IN-2", "WZ-FIX-2", 970m));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.SubcontractFinishedStatusFixed.Should().Be(3);
        (await ctx.SubcontractFinishedOrders.FirstAsync(o => o.Id == partialOrder.Id)).Status
            .Should().Be(SubcontractOrderStatus.PartialReturned);
        (await ctx.SubcontractFinishedOrders.FirstAsync(o => o.Id == completedOrder.Id)).Status
            .Should().Be(SubcontractOrderStatus.Completed);
        (await ctx.SubcontractFinishedOrders.FirstAsync(o => o.Id == sentOrder.Id)).Status
            .Should().Be(SubcontractOrderStatus.Sent);

        var second = await svc.FixAllAsync();
        second.SubcontractFinishedStatusFixed.Should().Be(0);
    }

    // ========== 库存批次定尺切割匹配标识 ==========

    [Fact]
    public async Task FixAllAsync_库存定尺匹配标识_按成品区定尺批次重算并清理不适用行()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseAsync(ctx, "订单成品区", WarehouseCodes.FinishedGoods);
        var otherWh = await SeedWarehouseAsync(ctx, "半成品库", "WH-OTHER");

        var wo = new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "WO-CL-1",
            SalesOrderNo = "SO-CL",
            OrderItemIds = "1",
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            StandardCode = "GB/T 8163",
            PlantGrade = "304",
            Specification = "219*8",
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();

        ctx.FixedLengthWorkOrders.Add(new FixedLengthWorkOrder
        {
            WorkOrderId = wo.Id,
            WorkOrderNo = "WO-CL-1",
            SalesOrderNo = "SO-CL",
            Length = 6000m,
            PlannedQuantity = 10,
        });

        InventoryBatch NewInventory(string batchNo, int warehouseId, string workOrderNo, string? matchType) => new()
        {
            InventoryBatchNo = batchNo,
            WarehouseId = warehouseId,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = "生产入库",
            SourceName = "测试",
            InboundDate = DateTime.Today,
            LengthStatus = nameof(LengthStatus.Fixed),
            MinLength = 6000m,
            CutLengthMatchType = matchType,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            WorkOrderNo = workOrderNo,
        };

        // 成品区 + 订单成品 + 定尺：长度命中 → FullMatch；非成品区残留标识 → 清空
        var fgBatch = NewInventory("INV-FG-1", fgWh.Id, "WO-CL-1", null);
        var otherBatch = NewInventory("INV-OT-1", otherWh.Id, "WO-CL-1", nameof(CutLengthMatchType.FullMatch));
        ctx.InventoryBatches.AddRange(fgBatch, otherBatch);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.InventoryCutLengthMatchFixed.Should().Be(2);
        (await ctx.InventoryBatches.FirstAsync(b => b.Id == fgBatch.Id)).CutLengthMatchType
            .Should().Be(nameof(CutLengthMatchType.FullMatch));
        (await ctx.InventoryBatches.FirstAsync(b => b.Id == otherBatch.Id)).CutLengthMatchType
            .Should().BeNull();

        var second = await svc.FixAllAsync();
        second.InventoryCutLengthMatchFixed.Should().Be(0);
    }

    // ========== 批次有效投料同步 ==========

    [Fact]
    public async Task FixAllAsync_批次有效投料_与领料数量重量同步()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.InputQuantity = 100;
        batch.InputWeight = 1000.5m;
        batch.CurrentValidQty = 1;
        batch.CurrentValidWeight = 0;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.FixAllAsync();

        var fixedBatch = await ctx.Set<ProductionBatch>().FirstAsync(b => b.Id == batch.Id);
        fixedBatch.CurrentValidQty.Should().Be(100);
        fixedBatch.CurrentValidWeight.Should().Be(1000);
    }

    // ========== 用料计划系统派生字段 ==========

    [Fact]
    public async Task FixAllAsync_用料计划派生字段_两类计划重算密度单重并幂等()
    {
        var ctx = CreateDbContext();
        await SeedGradeMappingAsync(ctx, standardGrade: "304", plantGrade: "SUS304", density: 7.93m);

        var wo = new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "WO-MP-1",
            SalesOrderNo = "SO-MP",
            OrderItemIds = "1",
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            StandardCode = "GB/T 8163",
            PlantGrade = "SUS304",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            MaxLength = 6000m,
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();

        var semiPlan = new PurchaseSemiPlan
        {
            WorkOrderId = wo.Id,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8m,
            YieldRate = 90m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            Density = 0m,
            UnitWeight = 0m,
            RawUnitWeight = 0m,
            PlantGrade = "SUS304",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "219*8",
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            StandardCycle = 3,
        };
        var piercingPlan = new RoundBarPiercingPlan
        {
            WorkOrderId = wo.Id,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8m,
            YieldRate = 90m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            Density = 0m,
            UnitWeight = 0m,
            RawUnitWeight = 0m,
            PlantGrade = "SUS304",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            StandardCycle = 3,
        };
        ctx.PurchaseSemiPlans.Add(semiPlan);
        ctx.RoundBarPiercingPlans.Add(piercingPlan);
        await ctx.SaveChangesAsync();

        // 与服务同口径的期望值：单米重量 6 位 → 成品单重 3 位 → 落库 1 位；原料单重基于 3 位成品单重推导后 1 位
        var perMeter = Math.Round(MathConstants.Pi * 7.93m * 8m * (219m - 8m) / 1000m, 6);
        var unitWeight3 = Math.Round(perMeter * 6m, 3);
        var expectedUnit = WeightRoundingHelper.Round(unitWeight3);
        var expectedRaw = WeightRoundingHelper.Round(unitWeight3 / 0.9m * 1);

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        report.MaterialPlanDerivedFixed.Should().Be(2);
        var fixedSemi = await ctx.PurchaseSemiPlans.FirstAsync(p => p.Id == semiPlan.Id);
        fixedSemi.Density.Should().Be(7.93m);
        fixedSemi.UnitWeight.Should().Be(expectedUnit);
        fixedSemi.RawUnitWeight.Should().Be(expectedRaw);

        var fixedPiercing = await ctx.RoundBarPiercingPlans.FirstAsync(p => p.Id == piercingPlan.Id);
        fixedPiercing.Density.Should().Be(7.93m);
        fixedPiercing.UnitWeight.Should().Be(expectedUnit);
        fixedPiercing.RawUnitWeight.Should().Be(expectedRaw);

        // 幂等：重量比较按落库 1 位小数口径，再次执行无改动
        var second = await svc.FixAllAsync();
        second.MaterialPlanDerivedFixed.Should().Be(0);
    }

    // ========== 受托加工库派生字段 ==========

    [Fact]
    public async Task FixAllAsync_受托加工库_按出库重算结余并同步出库单号且幂等()
    {
        var ctx = CreateDbContext();

        // 台账 A：入库 10 支/1000kg，两条出库（2 支/200.5kg + 3 支/300.5kg），剩余量被导入改花成入库原值
        var batchA = new EntrustedInventoryBatch
        {
            EntrustedBatchNo = "DW-FIX-A",
            Stage = EntrustedInventoryStage.Raw,
            OrderNo = "JG26121901",
            Sequence = 1,
            CustomerId = 1,
            MaterialForm = MaterialForm.RoughTube,
            Specification = "219*8",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            InboundDate = DateTime.Today,
        };
        ctx.EntrustedInventoryBatches.Add(batchA);
        await ctx.SaveChangesAsync();

        ctx.EntrustedOutboundRecords.AddRange(
            new EntrustedOutboundRecord
            {
                EntrustedInventoryBatchId = batchA.Id,
                OutboundType = EntrustedOutboundType.RawIssue,
                OrderNo = "JG26121901", // 与台账一致
                OutboundQuantity = 2,
                OutboundWeight = 200.5m,
                OutboundDate = DateTime.Today,
            },
            new EntrustedOutboundRecord
            {
                EntrustedInventoryBatchId = batchA.Id,
                OutboundType = EntrustedOutboundType.RawIssue,
                OrderNo = "OLD-ORDER-NO", // 对账快照漂移
                OutboundQuantity = 3,
                OutboundWeight = 300.5m,
                OutboundDate = DateTime.Today,
            });

        // 台账 B：出库超过入库（负结余）→ 剩余量归零兜底
        var batchB = new EntrustedInventoryBatch
        {
            EntrustedBatchNo = "DW-FIX-B",
            Stage = EntrustedInventoryStage.Finished,
            OrderNo = "JG26121902",
            Sequence = 1,
            CustomerId = 1,
            MaterialForm = MaterialForm.Finished,
            Specification = "89*5",
            InitialQuantity = 2,
            InitialWeight = 200m,
            RemainingQuantity = 2,
            RemainingWeight = 200m,
            InboundDate = DateTime.Today,
        };
        ctx.EntrustedInventoryBatches.Add(batchB);
        await ctx.SaveChangesAsync();

        ctx.EntrustedOutboundRecords.Add(new EntrustedOutboundRecord
        {
            EntrustedInventoryBatchId = batchB.Id,
            OutboundType = EntrustedOutboundType.FinishedDeliver,
            OrderNo = "JG26121902",
            OutboundQuantity = 5,
            OutboundWeight = 600m,
            OutboundDate = DateTime.Today,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var report = await svc.FixAllAsync();

        // 修复条数：台账 A 重算 1 + 台账 B 重算 1 + 出库单号漂移 1
        report.EntrustedInventoryFixed.Should().Be(3);

        var fixedA = await ctx.EntrustedInventoryBatches.FirstAsync(b => b.Id == batchA.Id);
        fixedA.RemainingQuantity.Should().Be(5);
        fixedA.RemainingWeight.Should().Be(499m);

        var fixedB = await ctx.EntrustedInventoryBatches.FirstAsync(b => b.Id == batchB.Id);
        fixedB.RemainingQuantity.Should().Be(0);
        fixedB.RemainingWeight.Should().Be(0m);

        var recordsA = await ctx.EntrustedOutboundRecords.Where(r => r.EntrustedInventoryBatchId == batchA.Id).ToListAsync();
        recordsA.Should().OnlyContain(r => r.OrderNo == "JG26121901");

        // 幂等：再次执行无改动
        var second = await svc.FixAllAsync();
        second.EntrustedInventoryFixed.Should().Be(0);
    }
}
