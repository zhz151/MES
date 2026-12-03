using FluentAssertions;
using Moq;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 订单进度树查询服务测试：工单聚合(WorkOrderExecutionSummary 快照，一工单一节点) +
/// 原料锁定（头部摘要 + 已投/待投）+ 产检执行（头部 7 项快照指标 + 按生产模式折叠的非完结批次）+ 成品入库(实时)。
/// </summary>
public class OrderProgressQueryServiceTests : TestBase
{
    private const string SO = "SO001";

    private static OrderProgressQueryService CreateService(AppDbContext ctx)
    {
        var processDefMock = new Mock<IProcessDefinitionService>();
        processDefMock.Setup(s => s.GetEnabledProcessesAsync()).ReturnsAsync(SampleProcessDefinitions());
        return new(ctx, processDefMock.Object);
    }

    /// <summary>造一条工单执行快照行（必填字符串默认值齐全）</summary>
    private static WorkOrderExecutionSummary NewSummary(int woId, string mainNo, int stage)
        => new()
        {
            WorkOrderId = woId,
            WorkOrderNo = $"WO-{woId:000}",
            SalesOrderNo = SO,
            Salesman = "测试业务员",
            CustomerShortName = "测试客户",
            MaterialName = "无缝管",
            DeliveryState = "Fixed",
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = "Fixed",
            SignDate = new DateTime(2026, 8, 1),
            DeliveryDate = new DateTime(2026, 12, 1),
            SettlementMethod = "电汇",
            ScheduleStage = stage,
            LastRefreshTime = new DateTime(2026, 9, 1, 10, 0, 0),
            CreatedBy = "u1",
        };

    /// <summary>造一条订单成品区存批次（OrderFinished，成品库）</summary>
    private static InventoryBatch NewOrderFinishedBatch(int warehouseId, string batchNo, string workOrderNo,
        decimal initialWeight, decimal remainingWeight)
        => new()
        {
            InventoryBatchNo = batchNo,
            WarehouseId = warehouseId,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            PlantGrade = "Q345B",
            Specification = "219*8",
            InitialQuantity = (int)initialWeight,
            InitialWeight = initialWeight,
            RemainingQuantity = (int)remainingWeight,
            RemainingWeight = remainingWeight,
            InboundDate = new DateTime(2026, 9, 1),
            WorkOrderNo = workOrderNo,
            CreatedBy = "u1",
        };

    /// <summary>造一条工单（订单成品入库分支经工单号反查订单归属）</summary>
    private static MES.Data.Entities.WorkOrder.WorkOrder NewWorkOrder(string workOrderNo)
        => new()
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = SO,
            OrderItemIds = "1",
            SignDate = new DateTime(2026, 8, 1),
            Salesman = "测试业务员",
            DeliveryDate = new DateTime(2026, 12, 1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "TEST-STD-NO",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            Status = WorkOrderStatus.Pending,
        };

    /// <summary>造一个指定仓库代码的仓库（SeedWarehouseAsync 固定 WH001，此处需 WIP/FG）</summary>
    private static async Task<Warehouse> SeedWarehouseWithCodeAsync(AppDbContext ctx, string code, string name)
    {
        var wh = new Warehouse { Code = code, Name = name };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>造一条生产批次（既是「生产批号 → 订单+工单」反查桥，也是完结工单「投料」的工艺卡取数源）</summary>
    private static ProductionBatch NewProductionBatch(string batchNo, string workOrderNo,
        OrderMatch manufacturingItem = OrderMatch.Order, string? productionType = null,
        decimal? inputWeight = null)
        => new()
        {
            ProductionBatchNo = batchNo,
            ManufacturingItem = manufacturingItem,
            ProductionType = productionType,
            InputWeight = inputWeight,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = SO,
            // OrderItemIds 存「项次序号 Sequence」（非 OrderItem.Id）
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

    /// <summary>造一条工艺卡生产模式（生产执行实时重算的工段判定数据源）</summary>
    private static ProcessGroup Pg(string processName, int seq,
        int? coldRollDraw = null, int? outerPolish = null, int? straighten = null)
        => new()
        {
            ProcessName = processName,
            SequenceNumber = seq,
            ColdRolling = coldRollDraw,
            OuterPolish = outerPolish,
            Straighten = straighten,
        };

    /// <summary>
    /// 造一条「生产执行实时重算」用生产批次：状态在产、带生产模式。
    /// ⚠️ 生产模式必须经批次导航集合挂载（EF InMemory 才会 fixup），否则 Include 后恒空 → 待量恒 0。
    /// </summary>
    private static ProductionBatch NewPendingBatch(string batchNo, string workOrderNo,
        decimal? validWeight, string? currentGroup, string? currentSection, bool? sectionCompleted,
        params ProcessGroup[] groups)
        => new()
        {
            ProductionBatchNo = batchNo,
            Status = BatchStatus.InProgress,
            CurrentValidWeight = validWeight == null ? null : (int)validWeight.Value,
            CurrentGroupName = currentGroup,
            CurrentSectionName = currentSection,
            CurrentSectionCompleted = sectionCompleted,
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = SO,
            // OrderItemIds 存「项次序号 Sequence」（非 OrderItem.Id）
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
            ProcessGroups = groups.ToList(),
        };

    /// <summary>造一条指定仓库的入库批次（余料/备料成品共用；ProductionBatchNo 为反查订单的唯一桥）</summary>
    private static InventoryBatch NewInboundBatch(int warehouseId, string batchNo,
        MaterialForm form, QualityStatus quality, string inboundSource,
        string? productionBatchNo, decimal initialWeight)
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
            InboundDate = new DateTime(2026, 9, 1),
            ProductionBatchNo = productionBatchNo,
            CreatedBy = "u1",
        };

    /// <summary>造一条销售出库记录</summary>
    private static OutboundRecord NewSalesOut(long id, int inventoryBatchId, decimal weight)
        => NewOutbound(id, inventoryBatchId, OutboundType.SalesOut, weight);

    /// <summary>造一条退货出库记录（成品不合格区「先入库、后退货出库」的下半程）</summary>
    private static OutboundRecord NewReturnOut(long id, int inventoryBatchId, decimal weight)
        => NewOutbound(id, inventoryBatchId, OutboundType.ReturnOut, weight);

    private static OutboundRecord NewOutbound(long id, int inventoryBatchId, OutboundType type, decimal weight)
        => new()
        {
            Id = id,
            InventoryBatchId = inventoryBatchId,
            OutboundType = type,
            OutboundQuantity = (int)weight,
            OutboundWeight = weight,
            OutboundDate = new DateTime(2026, 9, 2),
            CreatedTime = DateTimeOffset.Now,
            CreatedBy = "u1",
            UpdatedTime = DateTimeOffset.Now,
            UpdatedBy = "u1",
        };

    /// <summary>造一条委外制成品实发（OutboundType=SubcontractManufacturingOut，按 SourceOrderNo 归 WZ 单）</summary>
    private static OutboundRecord NewSubMfgOut(long id, string wzOrderNo, decimal weight)
        => new()
        {
            Id = id,
            InventoryBatchId = 0,
            OutboundType = OutboundType.SubcontractManufacturingOut,
            SourceOrderNo = wzOrderNo,
            OutboundQuantity = (int)weight,
            OutboundWeight = weight,
            OutboundDate = new DateTime(2026, 9, 2),
            CreatedTime = DateTimeOffset.Now,
            CreatedBy = "u1",
            UpdatedTime = DateTimeOffset.Now,
            UpdatedBy = "u1",
        };

    private static ProgressLeafDto? LeafOf(ProgressBranchDto? branch, string key)
        => branch?.Leaves.FirstOrDefault(l => l.Key == key);

    /// <summary>分支头部摘要取值（标签 → 值文本；不存在按 null）</summary>
    private static string? HeaderValue(ProgressBranchDto? branch, string label)
        => branch?.Header.FirstOrDefault(h => h.Label == label)?.Value;

    private static bool HasHeader(ProgressBranchDto? branch, string label)
        => branch?.Header.Any(h => h.Label == label) ?? false;

    private static async Task WithToleranceAsync(decimal tolerance, Func<Task> action)
    {
        var original = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        MaterialPlanToleranceProvider.Apply(tolerance);
        try { await action(); }
        finally { MaterialPlanToleranceProvider.Apply(original); }
    }

    // ===================== 工单聚合：生产8节点（实时）/ 总重 / 紧急 =====================

    [Fact]
    public async Task GetTreeAsync_两工单_各成一节点_生产实时重算且各取本单总重与紧急()
    {
        var ctx = CreateDbContext();
        var r1 = NewSummary(1, "G100", stage: 3);
        r1.TotalWeight = 1000m;
        r1.PendingSections = new PendingSectionValues { ColdRoll60 = 999m, ColdRoll50 = 999m }; // 快照旧值：应被实时口径忽略
        r1.UrgencyLevel = UrgencyLevelKeys.BOrder;
        r1.LastRefreshTime = new DateTime(2026, 9, 1, 10, 0, 0);

        var r2 = NewSummary(2, "G100", stage: 3);
        r2.TotalWeight = 2000m;
        r2.PendingSections = new PendingSectionValues { ColdRoll60 = 999m, ColdRoll50 = 999m };
        r2.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
        r2.LastRefreshTime = new DateTime(2026, 9, 1, 11, 0, 0);

        // 生产执行改为实时重算：数据源是该订单各工单下的生产批次
        ctx.Set<WorkOrderExecutionSummary>().AddRange(r1, r2);
        ctx.ProductionBatches.AddRange(
            NewPendingBatch("2609-A1", "WO-001", 100m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            NewPendingBatch("2609-A2", "WO-002", 150m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            NewPendingBatch("2609-B1", "WO-002", 200m, ProcessKeys.ColdRoll50, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll50, 1, coldRollDraw: 1)));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        tree.Should().NotBeNull();
        tree!.SalesOrderNo.Should().Be(SO);
        tree.CustomerShortName.Should().Be("测试客户");
        tree.Salesman.Should().Be("测试业务员");

        // 一工单一节点（按工单号升序）：不再按主号合并，两工单各成一节点
        tree.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-001", "WO-002");

        var wo1 = tree.WorkOrders[0];
        wo1.ScheduleStage.Should().Be(3);
        wo1.IsCompleted.Should().BeFalse();
        wo1.TotalWeightKg.Should().Be(1000m); // 本工单 TotalWeight
        wo1.UrgencyLevel.Should().Be(UrgencyLevelKeys.BOrder);
        wo1.RawMaterialLock.Should().NotBeNull(); // 三块恒显：原料锁定恒出（头部恒带总料状态）
        HasHeader(wo1.RawMaterialLock, "总料状态").Should().BeTrue();
        wo1.Warehousing.Should().BeNull();
        wo1.ProductionInspection.Should().NotBeNull();
        wo1.ProductionInspection!.Leaves.Should().HaveCount(1);
        LeafOf(wo1.ProductionInspection, ProcessKeys.ColdRoll60)!.WeightKg.Should().Be(100m); // 实时：100（快照 999 不被采用）

        var wo2 = tree.WorkOrders[1];
        wo2.TotalWeightKg.Should().Be(2000m);
        wo2.UrgencyLevel.Should().Be(UrgencyLevelKeys.APlusUrgent);
        wo2.ProductionInspection.Should().NotBeNull();
        wo2.ProductionInspection!.Leaves.Should().HaveCount(2);
        LeafOf(wo2.ProductionInspection, ProcessKeys.ColdRoll60)!.WeightKg.Should().Be(150m); // 实时：150
        LeafOf(wo2.ProductionInspection, ProcessKeys.ColdRoll50)!.WeightKg.Should().Be(200m); // 实时：200（快照 999 不被采用）
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_无即时批次_仅出头部七项指标()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, "G100", stage: 3);
        r.TotalBatchCount = 5;
        r.InputWeight = 1234m;
        r.ValidOutputQty = 20m;
        r.ValidOutputWeight = 800m;
        r.PendingSections = new PendingSectionValues { ColdRoll60 = 500m }; // 快照旧值：实时口径下无批次 → 不建折叠
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var branch = tree!.WorkOrders.Should().ContainSingle().Subject.ProductionInspection!;
        branch.Leaves.Should().BeEmpty();
        branch.Header.Select(h => h.Label).Should().Equal(
            "生产关注", "投料总批", "投料总重", "产检成支", "产检成重", "现次成支", "现次成重");
        HeaderValue(branch, "投料总批").Should().Be("5 批");
        HeaderValue(branch, "投料总重").Should().Be("1234 kg");
        HeaderValue(branch, "产检成支").Should().Be("20 支");
        HeaderValue(branch, "产检成重").Should().Be("800 kg");
        HeaderValue(branch, "现次成支").Should().Be("-");
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_按当前生产模式折叠_在产含全部非完结批次()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        // 按 CurrentGroupName 归折（2026-12 口径）：B1/B2 当前在荒管处理、B3 当前在 60 冷轧；
        // 在产 = 全部非完结批次（不区分状态是否「在产」，亦不再有「在途」概念）
        ctx.ProductionBatches.AddRange(
            NewPendingBatch("2609-001", "WO-001", 100m, ProcessKeys.RoughTubeProcessing, null, null),
            NewPendingBatch("2609-002", "WO-001", 200m, ProcessKeys.RoughTubeProcessing, SectionKeys.Straighten, null),
            NewPendingBatch("2609-003", "WO-001", 300m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var branch = tree!.WorkOrders[0].ProductionInspection!;

        // 顺序按配置 DisplayOrder：荒管处理(1) → 60冷轧(5)
        branch.Leaves.Select(l => l.Key).Should().Equal(ProcessKeys.RoughTubeProcessing, ProcessKeys.ColdRoll60);

        var rough = LeafOf(branch, ProcessKeys.RoughTubeProcessing)!;
        rough.Text.Should().Be("荒管处理");
        rough.WeightKg.Should().Be(300m); // 100+200
        rough.BatchCount.Should().Be(2);
        var roughSeg = rough.BatchSegments.Should().ContainSingle().Subject;
        roughSeg.Key.Should().Be("InProduction");
        roughSeg.Label.Should().Be("在产");
        roughSeg.Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-001", "2609-002");

        var roll60 = LeafOf(branch, ProcessKeys.ColdRoll60)!;
        roll60.Text.Should().Be("LG60");
        roll60.WeightKg.Should().Be(300m);
        roll60.BatchCount.Should().Be(1);
        roll60.BatchSegments.Should().ContainSingle().Which.Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-003");
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_完结批次不入折叠_未产批次单列首折_成检恒置末()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        var completed = NewPendingBatch("2609-900", "WO-001", 999m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false);
        completed.Status = BatchStatus.Completed; // 完工 → 不显示
        ctx.ProductionBatches.AddRange(
            completed,
            NewPendingBatch("2609-001", "WO-001", 100m, null, null, null), // 未产（无当前生产模式）
            NewPendingBatch("2609-002", "WO-001", 200m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false),
            NewPendingBatch("2609-003", "WO-001", 300m, ProcessKeys.AdditionalFinalInspection, SectionKeys.Packing, false));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var branch = tree!.WorkOrders[0].ProductionInspection!;

        // 未产 → 生产模式 → 成检（成检配置 DisplayOrder=16，不在末位，须强制置末）
        branch.Leaves.Select(l => l.Key).Should().Equal(
            "NotStarted", ProcessKeys.ColdRoll60, ProcessKeys.AdditionalFinalInspection);
        LeafOf(branch, "NotStarted")!.Text.Should().Be("未产");
        LeafOf(branch, ProcessKeys.AdditionalFinalInspection)!.Text.Should().Be("成检");
        branch.Leaves.Sum(l => l.WeightKg).Should().Be(600m); // 完结批次 999 不计
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_单折单段()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        ctx.ProductionBatches.Add(NewPendingBatch("2609-001", "WO-001", 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var leaf = LeafOf(tree!.WorkOrders[0].ProductionInspection, ProcessKeys.ColdRoll60)!;
        leaf.BatchSegments.Should().ContainSingle().Which.Key.Should().Be("InProduction");
    }

    [Fact]
    public async Task GetTreeAsync_生产节点_只取本订单工单范围批次()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        // 同订单，但挂在不属于本订单的工单（不在快照行范围内）→ 不计
        var other = NewPendingBatch("2609-900", "WO-999", 777m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));
        other.SalesOrderNo = SO;
        ctx.ProductionBatches.Add(other);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        // 不在本订单工单范围内的批次不入折叠（头部仍恒出）
        tree!.WorkOrders.Should().ContainSingle().Subject.ProductionInspection!.Leaves.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTreeAsync_无该订单工单_返回空()
    {
        var ctx = CreateDbContext();
        var tree = await CreateService(ctx).GetTreeAsync("SO-NOT-EXIST");
        tree.Should().BeNull();
    }

    [Fact]
    public async Task GetTreeAsync_空订单号_返回空()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync("  ");
        tree.Should().BeNull();
    }

    [Fact]
    public async Task GetTreeAsync_头部聚合字段与实时项次牌号标准_取值正确()
    {
        var ctx = CreateDbContext();

        // SalesOrder → OrderItem(Sequence 定位) → WorkOrder(OrderItemIds 逗号分隔引用 Sequence)
        var so = new MES.Data.Entities.Order.SalesOrder
        {
            OrderNumber = SO,
            SignDate = new DateTime(2026, 8, 1),
            Status = MES.Core.Enums.SalesOrderStatus.Confirmed,
            RowVersion = new byte[8],
            CustomerShortName = "实时客户",
            Salesman = "实时业务员",
        };
        ctx.SalesOrders.Add(so);
        await ctx.SaveChangesAsync();

        ctx.OrderItems.Add(new MES.Data.Entities.Order.OrderItem
        {
            SalesOrderId = so.Id,
            Sequence = 1,
            StandardGrade = "S32168",
            StandardNo = "GB/T 13296-2023",
            PlantGrade = "20#",
            Density = 7.85m,
            OuterDiameter = 25m,
            WallThickness = 2.5m,
            Specification = "25*2.5",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            LengthStatus = LengthStatus.Fixed,
            Quantity = 10,
            ContractWeight = 2500m,
            TheoreticalWeight = 2500m,
        });
        ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "WO-001", // 须与 WES 行的 WorkOrderNo 一致，否则实时项次 join 查空
            SalesOrderNo = SO,
            OrderItemIds = "1",
            Status = WorkOrderStatus.Pending,
            RowVersion = new byte[8],
            SignDate = new DateTime(2026, 8, 1),
            Salesman = "测试",
            DeliveryDate = new DateTime(2026, 12, 1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T13296-2023",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "20#",
            Specification = "25*2.5",
            LengthStatus = LengthStatus.Fixed,
            TotalQuantity = 100,
            TotalWeight = 1000m,
            TotalItemCount = 1,
        });
        await ctx.SaveChangesAsync();

        var r = NewSummary(1, "G100", stage: 3);
        r.TotalWeight = 1000m;
        r.TotalQuantity = 100;
        r.Specification = "25*2.5";
        r.LengthStatus = "Fixed";
        r.DeliveryState = "SolutionAnnealedAndPickled";
        r.DelayPenalty = true;
        r.SignDate = new DateTime(2026, 8, 1);
        r.DeliveryDate = new DateTime(2026, 12, 1);
        r.EstimatedProcessCompletionDate = new DateTime(2026, 10, 8);
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        // 订单头：签订 / 交期截止(取最大) / 延期罚款(Any) / 总重(Σ) / 含项次(实时去重)
        tree!.SignDate.Should().Be(new DateTime(2026, 8, 1));
        tree.DeliveryDate.Should().Be(new DateTime(2026, 12, 1));
        tree.DelayPenalty.Should().BeTrue();
        tree.OrderTotalWeightKg.Should().Be(1000m);
        tree.ItemCount.Should().Be(1);

        // 工单头：牌号/产品标准走实时 join OrderItem；规格/长度/交货/支数/预计走 WES 快照
        var wo = tree.WorkOrders.Should().ContainSingle().Subject;
        wo.WorkOrderNo.Should().Be("WO-001");
        wo.StandardGrade.Should().Be("S32168");
        wo.ProductStandard.Should().Be("GB/T 13296-2023");
        wo.Specification.Should().Be("25*2.5");
        wo.LengthStatus.Should().Be("Fixed");
        wo.DeliveryState.Should().Be("SolutionAnnealedAndPickled");
        wo.QuantitySum.Should().Be(100);
        wo.EstimatedCompletionDate.Should().Be(new DateTime(2026, 10, 8));
    }

    // ===================== 原料锁定（A–D 单叶，按类取现成字段） =====================

    [Fact]
    public async Task GetTreeAsync_原料锁定A质量补料_头部出原锁类型与本单缺口()
    {
        await WithToleranceAsync(0.03m, async () =>
        {
            var ctx = CreateDbContext();
            var r1 = NewSummary(1, "G100", stage: 2);
            r1.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            r1.SemiPlanWeight = 1000m;   // 计划投料，现可 0 → 缺 1000
            var r2 = NewSummary(2, "G100", stage: 2);
            r2.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
            r2.SemiPlanWeight = 1000m;
            ctx.Set<WorkOrderExecutionSummary>().AddRange(r1, r2);
            await ctx.SaveChangesAsync();

            var tree = await CreateService(ctx).GetTreeAsync(SO);

            // 两工单各自成节点：原锁类型 + 原锁缺口（本单缺口 1000）均进头部内联摘要
            tree!.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-001", "WO-002");

            HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁类型").Should().Be("质量补料");
            HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁缺口").Should().Be("1000 kg");
            HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁类型").Should().Be("质量补料");
            HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁缺口").Should().Be("1000 kg");
        });
    }

    [Fact]
    public async Task GetTreeAsync_原料锁定C执行计划与D完善计划_头部出原锁类型与缺口()
    {
        await WithToleranceAsync(0.03m, async () =>
        {
            var ctx = CreateDbContext();
            var r1 = NewSummary(1, "G100", stage: 2);
            r1.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
            r1.SemiPlanWeight = 1500m;   // 缺 1500
            var r2 = NewSummary(2, "G200", stage: 2);
            r2.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
            r2.SemiPlanWeight = 800m;    // 缺 800
            ctx.Set<WorkOrderExecutionSummary>().AddRange(r1, r2);
            await ctx.SaveChangesAsync();

            var tree = await CreateService(ctx).GetTreeAsync(SO);

            tree!.WorkOrders.Should().HaveCount(2);
            HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁类型").Should().Be("执行用料");
            HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁缺口").Should().Be("1500 kg");
            HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁类型").Should().Be("完善用料");
            HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁缺口").Should().Be("800 kg");
        });
    }

    // ===================== 完结工单（投料：生产批次工艺卡 + 产出：各仓库实收） =====================

    [Fact]
    public async Task GetTreeAsync_完结工单_忽略在产待量与看板_零值快照分支不渲染且成品入库保留()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "成品仓库", WarehouseCodes.FinishedGoods);
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));
        var batch = NewOrderFinishedBatch(wh.Id, "CK001", "WO-001", initialWeight: 1000m, remainingWeight: 700m);
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.AddRange(
            NewSalesOut(9001, batch.Id, weight: 300m),
            NewSalesOut(9002, batch.Id, weight: 200m));
        var r = NewSummary(1, "G100", stage: 1); // 完结
        r.TotalWeight = 1000m;
        r.PendingSections = new PendingSectionValues { ColdRoll60 = 500m }; // 完结工单亦强制不显示在产
        r.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.IsCompleted.Should().BeTrue();
        wo.RawMaterialLock.Should().NotBeNull(); // 三块恒显：完结工单亦出原料锁定（头部恒带总料状态）
        HasHeader(wo.RawMaterialLock, "总料状态").Should().BeTrue();
        // 完结工单产检执行块仍出头部历史汇总，但不出非完结批次折叠
        wo.ProductionInspection.Should().NotBeNull();
        wo.ProductionInspection!.Leaves.Should().BeEmpty();

        // 完结专属分支零值全部不渲染（无生产批次 → 投料 0；无有生产批号的全库入库 → 余次备产空）
        wo.ProductionInput.Should().BeNull();
        wo.OtherInbound.Should().BeNull();

        // 成品库里该批制造状态为空、工单交货状态=固溶酸洗 → OrderMatchHelper 判临界成品
        wo.Warehousing.Should().NotBeNull();
        wo.Warehousing!.Leaves.Should().HaveCount(3);
        LeafOf(wo.Warehousing, "CriticalFinished")!.Text.Should().Be("临界成品");
        LeafOf(wo.Warehousing, "CriticalFinished")!.WeightKg.Should().Be(1000m);
        LeafOf(wo.Warehousing, "Stock")!.Text.Should().Be("库存");
        LeafOf(wo.Warehousing, "Stock")!.WeightKg.Should().Be(700m);
        LeafOf(wo.Warehousing, "Outbound")!.Text.Should().Be("出库");
        LeafOf(wo.Warehousing, "Outbound")!.WeightKg.Should().Be(500m); // 300+200 两条 SalesOut 求和
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_投料取生产批次工艺卡领料重并排除返整委外生产对外加工()
    {
        var ctx = CreateDbContext();

        // 投料 = Σ 生产批次工艺卡 InputWeight；排除 委外生产/对外加工；不限制造物品；
        // 标题 = 该工单投料批次 ProductionType 去重、按 ProductionTypeKeys.All 序、中文「+」连接
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-1001", "WO-001", OrderMatch.Order, ProductionTypeKeys.RoughTube, 600m),
            NewProductionBatch("2609-1002", "WO-001", OrderMatch.Stock, ProductionTypeKeys.InProcess, 400m), // 非订单成品制造物品亦计
            NewProductionBatch("2609-1003", "WO-001", OrderMatch.Order, ProductionTypeKeys.InProcess, 300m), // 类型重复：标题去重
            NewProductionBatch("2609-1004", "WO-001", OrderMatch.Order, ProductionTypeKeys.OutsourcedPurchased, 200m),
            NewProductionBatch("2609-1006", "WO-001", OrderMatch.Order, ProductionTypeKeys.Subcontract, 888m),   // 委外生产：不计
            NewProductionBatch("2609-1007", "WO-001", OrderMatch.Order, ProductionTypeKeys.ExternalProcessing, 777m)); // 对外加工：不计

        var r = NewSummary(1, "G100", stage: 1); // 完结
        r.InputWeight = 12345m;                  // WES 快照投料：新口径不再采用
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.IsCompleted.Should().BeTrue();

        wo.ProductionInput.Should().NotBeNull();
        wo.ProductionInput!.Title.Should().Be("生产投料[荒管生产+库料改制+外购成检]");
        var input = LeafOf(wo.ProductionInput, "Input")!;
        input.Text.Should().Be("投料");
        input.WeightKg.Should().Be(1500m); // 600+400+300+200

        // 三块恒显：原料锁定恒出（头部带总料状态）；产检执行仅出头部历史汇总、无折叠
        wo.RawMaterialLock.Should().NotBeNull();
        HasHeader(wo.RawMaterialLock, "总料状态").Should().BeTrue();
        wo.ProductionInspection.Should().NotBeNull();
        wo.ProductionInspection!.Leaves.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_余次备产按合格非合格两档_全库按生产批号反查工单并排除成品区与无批号行()
    {
        var ctx = CreateDbContext();
        var raw = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");
        var defect = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");

        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-3001", "WO-001"),
            NewProductionBatch("2609-3002", "WO-002"));

        // 余次备产 = 全库（排除订单成品区 FG）有生产批号的入库，按质量状态拆合格/非合格
        var d1 = NewInboundBatch(raw.Id, "CK-D1", MaterialForm.RoughTube, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-3001", 500m);
        var d2 = NewInboundBatch(raw.Id, "CK-D2", MaterialForm.RoughTube, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-3002", 111m); // 归属另一工单
        var d3 = NewInboundBatch(defect.Id, "CK-D3", MaterialForm.RoundBar, QualityStatus.Scrap, InboundSourceKeys.ProductionInbound, "2609-3001", 60m);
        var d4 = NewInboundBatch(defect.Id, "CK-D4", MaterialForm.SemiFinished, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, null, 999m); // 无生产批号：不计
        var d5 = NewInboundBatch(fg.Id, "CK-B9", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-3001", 777m); // 订单成品区：走订单成品入库，此处不计
        ctx.InventoryBatches.AddRange(d1, d2, d3, d4, d5);
        await ctx.SaveChangesAsync();

        // 退货出库只挂非合格档：d1 退 400；d5（合格料、且在 FG 区）退货出库不计入余次备产
        ctx.OutboundRecords.AddRange(
            NewReturnOut(9101, d1.Id, 400m),
            NewReturnOut(9102, d5.Id, 700m));
        await ctx.SaveChangesAsync();

        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            NewSummary(1, "G100", stage: 1),
            NewSummary(2, "G200", stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        g1.OtherInbound.Should().NotBeNull();
        g1.OtherInbound!.Title.Should().Be("余次备产");
        g1.OtherInbound.Leaves.Should().HaveCount(1); // 仅非合格（无合格入库）
        var nonq = LeafOf(g1.OtherInbound, "NonQualified")!;
        nonq.Text.Should().Be("非合格");
        nonq.WeightKg.Should().Be(560m); // 500 + 60
        nonq.ReturnWeightKg.Should().Be(400m);

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        LeafOf(g2.OtherInbound!, "NonQualified")!.WeightKg.Should().Be(111m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_余次备产合格档按生产批号反查订单工单聚合并忽略无批号行()
    {
        var ctx = CreateDbContext();
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");

        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-0001", "WO-001"),
            NewProductionBatch("2609-0002", "WO-001"),
            NewProductionBatch("2609-0003", "WO-002", inputWeight: 800m));

        ctx.InventoryBatches.AddRange(
            // 余料库余料（合格）：同工单两批求和；入库行自身不带订单号，只能靠生产批号反查
            NewInboundBatch(wip.Id, "CK-S1", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0001", 300m),
            NewInboundBatch(wip.Id, "CK-S2", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0002", 200m),
            NewInboundBatch(wip.Id, "CK-S3", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, null, 999m), // 无生产批号：不计
            // 备料成品区备料成品（合格）：归属另一工单
            NewInboundBatch(fgStock.Id, "CK-B1", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0003", 700m));

        var g200 = NewSummary(2, "G200", stage: 1);
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, "G100", stage: 1), g200);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        g1.OtherInbound!.Title.Should().Be("余次备产");
        var q1 = LeafOf(g1.OtherInbound, "Qualified")!;
        q1.Text.Should().Be("合格");
        q1.WeightKg.Should().Be(500m); // 300+200，无批号的 999 不计
        LeafOf(g1.OtherInbound, "NonQualified").Should().BeNull();

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        LeafOf(g2.OtherInbound, "Qualified")!.WeightKg.Should().Be(700m);
        g2.ProductionInput!.Title.Should().Be("生产投料"); // 无生产类型 → 无方括号
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_非批次投料含委外生产侧与备料成品直接发货_并计入非正规入库()
    {
        var ctx = CreateDbContext();
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        var external = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.ExternalFinished, "外来成品待检区");

        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));

        // 备料成品区 / 外来成品待检区 直接销售出库（未走订单成品区正规入库）
        var fs = NewOrderFinishedBatch(fgStock.Id, "FS1", "WO-001", initialWeight: 1000m, remainingWeight: 400m);
        var ex = NewOrderFinishedBatch(external.Id, "EX1", "WO-001", initialWeight: 500m, remainingWeight: 200m);
        ctx.InventoryBatches.AddRange(fs, ex);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.AddRange(
            NewSalesOut(9201, fs.Id, 600m),   // 备料成品直接发货：既计入非批次投料，又计入非正规入库
            NewSalesOut(9202, ex.Id, 200m));  // 外来成品直接发货：仅计入非正规入库
        // 委外制成品-生产侧（目标规格≠发出规格）实发 888
        ctx.OutboundRecords.Add(NewSubMfgOut(9203, "WZ260101001", 888m));
        ctx.SubcontractFinishedOrders.Add(new MES.Data.Entities.Materials.SubcontractFinishedOrder
        {
            OrderNo = "WZ260101001",
            WorkOrderNo = "WO-001",
            OutMaterialForm = MaterialForm.Finished,
            OutSpecification = "245*10",
            TargetSpecification = "219*8", // ≠ 发出规格 → 生产侧
            TargetWeight = 900m,
            OrderDate = new DateTime(2026, 9, 1),
            CreatedBy = "u1",
        });
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        // 非批次投料 = FG_STOCK 直接发货 600 + 委外生产侧 888；无生产批次工艺卡投料
        var nonBatch = LeafOf(wo.ProductionInput, "NonBatchInput")!;
        nonBatch.Text.Should().Be("非批次投料");
        nonBatch.WeightKg.Should().Be(1488m);
        LeafOf(wo.ProductionInput, "Input").Should().BeNull();

        // 非正规入库 = FG_STOCK 600 + EXTERNAL_FG 200
        var nf = LeafOf(wo.Warehousing, "NonFormalInbound")!;
        nf.Text.Should().Be("非正规入库");
        nf.WeightKg.Should().Be(800m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_订单成品入库按OrderMatch拆订单成品与临界成品()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");

        ctx.WorkOrders.Add(NewWorkOrder("WO-001")); // DeliveryState=SolutionAnnealedAndPickled

        // 订单成品：制造状态与工单交货状态一致
        var order = NewOrderFinishedBatch(fg.Id, "FG-ORD", "WO-001", initialWeight: 400m, remainingWeight: 400m);
        order.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        // 临界成品：制造状态不同
        var critical = NewOrderFinishedBatch(fg.Id, "FG-CRT", "WO-001", initialWeight: 300m, remainingWeight: 200m);
        critical.ManufacturingStatus = nameof(DeliveryState.Bright);
        // 非正规入库：备料成品区直接发货 100
        var fs = NewOrderFinishedBatch(fgStock.Id, "FS1", "WO-001", initialWeight: 500m, remainingWeight: 500m);
        ctx.InventoryBatches.AddRange(order, critical, fs);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.Add(NewSalesOut(9301, fs.Id, 100m));
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        LeafOf(wo.Warehousing, "OrderFinished")!.WeightKg.Should().Be(400m);
        LeafOf(wo.Warehousing, "CriticalFinished")!.WeightKg.Should().Be(300m);
        LeafOf(wo.Warehousing, "NonFormalInbound")!.WeightKg.Should().Be(100m);
        LeafOf(wo.Warehousing, "Stock")!.WeightKg.Should().Be(600m); // FG 两批剩余合计（订单成品 400 + 临界成品 200）
        LeafOf(wo.Warehousing, "Outbound").Should().BeNull();        // FG 区无销售出库
    }

    [Fact]
    public async Task GetTreeAsync_批次名单_按生产批号Ordinal稳定序()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, "G100", stage: 3));
        // 插入序打乱，断言输出按生产批号 Ordinal 升序（不依赖 ProcessGroups/GroupBy 组序）
        ctx.ProductionBatches.AddRange(
            NewPendingBatch("2609-300", "WO-001", 1m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            NewPendingBatch("2609-100", "WO-001", 1m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            NewPendingBatch("2609-200", "WO-001", 1m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        LeafOf(tree!.WorkOrders[0].ProductionInspection, "ColdRoll60")!
            .BatchSegments.Single().Batches.Select(b => b.ProductionBatchNo)
            .Should().Equal("2609-100", "2609-200", "2609-300");
    }

    // ===================== 成品入库（跨批求和 / 0叶省略 / 空分支为 null） =====================

    [Fact]
    public async Task GetTreeAsync_成品入库多批求和_零叶省略且空分支为null()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "成品仓库", WarehouseCodes.FinishedGoods);
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));
        ctx.InventoryBatches.AddRange(
            NewOrderFinishedBatch(wh.Id, "CK101", "WO-001", initialWeight: 1000m, remainingWeight: 700m),
            NewOrderFinishedBatch(wh.Id, "CK102", "WO-001", initialWeight: 2000m, remainingWeight: 0m),
            NewOrderFinishedBatch(wh.Id, "CK201", "WO-002", initialWeight: 0m, remainingWeight: 0m));
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            NewSummary(1, "G100", stage: 3),
            NewSummary(2, "G200", stage: 3));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        g1.Warehousing.Should().NotBeNull();
        g1.Warehousing!.Leaves.Should().HaveCount(2); // 临界成品+库存；无出库 → 出库 0 叶省略
        // 两批制造状态为空、工单交货状态=固溶酸洗 → OrderMatchHelper 均判临界成品
        LeafOf(g1.Warehousing, "CriticalFinished")!.WeightKg.Should().Be(3000m); // 1000+2000 跨批求和
        LeafOf(g1.Warehousing, "Stock")!.WeightKg.Should().Be(700m);
        LeafOf(g1.Warehousing, "Outbound").Should().BeNull();

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        g2.Warehousing.Should().BeNull(); // 全 0 → 空分支为 null
    }

    // ===================== 排序：一律按工单号升序（完结与紧急程度不再参与排序） =====================

    [Fact]
    public async Task GetTreeAsync_节点按工单号升序_完结与紧急不再影响序()
    {
        var ctx = CreateDbContext();
        var active1 = NewSummary(1, "ACTIVE-B", stage: 3);
        active1.UrgencyLevel = UrgencyLevelKeys.BOrder;
        var active2 = NewSummary(2, "ACTIVE-A", stage: 3);
        active2.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
        var completed = NewSummary(3, "COMPLETED", stage: 1);
        completed.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
        ctx.Set<WorkOrderExecutionSummary>().AddRange(active1, active2, completed);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        // 按工单号（WO-001/002/003）升序，完结工单不再沉底
        tree!.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-001", "WO-002", "WO-003");
        tree.WorkOrders[0].IsCompleted.Should().BeFalse();
        tree.WorkOrders[1].IsCompleted.Should().BeFalse();
        tree.WorkOrders[2].IsCompleted.Should().BeTrue();
    }
}
