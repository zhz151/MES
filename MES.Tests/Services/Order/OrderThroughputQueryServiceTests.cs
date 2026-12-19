using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 生产投料产出查询服务测试（2026-12 改版，口径对齐订单进度树简化版）：
/// 仅三类生产批次（荒管/半成品/库料改制）、投料与次品废品不扣退货、产出按批号归属工单、
/// 成品区订+临合计为产出成品、备料成品区为备料、余料库为余料、次品/废品两列合计、
/// 四比率（分母=投料量）与 null 分支、工单数判据、完成月归属 / 12 个月窗口 / 日期区间聚合、
/// 下钻明细与月度行同源同口径。
/// </summary>
public class OrderThroughputQueryServiceTests : TestBase
{
    private const string OrderA = "SO-A";
    private const string OrderB = "SO-B";

    private static OrderThroughputQueryService CreateService(AppDbContext ctx) => new(ctx);

    /// <summary>造一条工单执行快照行（订单月归属只取 SalesOrderNo / ScheduleStage / WarehousingEndDate；WorkOrderNo 为批次归属键）</summary>
    private static WorkOrderExecutionSummary NewSummary(string orderNo, int stage,
        DateTime? warehousingEndDate, int woId = 1, string? workOrderNo = null)
        => new()
        {
            WorkOrderId = woId,
            WorkOrderNo = workOrderNo ?? $"WO-{orderNo}-{woId}",
            SalesOrderNo = orderNo,
            Salesman = "测试业务员",
            CustomerShortName = "测试客户",
            MaterialName = "无缝管",
            DeliveryState = "Fixed",
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = "Fixed",
            SignDate = new DateTime(2026, 1, 1),
            DeliveryDate = new DateTime(2026, 12, 1),
            SettlementMethod = "电汇",
            ScheduleStage = stage,
            WarehousingEndDate = warehousingEndDate,
            LastRefreshTime = new DateTime(2026, 9, 1, 10, 0, 0),
            CreatedBy = "u1",
        };

    /// <summary>造一条生产批次（工单号默认 WO-{orderNo}-1，与单工单订单的默认 Summary 工单号一致）</summary>
    private static ProductionBatch NewProductionBatch(string batchNo, string orderNo, string? productionType,
        decimal? inputWeight, string? workOrderNo = null)
        => new()
        {
            ProductionBatchNo = batchNo,
            ManufacturingItem = OrderMatch.Order,
            ProductionType = productionType,
            InputWeight = inputWeight,
            WorkOrderNo = workOrderNo ?? $"WO-{orderNo}-1",
            SalesOrderNo = orderNo,
            Salesman = "测试业务员",
            MaterialName = "无缝管",
            SettlementMethod = "电汇",
            StandardCode = "GB/T13296-2023",
            DeliveryState = "Fixed",
            LengthStatus = "Fixed",
            PlantGrade = "Q345B",
            Specification = "219*8",
            TechnicalRequirements = "无",
            CreatedBy = "u1",
        };

    /// <summary>造一条入库批次（产出归属只看主批号/附加批号、仓库 Code、MaterialForm、QualityStatus、InitialWeight）</summary>
    private static InventoryBatch NewInventoryBatch(int warehouseId, string batchNo,
        MaterialForm form, QualityStatus? quality, decimal initialWeight,
        string? productionBatchNo = null, string? additionalBatchEntries = null)
        => new()
        {
            InventoryBatchNo = batchNo,
            WarehouseId = warehouseId,
            MaterialForm = form,
            QualityStatus = quality,
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "生产入库",
            PlantGrade = "Q345B",
            Specification = "219*8",
            InitialQuantity = (int)initialWeight,
            InitialWeight = initialWeight,
            RemainingQuantity = (int)initialWeight,
            RemainingWeight = initialWeight,
            InboundDate = new DateTime(2026, 1, 5),
            ProductionBatchNo = productionBatchNo,
            AdditionalBatchEntries = additionalBatchEntries,
            CreatedBy = "u1",
        };

    /// <summary>造一条退货出库记录（新口径不再扣减，仅用于验证不扣退货）</summary>
    private static OutboundRecord NewReturnOut(long id, int inventoryBatchId, decimal weight)
        => new()
        {
            Id = id,
            InventoryBatchId = inventoryBatchId,
            OutboundType = OutboundType.ReturnOut,
            OutboundQuantity = (int)weight,
            OutboundWeight = weight,
            OutboundDate = new DateTime(2026, 1, 10),
            CreatedTime = DateTimeOffset.Now,
            CreatedBy = "u1",
            UpdatedTime = DateTimeOffset.Now,
            UpdatedBy = "u1",
        };

    private static async Task<Warehouse> SeedWarehouseWithCodeAsync(AppDbContext ctx, string code, string name)
    {
        var wh = new Warehouse { Code = code, Name = name };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>造一条订单列表读模型行（下钻明细的订单头字段来源）</summary>
    private static OrderListSummary NewOrderListSummary(int orderId, string orderNo, DateTime signDate,
        string customerShortName = "终端客户甲", bool hasDelayPenalty = false,
        int totalContractWeight = 1000, int itemCount = 2, DateTime? deliveryEnd = null)
        => new()
        {
            OrderId = orderId,
            OrderNumber = orderNo,
            SignDate = signDate,
            Salesman = "测试业务员",
            CustomerShortName = customerShortName,
            DeliveryStart = deliveryEnd,
            DeliveryEnd = deliveryEnd,
            HasDelayPenalty = hasDelayPenalty,
            TotalContractWeight = totalContractWeight,
            ItemCount = itemCount,
            Status = SalesOrderStatus.Confirmed,
            LastChangeDate = signDate,
            CreatedTime = DateTimeOffset.Now,
            CreatedBy = "u1",
        };

    // ===================== 完成月归属 / 工单数 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_按订单完成月聚合_工单数与投料同月归并()
    {
        var ctx = CreateDbContext();
        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 5);
        var prevMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        // SO-A 两个工单均完成 → 完成日取最大值 prevMonth+9（同月）
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, prevMonth.AddDays(4), woId: 1, workOrderNo: "WO-A1"),
            NewSummary(OrderA, stage: 1, prevMonth.AddDays(9), woId: 2, workOrderNo: "WO-A2"),
            // SO-B 单工单完成 thisMonth+3
            NewSummary(OrderB, stage: 1, thisMonth.AddDays(3), woId: 3, workOrderNo: "WO-B1"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.SemiFinished, 500m, workOrderNo: "WO-A2"),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.InProcess, 2000m, workOrderNo: "WO-B1"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync();

        result.Months.Should().HaveCount(2);
        result.Months[0].Month.Should().Be(prevMonth.ToString("yyyy-MM"));
        result.Months[0].WorkOrderCount.Should().Be(2);
        result.Months[0].InputWeight.Should().Be(1500m);
        result.Months[1].Month.Should().Be(thisMonth.ToString("yyyy-MM"));
        result.Months[1].WorkOrderCount.Should().Be(1);
        result.Months[1].InputWeight.Should().Be(2000m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_订单级档位归并序_任一行非完成档即整单不计入()
    {
        var ctx = CreateDbContext();
        // SO-A 两个工单：一个完成、一个仍在生产（档 3）→ 归并后档位=3，整单不计入
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 1, 15), woId: 1),
            NewSummary(OrderA, stage: 3, null, woId: 2));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync();

        result.Months.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_窗口外完成月与无完成月隐藏()
    {
        var ctx = CreateDbContext();
        var windowStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-11);
        // SO-A 完成日早于 12 个月窗口 → 隐藏
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, windowStart.AddDays(-1)));
        // SO-B 未完成（档 4 成检）→ 不产生行
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderB, stage: 4, null, woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 800m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync();

        result.Months.Should().BeEmpty();
    }

    // ===================== 日期区间（整区间聚合为单行，按真实完成日闭区间） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_整区间聚合为单行且按真实完成日纳入()
    {
        var ctx = CreateDbContext();
        // 三个完成日：2026-03-20 / 2026-04-02 / 2026-06-28，均落入 [2026-03-15, 2026-06-20]
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 20)),
            NewSummary(OrderB, stage: 1, new DateTime(2026, 4, 2)),
            NewSummary("SO-C", stage: 1, new DateTime(2026, 6, 28)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m),
            NewProductionBatch("PB-C1", "SO-C", ProductionTypeKeys.RoughTube, 300m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(
            new DateTime(2026, 3, 15), new DateTime(2026, 6, 20));

        var row = result.Months.Should().ContainSingle().Subject;
        row.Month.Should().Be("2026-03-15 - 2026-06-20");
        row.WorkOrderCount.Should().Be(2);         // SO-A + SO-B
        row.InputWeight.Should().Be(300m);         // 100 + 200（SO-C 完成日 06-28 超出止日）
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_边界按真实完成日直比含起止当日()
    {
        var ctx = CreateDbContext();
        // 边界四例：起日前一天 / 起日当天（含）/ 止日当天（含）/ 止日后一天
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary("SO-BEFORE", stage: 1, new DateTime(2026, 3, 14)),
            NewSummary("SO-ON-FROM", stage: 1, new DateTime(2026, 3, 15)),
            NewSummary("SO-ON-TO", stage: 1, new DateTime(2026, 4, 10)),
            NewSummary("SO-AFTER", stage: 1, new DateTime(2026, 4, 11)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-1", "SO-BEFORE", ProductionTypeKeys.RoughTube, 1m),
            NewProductionBatch("PB-2", "SO-ON-FROM", ProductionTypeKeys.RoughTube, 10m),
            NewProductionBatch("PB-3", "SO-ON-TO", ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-4", "SO-AFTER", ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var row = (await CreateService(ctx).GetMonthlySummaryAsync(
            new DateTime(2026, 3, 15), new DateTime(2026, 4, 10)))
            .Months.Should().ContainSingle().Subject;

        row.WorkOrderCount.Should().Be(2);         // 起日当天 + 止日当天
        row.InputWeight.Should().Be(110m);         // 10 + 100
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_默认窗口_仍按完成月分行()
    {
        var ctx = CreateDbContext();
        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 5);
        var lastMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1).AddDays(4);
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, lastMonth),
            NewSummary(OrderB, stage: 1, thisMonth));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync();

        result.Months.Should().HaveCount(2);
        result.Months[0].Month.Should().Be(lastMonth.ToString("yyyy-MM"));
        result.Months[1].Month.Should().Be(thisMonth.ToString("yyyy-MM"));
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_可查默认12个月窗口之外的历史完成月()
    {
        var ctx = CreateDbContext();
        var oldDone = new DateTime(DateTime.Today.Year - 3, 5, 12);
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, oldDone));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 700m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.GetMonthlySummaryAsync()).Months.Should().BeEmpty();

        var ranged = await service.GetMonthlySummaryAsync(
            new DateTime(oldDone.Year, 5, 1), new DateTime(oldDone.Year, 5, 31));
        var row = ranged.Months.Should().ContainSingle().Subject;
        row.Month.Should().Be($"{oldDone.Year}-05-01 - {oldDone.Year}-05-31");
        row.InputWeight.Should().Be(700m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_单端为空视为开放边界()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2020, 1, 10)),
            NewSummary(OrderB, stage: 1, new DateTime(2030, 1, 10)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        // 仅给止日 → 起点开放：2020-01-10 命中，2030-01-10（完成日 > 止日）排除
        var toOnly = (await service.GetMonthlySummaryAsync(null, new DateTime(2025, 12, 31)))
            .Months.Should().ContainSingle().Subject;
        toOnly.Month.Should().Be("不限 - 2025-12-31");
        toOnly.InputWeight.Should().Be(100m);

        // 仅给起日 → 终点开放：2030-01 命中，2020-01 排除
        var fromOnly = (await service.GetMonthlySummaryAsync(new DateTime(2025, 1, 1), null))
            .Months.Should().ContainSingle().Subject;
        fromOnly.Month.Should().Be("2025-01-01 - 不限");
        fromOnly.InputWeight.Should().Be(200m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_起晚于止返回空行()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(
            new DateTime(2026, 6, 1), new DateTime(2026, 3, 31));

        result.Months.Should().BeEmpty();
    }

    // ===================== 三类生产批次过滤 / 不扣退货 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_只统计三类生产批次_外购委外对外加工库存类型排除()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 1)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-2", OrderA, ProductionTypeKeys.SemiFinished, 200m),
            NewProductionBatch("PB-3", OrderA, ProductionTypeKeys.InProcess, 300m),
            // 以下均不在三类内 → 投料计数与产出归属锚点都不参与
            NewProductionBatch("PB-4", OrderA, ProductionTypeKeys.Inventory, 400m),
            NewProductionBatch("PB-5", OrderA, ProductionTypeKeys.OutsourcedPurchased, 500m),
            NewProductionBatch("PB-6", OrderA, ProductionTypeKeys.Subcontract, 600m),
            NewProductionBatch("PB-7", OrderA, ProductionTypeKeys.ExternalProcessing, 700m),
            NewProductionBatch("PB-8", OrderA, null, 800m));
        await ctx.SaveChangesAsync();

        var row = (await CreateService(ctx).GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.WorkOrderCount.Should().Be(1);
        row.InputWeight.Should().Be(600m);         // 100 + 200 + 300
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_投料重为空视为0_且不扣退货()
    {
        var ctx = CreateDbContext();
        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 1)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.SemiFinished, null));
        var defectBatch = NewInventoryBatch(defectWh.Id, "IB-D1", MaterialForm.Finished, QualityStatus.Defect,
            200m, productionBatchNo: "PB-A1");
        ctx.InventoryBatches.Add(defectBatch);
        await ctx.SaveChangesAsync();

        // 加一条退货出库：新口径不扣退货（投料量、次品均为毛值）
        ctx.OutboundRecords.Add(NewReturnOut(1L, defectBatch.Id, 50m));
        await ctx.SaveChangesAsync();

        var row = (await CreateService(ctx).GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.InputWeight.Should().Be(1000m);        // 不扣退货，空值批次计 0
        row.DefectWeight.Should().Be(200m);        // 不扣退货
        row.TotalOutputRate.Should().Be(200m / 1000m);
        row.DefectScrapRate.Should().Be(200m / 1000m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_分母为零_四比率均返回null()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 7, 1)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-N", OrderA, ProductionTypeKeys.RoughTube, null));
        await ctx.SaveChangesAsync();

        var row = (await CreateService(ctx).GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.WorkOrderCount.Should().Be(1);
        row.InputWeight.Should().Be(0m);
        row.TotalOutputRate.Should().BeNull();
        row.QualifiedRate.Should().BeNull();
        row.SurplusPreparedRate.Should().BeNull();
        row.DefectScrapRate.Should().BeNull();
    }

    // ===================== 产出归属（主批号优先 / 附加批号兜底） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_产出归属_主批号优先且附加批号兜底_未命中不计()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 5), woId: 1, workOrderNo: "WO-A1"),
            NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 6), woId: 2, workOrderNo: "WO-A2"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.SemiFinished, 2000m, workOrderNo: "WO-A2"));
        ctx.InventoryBatches.AddRange(
            // 主批号命中 WO-A1
            NewInventoryBatch(fgWh.Id, "IB-1", MaterialForm.Finished, QualityStatus.Qualified,
                300m, productionBatchNo: "PB-A1"),
            // 主批号空、附加批号命中 WO-A2
            NewInventoryBatch(fgWh.Id, "IB-2", MaterialForm.Finished, QualityStatus.Qualified,
                200m, additionalBatchEntries: ",PB-A2:5,"),
            // 主批号未命中 → 回退附加批号命中 WO-A1
            NewInventoryBatch(fgWh.Id, "IB-3", MaterialForm.Finished, QualityStatus.Qualified,
                100m, productionBatchNo: "PB-UNKNOWN", additionalBatchEntries: ",PB-A1:1,"),
            // 均不命中 → 整包不计
            NewInventoryBatch(fgWh.Id, "IB-4", MaterialForm.Finished, QualityStatus.Qualified,
                999m, productionBatchNo: "PB-X", additionalBatchEntries: ",PB-Y:1,"),
            // 无任何批号 → 不参与产出归属
            NewInventoryBatch(fgWh.Id, "IB-5", MaterialForm.Finished, QualityStatus.Qualified, 888m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var row = (await service.GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.FinishedWeight.Should().Be(600m);      // 300 + 200 + 100

        var order = (await service.GetOrderDetailsAsync("2026-06")).Should().ContainSingle().Subject;
        order.WorkOrders.Single(w => w.WorkOrderNo == "WO-A1").FinishedWeight.Should().Be(400m);
        order.WorkOrders.Single(w => w.WorkOrderNo == "WO-A2").FinishedWeight.Should().Be(200m);
    }

    // ===================== 产出分桶（成品 / 备料 / 余料 / 次品 / 废品） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_产出分桶_五桶归类与四比率口径()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStockWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        var wipWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var rawWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");
        var semiWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.SemiFinished, "半成品库");
        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        var externalWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.ExternalFinished, "外来成品待检区");
        var roundBarWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.RoundBar, "圆棒库");

        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 10000m));
        ctx.InventoryBatches.AddRange(
            // 产出成品（订+临合计）：FG + 合格 + 成品形态
            NewInventoryBatch(fgWh.Id, "IB-F1", MaterialForm.Finished, QualityStatus.Qualified, 1000m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(fgWh.Id, "IB-F2", MaterialForm.Finished, QualityStatus.Qualified, 500m, productionBatchNo: "PB-A1"),
            // FG 合格但非成品形态 → 不计入任何桶
            NewInventoryBatch(fgWh.Id, "IB-F3", MaterialForm.RoughTube, QualityStatus.Qualified, 777m, productionBatchNo: "PB-A1"),
            // 备料：FG_STOCK + 合格 + 成品形态
            NewInventoryBatch(fgStockWh.Id, "IB-P1", MaterialForm.Finished, QualityStatus.Qualified, 300m, productionBatchNo: "PB-A1"),
            // 余料：WIP + 合格（任意形态）
            NewInventoryBatch(wipWh.Id, "IB-S1", MaterialForm.Surplus, QualityStatus.Qualified, 200m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(wipWh.Id, "IB-S2", MaterialForm.Finished, QualityStatus.Qualified, 100m, productionBatchNo: "PB-A1"),
            // 次品：相关库房所有 Defect 合计（成品不合格区/荒管库/半成品库）
            NewInventoryBatch(defectWh.Id, "IB-D1", MaterialForm.Finished, QualityStatus.Defect, 60m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(rawWh.Id, "IB-D2", MaterialForm.RoughTube, QualityStatus.Defect, 40m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(semiWh.Id, "IB-D3", MaterialForm.SemiFinished, QualityStatus.Defect, 20m, productionBatchNo: "PB-A1"),
            // 废品：相关库房所有 Scrap 合计
            NewInventoryBatch(defectWh.Id, "IB-W1", MaterialForm.Finished, QualityStatus.Scrap, 50m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(rawWh.Id, "IB-W2", MaterialForm.RoughTube, QualityStatus.Scrap, 10m, productionBatchNo: "PB-A1"),
            // 非合格料（QualityStatus 为空）与本次重 ≤0 → 不计
            NewInventoryBatch(defectWh.Id, "IB-NULL", MaterialForm.Finished, null, 999m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(defectWh.Id, "IB-ZERO", MaterialForm.Finished, QualityStatus.Defect, 0m, productionBatchNo: "PB-A1"),
            // 不在产出库房清单内（外来待检区 / 圆棒库）→ 不计
            NewInventoryBatch(externalWh.Id, "IB-EXT", MaterialForm.Finished, QualityStatus.Qualified, 500m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(roundBarWh.Id, "IB-RB", MaterialForm.RoundBar, QualityStatus.Defect, 500m, productionBatchNo: "PB-A1"));
        await ctx.SaveChangesAsync();

        var row = (await CreateService(ctx).GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.FinishedWeight.Should().Be(1500m);
        row.PreparedWeight.Should().Be(300m);
        row.SurplusWeight.Should().Be(300m);
        row.DefectWeight.Should().Be(120m);
        row.ScrapWeight.Should().Be(60m);
        // 四比率：分母均为投料量 10000
        row.TotalOutputRate.Should().Be(2280m / 10000m);           // (1500+300+300+120+60)
        row.QualifiedRate.Should().Be(1500m / 10000m);
        row.SurplusPreparedRate.Should().Be(600m / 10000m);        // (300+300)
        row.DefectScrapRate.Should().Be(180m / 10000m);            // (120+60)
    }

    // ===================== 工单数判据 / 无相关工单的月隐藏 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_工单数只计拥有三类生产批次的工单_无此类工单的完成月隐藏()
    {
        var ctx = CreateDbContext();
        // 同一完成月（2026-06）SO-A 两个工单：仅 WO-A1 有荒管批次，WO-A2 只有外购批次
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 3), woId: 1, workOrderNo: "WO-A1"),
            NewSummary(OrderA, stage: 1, new DateTime(2026, 6, 4), woId: 2, workOrderNo: "WO-A2"),
            // SO-B 完成月只有对外加工批次 → 该月整行隐藏
            NewSummary(OrderB, stage: 1, new DateTime(2026, 7, 8), woId: 3, workOrderNo: "WO-B1"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.OutsourcedPurchased, 500m, workOrderNo: "WO-A2"),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.ExternalProcessing, 900m, workOrderNo: "WO-B1"));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var row = (await service.GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;

        row.Month.Should().Be("2026-06");
        row.WorkOrderCount.Should().Be(1);         // 只有 WO-A1
        row.InputWeight.Should().Be(100m);

        var details = await service.GetOrderDetailsAsync("2026-06");
        details.Should().ContainSingle().Which.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-A1");
    }

    // ===================== 下钻明细 =====================

    [Fact]
    public async Task GetOrderDetailsAsync_六项量与四比率_与同月报表行逐列一致()
    {
        var ctx = CreateDbContext();
        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
        var doneA = thisMonth.AddDays(4);
        var doneB = thisMonth.AddDays(19);
        var monthKey = thisMonth.ToString("yyyy-MM");

        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        var wipWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStockWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");

        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, doneA, woId: 1, workOrderNo: "WO-A1"),
            NewSummary(OrderB, stage: 1, doneB, woId: 2, workOrderNo: "WO-B1"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.InProcess, 2000m, workOrderNo: "WO-B1"));
        ctx.InventoryBatches.AddRange(
            NewInventoryBatch(fgWh.Id, "IB-F1", MaterialForm.Finished, QualityStatus.Qualified, 300m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(wipWh.Id, "IB-S1", MaterialForm.Surplus, QualityStatus.Qualified, 120m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(defectWh.Id, "IB-D1", MaterialForm.SemiFinished, QualityStatus.Defect, 60m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(fgStockWh.Id, "IB-P1", MaterialForm.Finished, QualityStatus.Qualified, 80m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(defectWh.Id, "IB-W1", MaterialForm.Finished, QualityStatus.Scrap, 40m, productionBatchNo: "PB-A1"));
        await ctx.SaveChangesAsync();

        // 退货 50：新口径两处均不扣
        var defectBatchId = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "IB-D1").Id;
        ctx.OutboundRecords.Add(NewReturnOut(1L, defectBatchId, 50m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var row = (await service.GetMonthlySummaryAsync()).Months.Should().ContainSingle().Subject;
        var details = await service.GetOrderDetailsAsync(monthKey);

        details.Should().HaveCount(row.WorkOrderCount);
        details.Should().HaveCount(2);
        details.Sum(d => d.InputWeight).Should().Be(row.InputWeight);
        details.Sum(d => d.FinishedWeight).Should().Be(row.FinishedWeight);
        details.Sum(d => d.PreparedWeight).Should().Be(row.PreparedWeight);
        details.Sum(d => d.SurplusWeight).Should().Be(row.SurplusWeight);
        details.Sum(d => d.DefectWeight).Should().Be(row.DefectWeight);
        details.Sum(d => d.ScrapWeight).Should().Be(row.ScrapWeight);
        details.Sum(d => d.WorkOrders.Count).Should().Be(row.WorkOrderCount);

        row.WorkOrderCount.Should().Be(2);
        row.InputWeight.Should().Be(3000m);
        row.FinishedWeight.Should().Be(300m);
        row.PreparedWeight.Should().Be(80m);
        row.SurplusWeight.Should().Be(120m);
        row.DefectWeight.Should().Be(60m);
        row.ScrapWeight.Should().Be(40m);
        row.TotalOutputRate.Should().Be(600m / 3000m);             // 300+80+120+60+40
        row.QualifiedRate.Should().Be(300m / 3000m);
        row.SurplusPreparedRate.Should().Be(200m / 3000m);         // 120+80
        row.DefectScrapRate.Should().Be(100m / 3000m);             // 60+40

        var a = details.Single(d => d.OrderNumber == OrderA);
        a.InputWeight.Should().Be(1000m);          // 不扣退货
        a.FinishedWeight.Should().Be(300m);
        a.PreparedWeight.Should().Be(80m);
        a.SurplusWeight.Should().Be(120m);
        a.DefectWeight.Should().Be(60m);
        a.ScrapWeight.Should().Be(40m);
        a.TotalOutputRate.Should().Be(600m / 1000m);
        a.QualifiedRate.Should().Be(300m / 1000m);
        a.SurplusPreparedRate.Should().Be(200m / 1000m);
        a.DefectScrapRate.Should().Be(100m / 1000m);

        var b = details.Single(d => d.OrderNumber == OrderB);
        b.InputWeight.Should().Be(2000m);
        b.FinishedWeight.Should().Be(0m);
        b.TotalOutputRate.Should().Be(0m);
        b.QualifiedRate.Should().Be(0m);
        b.SurplusPreparedRate.Should().Be(0m);
        b.DefectScrapRate.Should().Be(0m);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_工单明细_按工单号升序且合计等于订单级()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 2), woId: 1, workOrderNo: "WO-A2"),
            NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5), woId: 2, workOrderNo: "WO-A1"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.SemiFinished, 500m, workOrderNo: "WO-A2"));
        await ctx.SaveChangesAsync();

        var order = (await CreateService(ctx).GetOrderDetailsAsync(
            null, new DateTime(2026, 1, 1), new DateTime(2026, 3, 31)))
            .Should().ContainSingle().Subject;

        order.InputWeight.Should().Be(1500m);
        order.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-A1", "WO-A2");
        order.WorkOrders.Sum(m => m.InputWeight).Should().Be(order.InputWeight);
        order.WorkOrders.Sum(m => m.FinishedWeight).Should().Be(order.FinishedWeight);
        order.WorkOrders.Sum(m => m.PreparedWeight).Should().Be(order.PreparedWeight);
        order.WorkOrders.Sum(m => m.SurplusWeight).Should().Be(order.SurplusWeight);
        order.WorkOrders.Sum(m => m.DefectWeight).Should().Be(order.DefectWeight);
        order.WorkOrders.Sum(m => m.ScrapWeight).Should().Be(order.ScrapWeight);
        order.WorkOrders.Single(m => m.WorkOrderNo == "WO-A1").InputWeight.Should().Be(1000m);
        order.WorkOrders.Single(m => m.WorkOrderNo == "WO-A2").InputWeight.Should().Be(500m);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_订单头字段_取自订单列表读模型()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        ctx.OrderListSummaries.Add(NewOrderListSummary(11, OrderA, new DateTime(2025, 12, 20),
            customerShortName: "终端客户乙", hasDelayPenalty: true, totalContractWeight: 8888, itemCount: 7,
            deliveryEnd: new DateTime(2026, 2, 28)));
        await ctx.SaveChangesAsync();

        var order = (await CreateService(ctx).GetOrderDetailsAsync("2026-03")).Single();

        order.OrderId.Should().Be(11);
        order.CompletedDate.Should().Be(new DateTime(2026, 3, 5));
        order.SignDate.Should().Be(new DateTime(2025, 12, 20));
        order.Salesman.Should().Be("测试业务员");
        order.CustomerShortName.Should().Be("终端客户乙");
        order.DeliveryEnd.Should().Be(new DateTime(2026, 2, 28));
        order.HasDelayPenalty.Should().BeTrue();
        order.TotalContractWeight.Should().Be(8888);
        order.ItemCount.Should().Be(7);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_读模型缺行_头字段留省不阻断()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var order = (await CreateService(ctx).GetOrderDetailsAsync("2026-03")).Single();

        order.OrderId.Should().Be(0);
        order.CustomerShortName.Should().BeNull();
        order.ItemCount.Should().Be(0);
        order.InputWeight.Should().Be(1000m);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_日期区间模式_忽略月份键返回区间内全部订单()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 1, 15)),
            NewSummary(OrderB, stage: 1, new DateTime(2026, 2, 20)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 2000m));
        await ctx.SaveChangesAsync();

        var details = await CreateService(ctx).GetOrderDetailsAsync(
            null, new DateTime(2026, 1, 15), new DateTime(2026, 2, 28));

        details.Should().HaveCount(2);
        details.Sum(d => d.InputWeight).Should().Be(3000m);
        details.Select(d => d.OrderNumber).Should().Equal(OrderA, OrderB);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_默认模式_月份不符或为空返回空()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.GetOrderDetailsAsync("2026-02")).Should().BeEmpty();
        (await service.GetOrderDetailsAsync(null)).Should().BeEmpty();
        (await service.GetOrderDetailsAsync("  ")).Should().BeEmpty();
        (await service.GetOrderDetailsAsync("2026-03")).Should().ContainSingle();
    }

    [Fact]
    public async Task GetOrderDetailsAsync_非三类订单不列入()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, stage: 1, new DateTime(2026, 3, 5), woId: 1),
            NewSummary(OrderB, stage: 1, new DateTime(2026, 3, 20), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.OutsourcedPurchased, 2000m));
        await ctx.SaveChangesAsync();

        var details = await CreateService(ctx).GetOrderDetailsAsync("2026-03");

        details.Select(d => d.OrderNumber).Should().Equal(OrderA);
    }

    [Fact]
    public async Task GetOrderDetailsAsync_无完成订单_返回空列表()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, stage: 3, null));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        (await CreateService(ctx).GetOrderDetailsAsync("2026-03")).Should().BeEmpty();
    }
}
