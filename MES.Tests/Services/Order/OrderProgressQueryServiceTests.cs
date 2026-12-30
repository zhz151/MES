using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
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
    private static WorkOrderExecutionSummary NewSummary(int woId, int stage)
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
        decimal initialWeight, decimal remainingWeight,
        string? productionBatchNo = null, string? additionalBatchEntries = null)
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
            ProductionBatchNo = productionBatchNo,
            AdditionalBatchEntries = additionalBatchEntries,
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

    // ===================== 工单聚合：生产8节点（实时）/ 总重 / 紧急 =====================

    [Fact]
    public async Task GetTreeAsync_两工单_各成一节点_生产实时重算且各取本单总重与紧急()
    {
        var ctx = CreateDbContext();
        var r1 = NewSummary(1, stage: 3);
        r1.TotalWeight = 1000m;
        r1.PendingSections = new PendingSectionValues { ColdRoll60 = 999m, ColdRoll50 = 999m }; // 快照旧值：应被实时口径忽略
        r1.UrgencyLevel = UrgencyLevelKeys.BOrder;
        r1.LastRefreshTime = new DateTime(2026, 9, 1, 10, 0, 0);

        var r2 = NewSummary(2, stage: 3);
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
        wo1.RawMaterialLock.Should().NotBeNull(); // 三块恒显：原料锁定恒出（头部恒带估算用料状态）
        HasHeader(wo1.RawMaterialLock, "估算用料状态").Should().BeTrue();
        wo1.FinishedGoods.Should().NotBeNull(); // 成品入库块恒出（无任何入库 → 空叶）
        wo1.FinishedGoods!.Leaves.Should().BeEmpty();
        wo1.InputWeightKg.Should().Be(0m); // 未完结工单不算投料产出标量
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
    public async Task GetTreeAsync_产检执行_无即时批次_头部仅出有数据指标()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, stage: 3);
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
        // 2026-12：0 / "-" / 空的指标整项不显示；本夹具 生产关注为空、现次成支/重无值 → 只剩 4 项
        branch.Header.Select(h => h.Label).Should().Equal("投料总批", "投料总重", "产检成支", "产检成重");
        HeaderValue(branch, "投料总批").Should().Be("5 批");
        HeaderValue(branch, "投料总重").Should().Be("1234 kg");
        HeaderValue(branch, "产检成支").Should().Be("20 支");
        HeaderValue(branch, "产检成重").Should().Be("800 kg");
        HasHeader(branch, "生产关注").Should().BeFalse();
        HasHeader(branch, "现次成支").Should().BeFalse();
        HasHeader(branch, "现次成重").Should().BeFalse();
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_现次成缺陷有值_头部显示并高亮()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, stage: 3);
        r.ConvertedFinishedDefectQty = 3m;
        r.ConvertedFinishedDefectWeight = 75m;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var branch = tree!.WorkOrders.Should().ContainSingle().Subject.ProductionInspection!;
        HeaderValue(branch, "现次成支").Should().Be("3 支");
        HeaderValue(branch, "现次成重").Should().Be("75 kg");
        branch.Header.Single(h => h.Label == "现次成支").Highlight.Should().BeTrue();
        branch.Header.Single(h => h.Label == "现次成重").Highlight.Should().BeTrue();
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_按当前生产模式折叠_在产含全部非完结批次()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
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
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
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
    public async Task GetTreeAsync_产检执行_批次当前模式存配置显示名_按配置DisplayOrder排序()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
        // 批次 CurrentGroupName 存配置显示名（LG60/LG50/LG30），须归一为 ProcessKey 后才对得上配置 DisplayOrder
        // （LG60=5 → LG50=6 → LG30=7）；直比显示名字符串序会把 LG30 排到 LG60 前
        ctx.ProductionBatches.AddRange(
            NewPendingBatch("2609-001", "WO-001", 100m, "LG30", SectionKeys.ColdRolling, false),
            NewPendingBatch("2609-002", "WO-001", 200m, "LG60", SectionKeys.ColdRolling, false),
            NewPendingBatch("2609-003", "WO-001", 300m, "LG50", SectionKeys.ColdRolling, false));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var branch = tree!.WorkOrders[0].ProductionInspection!;

        // 折叠顺序 = 配置 DisplayOrder：LG60(5) → LG50(6) → LG30(7)
        branch.Leaves.Select(l => l.Text).Should().Equal("LG60", "LG50", "LG30");
        branch.Leaves.Select(l => l.Key).Should().Equal(
            ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50, ProcessKeys.ColdRoll30);
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_显示名与Key混存_合并为同一折()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
        ctx.ProductionBatches.AddRange(
            NewPendingBatch("2609-001", "WO-001", 100m, "LG60", SectionKeys.ColdRolling, false),
            NewPendingBatch("2609-002", "WO-001", 200m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var branch = tree!.WorkOrders[0].ProductionInspection!;

        branch.Leaves.Should().ContainSingle();
        var leaf = branch.Leaves[0];
        leaf.Key.Should().Be(ProcessKeys.ColdRoll60);
        leaf.Text.Should().Be("LG60");
        leaf.WeightKg.Should().Be(300m);
        leaf.BatchCount.Should().Be(2);
    }

    [Fact]
    public async Task GetTreeAsync_产检执行_单折单段()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
        ctx.ProductionBatches.Add(NewPendingBatch("2609-001", "WO-001", 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var leaf = LeafOf(tree!.WorkOrders[0].ProductionInspection, ProcessKeys.ColdRoll60)!;
        leaf.BatchSegments.Should().ContainSingle().Which.Key.Should().Be("InProduction");
    }

    [Fact]
    public async Task GetTreeAsync_委外制成品_未完结按侧出块_两侧各自聚合()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, stage: 3);
        // 生产侧（目标规格 ≠ 发出规格）
        r.SubProdRawQty = 10;
        r.SubProdRawWeight = 1000m;
        r.SubProdTargetQty = 8;
        r.SubProdTargetWeight = 780m;
        r.SubProdRecoveredQty = 2;
        r.SubProdRecoveredWeight = 195m;
        r.SubProdRecoveryStatus = SubcontractOrderStatus.PartialReturned;
        r.SubProdMadeRatio = 96.5m;
        r.SubProdStartDate = new DateTime(2026, 10, 1);
        r.SubProdRequireRecoveryDate = new DateTime(2026, 11, 1);
        r.SubProdRecoveryDeadline = new DateTime(2026, 10, 20);
        // 检验侧（目标规格 = 发出规格）
        r.SubInspRawQty = 4;
        r.SubInspRawWeight = 400m;
        r.SubInspTargetQty = 4;
        r.SubInspTargetWeight = 400m;
        r.SubInspRecoveredQty = 1;
        r.SubInspRecoveredWeight = 100m;
        r.SubInspRecoveryStatus = SubcontractOrderStatus.Sent;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var prod = wo.SubcontractProduction!;
        prod.Key.Should().Be("SubcontractProduction");
        prod.Title.Should().Be("委外制成品（生产侧）");
        prod.Header.Select(h => h.Label).Should().Equal("回收状态", "制成比", "委外起始", "要求回收", "回收截止");
        HeaderValue(prod, "回收状态").Should().Be("部分收回");
        HeaderValue(prod, "制成比").Should().Be("96.5%");
        HeaderValue(prod, "委外起始").Should().Be("2026-10-01");
        HeaderValue(prod, "要求回收").Should().Be("2026-11-01");
        HeaderValue(prod, "回收截止").Should().Be("2026-10-20");
        LeafOf(prod, "Raw")!.ValueText.Should().Be("10 支 · 1000 kg");
        LeafOf(prod, "Target")!.ValueText.Should().Be("8 支 · 780 kg");
        LeafOf(prod, "Recovered")!.ValueText.Should().Be("2 支 · 195 kg");

        var insp = wo.SubcontractInspection!;
        insp.Key.Should().Be("SubcontractInspection");
        insp.Title.Should().Be("委外制成品（检验侧）");
        HeaderValue(insp, "回收状态").Should().Be("已发出");
        HeaderValue(insp, "制成比").Should().BeNull();
        LeafOf(insp, "Raw")!.ValueText.Should().Be("4 支 · 400 kg");
        LeafOf(insp, "Recovered")!.ValueText.Should().Be("1 支 · 100 kg");
    }

    [Fact]
    public async Task GetTreeAsync_委外制成品_完结工单不生块()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, stage: 1);
        r.SubProdTargetQty = 8;
        r.SubProdTargetWeight = 780m;
        r.SubProdRecoveryStatus = SubcontractOrderStatus.Completed;
        r.SubInspTargetQty = 4;
        r.SubInspTargetWeight = 400m;
        r.SubInspRecoveryStatus = SubcontractOrderStatus.Completed;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.IsCompleted.Should().BeTrue();
        wo.SubcontractProduction.Should().BeNull();
        wo.SubcontractInspection.Should().BeNull();
    }

    [Fact]
    public async Task GetTreeAsync_委外制成品_无该侧委外单_该侧为null()
    {
        var ctx = CreateDbContext();
        var r = NewSummary(1, stage: 3);
        r.SubProdTargetQty = 8;
        r.SubProdTargetWeight = 780m;
        r.SubProdRecoveryStatus = SubcontractOrderStatus.Sent;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.SubcontractProduction.Should().NotBeNull();
        wo.SubcontractInspection.Should().BeNull();
    }

    [Fact]
    public async Task GetTreeAsync_生产节点_只取本订单工单范围批次()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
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
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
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

        var r = NewSummary(1, stage: 3);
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
    public async Task GetTreeAsync_原料锁定A质量补料_头部出原锁类型()
    {
        var ctx = CreateDbContext();
        var r1 = NewSummary(1, stage: 2);
        r1.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
        var r2 = NewSummary(2, stage: 2);
        r2.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
        ctx.Set<WorkOrderExecutionSummary>().AddRange(r1, r2);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        // 两工单各自成节点，原锁类型进头部内联摘要
        tree!.WorkOrders.Select(w => w.WorkOrderNo).Should().Equal("WO-001", "WO-002");

        HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁类型").Should().Be("质量补料");
        HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁类型").Should().Be("质量补料");
    }

    [Fact]
    public async Task GetTreeAsync_原料锁定C执行计划与D完善计划_头部出原锁类型()
    {
        var ctx = CreateDbContext();
        var r1 = NewSummary(1, stage: 2);
        r1.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
        var r2 = NewSummary(2, stage: 2);
        r2.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
        ctx.Set<WorkOrderExecutionSummary>().AddRange(r1, r2);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        tree!.WorkOrders.Should().HaveCount(2);
        HeaderValue(tree.WorkOrders[0].RawMaterialLock, "原锁类型").Should().Be("执行用料");
        HeaderValue(tree.WorkOrders[1].RawMaterialLock, "原锁类型").Should().Be("完善用料");
    }

    // ===================== 完结工单（投料：生产批次工艺卡 + 产出：各仓库实收） =====================

    [Fact]
    public async Task GetTreeAsync_完结工单_忽略在产待量与看板_零值叶省略且成品入库恒出()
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
        var r = NewSummary(1, stage: 1); // 完结
        r.TotalWeight = 1000m;
        r.PendingSections = new PendingSectionValues { ColdRoll60 = 500m }; // 完结工单亦强制不显示在产
        r.RawMaterialLockRemark = RawMaterialLockRemarkKeys.QualityReplenish;
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.IsCompleted.Should().BeTrue();
        wo.RawMaterialLock.Should().NotBeNull(); // 三块恒显：完结工单亦出原料锁定（头部恒带估算用料状态）
        HasHeader(wo.RawMaterialLock, "估算用料状态").Should().BeTrue();
        // 完结工单产检执行块仍出头部历史汇总，但不出非完结批次折叠
        wo.ProductionInspection.Should().NotBeNull();
        wo.ProductionInspection!.Leaves.Should().BeEmpty();

        // 完结专属标量：无三类生产批次 → 投料 0；无批号 → 产出全 0
        wo.InputWeightKg.Should().Be(0m);
        wo.FinishedOrderWeightKg.Should().Be(0m);
        wo.FinishedCriticalWeightKg.Should().Be(0m);
        wo.StockWeightKg.Should().Be(0m);
        wo.SurplusWeightKg.Should().Be(0m);

        // 成品入库块恒出：FG 该批制造状态为空、工单交货状态=固溶酸洗 → OrderMatchHelper 判临界成品（A）
        wo.FinishedGoods.Should().NotBeNull();
        wo.FinishedGoods!.Leaves.Should().ContainSingle();
        var critical = LeafOf(wo.FinishedGoods, "CriticalFinished")!;
        critical.Text.Should().Be("检验入库");
        critical.GroupName.Should().Be("临界成品");
        // 临界成品不计入「订单成品入库量 Y」；销售出库/剩余库存不再单独出叶
        critical.ValueText.Should().Be("1000 支 · 1000 kg");
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_投料取生产批次工艺卡领料重并排除返整委外生产对外加工()
    {
        var ctx = CreateDbContext();

        // 投料 = 仅「荒管生产 / 半成品生产 / 库料改制」三类生产批次的 InputWeight；
        // 其余生产类型（外购成检/委外生产/对外加工等）一律排除；不限制造物品
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-1001", "WO-001", OrderMatch.Order, ProductionTypeKeys.RoughTube, 600m),
            NewProductionBatch("2609-1002", "WO-001", OrderMatch.Stock, ProductionTypeKeys.InProcess, 400m), // 非订单成品制造物品亦计
            NewProductionBatch("2609-1003", "WO-001", OrderMatch.Order, ProductionTypeKeys.InProcess, 300m),
            NewProductionBatch("2609-1004", "WO-001", OrderMatch.Order, ProductionTypeKeys.OutsourcedPurchased, 200m),
            NewProductionBatch("2609-1006", "WO-001", OrderMatch.Order, ProductionTypeKeys.Subcontract, 888m),   // 委外生产：不计
            NewProductionBatch("2609-1007", "WO-001", OrderMatch.Order, ProductionTypeKeys.ExternalProcessing, 777m)); // 对外加工：不计

        var r = NewSummary(1, stage: 1); // 完结
        r.InputWeight = 12345m;                  // WES 快照投料：新口径不再采用
        ctx.Set<WorkOrderExecutionSummary>().Add(r);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;
        wo.IsCompleted.Should().BeTrue();

        // 投料量 = 600 + (400+300)（外购成检 200 / 委外生产 888 / 对外加工 777 排除）
        wo.InputWeightKg.Should().Be(1300m);
        wo.InputRoughTubeWeightKg.Should().Be(600m);
        wo.InputSemiFinishedWeightKg.Should().Be(0m);
        wo.InputInProcessWeightKg.Should().Be(700m);
        // 无对应批号的入库 → 产出全 0
        wo.FinishedOrderWeightKg.Should().Be(0m);
        wo.FinishedCriticalWeightKg.Should().Be(0m);
        wo.StockWeightKg.Should().Be(0m);
        wo.SurplusWeightKg.Should().Be(0m);

        // 三块恒显：原料锁定恒出（头部带估算用料状态）；产检执行仅出头部历史汇总、无折叠
        wo.RawMaterialLock.Should().NotBeNull();
        HasHeader(wo.RawMaterialLock, "估算用料状态").Should().BeTrue();
        wo.ProductionInspection.Should().NotBeNull();
        wo.ProductionInspection!.Leaves.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_投料源批在订单成品区时不扣除_按批次领料重全量计入()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var raw = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");

        var pb = NewProductionBatch("2609-7001", "WO-001", OrderMatch.Order, ProductionTypeKeys.RoughTube, 1000m);
        ctx.ProductionBatches.Add(pb);
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        // 工艺卡领料 1000：其中 800 来自订单成品区（库料改制源批）、200 来自荒管库 → 均属该批投料，不扣除
        var fgBatch = NewInboundBatch(fg.Id, "FG-SRC", MaterialForm.Finished, QualityStatus.Qualified,
            InboundSourceKeys.ProductionInbound, null, 800m);
        var rawBatch = NewInboundBatch(raw.Id, "RAW-SRC", MaterialForm.RoughTube, QualityStatus.Qualified,
            InboundSourceKeys.Purchase, null, 200m);
        ctx.InventoryBatches.AddRange(fgBatch, rawBatch);
        await ctx.SaveChangesAsync();

        ctx.Set<ProductionBatchInventory>().AddRange(
            new ProductionBatchInventory
            {
                ProductionBatchId = pb.Id,
                SourceType = BatchInputType.Warehouse,
                InventoryBatchId = fgBatch.Id,
                InputQuantity = 800,
                InputWeight = 800m,
            },
            new ProductionBatchInventory
            {
                ProductionBatchId = pb.Id,
                SourceType = BatchInputType.Warehouse,
                InventoryBatchId = rawBatch.Id,
                InputQuantity = 200,
                InputWeight = 200m,
            });
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        tree!.WorkOrders.Should().ContainSingle().Which.InputWeightKg.Should().Be(1000m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_委外生产侧发料源批在订单成品区时不计入投料()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));

        // 生产侧委外单（目标规格 ≠ 发出规格）实发 888：新口径投料只取三类生产批次 InputWeight，
        // 非批次投料（委外生产侧 / 对外加工等出库）整体不再统计 → 投料恒 0
        ctx.SubcontractFinishedOrders.Add(new MES.Data.Entities.Materials.SubcontractFinishedOrder
        {
            OrderNo = "WZ260101001",
            WorkOrderNo = "WO-001",
            OutMaterialForm = MaterialForm.Finished,
            OutSpecification = "245*10",
            TargetSpecification = "219*8",
            TargetWeight = 900m,
            OrderDate = new DateTime(2026, 9, 1),
            CreatedBy = "u1",
        });
        var fgBatch = NewInboundBatch(fg.Id, "FG-SRC", MaterialForm.Finished, QualityStatus.Qualified,
            InboundSourceKeys.ProductionInbound, null, 888m);
        ctx.InventoryBatches.Add(fgBatch);
        await ctx.SaveChangesAsync();
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            Id = 9204,
            InventoryBatchId = fgBatch.Id,
            OutboundType = OutboundType.SubcontractManufacturingOut,
            SourceOrderNo = "WZ260101001",
            OutboundQuantity = 888,
            OutboundWeight = 888m,
            OutboundDate = new DateTime(2026, 9, 2),
            CreatedTime = DateTimeOffset.Now,
            CreatedBy = "u1",
            UpdatedTime = DateTimeOffset.Now,
            UpdatedBy = "u1",
        });
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        tree!.WorkOrders.Should().ContainSingle().Which.InputWeightKg.Should().Be(0m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_次品报废按形态质量分叶_不限库但排除圆棒与无批号且退货不扣减()
    {
        var ctx = CreateDbContext();
        var raw = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");
        var defect = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));

        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-3001", "WO-001", productionType: ProductionTypeKeys.RoughTube),
            NewProductionBatch("2609-3002", "WO-002", productionType: ProductionTypeKeys.RoughTube));

        // 产出：按仓库归属四叶（荒管库→荒 / 半成品库→半 / 余料库→余 / 成品库→成），不筛来源、不判形态
        var d1 = NewInboundBatch(raw.Id, "CK-D1", MaterialForm.RoughTube, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-3001", 500m);
        var d2 = NewInboundBatch(raw.Id, "CK-D2", MaterialForm.RoughTube, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-3002", 111m); // 归属另一工单
        var d3 = NewInboundBatch(defect.Id, "CK-D3", MaterialForm.RoundBar, QualityStatus.Scrap, InboundSourceKeys.ProductionInbound, "2609-3001", 60m); // 圆棒：生产投料从荒管开始 → 不计
        var d4 = NewInboundBatch(defect.Id, "CK-D4", MaterialForm.SemiFinished, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, null, 999m); // 无生产批号：不计
        var d5 = NewInboundBatch(fg.Id, "CK-B9", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-3001", 777m); // 合格：不进 E
        var d6 = NewInboundBatch(defect.Id, "CK-D6", MaterialForm.Finished, QualityStatus.Scrap, InboundSourceKeys.Purchase, "2609-3001", 333m); // 采购来源：不计
        ctx.InventoryBatches.AddRange(d1, d2, d3, d4, d5, d6);
        await ctx.SaveChangesAsync();

        // 退货出库不参与（用户拍板「只到入库结束」）
        ctx.OutboundRecords.Add(NewReturnOut(9101, d1.Id, 400m));
        await ctx.SaveChangesAsync();

        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            NewSummary(1, stage: 1),
            NewSummary(2, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        var e1 = LeafOf(g1.FinishedGoods, "DefectRoughTubeDefect")!;
        e1.Text.Should().Be("次品荒管");
        e1.GroupName.Should().Be("次品/报废");
        e1.ValueText.Should().Be("500 支 · 500 kg"); // 退货 400 不扣减
        g1.FinishedGoods!.Leaves.Should().ContainSingle(); // 圆棒/无批号/非生产来源均不成立（FinishedGoods 块口径不变）

        // 生产投料产出（新口径）：RAW 库 Defect 500 → 荒次 500；DEFECT 库 Scrap 60(圆棒)+333(采购来源) → 成废 393；
        // FG 库 Qualified 成品制造状态为空 → 临界成品 777；d4 无批号排除
        g1.DefectRawWeightKg.Should().Be(500m);
        g1.DefectSemiFinishedWeightKg.Should().Be(0m);
        g1.DefectWipWeightKg.Should().Be(0m);
        g1.DefectFinishedWeightKg.Should().Be(0m);
        g1.ScrapRawWeightKg.Should().Be(0m);
        g1.ScrapFinishedWeightKg.Should().Be(393m);
        g1.FinishedCriticalWeightKg.Should().Be(777m);
        g1.FinishedOrderWeightKg.Should().Be(0m);

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        LeafOf(g2.FinishedGoods, "DefectRoughTubeDefect")!.ValueText.Should().Be("111 支 · 111 kg");
        g2.DefectRawWeightKg.Should().Be(111m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_备料成品与余料按生产批号反查归属_无批号不计()
    {
        var ctx = CreateDbContext();
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));

        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-0001", "WO-001", productionType: ProductionTypeKeys.RoughTube),
            NewProductionBatch("2609-0002", "WO-001", productionType: ProductionTypeKeys.RoughTube),
            NewProductionBatch("2609-0003", "WO-002", productionType: ProductionTypeKeys.RoughTube, inputWeight: 800m));

        ctx.InventoryBatches.AddRange(
            // D 余料（余料库 · 余料 · 合格）：同工单两批求和；入库行不带工单号，靠生产批号反查
            NewInboundBatch(wip.Id, "CK-S1", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0001", 300m),
            NewInboundBatch(wip.Id, "CK-S2", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0002", 200m),
            NewInboundBatch(wip.Id, "CK-S3", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, null, 999m), // 无生产批号：不计
            // C 备料成品（备料成品区 · 成品 · 合格）：归属另一工单
            NewInboundBatch(fgStock.Id, "CK-B1", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-0003", 700m));

        var g200 = NewSummary(2, stage: 1);
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, stage: 1), g200);
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        var surplus = LeafOf(g1.FinishedGoods, "Surplus")!;
        surplus.Text.Should().Be("入库量");
        surplus.GroupName.Should().Be("余料");
        surplus.ValueText.Should().Be("500 支 · 500 kg"); // 300+200，无批号 999 不计
        LeafOf(g1.FinishedGoods, "StockFinished").Should().BeNull();
        g1.SurplusWeightKg.Should().Be(500m);
        g1.StockWeightKg.Should().Be(0m);

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        var stock = LeafOf(g2.FinishedGoods, "StockFinished")!;
        stock.Text.Should().Be("入库量");
        stock.GroupName.Should().Be("备料成品");
        stock.ValueText.Should().Be("700 支 · 700 kg");
        g2.StockWeightKg.Should().Be(700m);
        g2.InputWeightKg.Should().Be(800m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_非批次投料与免检转入不再计入生产投料产出_成品块照常计入订单成品()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");

        ctx.WorkOrders.Add(NewWorkOrder("WO-001")); // DeliveryState=SolutionAnnealedAndPickled

        // 免检转入入库：订单成品区、来源=免检转入、制造状态=工单交货状态 → OrderMatch=Order
        var t1 = NewOrderFinishedBatch(fg.Id, "ET1", "WO-001", initialWeight: 1000m, remainingWeight: 400m);
        t1.InboundSource = InboundSourceKeys.ExemptTransferIn;
        t1.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        var t2 = NewOrderFinishedBatch(fg.Id, "ET2", "WO-001", initialWeight: 500m, remainingWeight: 200m);
        t2.InboundSource = InboundSourceKeys.ExemptTransferIn;
        t2.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        ctx.InventoryBatches.AddRange(t1, t2);
        await ctx.SaveChangesAsync();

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
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        // 新口径：投料只取三类生产批次 InputWeight（本夹具无三类批次 → 0）；非批次投料（委外生产侧等）不统计
        wo.InputWeightKg.Should().Be(0m);
        // 无三类生产批号 → 产出全 0（免检转入无批号亦不计产出）
        wo.FinishedOrderWeightKg.Should().Be(0m);
        wo.FinishedCriticalWeightKg.Should().Be(0m);

        // 成品入库块口径不变：免检转入入库 = 1500（计入订单成品）
        var nf = LeafOf(wo.FinishedGoods, "OrderExemptTransfer")!;
        nf.Text.Should().Be("免检转入入库");
        nf.GroupName.Should().Be("订单成品");
        nf.ValueText.Should().Be("1500 支 · 1500 kg");
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_成品按OrderMatch与入库来源对称拆分_检验入库与免检转入入库()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");

        ctx.WorkOrders.Add(NewWorkOrder("WO-001")); // DeliveryState=SolutionAnnealedAndPickled
        ctx.ProductionBatches.Add(NewProductionBatch("2609-9001", "WO-001", productionType: ProductionTypeKeys.RoughTube));

        // 订单成品-检验入库：制造状态与工单一致、来源非免检转入
        var order = NewOrderFinishedBatch(fg.Id, "FG-ORD", "WO-001", initialWeight: 400m, remainingWeight: 400m,
            productionBatchNo: "2609-9001");
        order.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        // 订单成品-免检转入入库：同状态、来源=免检转入
        var orderExempt = NewOrderFinishedBatch(fg.Id, "FG-ORD-ET", "WO-001", initialWeight: 100m, remainingWeight: 100m,
            productionBatchNo: "2609-9001");
        orderExempt.InboundSource = InboundSourceKeys.ExemptTransferIn;
        orderExempt.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        // 临界成品-检验入库：制造状态不同
        var critical = NewOrderFinishedBatch(fg.Id, "FG-CRT", "WO-001", initialWeight: 300m, remainingWeight: 200m,
            productionBatchNo: "2609-9001");
        critical.ManufacturingStatus = nameof(DeliveryState.Bright);
        // 临界成品-免检转入入库：制造状态不同 + 来源=免检转入
        var criticalExempt = NewOrderFinishedBatch(fg.Id, "FG-CRT-ET", "WO-001", initialWeight: 50m, remainingWeight: 50m,
            productionBatchNo: "2609-9001");
        criticalExempt.InboundSource = InboundSourceKeys.ExemptTransferIn;
        criticalExempt.ManufacturingStatus = nameof(DeliveryState.Bright);
        ctx.InventoryBatches.AddRange(order, orderExempt, critical, criticalExempt);
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var orderLeaf = LeafOf(wo.FinishedGoods, "OrderFinished")!;
        orderLeaf.Text.Should().Be("检验入库");
        orderLeaf.GroupName.Should().Be("订单成品");
        orderLeaf.ValueText.Should().Be("400 支 · 400 kg");

        var orderExemptLeaf = LeafOf(wo.FinishedGoods, "OrderExemptTransfer")!;
        orderExemptLeaf.Text.Should().Be("免检转入入库");
        orderExemptLeaf.GroupName.Should().Be("订单成品");
        orderExemptLeaf.ValueText.Should().Be("100 支 · 100 kg");

        var criticalLeaf = LeafOf(wo.FinishedGoods, "CriticalFinished")!;
        criticalLeaf.Text.Should().Be("检验入库");
        criticalLeaf.GroupName.Should().Be("临界成品");
        criticalLeaf.ValueText.Should().Be("300 支 · 300 kg");

        var criticalExemptLeaf = LeafOf(wo.FinishedGoods, "CriticalExemptTransfer")!;
        criticalExemptLeaf.Text.Should().Be("免检转入入库");
        criticalExemptLeaf.GroupName.Should().Be("临界成品");
        criticalExemptLeaf.ValueText.Should().Be("50 支 · 50 kg");

        // 两批判定均未进备料成品（C）
        LeafOf(wo.FinishedGoods, "StockFinished").Should().BeNull();

        // 新口径产出口径：OrderMatch=Order（400+100）→ 订；Critical（300+50）→ 临
        wo.FinishedOrderWeightKg.Should().Be(500m);
        wo.FinishedCriticalWeightKg.Should().Be(350m);
        wo.StockWeightKg.Should().Be(0m);
    }

    [Fact]
    public async Task GetTreeAsync_批次名单_按生产批号Ordinal稳定序()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 3));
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

    // ===================== 成品入库（跨批求和 / 0叶省略 / 无数据为空分支） =====================

    [Fact]
    public async Task GetTreeAsync_成品入库多批求和_零叶省略_无数据工单为空分支()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "成品仓库", WarehouseCodes.FinishedGoods);
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));
        ctx.InventoryBatches.AddRange(
            NewOrderFinishedBatch(wh.Id, "CK101", "WO-001", initialWeight: 1000m, remainingWeight: 700m),
            NewOrderFinishedBatch(wh.Id, "CK102", "WO-001", initialWeight: 2000m, remainingWeight: 0m),
            NewOrderFinishedBatch(wh.Id, "CK201", "WO-002", initialWeight: 0m, remainingWeight: 0m));
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            NewSummary(1, stage: 3),
            NewSummary(2, stage: 3));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        g1.FinishedGoods.Should().NotBeNull();
        g1.FinishedGoods!.Leaves.Should().ContainSingle(); // 仅 A 临界成品（库存/出库叶已删）
        // 两批制造状态为空、工单交货状态=固溶酸洗 → OrderMatchHelper 均判临界成品
        LeafOf(g1.FinishedGoods, "CriticalFinished")!.ValueText.Should().Be("3000 支 · 3000 kg"); // 1000+2000 跨批求和
        g1.FinishedOrderWeightKg.Should().Be(0m); // 非完结工单不算标量；且无三类生产批号不计产出

        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        g2.FinishedGoods.Should().NotBeNull(); // 恒出分支
        g2.FinishedGoods!.Leaves.Should().BeEmpty(); // 全 0 → 零叶全省略
    }

    [Fact]
    public async Task GetTreeAsync_成品入库_临界与订单成品明细列生产批号_合并入库按批号去重并映射批次Id()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));

        var pbOrder1 = NewProductionBatch("2609-1001", "WO-001");
        var pbOrder2 = NewProductionBatch("2609-1002", "WO-001");
        var pbCritical = NewProductionBatch("2609-2001", "WO-001");
        ctx.ProductionBatches.AddRange(pbOrder1, pbOrder2, pbCritical);
        await ctx.SaveChangesAsync();

        // 正规：一条主批号 1001 + 附加批号 1002（合并入库）；另一条主批号仍为 1001（重复批号须去重）
        var order1 = NewOrderFinishedBatch(fg.Id, "FG-A", "WO-001", 300m, 300m,
            productionBatchNo: "2609-1001", additionalBatchEntries: ",2609-1002:50");
        order1.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        var order2 = NewOrderFinishedBatch(fg.Id, "FG-B", "WO-001", 200m, 200m, productionBatchNo: "2609-1001");
        order2.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        // 临界
        var critical = NewOrderFinishedBatch(fg.Id, "FG-C", "WO-001", 150m, 150m, productionBatchNo: "2609-2001");
        critical.ManufacturingStatus = nameof(DeliveryState.Bright);

        ctx.InventoryBatches.AddRange(order1, order2, critical);
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var orderLeaf = LeafOf(wo.FinishedGoods, "OrderFinished")!;
        orderLeaf.ValueText.Should().Be("500 支 · 500 kg");
        orderLeaf.BatchCount.Should().Be(2); // 1001 去重 + 1002
        var orderSeg = orderLeaf.BatchSegments.Should().ContainSingle().Subject;
        orderSeg.Label.Should().Be("批次");
        orderSeg.Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-1001", "2609-1002");
        orderSeg.Batches[0].BatchId.Should().Be(pbOrder1.Id); // 批号映射生产批次 Id（点击弹进度）
        orderSeg.Batches[1].BatchId.Should().Be(pbOrder2.Id);

        var criticalLeaf = LeafOf(wo.FinishedGoods, "CriticalFinished")!;
        criticalLeaf.BatchSegments.Should().ContainSingle()
            .Which.Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-2001");
    }

    [Fact]
    public async Task GetTreeAsync_成品入库_次品报废八叶固定序_形态乘质量全组合()
    {
        var ctx = CreateDbContext();
        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Defect, "成品不合格区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));
        ctx.ProductionBatches.Add(NewProductionBatch("2609-5001", "WO-001", productionType: ProductionTypeKeys.RoughTube));
        await ctx.SaveChangesAsync();

        // 形态（荒管/半成品/成品/余料）× 质量（次品/报废）共 8 条，来源均为生产入库
        var combos = new (MaterialForm Form, QualityStatus Quality, decimal Weight)[]
        {
            (MaterialForm.RoughTube, QualityStatus.Defect, 10m),
            (MaterialForm.RoughTube, QualityStatus.Scrap, 20m),
            (MaterialForm.SemiFinished, QualityStatus.Defect, 30m),
            (MaterialForm.SemiFinished, QualityStatus.Scrap, 40m),
            (MaterialForm.Finished, QualityStatus.Defect, 50m),
            (MaterialForm.Finished, QualityStatus.Scrap, 60m),
            (MaterialForm.Surplus, QualityStatus.Defect, 70m),
            (MaterialForm.Surplus, QualityStatus.Scrap, 80m),
        };
        var i = 0;
        foreach (var c in combos)
        {
            ctx.InventoryBatches.Add(NewInboundBatch(defectWh.Id, $"CK-E{++i}", c.Form, c.Quality,
                InboundSourceKeys.ProductionInbound, "2609-5001", c.Weight));
        }
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var leaves = wo.FinishedGoods!.Leaves.Where(l => l.GroupKey == "Defect").ToList();
        leaves.Select(l => l.Text).Should().Equal(
            "次品荒管", "报废荒管",
            "次品半成品", "报废半成品",
            "次品成品", "报废成品",
            "次品余料", "报废余料");
        leaves.Select(l => l.ValueText).Should().Equal(
            "10 支 · 10 kg", "20 支 · 20 kg", "30 支 · 30 kg", "40 支 · 40 kg",
            "50 支 · 50 kg", "60 支 · 60 kg", "70 支 · 70 kg", "80 支 · 80 kg");

        // 生产投料产出：8 条均在 DEFECT（成品不合格区）→ 按仓库统一归「成」叶，不按形态分
        wo.DefectFinishedWeightKg.Should().Be(160m); // 10+30+50+70
        wo.ScrapFinishedWeightKg.Should().Be(200m);   // 20+40+60+80
        wo.DefectRawWeightKg.Should().Be(0m);
        wo.DefectSemiFinishedWeightKg.Should().Be(0m);
        wo.DefectWipWeightKg.Should().Be(0m);
        wo.ScrapRawWeightKg.Should().Be(0m);
        wo.ScrapSemiFinishedWeightKg.Should().Be(0m);
        wo.ScrapWipWeightKg.Should().Be(0m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_产出归属简单版_主批号命中优先且整包归主批号工单_附加批号兜底()
    {
        var ctx = CreateDbContext();
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, stage: 1), NewSummary(2, stage: 1));

        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2609-8801", "WO-001", productionType: ProductionTypeKeys.RoughTube),
            NewProductionBatch("2609-8802", "WO-002", productionType: ProductionTypeKeys.RoughTube));
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.AddRange(
            // 主批号命中 WO-001，附加批号 8802（WO-002）不参与拆分 → 整包归 WO-001
            NewInboundBatch(wip.Id, "CK-M1", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, "2609-8801", 111m),
            // 主批号未命中 → 附加批号 8802 命中 → 整包归 WO-002
            NewInboundBatch(wip.Id, "CK-M2", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, "2609-9999", 222m),
            // 主批号与附加批号均不命中 → 排除
            NewInboundBatch(wip.Id, "CK-M3", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, "2609-9999", 999m),
            // 主批号为空、附加批号命中 WO-001 → 归 WO-001
            NewInboundBatch(wip.Id, "CK-M4", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, null, 333m));
        var m2 = ctx.InventoryBatches.Local.Single(b => b.InventoryBatchNo == "CK-M2");
        m2.AdditionalBatchEntries = ",2609-8802:5";
        var m4 = ctx.InventoryBatches.Local.Single(b => b.InventoryBatchNo == "CK-M4");
        m4.AdditionalBatchEntries = ",2609-8801:3";
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var g1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        var g2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        g1.SurplusWeightKg.Should().Be(444m); // 111 + 333
        g2.SurplusWeightKg.Should().Be(222m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_产出四库归属_次品报废荒半余成四叶与合格备料余料成品()
    {
        var ctx = CreateDbContext();
        var raw = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.Raw, "荒管库");
        var semi = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.SemiFinished, "半成品库");
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        ctx.ProductionBatches.Add(NewProductionBatch("2609-8901", "WO-001", productionType: ProductionTypeKeys.SemiFinished));
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.AddRange(
            NewInboundBatch(raw.Id, "CK-R1", MaterialForm.RoughTube, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-8901", 11m),
            NewInboundBatch(raw.Id, "CK-R2", MaterialForm.RoughTube, QualityStatus.Scrap, InboundSourceKeys.ProductionInbound, "2609-8901", 12m),
            NewInboundBatch(semi.Id, "CK-S1", MaterialForm.SemiFinished, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-8901", 21m),
            NewInboundBatch(semi.Id, "CK-S2", MaterialForm.SemiFinished, QualityStatus.Scrap, InboundSourceKeys.ProductionInbound, "2609-8901", 22m),
            NewInboundBatch(wip.Id, "CK-W1", MaterialForm.Surplus, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-8901", 31m),
            NewInboundBatch(wip.Id, "CK-W2", MaterialForm.Surplus, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-8901", 32m),
            NewInboundBatch(wip.Id, "CK-W3", MaterialForm.Surplus, QualityStatus.Scrap, InboundSourceKeys.ProductionInbound, "2609-8901", 33m),
            NewInboundBatch(fgStock.Id, "CK-C1", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-8901", 41m),
            NewInboundBatch(fg.Id, "CK-F1", MaterialForm.Finished, QualityStatus.Defect, InboundSourceKeys.ProductionInbound, "2609-8901", 51m));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        wo.InputWeightKg.Should().Be(0m); // InputWeight 为 null → 计 0
        wo.InputSemiFinishedWeightKg.Should().Be(0m);
        wo.DefectRawWeightKg.Should().Be(11m);
        wo.ScrapRawWeightKg.Should().Be(12m);
        wo.DefectSemiFinishedWeightKg.Should().Be(21m);
        wo.ScrapSemiFinishedWeightKg.Should().Be(22m);
        wo.SurplusWeightKg.Should().Be(31m);
        wo.DefectWipWeightKg.Should().Be(32m);
        wo.ScrapWipWeightKg.Should().Be(33m);
        wo.StockWeightKg.Should().Be(41m);
        wo.DefectFinishedWeightKg.Should().Be(51m);
    }

    [Fact]
    public async Task GetTreeAsync_完结工单_非三类生产批次_投料与产出均不计入()
    {
        var ctx = CreateDbContext();
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));

        // 外购成检（非三类）批次：即使有 InputWeight 且有「产出」入库，投料与产出均排除
        ctx.ProductionBatches.Add(NewProductionBatch("2609-9101", "WO-001",
            productionType: ProductionTypeKeys.OutsourcedPurchased, inputWeight: 500m));
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(NewInboundBatch(wip.Id, "CK-X1", MaterialForm.Surplus, QualityStatus.Qualified,
            InboundSourceKeys.ProductionInbound, "2609-9101", 300m));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        wo.InputWeightKg.Should().Be(0m);
        wo.SurplusWeightKg.Should().Be(0m);
    }

    [Fact]
    public async Task GetTreeAsync_成品入库_F清单_已完工未入订单成品按入备料区与失联两段()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));

        var lost = NewProductionBatch("2609-4001", "WO-001", productionType: ProductionTypeKeys.RoughTube);
        lost.Status = BatchStatus.Completed;                 // 失联
        var inStock = NewProductionBatch("2609-4002", "WO-001", productionType: ProductionTypeKeys.RoughTube);
        inStock.Status = BatchStatus.Completed;               // 入备料区
        var inProgress = NewProductionBatch("2609-4003", "WO-001", productionType: ProductionTypeKeys.RoughTube); // 在产：不进 F
        var withOutput = NewProductionBatch("2609-4004", "WO-001", productionType: ProductionTypeKeys.RoughTube);
        withOutput.Status = BatchStatus.Completed;            // 已入订单成品：不进 F
        ctx.ProductionBatches.AddRange(lost, inStock, inProgress, withOutput);
        await ctx.SaveChangesAsync();

        // 4002 进备料成品区（C），4004 进订单成品区正规入库（B）
        var fgBatch = NewOrderFinishedBatch(fg.Id, "FG-1", "WO-001", 100m, 100m, productionBatchNo: "2609-4004");
        fgBatch.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        ctx.InventoryBatches.AddRange(
            NewInboundBatch(fgStock.Id, "CK-S1", MaterialForm.Finished, QualityStatus.Qualified, InboundSourceKeys.ProductionInbound, "2609-4002", 300m),
            fgBatch);
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var f = LeafOf(wo.FinishedGoods, "CompletedWithoutOutput")!;
        f.Text.Should().Be("批次");
        f.GroupName.Should().Be("已完工未入成品");
        f.BatchCount.Should().Be(2); // 4001 失联 + 4002 入备料区；4003 在产 / 4004 已入成品不计
        var segs = f.BatchSegments.ToDictionary(s => s.Key);
        segs["InStock"].Label.Should().Be("入备料区");
        segs["InStock"].Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-4002");
        segs["InStock"].Batches[0].BatchId.Should().Be(inStock.Id);
        segs["Lost"].Label.Should().Be("失联");
        segs["Lost"].Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-4001");

        // 生产投料产出：4002→备料成品区 300；4004→订单成品区制造状态=工单交态 100（订）
        LeafOf(wo.FinishedGoods, "StockFinished")!.ValueText.Should().Be("300 支 · 300 kg");
        wo.StockWeightKg.Should().Be(300m);
        wo.FinishedOrderWeightKg.Should().Be(100m);
        wo.FinishedCriticalWeightKg.Should().Be(0m);
    }

    [Fact]
    public async Task GetTreeAsync_成品入库_F清单_完工批次已转余料或次品_不再误报失联()
    {
        var ctx = CreateDbContext();
        var wip = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var defectWh = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.Add(NewWorkOrder("WO-001"));

        var toSurplus = NewProductionBatch("2609-4101", "WO-001");
        toSurplus.Status = BatchStatus.Completed;             // 只在 D 余料出现
        var toDefect = NewProductionBatch("2609-4102", "WO-001");
        toDefect.Status = BatchStatus.Completed;              // 只在 E 次品出现
        var trulyLost = NewProductionBatch("2609-4103", "WO-001");
        trulyLost.Status = BatchStatus.Completed;             // 无任何入库 → 真失联
        ctx.ProductionBatches.AddRange(toSurplus, toDefect, trulyLost);
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.AddRange(
            NewInboundBatch(wip.Id, "CK-D1", MaterialForm.Surplus, QualityStatus.Qualified,
                InboundSourceKeys.ProductionInbound, "2609-4101", 120m),
            NewInboundBatch(defectWh.Id, "CK-E-4102", MaterialForm.Finished, QualityStatus.Defect,
                InboundSourceKeys.ProductionInbound, "2609-4102", 30m));
        ctx.Set<WorkOrderExecutionSummary>().Add(NewSummary(1, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo = tree!.WorkOrders.Should().ContainSingle().Subject;

        var f = LeafOf(wo.FinishedGoods, "CompletedWithoutOutput")!;
        f.BatchCount.Should().Be(3);
        var segs = f.BatchSegments.ToDictionary(s => s.Key);
        segs["ToSurplus"].Label.Should().Be("转余料");
        segs["ToSurplus"].Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-4101");
        segs["ToDefect"].Label.Should().Be("转次品/报废");
        segs["ToDefect"].Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-4102");
        segs["Lost"].Label.Should().Be("失联");
        segs["Lost"].Batches.Select(b => b.ProductionBatchNo).Should().Equal("2609-4103");
        segs.Should().NotContainKey("InStock");
    }

    // ===================== 订单成品收发存（已入库/现库存/已出库，仅订单成品口径） =====================

    [Fact]
    public async Task GetTreeAsync_订单成品收发存_仅订单成品批次_按工单汇总并合并到订单级()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var fgStock = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));

        // WO-001：订单成品检验入库 400（余 300，入库 09-10）+ 订单成品免检转入 100（余 50，入库 09-20）+ 临界成品 200（不计）
        var b1 = NewOrderFinishedBatch(fg.Id, "FG-1", "WO-001", initialWeight: 400m, remainingWeight: 300m);
        b1.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        b1.InboundDate = new DateTime(2026, 9, 10);
        var b2 = NewOrderFinishedBatch(fg.Id, "FG-2", "WO-001", initialWeight: 100m, remainingWeight: 50m);
        b2.InboundSource = InboundSourceKeys.ExemptTransferIn;
        b2.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        b2.InboundDate = new DateTime(2026, 9, 20);
        var critical = NewOrderFinishedBatch(fg.Id, "FG-C", "WO-001", initialWeight: 200m, remainingWeight: 150m);
        critical.ManufacturingStatus = nameof(DeliveryState.Bright);

        // WO-002：订单成品 500（余 400，入库 09-15）+ 备料成品 300（C，不计）
        var b4 = NewOrderFinishedBatch(fg.Id, "FG-4", "WO-002", initialWeight: 500m, remainingWeight: 400m);
        b4.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        b4.InboundDate = new DateTime(2026, 9, 15);
        ctx.InventoryBatches.AddRange(b1, b2, critical, b4);
        ctx.ProductionBatches.Add(NewProductionBatch("2609-9001", "WO-002"));
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(NewInboundBatch(fgStock.Id, "CK-S1", MaterialForm.Finished, QualityStatus.Qualified,
            InboundSourceKeys.ProductionInbound, "2609-9001", 300m));
        // 销售出库：b1 100（09-25）、b4 50（09-28）；临界批 30 与非 SalesOut 20 均不计
        var o1 = NewSalesOut(9001, b1.Id, 100m);
        o1.OutboundDate = new DateTime(2026, 9, 25);
        var o2 = NewSalesOut(9002, b4.Id, 50m);
        o2.OutboundDate = new DateTime(2026, 9, 28);
        var oCritical = NewSalesOut(9003, critical.Id, 30m);
        oCritical.OutboundDate = new DateTime(2026, 9, 26);
        var oOther = NewOutbound(9004, b1.Id, OutboundType.ReturnOut, 20m);
        oOther.OutboundDate = new DateTime(2026, 9, 27);
        ctx.OutboundRecords.AddRange(o1, o2, oCritical, oOther);
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, stage: 1), NewSummary(2, stage: 1));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);
        var wo1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        wo1.OrderFinishedGoods.InboundWeightKg.Should().Be(500m);
        wo1.OrderFinishedGoods.FirstInboundDate.Should().Be(new DateTime(2026, 9, 10));
        wo1.OrderFinishedGoods.LastInboundDate.Should().Be(new DateTime(2026, 9, 20));
        wo1.OrderFinishedGoods.StockWeightKg.Should().Be(350m);
        wo1.OrderFinishedGoods.OutboundWeightKg.Should().Be(100m);
        wo1.OrderFinishedGoods.FirstOutboundDate.Should().Be(new DateTime(2026, 9, 25));
        wo1.OrderFinishedGoods.LastOutboundDate.Should().Be(new DateTime(2026, 9, 25));

        var wo2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        wo2.OrderFinishedGoods.InboundWeightKg.Should().Be(500m);
        wo2.OrderFinishedGoods.FirstInboundDate.Should().Be(new DateTime(2026, 9, 15));
        wo2.OrderFinishedGoods.LastInboundDate.Should().Be(new DateTime(2026, 9, 15));
        wo2.OrderFinishedGoods.StockWeightKg.Should().Be(400m);
        wo2.OrderFinishedGoods.OutboundWeightKg.Should().Be(50m);
        wo2.OrderFinishedGoods.FirstOutboundDate.Should().Be(new DateTime(2026, 9, 28));
        wo2.OrderFinishedGoods.LastOutboundDate.Should().Be(new DateTime(2026, 9, 28));

        // 订单级 = 各工单合并（重量求和、日期取最早/最晚）
        tree.OrderFinishedGoods.InboundWeightKg.Should().Be(1000m);
        tree.OrderFinishedGoods.FirstInboundDate.Should().Be(new DateTime(2026, 9, 10));
        tree.OrderFinishedGoods.LastInboundDate.Should().Be(new DateTime(2026, 9, 20));
        tree.OrderFinishedGoods.StockWeightKg.Should().Be(750m);
        tree.OrderFinishedGoods.OutboundWeightKg.Should().Be(150m);
        tree.OrderFinishedGoods.FirstOutboundDate.Should().Be(new DateTime(2026, 9, 25));
        tree.OrderFinishedGoods.LastOutboundDate.Should().Be(new DateTime(2026, 9, 28));
    }

    [Fact]
    public async Task GetTreeAsync_订单成品收发存_无数据为零且日期为空_单日期仅一端()
    {
        var ctx = CreateDbContext();
        var fg = await SeedWarehouseWithCodeAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));

        var only = NewOrderFinishedBatch(fg.Id, "FG-ONLY", "WO-002", initialWeight: 200m, remainingWeight: 200m);
        only.ManufacturingStatus = nameof(DeliveryState.SolutionAnnealedAndPickled);
        only.InboundDate = new DateTime(2026, 10, 5);
        ctx.InventoryBatches.Add(only);
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, stage: 3), NewSummary(2, stage: 3));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        // WO-001 无订单成品数据 → 全 0 且日期为空（前端不显示括号）
        var wo1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        wo1.OrderFinishedGoods.InboundWeightKg.Should().Be(0m);
        wo1.OrderFinishedGoods.StockWeightKg.Should().Be(0m);
        wo1.OrderFinishedGoods.OutboundWeightKg.Should().Be(0m);
        wo1.OrderFinishedGoods.FirstInboundDate.Should().BeNull();
        wo1.OrderFinishedGoods.LastInboundDate.Should().BeNull();
        wo1.OrderFinishedGoods.FirstOutboundDate.Should().BeNull();
        wo1.OrderFinishedGoods.LastOutboundDate.Should().BeNull();

        // WO-002 仅 1 个入库日期、无出库 → 出库日期为空
        var wo2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        wo2.OrderFinishedGoods.InboundWeightKg.Should().Be(200m);
        wo2.OrderFinishedGoods.FirstInboundDate.Should().Be(new DateTime(2026, 10, 5));
        wo2.OrderFinishedGoods.LastInboundDate.Should().Be(new DateTime(2026, 10, 5));
        wo2.OrderFinishedGoods.OutboundWeightKg.Should().Be(0m);
        wo2.OrderFinishedGoods.FirstOutboundDate.Should().BeNull();
        wo2.OrderFinishedGoods.LastOutboundDate.Should().BeNull();

        // 订单级合并 = WO-002 单批
        tree.OrderFinishedGoods.InboundWeightKg.Should().Be(200m);
        tree.OrderFinishedGoods.FirstInboundDate.Should().Be(new DateTime(2026, 10, 5));
        tree.OrderFinishedGoods.LastInboundDate.Should().Be(new DateTime(2026, 10, 5));
        tree.OrderFinishedGoods.StockWeightKg.Should().Be(200m);
        tree.OrderFinishedGoods.OutboundWeightKg.Should().Be(0m);
        tree.OrderFinishedGoods.FirstOutboundDate.Should().BeNull();
        tree.OrderFinishedGoods.LastOutboundDate.Should().BeNull();
    }

    // ===================== 排序：一律按工单号升序（完结与紧急程度不再参与排序） =====================

    [Fact]
    public async Task GetTreeAsync_节点按工单号升序_完结与紧急不再影响序()
    {
        var ctx = CreateDbContext();
        var active1 = NewSummary(1, stage: 3);
        active1.UrgencyLevel = UrgencyLevelKeys.BOrder;
        var active2 = NewSummary(2, stage: 3);
        active2.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
        var completed = NewSummary(3, stage: 1);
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

    // ===================== 批次开卡投料（全部生产批次 InputWeight，按生产类型七类汇总，不等完结） =====================

    [Fact]
    public async Task GetTreeAsync_批次开卡投料_按生产类型七类汇总_未完结也填()
    {
        var ctx = CreateDbContext();
        ctx.WorkOrders.AddRange(NewWorkOrder("WO-001"), NewWorkOrder("WO-002"));
        ctx.ProductionBatches.AddRange(
            NewProductionBatch("2612-1001", "WO-001", productionType: ProductionTypeKeys.RoughTube, inputWeight: 100m),
            NewProductionBatch("2612-1002", "WO-001", productionType: ProductionTypeKeys.SemiFinished, inputWeight: 200m),
            NewProductionBatch("2612-1003", "WO-001", productionType: ProductionTypeKeys.InProcess, inputWeight: 300m),
            NewProductionBatch("2612-1004", "WO-001", productionType: ProductionTypeKeys.Inventory, inputWeight: 400m),
            NewProductionBatch("2612-1005", "WO-001", productionType: ProductionTypeKeys.OutsourcedPurchased, inputWeight: 500m),
            NewProductionBatch("2612-1006", "WO-001", productionType: ProductionTypeKeys.Subcontract, inputWeight: 600m),
            NewProductionBatch("2612-1007", "WO-001", productionType: ProductionTypeKeys.ExternalProcessing, inputWeight: 700m),
            NewProductionBatch("2612-1008", "WO-001", productionType: null, inputWeight: 800m),                              // 空类型 → 其它
            NewProductionBatch("2612-1009", "WO-001", productionType: ProductionTypeKeys.RoughTube, inputWeight: null),    // null 计 0
            NewProductionBatch("2612-2001", "WO-002", productionType: ProductionTypeKeys.RoughTube, inputWeight: 50m));
        ctx.Set<WorkOrderExecutionSummary>().AddRange(NewSummary(1, stage: 3), NewSummary(2, stage: 3));
        await ctx.SaveChangesAsync();

        var tree = await CreateService(ctx).GetTreeAsync(SO);

        var wo1 = tree!.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-001").Subject;
        wo1.IsCompleted.Should().BeFalse();
        wo1.BatchOpenInputWeightKg.Should().Be(3600m);
        wo1.BatchOpenInputRoughWeightKg.Should().Be(100m);
        wo1.BatchOpenInputSemiFinishedWeightKg.Should().Be(200m);
        wo1.BatchOpenInputInProcessWeightKg.Should().Be(300m);
        wo1.BatchOpenInputInventoryWeightKg.Should().Be(400m);
        wo1.BatchOpenInputOutsourcedPurchasedWeightKg.Should().Be(500m);
        wo1.BatchOpenInputSubcontractWeightKg.Should().Be(600m);
        wo1.BatchOpenInputOtherWeightKg.Should().Be(1500m);   // 其它 = ExternalProcessing 700 + 空类型 800

        var wo2 = tree.WorkOrders.Should().ContainSingle(w => w.WorkOrderNo == "WO-002").Subject;
        wo2.BatchOpenInputWeightKg.Should().Be(50m);
        wo2.BatchOpenInputRoughWeightKg.Should().Be(50m);
        wo2.BatchOpenInputOtherWeightKg.Should().Be(0m);
    }

    // ===================== 首页订单进度查询卡：模糊搜索候选（2026-12-22） =====================

    private static OrderListSummary NewOrderListSummary(int orderId, string orderNumber,
        string customer, string salesman, DateTime? deliveryEnd = null, DateTime? signDate = null, int? stage = null)
        => new()
        {
            OrderId = orderId,
            OrderNumber = orderNumber,
            SignDate = signDate ?? new DateTime(2026, 8, 1),
            Salesman = salesman,
            CustomerShortName = customer,
            DeliveryEnd = deliveryEnd,
            Status = SalesOrderStatus.Confirmed,
            ScheduleStage = stage,
            CreatedBy = "u1"
        };

    [Fact]
    public async Task SearchAsync_精确订单号优先_并标记IsExactMatch()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummary>().AddRange(
            NewOrderListSummary(1, "SO-001", "客户A", "张三", deliveryEnd: new DateTime(2026, 10, 1)),
            NewOrderListSummary(2, "SO-0011", "客户B", "李四", deliveryEnd: new DateTime(2027, 1, 1)),
            NewOrderListSummary(3, "SO-001A", "客户C", "王五", deliveryEnd: new DateTime(2026, 12, 1)));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).SearchAsync("SO-001");

        result.Should().HaveCount(3);
        result[0].OrderNumber.Should().Be("SO-001");
        result[0].IsExactMatch.Should().BeTrue();
        result.Skip(1).Should().OnlyContain(x => !x.IsExactMatch);
        // 其余按交期截止倒序
        result[1].OrderNumber.Should().Be("SO-0011");
        result[2].OrderNumber.Should().Be("SO-001A");
    }

    [Fact]
    public async Task SearchAsync_按客户简称或业务员模糊命中()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummary>().AddRange(
            NewOrderListSummary(1, "SO-001", "华东特钢", "张三"),
            NewOrderListSummary(2, "SO-002", "华南机械", "李四"));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        (await svc.SearchAsync("华东")).Should().ContainSingle(x => x.OrderNumber == "SO-001");
        (await svc.SearchAsync("李四")).Should().ContainSingle(x => x.OrderNumber == "SO-002");
    }

    [Fact]
    public async Task SearchAsync_关键字不足2字符_返回空()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummary>().Add(NewOrderListSummary(1, "SO-001", "客户A", "张三"));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        (await svc.SearchAsync("S")).Should().BeEmpty();
        (await svc.SearchAsync("   ")).Should().BeEmpty();
    }

    [Fact]
    public async Task SearchAsync_Limit截断候选条数()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummary>().AddRange(
            NewOrderListSummary(1, "SO-100", "客户A", "张三"),
            NewOrderListSummary(2, "SO-101", "客户A", "张三"),
            NewOrderListSummary(3, "SO-102", "客户A", "张三"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).SearchAsync("SO-1", limit: 2);

        result.Should().HaveCount(2);
    }
}
