using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using WorkOrderEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Services.Batch;
using MES.Services.Scheduling;
using MES.Tests.Tests;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 成检计划服务测试：两档看板（待检验/检验中）+「完成检验待入库」批次归类口径。
/// 候选口径：批次状态 == InFinalInspection（成检）的批次；
/// 行粒度 = 生产批号 + 成检类型（2026-11-01 起批次字段 InspectionStage 已删除 → 看板行恒为正式成检）；
/// 检验日期/数量按「生产批号+成检类型」匹配；
/// 2026-10-18 起「成检到料」已删除，「待到料」档取消，「到料日」由批次最近生产记录执行日派生。
/// </summary>
public class FinalInspectionPlanServiceTests : TestBase
{
    /// <summary>2026-11-04 起看板主体在批次执行上下文，计划服务为薄壳委托（断言口径不变）</summary>
    private static FinalInspectionPlanService CreateService(AppDbContext ctx)
        => new(new InspectionBoardQueryService(ctx));

    /// <summary>
    /// 种子一个批次（含生产模式），默认模拟「已完成生产、处于成品检验阶段」的 InFinalInspection 字段形态。
    /// </summary>
    private static async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo,
        BatchStatus status,
        string? manufacturingStatus = null,
        string lengthStatus = "Fixed",
        bool cutRequirement = false,
        int? theoreticalOutputQty = null,
        int? theoreticalOutputWeight = null,
        decimal? theoreticalUnitWeight = null,
        decimal? productUnitWeight = null,
        string? currentSectionName = null, bool? currentSectionCompleted = null,
        string? nextSectionName = null, string? nextProcess = null,
        string? productionType = null, string? sourceHeatNo = null, string? sourceName = null,
        string? workOrderNo = null, string? salesOrderNo = null, string? productionMainNo = null,
        params (string ProcessName, int Seq)[] processGroups)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = status,
            WorkOrderNo = workOrderNo ?? "WO-" + batchNo,
            SalesOrderNo = salesOrderNo ?? "SO001",
            SignDate = DateTime.Today,
            Salesman = "业务员A",
            DeliveryDate = DateTime.Today.AddMonths(1),
            MaterialName = "无缝管",
            SettlementMethod = "Theoretical",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = lengthStatus,
            ManufacturingItem = "OrderFinished",
            ManufacturingStatus = manufacturingStatus,
            ProductionType = productionType,
            SourceHeatNo = sourceHeatNo,
            SourceName = sourceName,
            PlantGrade = "304",
            Specification = "219*8",
            TotalQuantity = 50,
            TotalMeters = 600,
            TotalWeight = 1000,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CutRequirement = cutRequirement,
            TheoreticalOutputQty = theoreticalOutputQty,
            TheoreticalOutputWeight = theoreticalOutputWeight,
            TheoreticalUnitWeight = theoreticalUnitWeight,
            ProductUnitWeight = productUnitWeight,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = currentSectionCompleted,
            NextSectionName = nextSectionName,
            NextProcess = nextProcess,
            CurrentValidQty = 50,
            CurrentValidWeight = 1000,
            RowVersion = new byte[8],
            ProcessGroups = processGroups
                .Select(pg => new ProcessGroup { ProcessName = pg.ProcessName, SequenceNumber = pg.Seq })
                .ToList()
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private static async Task SeedFinalInspectionAsync(AppDbContext ctx, ProductionBatch batch,
        string? processName = null, int quantity = 50)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.PMIInspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            // 2026-10-18：空 = 成检（保守口径）
            ProcessName = processName,
            Quantity = quantity,
            QualifiedQuantity = quantity
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>种子多条正式成检记录（指定检验项集合）</summary>
    private static async Task SeedFinalInspectionsAsync(AppDbContext ctx, ProductionBatch batch,
        params string[] sectionKeys)
    {
        foreach (var sectionKey in sectionKeys)
        {
            ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
            {
                SectionName = sectionKey,
                InspectionDate = DateTime.Today,
                ProductionBatchNo = batch.ProductionBatchNo,
                ProductionBatchId = batch.Id,
                ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
                Quantity = 50,
                QualifiedQuantity = 50
            });
        }
        await ctx.SaveChangesAsync();
    }

    /// <summary>种子订单项次（Sequence=1）+ 技术要求（9 个成品检验项 2 值枚举；表检默认「是」=要求正式成检）</summary>
    private static async Task SeedRequirementAsync(AppDbContext ctx,
        InspectionRequirementStage surfaceInspection = InspectionRequirementStage.FinalOnly,
        InspectionRequirementStage eddyCurrent = InspectionRequirementStage.None,
        InspectionRequirementStage ultrasonicTest = InspectionRequirementStage.None,
        InspectionRequirementStage pmiInspection = InspectionRequirementStage.None)
    {
        var orderItem = new OrderItem
        {
            OrderNumber = "SO001",
            Sequence = 1,
            DeliveryDate = DateTime.Today,
            StandardGrade = "304",
            PlantGrade = "304",
            Specification = "219*8",
            SettlementMethod = SettlementMethod.Theoretical,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            LengthStatus = LengthStatus.Fixed,
            Quantity = 50,
            ContractWeight = 1000,
            TheoreticalWeight = 1000
        };
        ctx.OrderItems.Add(orderItem);
        await ctx.SaveChangesAsync();

        ctx.ProductRequirements.Add(new ProductRequirement
        {
            OrderItemId = orderItem.Id,
            RequirementType = RequirementType.Normal,
            PmiInspection = pmiInspection,
            SurfaceInspection = surfaceInspection,
            Endoscopy = InspectionRequirementStage.None,
            HydrostaticTest = InspectionRequirementStage.None,
            UnderwaterPressure = InspectionRequirementStage.None,
            EddyCurrent = eddyCurrent,
            UltrasonicTest = ultrasonicTest,
            PortColoring = InspectionRequirementStage.None
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>种子指定检验项 + 检验类型（预成检/正式成检）的成检记录</summary>
    private static async Task SeedInspectionAsync(AppDbContext ctx, ProductionBatch batch,
        string sectionKey, string? processName = null)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = sectionKey,
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            // 2026-10-18：空 = 成检（保守口径）
            ProcessName = processName,
            Quantity = 50,
            QualifiedQuantity = 50
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>种子工单（OrderItemIds 存项次序号 Sequence 列表，供批次 OrderItemIds 为空时回退关联）</summary>
    private static async Task SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo, string salesOrderNo, string orderItemIds)
    {
        ctx.WorkOrders.Add(new WorkOrderEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = orderItemIds,
            Salesman = "业务员A",
            StandardCode = "GB/T 8163",
            PlantGrade = "304",
            Specification = "219*8",
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1)
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedCutRecordAsync(AppDbContext ctx, ProductionBatch batch,
        int? postCutQuantity = null, int? quantity = null)
    {
        var pg = batch.ProcessGroups.First();
        var rec = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 2,
            ExecDate = DateTime.Today,
            ProductStatus = ProductStatuses.Finished,
            Quantity = quantity
        };
        if (postCutQuantity.HasValue)
        {
            rec.CutLines.Add(new ProductionRecordCutLine
            {
                FinishedCutLength = 4000m,
                PostCutQuantity = postCutQuantity,
                SortOrder = 1,
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName
            });
        }
        ctx.ProductionRecords.Add(rec);
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedInboundAsync(AppDbContext ctx, ProductionBatch batch)
    {
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB-" + batch.ProductionBatchNo,
            WarehouseId = 1,
            MaterialType = "OrderFinished",
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = "FinalInspection",
            SourceName = "成品检验",
            InboundDate = DateTime.Today,
            InitialQuantity = 50,
            InitialWeight = 1000,
            RemainingQuantity = 50,
            RemainingWeight = 1000,
            ProductionBatchNo = batch.ProductionBatchNo,
            RowVersion = new byte[8]
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetKanbanAsync_InFinalInspection批次无检验_归入待检验()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-FIN-1", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            productionType: "RoughTube", sourceHeatNo: "HN-001", sourceName: "供应商X",
            workOrderNo: "WO-B-FIN-1", salesOrderNo: "SO001", productionMainNo: "D01",
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().HaveCount(1);
        var row = result.Single();
        row.ProductionBatchNo.Should().Be("B-FIN-1");
        row.KanbanStage.Should().Be("待检验");
        // 无生产记录 → 到料日兜底批次创建时间（仅排队展示，不参与等待时长）
        row.ReceiveDate.Should().Be(batch.CreatedTime.DateTime);
        // 看板行恒为正式成检 + 合并字段基础映射
        row.InspectionType.Should().Be(InspectionStage.FormalInspection);
        row.InspectionTypeDisplay.Should().Be("成检");
        row.ManufacturingItem.Should().Be(MaterialType.OrderFinished);
        row.ManufacturingStatusDisplay.Should().Be("-");
        row.IsDeliveryStatusDisplay.Should().Be("否");
        // 新增批次信息列：生产类型/炉号/来料单位/工单号/订单号
        row.ProductionType.Should().Be(ProductionType.RoughTube);
        row.ProductionTypeDisplay.Should().Be("荒管生产");
        row.SourceHeatNo.Should().Be("HN-001");
        row.SourceName.Should().Be("供应商X");
        row.WorkOrderNo.Should().Be("WO-B-FIN-1");
        row.SalesOrderNo.Should().Be("SO001");
        row.Salesman.Should().Be("业务员A");
    }

    [Fact]
    public async Task GetKanbanAsync_到料日_取批次最近生产记录执行日()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-FIN-2", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        var pgId = batch.ProcessGroups.First().Id;
        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pgId,
                ProcessName = ProcessKeys.InProcessRepair,
                SectionName = SectionKeys.OuterPolish,
                SequenceNumber = 1,
                ExecDate = new DateTime(2026, 8, 3)
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = pgId,
                ProcessName = ProcessKeys.InProcessRepair,
                SectionName = SectionKeys.OuterPolish,
                SequenceNumber = 1,
                ExecDate = new DateTime(2026, 8, 9)
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().HaveCount(1);
        var row = result.Single();
        row.KanbanStage.Should().Be("待检验");
        row.ReceiveDate.Should().Be(new DateTime(2026, 8, 9)); // 最近生产记录执行日
    }

    [Fact]
    public async Task GetKanbanAsync_有检验无生产记录批次_归入检验中()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-FIN-5", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        // 已有检验记录 → 归入检验中（不再有「待到料」档）
        await SeedFinalInspectionAsync(ctx, batch);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().HaveCount(1);
        var row = result.Single();
        row.KanbanStage.Should().Be("检验中");
        row.ReceiveDate.Should().Be(batch.CreatedTime.DateTime); // 无生产记录 → 兜底批次创建时间
        row.MaxInspectionDate.Should().Be(DateTime.Today);
    }

    [Fact]
    public async Task GetKanbanAsync_InProgress批次_不纳入看板()
    {
        using var ctx = CreateDbContext();
        // 批次状态非「成检」，即使下一工段为检验且为最后一道，也不纳入成检计划
        await SeedBatchAsync(ctx, "B-IP-1", BatchStatus.InProgress,
            currentSectionName: SectionKeys.OuterPolish, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Inspection, nextProcess: ProcessKeys.AdditionalFinalInspection,
            processGroups: new[] { (ProcessKeys.RoughTubeProcessing, 1), (ProcessKeys.AdditionalFinalInspection, 2) });

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetKanbanAsync_已入库批次_脱离看板()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-FIN-3", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        await SeedFinalInspectionAsync(ctx, batch);
        await SeedInboundAsync(ctx, batch);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetKanbanAsync_检验数据按生产批号成检类型匹配()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-TYPE-1", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });

        // 同批次两条检验记录：非成检生产模式(PMI) + 正式成检(表检)，正式成检行只应匹配正式成检记录
        // 无技术要求 → 兜底 {表检}，正式成检行唯一要求项(表检)已检 → 完成检验待入库
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.PMIInspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = "外观检验", // 非「成检」生产模式 → 无成检类型
            Quantity = 50,
            QualifiedQuantity = 50
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today.AddDays(1),
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
            Quantity =30,
            QualifiedQuantity = 30
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().HaveCount(1);
        var row = result.Single();
        row.KanbanStage.Should().Be("完成检验待入库");
        row.InspectionType.Should().Be(InspectionStage.FormalInspection);
        row.PmiDate.Should().BeNull();                     // PMI 记录无成检类型，不匹配正式成检行
        row.VisualDate.Should().Be(DateTime.Today.AddDays(1));
        row.InspectionCount.Should().Be(1);
        row.TotalQuantity.Should().Be(30);
        row.QualifiedQuantity.Should().Be(30);
    }

    [Fact]
    public async Task GetKanbanAsync_流转支数_检验支数分组求和取最大减严重次品()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-REQ-1", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });

        // 同项目(表检)两条记录求和 100，另一项目(超声) 100 → 检验支数取最大 100；严重次品=20 → 流转支数=80
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
            Quantity =60,
            QualifiedQuantity = 60,
            // 2026-11-02 起三档（返整 10 + 可入备库 5 + 入次品库 5）合并为单值严重次品支
            DefectTotalQuantity = 20
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today.AddDays(1),
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
            Quantity =40,
            QualifiedQuantity = 40
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Ultrasonic),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
            Quantity =100,
            QualifiedQuantity = 100
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.TotalQuantity.Should().Be(100);       // 表检求和 100 = 超声 100 → 取最大 100
        // 2026-11-02 起严重次品支统一落在「入次品库」列承载，返整/可入备库两列恒 0
        row.DefectReworkQuantity.Should().Be(0);
        row.DefectWarehouseQuantity.Should().Be(0);
        row.DefectScrapQuantity.Should().Be(20);
        row.QualifiedQuantity.Should().Be(80);    // 100 - 20
    }

    [Fact]
    public async Task GetKanbanAsync_流转支数_次品大于检验支数归零()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-REQ-2", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });

        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            SectionName = nameof(SectionKeys.Inspection),
            InspectionDate = DateTime.Today,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection, // 2026-10-18：成检判定看生产模式名称
            Quantity =10,
            QualifiedQuantity = 10,
            // 2026-11-02 起三档合并为单值严重次品支：8 + 9 = 17
            DefectTotalQuantity = 17
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.TotalQuantity.Should().Be(10);
        row.QualifiedQuantity.Should().Be(0);     // 10 - 17 < 0 → 归零
    }

    [Fact]
    public async Task GetKanbanAsync_生产支数重量_定尺按切后支数()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-CUT-1", BatchStatus.InFinalInspection,
            cutRequirement: true, productUnitWeight: 2.5m,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        await SeedCutRecordAsync(ctx, batch, postCutQuantity: 40);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.ProductionCutQuantity.Should().Be(40);
        row.ProductionWeight.Should().Be(100m); // 40 * 2.5
    }

    [Fact]
    public async Task GetKanbanAsync_生产支数重量_非定尺按加工支数理论重量()
    {
        using var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "B-CUT-2", BatchStatus.InFinalInspection,
            lengthStatus: "NonFixed", cutRequirement: true, theoreticalOutputWeight: 800,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        await SeedCutRecordAsync(ctx, batch, quantity: 30);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.ProductionCutQuantity.Should().Be(30);
        row.ProductionWeight.Should().Be(800m);
    }

    [Fact]
    public async Task GetKanbanAsync_技术要求要求项全部检验_归入完成检验待入库()
    {
        using var ctx = CreateDbContext();
        // 要求项 = 表检 + 涡流+超声波（技术要求）= 3 项
        await SeedRequirementAsync(ctx,
            surfaceInspection: InspectionRequirementStage.FinalOnly,
            eddyCurrent: InspectionRequirementStage.FinalOnly, ultrasonicTest: InspectionRequirementStage.FinalOnly);
        // 批次已不再冗余项次 → 技术要求一律经「批次工单号 → 工单() → OrderItem → ProductRequirement」关联
        await SeedWorkOrderAsync(ctx, "WO-B-REQ-1", "SO001", "1");
        var batch = await SeedBatchAsync(ctx, "B-REQ-1", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        // 3 项要求全部检验完毕 → 完成检验待入库
        await SeedFinalInspectionsAsync(ctx, batch,
            SectionKeys.Inspection,
            SectionKeys.EddyCurrent, SectionKeys.Ultrasonic);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        result.Should().HaveCount(1);
        var row = result.Single();
        row.KanbanStage.Should().Be("完成检验待入库");
        // 技术要求检验项填充（含必检项数）
        row.ReqCount.Should().Be(3);
        row.ReqVisual.Should().BeTrue();
        row.ReqEddy.Should().BeTrue();
        row.ReqUltrasonic.Should().BeTrue();
        row.ReqPmi.Should().BeFalse();
        row.ReqEndoscopy.Should().BeFalse();
        row.ReqHydro.Should().BeFalse();
        row.ReqUnderwater.Should().BeFalse();
        row.ReqPortColoring.Should().BeFalse();
    }

    [Fact]
    public async Task GetKanbanAsync_技术要求部分检验_仍归入检验中()
    {
        using var ctx = CreateDbContext();
        await SeedRequirementAsync(ctx,
            surfaceInspection: InspectionRequirementStage.FinalOnly,
            eddyCurrent: InspectionRequirementStage.FinalOnly, ultrasonicTest: InspectionRequirementStage.FinalOnly);
        await SeedWorkOrderAsync(ctx, "WO-B-REQ-2", "SO001", "1");
        var batch = await SeedBatchAsync(ctx, "B-REQ-2", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        // 只检验了表检，涡流+超声波未检 → 要求项 3 ⊄ 已检 1 → 仍检验中
        await SeedFinalInspectionsAsync(ctx, batch,
            SectionKeys.Inspection);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.KanbanStage.Should().Be("检验中");
        row.ReqCount.Should().Be(3);
        result.Should().NotContain(x => x.KanbanStage == "完成检验待入库");
    }

    [Fact]
    public async Task GetKanbanAsync_无技术要求_默认表检全检_归入完成检验待入库()
    {
        using var ctx = CreateDbContext();
        // 无 OrderItem/ProductRequirement 关联 → 非工单批次兜底：{表检} 正式成检与预成检均要求
        var batch = await SeedBatchAsync(ctx, "B-REQ-3", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: true,
            nextSectionName: SectionKeys.Warehouse, nextProcess: ProcessKeys.InProcessRepair,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1), (ProcessKeys.AdditionalFinalInspection, 2) });
        // 表检已检 → 完成检验待入库
        await SeedFinalInspectionsAsync(ctx, batch,
            SectionKeys.Inspection);

        var svc = CreateService(ctx);
        var result = await svc.GetKanbanAsync();

        var row = result.Single();
        row.KanbanStage.Should().Be("完成检验待入库");
        row.ReqCount.Should().Be(1);
        row.ReqVisual.Should().BeTrue();
        row.ReqPmi.Should().BeFalse();
        row.ReqEddy.Should().BeFalse();
    }

    // ========== 待检批支重汇总（行=检验项，列=待检验/检验中/汇总数据；
    // 统计要求该检验项且尚未完成该检验的看板批次，每列批次数/生产支数/生产重量，预+正式合并、按批次去重） ==========

    [Fact]
    public async Task GetSummaryAsync_待检量_已检检验项不纳入_按看板状态分列()
    {
        using var ctx = CreateDbContext();
        // A：待检验（无检验记录），无技术要求 → 兜底 {表检}，未检
        await SeedBatchAsync(ctx, "B-SUM-A", BatchStatus.InFinalInspection,
            salesOrderNo: "SO001",
            theoreticalOutputQty: 100, productUnitWeight: 80m);
        // B：正式成检只做了表检 → 表检已检不计入待检
        var b = await SeedBatchAsync(ctx, "B-SUM-B", BatchStatus.InFinalInspection,
            salesOrderNo: "SO002",
            theoreticalOutputQty: 50, productUnitWeight: 60m);
        await SeedInspectionAsync(ctx, b, SectionKeys.Inspection);
        // C：待检验（无检验记录），全部未检
        await SeedBatchAsync(ctx, "B-SUM-C", BatchStatus.InFinalInspection,
            salesOrderNo: "SO003",
            theoreticalOutputQty: 80, productUnitWeight: 70m,
            processGroups: new[] { (ProcessKeys.InProcessRepair, 1) });
        // D：完成检验待入库（表检已检，未入库）→ 已检，不计入任何检验项
        var d = await SeedBatchAsync(ctx, "B-SUM-D", BatchStatus.InFinalInspection,
            salesOrderNo: "SO004",
            theoreticalOutputQty: 120, productUnitWeight: 100m);
        await SeedInspectionAsync(ctx, d, SectionKeys.Inspection);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        // PMI：兜底不含 PMI（A/C/D 均无技术要求）→ 全 0
        var pmi = rows.Single(r => r.InspectionItemName == "PMI检验");
        pmi.WaitingInspectionCount.Should().Be(0);
        pmi.InspectingCount.Should().Be(0);
        pmi.TotalCount.Should().Be(0);

        // 表检：待检验=A+C；检验中=0（B/D 表检已检，不纳入待检）→ 汇总 2 批 / 180 支 / 13600kg
        var visual = rows.Single(r => r.InspectionItemName == "表检");
        visual.WaitingInspectionCount.Should().Be(2);
        visual.InspectingCount.Should().Be(0);
        visual.TotalCount.Should().Be(2);
        visual.TotalQuantity.Should().Be(180);
        visual.TotalWeight.Should().Be(13600m);

        // 无要求项恒 0
        var eddy = rows.Single(r => r.InspectionItemName == "涡流");
        eddy.TotalCount.Should().Be(0);
        eddy.TotalQuantity.Should().Be(0);
        eddy.TotalWeight.Should().Be(0);
    }
}
