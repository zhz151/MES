using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 投料产出总况查询服务测试：按「订单完成月」跨订单聚合投料 / 订单成品 / 余库料 / 次品 / 备料成品 / 退货，
/// 覆盖完成订单判定（订单级档位归并序）、退货双向扣减、双路径订单成品口径（含/不含临界成品）、
/// 生产类型范围口径切换、比率 null 分支与 12 个月窗口。
/// </summary>
public class OrderThroughputQueryServiceTests : TestBase
{
    private const string OrderA = "SO-A";
    private const string OrderB = "SO-B";

    /// <summary>工单交货状态（<see cref="NewWorkOrder"/> 固定用它）：库存批制造状态设为同值即判「订单成品」，否则「临界成品」</summary>
    private const string MatchedDeliveryStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);

    private static OrderThroughputQueryService CreateService(AppDbContext ctx) => new(ctx);

    /// <summary>造一条工单执行快照行（订单月归属只取 SalesOrderNo / ScheduleStage / WarehousingEndDate）</summary>
    private static WorkOrderExecutionSummary NewSummary(string orderNo, string mainNo, int stage,
        DateTime? warehousingEndDate, int woId = 1)
        => new()
        {
            WorkOrderId = woId,
            WorkOrderNo = $"WO-{orderNo}-{woId}",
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

    /// <summary>造一条生产批次（生产类型 / 投料重 / 订单归属；工单号默认按批次号派生，工单级用例可显式指定）</summary>
    private static ProductionBatch NewProductionBatch(string batchNo, string orderNo, string? productionType,
        decimal? inputWeight, string? workOrderNo = null)
        => new()
        {
            ProductionBatchNo = batchNo,
            ManufacturingItem = OrderMatch.Order,
            ProductionType = productionType,
            InputWeight = inputWeight,
            WorkOrderNo = workOrderNo ?? $"WO-{batchNo}",
            SalesOrderNo = orderNo,
            // 主号列为 3e 待删的 vestigial 必填列，暂置空串占位（业务不再使用）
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

    /// <summary>造一条指定仓库的入库批次（订单成品 / 余库料 / 次品 / 备料成品共用）</summary>
    private static InventoryBatch NewInventoryBatch(int warehouseId, string batchNo,
        MaterialForm form, QualityStatus quality, string inboundSource,
        decimal initialWeight, string? productionBatchNo = null, string? workOrderNo = null,
        string? manufacturingStatus = null, string? manufacturingAppendix = null)
        => new()
        {
            InventoryBatchNo = batchNo,
            WarehouseId = warehouseId,
            MaterialForm = form,
            QualityStatus = quality,
            InboundSource = inboundSource,
            SourceName = "生产入库",
            PlantGrade = "Q345B",
            Specification = "219*8",
            InitialQuantity = (int)initialWeight,
            InitialWeight = initialWeight,
            RemainingQuantity = (int)initialWeight,
            RemainingWeight = initialWeight,
            InboundDate = new DateTime(2026, 1, 5),
            ProductionBatchNo = productionBatchNo,
            WorkOrderNo = workOrderNo,
            ManufacturingStatus = manufacturingStatus,
            ManufacturingStatusAppendix = manufacturingAppendix,
            CreatedBy = "u1",
        };

    /// <summary>造一条工单（库存批的订单归属经工单号反查 SalesOrderNo）</summary>
    private static MES.Data.Entities.WorkOrder.WorkOrder NewWorkOrder(string workOrderNo, string salesOrderNo)
        => new()
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = "1",
            SignDate = new DateTime(2026, 1, 1),
            Salesman = "测试业务员",
            DeliveryDate = new DateTime(2026, 12, 1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "TEST-STD-NO",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            TotalQuantity = 10,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            Status = WorkOrderStatus.Pending,
        };

    /// <summary>造一条退货出库记录（成品不合格区 ReturnOut）</summary>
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

    /// <summary>造一条成品销售出库记录（可带出库工单号；用于验证备料/外来区销售出库不计入报表列）</summary>
    private static OutboundRecord NewSalesOut(long id, int inventoryBatchId, decimal weight, string? workOrderNo = null)
        => new()
        {
            Id = id,
            InventoryBatchId = inventoryBatchId,
            OutboundType = OutboundType.SalesOut,
            OutboundQuantity = (int)weight,
            OutboundWeight = weight,
            WorkOrderNo = workOrderNo,
            OutboundDate = new DateTime(2026, 1, 12),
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

    /// <summary>造一条订单列表读模型行（下钻明细的订单头字段来源：签订日期 / 业务员 / 客户简称 / 交期 / 罚款 / 总重 / 项次数）</summary>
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

    // ===================== 完成月归属 / 订单数 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_按订单完成月聚合_订单数与投料同月归并()
    {
        var ctx = CreateDbContext();
        // SO-A 两个主号均完成 → 完成日取最大值 2026-01-20
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 1, 15), woId: 1),
            NewSummary(OrderA, "G101", stage: 1, new DateTime(2026, 1, 20), woId: 2),
            // SO-B 单工单完成 2026-02-10
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 2, 10), woId: 3));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.RoughTube, 500m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.InProcess, 2000m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        result.Scope.Should().Be(ProductionScopeKeys.All);
        result.Months.Should().HaveCount(2);
        result.Months[0].Month.Should().Be("2026-01");
        result.Months[0].OrderCount.Should().Be(1);
        result.Months[0].InputWeight.Should().Be(1500m);
        result.Months[1].Month.Should().Be("2026-02");
        result.Months[1].OrderCount.Should().Be(1);
        result.Months[1].InputWeight.Should().Be(2000m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_订单级档位归并序_任一行非完成档即整单不计入()
    {
        var ctx = CreateDbContext();
        // SO-A 两个主号：一个完成、一个仍在生产（档 3）→ 归并后档位=3，整单不计入
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 1, 15), woId: 1),
            NewSummary(OrderA, "G101", stage: 3, null, woId: 2));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        result.Months.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_窗口外完成月与无完成月隐藏()
    {
        var ctx = CreateDbContext();
        var windowStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-11);
        // SO-A 完成日早于 12 个月窗口 → 隐藏
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, windowStart.AddDays(-1)));
        // SO-B 未完成（档 4 成检）→ 不产生行
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderB, "G200", stage: 4, null, woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 800m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        result.Months.Should().BeEmpty();
    }

    // ===================== 完成日期区间（V2.0：替代原「完成月模糊搜索」） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_整区间聚合为单行且按真实完成日纳入()
    {
        var ctx = CreateDbContext();
        // 三个完成日：2026-03-20 / 2026-04-02 / 2026-06-28，均落入 [2026-03-15, 2026-06-20]
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 20), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 4, 2), woId: 2),
            NewSummary("SO-C", "G300", stage: 1, new DateTime(2026, 6, 28), woId: 3));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m),
            NewProductionBatch("PB-C1", "SO-C", ProductionTypeKeys.RoughTube, 300m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(
            null, new DateTime(2026, 3, 15), new DateTime(2026, 6, 20));

        // 区间模式只返回一行：跨 2026-03 + 2026-04 两个完成月聚合（2026-06-28 > 止日 → 剔除），首列 = 所选范围文本
        var row = result.Months.Should().ContainSingle().Subject;
        row.Month.Should().Be("2026-03-15 - 2026-06-20");
        row.OrderCount.Should().Be(2);            // SO-A + SO-B
        row.InputWeight.Should().Be(300m);        // 100 + 200（SO-C 完成日 06-28 超出止日）
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_边界按真实完成日直比含起止当日()
    {
        var ctx = CreateDbContext();
        // 边界四例：起日前一天 / 起日当天（含）/ 止日当天（含）/ 止日后一天
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary("SO-BEFORE", "G100", stage: 1, new DateTime(2026, 3, 14), woId: 1),
            NewSummary("SO-ON-FROM", "G200", stage: 1, new DateTime(2026, 3, 15), woId: 2),
            NewSummary("SO-ON-TO", "G300", stage: 1, new DateTime(2026, 4, 10), woId: 3),
            NewSummary("SO-AFTER", "G400", stage: 1, new DateTime(2026, 4, 11), woId: 4));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-1", "SO-BEFORE", ProductionTypeKeys.RoughTube, 1m),
            NewProductionBatch("PB-2", "SO-ON-FROM", ProductionTypeKeys.RoughTube, 10m),
            NewProductionBatch("PB-3", "SO-ON-TO", ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-4", "SO-AFTER", ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        // 修正前按「完成月月首」锚定：起日 03-15 → 3 月整月被剔除（月首 03-01 < 03-15），止日 04-10 → 4 月整月被纳入，
        // 即只得 SO-ON-TO + SO-AFTER（含 04-11 这一越界订单）。修正后按真实完成日直比，只留两端闭区间内的 2 单。
        var row = (await CreateService(ctx).GetMonthlySummaryAsync(
            null, new DateTime(2026, 3, 15), new DateTime(2026, 4, 10)))
            .Months.Should().ContainSingle().Subject;

        row.OrderCount.Should().Be(2);            // 起日当天 + 止日当天
        row.InputWeight.Should().Be(110m);        // 10 + 100
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_默认窗口_仍按完成月分行()
    {
        var ctx = CreateDbContext();
        var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 5);
        var lastMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1).AddDays(4);
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, lastMonth, woId: 1),
            NewSummary(OrderB, "G200", stage: 1, thisMonth, woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        result.Months.Should().HaveCount(2);
        result.Months[0].Month.Should().Be(lastMonth.ToString("yyyy-MM"));
        result.Months[1].Month.Should().Be(thisMonth.ToString("yyyy-MM"));
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_可查默认12个月窗口之外的历史完成月()
    {
        var ctx = CreateDbContext();
        // 完成日远早于默认 12 个月窗口（3 年前）
        var oldDone = new DateTime(DateTime.Today.Year - 3, 5, 12);
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, oldDone));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 700m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        // 默认窗口（两端皆空）→ 该月隐藏
        (await service.GetMonthlySummaryAsync(null)).Months.Should().BeEmpty();

        // 显式指定该历史区间 → 命中（聚合单行，首列为所选范围文本）
        var ranged = await service.GetMonthlySummaryAsync(
            null, new DateTime(oldDone.Year, 5, 1), new DateTime(oldDone.Year, 5, 31));
        var row = ranged.Months.Should().ContainSingle().Subject;
        row.Month.Should().Be($"{oldDone.Year}-05-01 - {oldDone.Year}-05-31");
        row.InputWeight.Should().Be(700m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_单端为空视为开放边界()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2020, 1, 10), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2030, 1, 10), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 200m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        // 仅给止日 → 起点开放：2020-01-10 命中，2030-01-10（完成日 > 止日）排除
        var toOnly = (await service.GetMonthlySummaryAsync(null, null, new DateTime(2025, 12, 31)))
            .Months.Should().ContainSingle().Subject;
        toOnly.Month.Should().Be("不限 - 2025-12-31");
        toOnly.InputWeight.Should().Be(100m);

        // 仅给起日 → 终点开放：2030-01 命中，2020-01 排除
        var fromOnly = (await service.GetMonthlySummaryAsync(null, new DateTime(2025, 1, 1), null))
            .Months.Should().ContainSingle().Subject;
        fromOnly.Month.Should().Be("2025-01-01 - 不限");
        fromOnly.InputWeight.Should().Be(200m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_日期区间_起晚于止返回空行()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(
            null, new DateTime(2026, 6, 1), new DateTime(2026, 3, 31));

        result.Months.Should().BeEmpty();
    }

    // ===================== 退货双向扣减 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_退货_分别从生产投料与次品入库扣减且单列供核对()
    {
        var ctx = CreateDbContext();
        // 2026-11-17 六库划分：非合格料随形态分散（荒管次品留荒管库），次品入库不再只看成品不合格区
        var rawWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-X", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        var defectBatch = NewInventoryBatch(rawWh.Id, "IB-D1", MaterialForm.RoughTube, QualityStatus.Defect,
            InboundSourceKeys.ProductionInbound, 200m, productionBatchNo: "PB-X");
        ctx.InventoryBatches.Add(defectBatch);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.Add(NewReturnOut(1L, defectBatch.Id, 50m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        var row = result.Months.Should().ContainSingle().Subject;
        row.Month.Should().Be("2026-03");
        row.InputWeight.Should().Be(950m);      // 1000 - 50
        row.DefectWeight.Should().Be(150m);     // 200 - 50
        row.ReturnWeight.Should().Be(50m);      // 单列核对值
        row.SurplusWeight.Should().Be(0m);
        row.PreparedWeight.Should().Be(0m);
        // 总产出 = 150 → 投料产出率 150/950、产出成品比 0/150
        row.InputOutputRate.Should().Be(150m / 950m);
        row.FinishedOutputRate.Should().Be(0m);
    }

    // ===================== 订单成品双路径（交付态 / 临界成品） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_全部口径_订单成品只计交付态且排除临界成品()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "成品库");
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 4, 1)));
        // 2026-11-19 借料：生产统计按生产批次工单（A）归集，故生产批次工单须与入库批工单一致
        ctx.ProductionBatches.Add(NewProductionBatch("PB-U", OrderA, ProductionTypeKeys.InProcess, 500m, workOrderNo: "WO-F1"));
        ctx.WorkOrders.Add(NewWorkOrder("WO-F1", OrderA));
        ctx.InventoryBatches.AddRange(
            // 订单成品（正式交付态）：带订单号且制造状态与工单交货状态一致 → 「全部」口径命中「订单成品入库」
            NewInventoryBatch(fgWh.Id, "IB-F1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 200m, productionBatchNo: "PB-U", workOrderNo: "WO-F1",
                manufacturingStatus: MatchedDeliveryStatus),
            // 临界成品（U 型管厂内自产）：不带订单号 → 「全部」口径不计
            NewInventoryBatch(fgWh.Id, "IB-F2", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 300m, productionBatchNo: "PB-U"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(ProductionScopeKeys.All);

        var row = result.Months.Should().ContainSingle().Subject;
        row.OrderInboundWeight.Should().Be(200m);        // 正式交付态 + 检验入库
        row.OrderExemptTransferWeight.Should().Be(0m);
        row.CriticalInboundWeight.Should().Be(0m);       // 「全部」口径排除临界成品
        row.CriticalExemptTransferWeight.Should().Be(0m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_非全部口径_拆临界与订单成品_U型管自产只到临界成品()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "成品库");
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 4, 1)));
        // 2026-11-19 借料：生产统计按生产批次工单（A）归集，故生产批次工单须与入库批工单一致
        ctx.ProductionBatches.Add(NewProductionBatch("PB-U", OrderA, ProductionTypeKeys.InProcess, 500m, workOrderNo: "WO-F1"));
        ctx.WorkOrders.Add(NewWorkOrder("WO-F1", OrderA));
        ctx.InventoryBatches.AddRange(
            // 订单成品：制造状态与工单交货状态一致
            NewInventoryBatch(fgWh.Id, "IB-F1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 200m, productionBatchNo: "PB-U", workOrderNo: "WO-F1",
                manufacturingStatus: MatchedDeliveryStatus),
            // 临界成品：成品合格但制造状态为空 → 与工单交货状态不一致
            NewInventoryBatch(fgWh.Id, "IB-F2", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 300m, productionBatchNo: "PB-U"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(ProductionScopeKeys.Pure);

        var row = result.Months.Should().ContainSingle().Subject;
        row.OrderInboundWeight.Should().Be(200m);            // 正式交付态（检验入库）
        row.CriticalInboundWeight.Should().Be(300m);         // 临界成品（未达到交付态，检验入库）
        row.OrderExemptTransferWeight.Should().Be(0m);
        row.CriticalExemptTransferWeight.Should().Be(0m);
        // 比率仍按四者之和计算：总产出 500、产出成品比 500/500 = 1
        row.FinishedOutputRate.Should().Be(1m);
    }

    // ===================== 余库料 / 备料成品（经生产批号反查） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_余库料与备料成品_经生产批号反查归属订单()
    {
        var ctx = CreateDbContext();
        var wipWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgStockWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 5, 8)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-R", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        ctx.InventoryBatches.AddRange(
            NewInventoryBatch(wipWh.Id, "IB-S1", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 120m, productionBatchNo: "PB-R"),
            NewInventoryBatch(fgStockWh.Id, "IB-P1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 80m, productionBatchNo: "PB-R"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        var row = result.Months.Should().ContainSingle().Subject;
        row.SurplusWeight.Should().Be(120m);
        row.PreparedWeight.Should().Be(80m);
        // 总产出 = 0 + 120 + 0 + 80 = 200
        row.InputOutputRate.Should().Be(200m / 1000m);
        row.FinishedOutputRate.Should().Be(0m);
    }

    // ===================== 生产类型范围口径 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_口径切换_合计档与单一生产类型档分别取数()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 6, 1)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-S1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-S2", OrderA, ProductionTypeKeys.OutsourcedPurchased, 900m),
            // 委外成检（Subcontract）2026-11-25 起已纳入「全部」口径
            NewProductionBatch("PB-S3", OrderA, ProductionTypeKeys.Subcontract, 777m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.GetMonthlySummaryAsync(null)).Months.Single().InputWeight.Should().Be(1777m);
        (await service.GetMonthlySummaryAsync("UnknownKey")).Months.Single().InputWeight.Should().Be(1777m);
        (await service.GetMonthlySummaryAsync(ProductionScopeKeys.All)).Months.Single().InputWeight.Should().Be(1777m);
        (await service.GetMonthlySummaryAsync(ProductionScopeKeys.Pure)).Months.Single().InputWeight.Should().Be(100m);
        (await service.GetMonthlySummaryAsync(ProductionTypeKeys.RoughTube)).Months.Single().InputWeight.Should().Be(100m);
        (await service.GetMonthlySummaryAsync(ProductionTypeKeys.OutsourcedPurchased)).Months.Single().InputWeight.Should().Be(900m);
        (await service.GetMonthlySummaryAsync(ProductionTypeKeys.Subcontract)).Months.Single().InputWeight.Should().Be(777m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_未知口径_归一为全部并回带回口径Key()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 6, 1)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-S1", OrderA, ProductionTypeKeys.RoughTube, 100m));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync("NotAValidScope");

        result.Scope.Should().Be(ProductionScopeKeys.All);
    }

    // ===================== 订单数（本口径下相关订单数） =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_单一类型口径_订单数只计该类型有批次的订单()
    {
        var ctx = CreateDbContext();
        // 同一完成月（2026-06）两个订单：SO-A 有荒管批次，SO-B 只有外购批次
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 6, 3), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 6, 8), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.OutsourcedPurchased, 900m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        // 「全部」口径：两单都相关
        (await service.GetMonthlySummaryAsync(null)).Months.Single().OrderCount.Should().Be(2);

        // 仅荒管口径：只有 SO-A 相关（SO-B 的外购批次不在范围内）
        var rough = (await service.GetMonthlySummaryAsync(ProductionTypeKeys.RoughTube)).Months.Single();
        rough.OrderCount.Should().Be(1);
        rough.InputWeight.Should().Be(100m);

        // 仅外购口径：只有 SO-B 相关
        (await service.GetMonthlySummaryAsync(ProductionTypeKeys.OutsourcedPurchased))
            .Months.Single().OrderCount.Should().Be(1);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_该口径下无相关订单_该月整行隐藏()
    {
        var ctx = CreateDbContext();
        // SO-A 完成月有荒管批次；SO-B 完成月只有对外加工批次（不在任何报表口径内）
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 6, 3), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 7, 8), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 100m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.ExternalProcessing, 500m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        // 仅荒管口径：2026-07 无相关订单 → 整行不显示
        var rough = (await service.GetMonthlySummaryAsync(ProductionTypeKeys.RoughTube)).Months;
        rough.Should().ContainSingle();
        rough[0].Month.Should().Be("2026-06");
        rough[0].OrderCount.Should().Be(1);

        // 「全部（六种）」口径仍不含对外加工 → 2026-07 整行不显示
        (await service.GetMonthlySummaryAsync(null)).Months.Should().ContainSingle()
            .Which.Month.Should().Be("2026-06");
    }

    // ===================== 比率 null 分支 =====================

    [Fact]
    public async Task GetMonthlySummaryAsync_分母为零_比率返回null不渲染()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 7, 1)));
        // 投料重为空 → 生产投料净量 0，且无任何产出 → 两比率均为 null
        ctx.ProductionBatches.Add(NewProductionBatch("PB-N", OrderA, ProductionTypeKeys.RoughTube, null));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(null);

        var row = result.Months.Should().ContainSingle().Subject;
        row.InputWeight.Should().Be(0m);
        row.InputOutputRate.Should().BeNull();
        row.FinishedOutputRate.Should().BeNull();
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_无完成订单_直接返回空行为不查询明细()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 0, null));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetMonthlySummaryAsync(ProductionScopeKeys.All);

        result.Months.Should().BeEmpty();
        result.Scope.Should().Be(ProductionScopeKeys.All);
    }

    // ===================== 「订单数」下钻明细（2026-09-16） =====================

    /// <summary>下钻口径纪律：六项量与两比率恒等于同月报表行</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_六项量与比率_与同月报表行逐列一致()
    {
        var ctx = CreateDbContext();
        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        var wipWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStockWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");

        // SO-A / SO-B 同月完成（2026-03）
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 3, 20), woId: 2));
        ctx.ProductionBatches.AddRange(
            // 2026-11-19 借料：生产统计按生产批次工单（A）归集，故生产批次工单须与入库批工单一致
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.InProcess, 2000m));
        ctx.WorkOrders.Add(NewWorkOrder("WO-A1", OrderA));
        ctx.InventoryBatches.AddRange(
            NewInventoryBatch(fgWh.Id, "IB-F1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 300m, productionBatchNo: "PB-A1", workOrderNo: "WO-A1",
                manufacturingStatus: MatchedDeliveryStatus),
            NewInventoryBatch(wipWh.Id, "IB-S1", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 120m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(defectWh.Id, "IB-D1", MaterialForm.SemiFinished, QualityStatus.Defect,
                InboundSourceKeys.ProductionInbound, 60m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(fgStockWh.Id, "IB-P1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 80m, productionBatchNo: "PB-A1"));
        await ctx.SaveChangesAsync();
        // 退货 50（成品不合格区 ReturnOut）→ 分别从生产投料与次品入库扣减
        var defectBatchId = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "IB-D1").Id;
        ctx.OutboundRecords.Add(NewReturnOut(1L, defectBatchId, 50m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var row = (await service.GetMonthlySummaryAsync(ProductionScopeKeys.All)).Months
            .Should().ContainSingle().Subject;

        var details = await service.GetOrderDetailsAsync(ProductionScopeKeys.All, "2026-03");

        details.Should().HaveCount(row.OrderCount);
        details.Should().HaveCount(2);
        details.Sum(d => d.InputWeight).Should().Be(row.InputWeight);
        details.Sum(d => d.CriticalInboundWeight).Should().Be(row.CriticalInboundWeight);
        details.Sum(d => d.CriticalExemptTransferWeight).Should().Be(row.CriticalExemptTransferWeight);
        details.Sum(d => d.OrderInboundWeight).Should().Be(row.OrderInboundWeight);
        details.Sum(d => d.OrderExemptTransferWeight).Should().Be(row.OrderExemptTransferWeight);
        details.Sum(d => d.SurplusWeight).Should().Be(row.SurplusWeight);
        details.Sum(d => d.DefectWeight).Should().Be(row.DefectWeight);
        details.Sum(d => d.PreparedWeight).Should().Be(row.PreparedWeight);
        details.Sum(d => d.ReturnWeight).Should().Be(row.ReturnWeight);
        // 合计比率与行比率同源（同一公式：总产出 ÷ 投料净量、成品合计[四组入库] ÷ 总产出）
        var finished = row.CriticalInboundWeight + row.CriticalExemptTransferWeight
            + row.OrderInboundWeight + row.OrderExemptTransferWeight;
        var totalOutput = finished + row.SurplusWeight + row.DefectWeight + row.PreparedWeight;
        (totalOutput / row.InputWeight).Should().Be(row.InputOutputRate);
        (finished / totalOutput).Should().Be(row.FinishedOutputRate);

        var a = details.Single(d => d.OrderNumber == OrderA);
        a.InputWeight.Should().Be(950m);        // 1000 - 50
        a.OrderInboundWeight.Should().Be(300m);
        a.SurplusWeight.Should().Be(120m);
        a.DefectWeight.Should().Be(10m);        // 60 - 50
        a.PreparedWeight.Should().Be(80m);
        a.ReturnWeight.Should().Be(50m);
        a.InputOutputRate.Should().Be(510m / 950m);
        a.FinishedOutputRate.Should().Be(300m / 510m);
    }

    /// <summary>
    /// 成品入库四组二分（2026-12-06）：订单成品区（FG）合格成品按「归属（订单/临界）× 入库来源（检验/免检转入）」
    /// 四列呈现，与工单执行现况 G17 四组对称口径一致；备料成品区 / 外来成品待检区的销售出库不再计入任何列。
    /// </summary>
    [Fact]
    public async Task GetMonthlySummaryAsync_成品入库_按归属与入库来源四组二分()
    {
        var ctx = CreateDbContext();
        var fgWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStockWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        var externalWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.ExternalFinished, "外来成品待检区");

        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"));
        ctx.WorkOrders.Add(NewWorkOrder("WO-A1", OrderA));
        ctx.InventoryBatches.AddRange(
            // 归属=订单（制造状态与工单交货状态一致）× 来源=检验入库 / 免检转入入库
            NewInventoryBatch(fgWh.Id, "IB-O1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 200m, productionBatchNo: "PB-A1", workOrderNo: "WO-A1",
                manufacturingStatus: MatchedDeliveryStatus),
            NewInventoryBatch(fgWh.Id, "IB-O2", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ExemptTransferIn, 150m, productionBatchNo: "PB-A1", workOrderNo: "WO-A1",
                manufacturingStatus: MatchedDeliveryStatus),
            // 归属=临界（制造状态为空 → 与工单不一致）× 来源=检验入库 / 免检转入入库
            NewInventoryBatch(fgWh.Id, "IB-C1", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 120m, productionBatchNo: "PB-A1", workOrderNo: "WO-A1"),
            NewInventoryBatch(fgWh.Id, "IB-C2", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ExemptTransferIn, 80m, productionBatchNo: "PB-A1", workOrderNo: "WO-A1"),
            // 备料成品区 / 外来成品待检区：非订单成品区，纵有销售出库也不计入任何列
            NewInventoryBatch(fgStockWh.Id, "IB-STOCK", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, 90m, productionBatchNo: "PB-A1"),
            NewInventoryBatch(externalWh.Id, "IB-EXT", MaterialForm.Finished, QualityStatus.Qualified,
                InboundSourceKeys.Other, 60m, workOrderNo: "WO-A1"));
        await ctx.SaveChangesAsync();

        var stockId = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "IB-STOCK").Id;
        var extId = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "IB-EXT").Id;
        ctx.OutboundRecords.AddRange(
            NewSalesOut(1L, stockId, 60m, workOrderNo: "WO-A1"),
            NewSalesOut(2L, extId, 40m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var row = (await service.GetMonthlySummaryAsync(ProductionScopeKeys.All)).Months
            .Should().ContainSingle().Subject;

        row.OrderInboundWeight.Should().Be(200m);
        row.OrderExemptTransferWeight.Should().Be(150m);
        row.CriticalInboundWeight.Should().Be(120m);
        row.CriticalExemptTransferWeight.Should().Be(80m);
        // 备料成品区 / 外来成品待检区的入库与销售出库均不改变任何列（四桶之和 = 550）
        (row.OrderInboundWeight + row.OrderExemptTransferWeight
            + row.CriticalInboundWeight + row.CriticalExemptTransferWeight).Should().Be(550m);

        // 下钻明细：订单级与工单级同源落到四组
        var order = (await service.GetOrderDetailsAsync(ProductionScopeKeys.All, "2026-03")).Single();
        order.OrderInboundWeight.Should().Be(200m);
        order.OrderExemptTransferWeight.Should().Be(150m);
        order.CriticalInboundWeight.Should().Be(120m);
        order.CriticalExemptTransferWeight.Should().Be(80m);
        var wo = order.WorkOrders.Single(w => w.WorkOrderNo == "WO-A1");
        wo.OrderInboundWeight.Should().Be(200m);
        wo.OrderExemptTransferWeight.Should().Be(150m);
        wo.CriticalInboundWeight.Should().Be(120m);
        wo.CriticalExemptTransferWeight.Should().Be(80m);
    }

    /// <summary>工单级明细：合计恒等于订单级，无工单号的批次归入「（未指定工单）」空键行</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_工单明细_合计等于订单级且含未指定工单行()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m, workOrderNo: "WO-A1"),
            NewProductionBatch("PB-A2", OrderA, ProductionTypeKeys.RoughTube, 500m, workOrderNo: "WO-A2"),
            // 无工单号批次（批量投料等，迁移/历史数据工单号为空串）→ 归入空键行
            NewProductionBatch("PB-A3", OrderA, ProductionTypeKeys.InProcess, 200m, workOrderNo: ""));
        await ctx.SaveChangesAsync();

        var details = await CreateService(ctx).GetOrderDetailsAsync(ProductionScopeKeys.All, "2026-03");

        var order = details.Should().ContainSingle().Subject;
        order.InputWeight.Should().Be(1700m);
        order.WorkOrders.Should().HaveCount(3);
        order.WorkOrders.Select(m => m.WorkOrderNo).Should().Equal("", "WO-A1", "WO-A2");
        order.WorkOrders.Sum(m => m.InputWeight).Should().Be(order.InputWeight);
        order.WorkOrders.Sum(m => m.OrderInboundWeight).Should().Be(order.OrderInboundWeight);
        order.WorkOrders.Sum(m => m.OrderExemptTransferWeight).Should().Be(order.OrderExemptTransferWeight);
        order.WorkOrders.Sum(m => m.CriticalInboundWeight).Should().Be(order.CriticalInboundWeight);
        order.WorkOrders.Sum(m => m.CriticalExemptTransferWeight).Should().Be(order.CriticalExemptTransferWeight);
        order.WorkOrders.Sum(m => m.SurplusWeight).Should().Be(order.SurplusWeight);
        order.WorkOrders.Sum(m => m.DefectWeight).Should().Be(order.DefectWeight);
        order.WorkOrders.Sum(m => m.PreparedWeight).Should().Be(order.PreparedWeight);
        order.WorkOrders.Sum(m => m.ReturnWeight).Should().Be(order.ReturnWeight);
        order.WorkOrders.Single(m => m.WorkOrderNo == "WO-A1").InputWeight.Should().Be(1000m);
    }

    /// <summary>订单头字段取自订单列表读模型（客户简称 / 延期罚款 / 总重 / 项次数 / 签订日期）</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_订单头字段_取自订单列表读模型()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        ctx.OrderListSummaries.Add(NewOrderListSummary(11, OrderA, new DateTime(2025, 12, 20),
            customerShortName: "终端客户乙", hasDelayPenalty: true, totalContractWeight: 8888, itemCount: 7,
            deliveryEnd: new DateTime(2026, 2, 28)));
        await ctx.SaveChangesAsync();

        var order = (await CreateService(ctx).GetOrderDetailsAsync(null, "2026-03")).Single();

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

    /// <summary>读模型缺行不阻断下钻（头字段留省，各量照常）</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_读模型缺行_头字段留省不阻断()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var order = (await CreateService(ctx).GetOrderDetailsAsync(null, "2026-03")).Single();

        order.OrderId.Should().Be(0);
        order.CustomerShortName.Should().BeNull();
        order.ItemCount.Should().Be(0);
        order.InputWeight.Should().Be(1000m);
    }

    /// <summary>日期区间模式：忽略月份键、返回区间内全部订单（整区间聚合为 1 行的行下钻）</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_日期区间模式_忽略月份键返回区间内全部订单()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 1, 15), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 2, 20), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.RoughTube, 2000m));
        await ctx.SaveChangesAsync();

        // 月份键故意传区间文本（服务端应忽略），实际由 dateFrom/dateTo 界定
        var details = await CreateService(ctx).GetOrderDetailsAsync(
            null, "2026-01-15 - 2026-02-28", new DateTime(2026, 1, 15), new DateTime(2026, 2, 28));

        details.Should().HaveCount(2);
        details.Sum(d => d.InputWeight).Should().Be(3000m);
        // 行序按完成日升序
        details.Select(d => d.OrderNumber).Should().Equal(OrderA, OrderB);
    }

    /// <summary>默认模式：月份不符 / 月份为空一律返回空</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_默认模式_月份不符或为空返回空()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5)));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.GetOrderDetailsAsync(null, "2026-02")).Should().BeEmpty();
        (await service.GetOrderDetailsAsync(null, null)).Should().BeEmpty();
        (await service.GetOrderDetailsAsync(null, "  ")).Should().BeEmpty();
        (await service.GetOrderDetailsAsync(null, "2026-03")).Should().ContainSingle();
    }

    /// <summary>口径过滤：非本口径订单不列入（该订单仅有外购批次 → 纯生产口径下不计，与行内订单数同判据）</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_口径过滤_非本口径订单不列入()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.AddRange(
            NewSummary(OrderA, "G100", stage: 1, new DateTime(2026, 3, 5), woId: 1),
            NewSummary(OrderB, "G200", stage: 1, new DateTime(2026, 3, 20), woId: 2));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m),
            NewProductionBatch("PB-B1", OrderB, ProductionTypeKeys.OutsourcedPurchased, 2000m));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.GetOrderDetailsAsync(ProductionScopeKeys.All, "2026-03"))
            .Select(d => d.OrderNumber).Should().Equal(OrderA, OrderB);
        var pureDetails = await service.GetOrderDetailsAsync(ProductionScopeKeys.Pure, "2026-03");
        pureDetails.Select(d => d.OrderNumber).Should().Equal(OrderA);
        (await service.GetOrderDetailsAsync(ProductionTypeKeys.OutsourcedPurchased, "2026-03"))
            .Select(d => d.OrderNumber).Should().Equal(OrderB);
        // 单数恒等于同口径报表行（Pure 档该行只计 SO-A）
        pureDetails.Should().HaveCount(
            (await service.GetMonthlySummaryAsync(ProductionScopeKeys.Pure)).Months.Single().OrderCount);
    }

    /// <summary>无完成订单（或窗口外）→ 空列表，不抛异常</summary>
    [Fact]
    public async Task GetOrderDetailsAsync_无完成订单_返回空列表()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrderExecutionSummaries.Add(NewSummary(OrderA, "G100", stage: 3, null));
        ctx.ProductionBatches.Add(NewProductionBatch("PB-A1", OrderA, ProductionTypeKeys.RoughTube, 1000m));
        await ctx.SaveChangesAsync();

        (await CreateService(ctx).GetOrderDetailsAsync(null, "2026-03")).Should().BeEmpty();
    }
}
