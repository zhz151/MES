using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using MES.Core.Constants;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Services.WorkOrder;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 定尺工单服务测试：长度查询（空白入参兜底）、长度双映射构建、
/// 联通视图列表（长度级成品定尺/成品表检 + 工单级盈亏预算/批次定尺）、打印 PDF 字节。
/// </summary>
public class FixedLengthWorkOrderServiceTests : TestBase
{
    private static FixedLengthWorkOrderService CreateService(AppDbContext ctx)
    {
        return new(ctx, NullLogger<FixedLengthWorkOrderService>.Instance, new MemoryCache(new MemoryCacheOptions()));
    }

    private static async Task SeedFixedAsync(AppDbContext ctx, string workOrderNo, string salesOrderNo,
        string mainNo, decimal length, int plannedQuantity = 10, int workOrderId = 1)
    {
        ctx.FixedLengthWorkOrders.Add(new FixedLengthWorkOrder
        {
            WorkOrderId = workOrderId,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            Length = length,
            PlannedQuantity = plannedQuantity
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string workOrderNo,
        string salesOrderNo, string mainNo, bool cutRequirement, int theoreticalOutputQty,
        string batchNo = "BATCH",
        int realtimeOutputQty = 0, int realtimePreLossQty = 0, int processInspectionDefectQty = 0,
        bool? cutExecution = null, int? cutQuantity = null, CutDoubtType? cutDoubt = null,
        string? manufacturingStatus = null, string? manufacturingStatusAppendix = null)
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
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "Hard",
            LengthStatus = "Fixed",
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
            TotalItemCount = 1,
            CutRequirement = cutRequirement,
            TheoreticalOutputQty = theoreticalOutputQty,
            RealtimeTheoreticalOutputQty = realtimeOutputQty,
            RealtimePreLossOutputQty = realtimePreLossQty,
            ProcessInspectionDefectQty = processInspectionDefectQty,
            CutExecution = cutExecution,
            CutQuantity = cutQuantity,
            CutDoubt = cutDoubt,
            ManufacturingStatus = manufacturingStatus,
            ManufacturingStatusAppendix = manufacturingStatusAppendix
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private static async Task SeedCutRecordAsync(AppDbContext ctx, int batchId, decimal finishedCutLength,
        int postCutQuantity, DateTime? execDate = null)
    {
        var rec = new ProductionRecord
        {
            ProductionBatchId = batchId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.CutToLength,
            SequenceNumber = 5,
            ExecDate = execDate ?? DateTime.Today,
            ProductStatus = ProductStatuses.Finished
        };
        rec.CutLines.Add(new ProductionRecordCutLine
        {
            FinishedCutLength = finishedCutLength,
            PostCutQuantity = postCutQuantity,
            SortOrder = 1,
            ProcessGroupId = rec.ProcessGroupId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8"
        });
        ctx.ProductionRecords.Add(rec);
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo,
        DeliveryState deliveryState, string? deliveryStateAppendix = null)
    {
        ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-1",
            OrderItemIds = "1",
            CombinedItemNos = "1",
            Salesman = "张三",
            StandardCode = "GB/T 14976",
            PlantGrade = "304",
            Specification = "219*8",
            DeliveryState = deliveryState,
            DeliveryStateAppendix = deliveryStateAppendix
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedInspectionAsync(AppDbContext ctx, int batchId, string fixedLength,
        int quantity, int defectQuantity, DateTime inspectionDate)
    {
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batchId,
            SectionName = SectionKeys.Inspection,
            ProductStatus = ProductStatuses.Finished,
            FixedLength = fixedLength,
            Quantity = quantity,
            DefectTotalQuantity = defectQuantity,
            InspectionDate = inspectionDate
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedInventoryBatchAsync(AppDbContext ctx, int warehouseId, string inventoryBatchNo,
        string? productionBatchNo, decimal maxLength, int quantity, DateTime inboundDate,
        string? manufacturingStatus = null, string? manufacturingStatusAppendix = null)
    {
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = inventoryBatchNo,
            WarehouseId = warehouseId,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "生产入库",
            InboundDate = inboundDate,
            ProductionBatchNo = productionBatchNo,
            MaxLength = maxLength,
            InitialQuantity = quantity,
            InitialWeight = quantity * 100m,
            RemainingQuantity = quantity,
            RemainingWeight = quantity * 100m,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            ManufacturingStatus = manufacturingStatus,
            ManufacturingStatusAppendix = manufacturingStatusAppendix
        });
        await ctx.SaveChangesAsync();
    }

    // ========== 长度查询 ==========

    [Fact]
    public async Task GetLengthsByWorkOrderNoAsync_空白入参_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.GetLengthsByWorkOrderNoAsync("  ")).Should().BeEmpty();
        (await svc.GetLengthsByWorkOrderNoAsync(null!)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetLengthsByWorkOrderNoAsync_命中返回长度集合()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m);
        await SeedFixedAsync(ctx, "WO-2", "SO-1", "M-1", 8000m);
        var svc = CreateService(ctx);

        var lengths = await svc.GetLengthsByWorkOrderNoAsync("WO-1");

        lengths.Should().Equal(6000m);
    }

    // ========== GetLengthMapsAsync ==========

    [Fact]
    public async Task GetLengthMapsAsync_构建工单号映射()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m);
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 4000m);
        await SeedFixedAsync(ctx, "WO-2", "SO-2", "M-2", 8000m);
        var svc = CreateService(ctx);

        var maps = await svc.GetLengthMapsAsync();

        maps.ByWorkOrderNo["WO-1"].Should().BeEquivalentTo(new[] { 6000m, 4000m });
        maps.ByWorkOrderNo["WO-2"].Should().Equal(8000m);
        // 工单号键大小写不敏感
        maps.ByWorkOrderNo.Should().ContainKey("wo-1");
    }

    // ========== GetListAsync ==========

    [Fact]
    public async Task GetListAsync_无定尺工单_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var list = await svc.GetListAsync();

        list.Should().BeEmpty();
    }

    [Fact]
    public async Task GetListAsync_长度级成品定尺与工单级盈亏预算批次定尺()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m, plannedQuantity: 10);

        // 已定尺批：投料成品 100、过程检次成 3 → 理论 97；定尺支数 5 → 实切盈缺 5−97=−92
        var cutBatch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: true, 100, "BATCH-CUT",
            realtimeOutputQty: 120, realtimePreLossQty: 4, processInspectionDefectQty: 3,
            cutExecution: true, cutQuantity: 5, cutDoubt: CutDoubtType.QuantityMismatch);
        // 待定尺批：投料成品 40、过程检次成 2 → 理论 38
        await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: true, 40, "BATCH-PENDING",
            realtimeOutputQty: 30, realtimePreLossQty: 1, processInspectionDefectQty: 2,
            cutExecution: false);
        // 无需定尺批：不计入待定尺/已定尺，但其实时成品/预损仍计入盈亏预算
        await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: false, 50, "BATCH-NOCUT",
            realtimeOutputQty: 60, realtimePreLossQty: 0);

        await SeedCutRecordAsync(ctx, cutBatch.Id, 6000m, 5, new DateTime(2026, 9, 1));
        var svc = CreateService(ctx);

        var list = await svc.GetListAsync();

        var row = list.Should().ContainSingle().Subject;
        row.WorkOrderNo.Should().Be("WO-1");
        row.Length.Should().Be(6000m);
        row.PlannedQuantity.Should().Be(10);

        // G5 成品定尺（工单+长度）
        row.CutQuantity.Should().Be(5);
        row.CutDeadline.Should().Be(new DateTime(2026, 9, 1));
        row.CutSurplus.Should().Be(-5);            // 切后支数 5 − 需求支数 10

        // G3 定尺工单盈亏预算（工单级）
        row.TotalRequirement.Should().Be(10);
        row.RealtimeOutputQty.Should().Be(210);   // 120 + 30 + 60
        row.RealtimePreLossQty.Should().Be(5);    // 4 + 1 + 0
        row.BudgetSurplus.Should().Be(195);       // 210 - 5 - 10
        row.BudgetSurplusStatus.Should().Be("略"); // 无执行摘要 → ScheduleStage 默认 0（工单暂停）

        // G4 工单批次定尺（工单级）
        row.PendingCutBatchCount.Should().Be(1);
        row.PendingCutBatchQty.Should().Be(38);
        row.CutBatchCount.Should().Be(1);
        row.CutBatchTheoreticalQty.Should().Be(97);
        row.CutBatchActualQty.Should().Be(5);
        row.CutBatchSurplus.Should().Be(-92);      // 已定尺批实际成支 5 − 理论成支 97
    }

    [Fact]
    public async Task GetListAsync_多长度_切后支数按长度过滤且批次定尺为工单级共享()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m);
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 4000m);
        var batch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: true, 100, cutExecution: true, cutQuantity: 5);
        await SeedCutRecordAsync(ctx, batch.Id, 6000m, 5);
        var svc = CreateService(ctx);

        var list = await svc.GetListAsync();

        list.Should().HaveCount(2);
        list.Single(r => r.Length == 6000m).CutQuantity.Should().Be(5);
        list.Single(r => r.Length == 4000m).CutQuantity.Should().Be(0);
        // 切后盈缺按长度各自扣减（需求支数各 10）
        list.Single(r => r.Length == 6000m).CutSurplus.Should().Be(-5);
        list.Single(r => r.Length == 4000m).CutSurplus.Should().Be(-10);
        // 工单级聚合为共享值（两行一致）
        list.All(r => r.CutBatchActualQty == 5).Should().BeTrue();
    }

    [Fact]
    public async Task GetListAsync_成品表检数据_临界成品优先且排除备料成品()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m, plannedQuantity: 10);
        await SeedWorkOrderAsync(ctx, "WO-1", DeliveryState.Hard);

        // 临界批：制造状态 Bright ≠ 工单交态 Hard
        var criticalBatch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-CRIT",
            manufacturingStatus: "Bright");
        // 订单批：制造状态 Hard = 工单交态 Hard
        var orderBatch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-ORDER",
            manufacturingStatus: "Hard");
        await SeedInspectionAsync(ctx, criticalBatch.Id, "6000", 3, 1, new DateTime(2026, 9, 1));
        await SeedInspectionAsync(ctx, orderBatch.Id, "6000", 5, 2, new DateTime(2026, 9, 2));

        // 备料成品：定尺工单有行但无工单实体 → 成品归属=Stock → 表检不计入
        await SeedFixedAsync(ctx, "WO-3", "SO-1", "M-1", 6000m, plannedQuantity: 10);
        var stockBatch = await SeedBatchAsync(ctx, "WO-3", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-STOCK",
            manufacturingStatus: "Hard");
        await SeedInspectionAsync(ctx, stockBatch.Id, "6000", 9, 0, new DateTime(2026, 9, 3));

        var svc = CreateService(ctx);

        var list = await svc.GetListAsync();

        var row = list.Single(r => r.WorkOrderNo == "WO-1");
        row.ArrivedQuantity.Should().Be(3);        // 临界优先：订单批 5 支不计
        row.DefectQuantity.Should().Be(1);
        row.QualifiedQuantity.Should().Be(2);
        row.QualifiedSurplus.Should().Be(-8);      // 合格 2 − 需求 10
        row.InspectionDeadline.Should().Be(new DateTime(2026, 9, 1));

        list.Single(r => r.WorkOrderNo == "WO-3").ArrivedQuantity.Should().Be(0);
    }

    [Fact]
    public async Task GetListAsync_成品入库_只统计订单成品区且临界成品优先()
    {
        var ctx = CreateDbContext();
        await SeedFixedAsync(ctx, "WO-1", "SO-1", "M-1", 6000m, plannedQuantity: 10);
        await SeedFixedAsync(ctx, "WO-2", "SO-1", "M-1", 6000m, plannedQuantity: 10);
        await SeedWorkOrderAsync(ctx, "WO-1", DeliveryState.Hard);
        await SeedWorkOrderAsync(ctx, "WO-2", DeliveryState.Hard);

        // 临界批（制态 Bright ≠ 交态 Hard）与订单批（制态 Hard = 交态 Hard）
        var criticalBatch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-CRIT",
            manufacturingStatus: "Bright");
        var orderBatch = await SeedBatchAsync(ctx, "WO-1", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-ORDER",
            manufacturingStatus: "Hard");
        var orderBatch2 = await SeedBatchAsync(ctx, "WO-2", "SO-1", "M-1",
            cutRequirement: false, theoreticalOutputQty: 0, batchNo: "B-ORDER-2",
            manufacturingStatus: "Hard");

        var fg = await SeedWarehouseAsync(ctx, "订单成品区", WarehouseCodes.FinishedGoods);
        var fgStock = await SeedWarehouseAsync(ctx, "备料成品区", WarehouseCodes.FinishedStock);

        // 订单成品区：临界 3 支 + 订单 5 支（临界优先 → 只取 3）
        await SeedInventoryBatchAsync(ctx, fg.Id, "CK-1", criticalBatch.ProductionBatchNo, 6000m, 3,
            new DateTime(2026, 9, 1), manufacturingStatus: "Bright");
        await SeedInventoryBatchAsync(ctx, fg.Id, "CK-2", orderBatch.ProductionBatchNo, 6000m, 5,
            new DateTime(2026, 9, 2), manufacturingStatus: "Hard");
        // 备料成品区：合格也不计入
        await SeedInventoryBatchAsync(ctx, fgStock.Id, "CK-3", orderBatch.ProductionBatchNo, 6000m, 9,
            new DateTime(2026, 9, 3), manufacturingStatus: "Hard");
        // WO-2 仅订单成品入库
        await SeedInventoryBatchAsync(ctx, fg.Id, "CK-4", orderBatch2.ProductionBatchNo, 6000m, 7,
            new DateTime(2026, 9, 4), manufacturingStatus: "Hard");

        var svc = CreateService(ctx);

        var list = await svc.GetListAsync();

        var row1 = list.Single(r => r.WorkOrderNo == "WO-1");
        row1.InboundQuantity.Should().Be(3);       // 临界优先，订单 5 支与备料 9 支均不计
        row1.InboundDeadline.Should().Be(new DateTime(2026, 9, 1));
        row1.InboundSurplus.Should().Be(-7);       // 3 − 需求 10

        var row2 = list.Single(r => r.WorkOrderNo == "WO-2");
        row2.InboundQuantity.Should().Be(7);
        row2.InboundSurplus.Should().Be(-3);
    }

    // ========== 打印 ==========

    [Fact]
    public async Task PrintFileAsync_返回PDF字节()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.PrintFileAsync("定尺工单", new List<Dictionary<string, object>>
        {
            new() { ["WorkOrderNo"] = "WO-1", ["Length"] = 6000m }
        }, new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号", Width = 30 },
            new() { Key = "Length", Label = "定尺长", Width = 20 }
        });

        bytes.Should().NotBeNullOrEmpty();
        bytes.Length.Should().BeGreaterThan(10);
    }
}
