using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using MES.Tests.Tests;

namespace MES.Tests.Services.Helpers;

/// <summary>
/// 生产执行 16 节点待量共享计算器测试（纯内存，不依赖 DbContext）：
/// 节点表单源锁定（配置表启用项 → 顺序/Key/主工段）、在产/在途分段不变式（Σ段 == 节点总量）、
/// 命中口径旁证（未到达生产模式 → 在途；生产模式含目标工段才计；已越过/完成 → 不计）、
/// 段内稳定序、Totals/ApplyTo 出口语义。
/// </summary>
public class ProductionPendingNodeHelperTests : TestBase
{
    /// <summary>与生产实际一致的 16 个启用生产模式（含成检），经 BuildNodeDefs 构造节点</summary>
    private static IReadOnlyList<ProductionPendingNodeHelper.PendingNodeDef> Nodes =>
        ProductionPendingNodeHelper.BuildNodeDefs(SampleProcessDefinitions());

    private static ProcessGroup Pg(string processName, int seq,
        int? coldRollDraw = null, int? outerPolish = null, int? inspection = null,
        int? straighten = null, int? pickle = null)
        => new()
        {
            ProcessName = processName,
            SequenceNumber = seq,
            ColdRolling = coldRollDraw,
            OuterPolish = outerPolish,
            Inspection = inspection,
            Straighten = straighten,
            Pickle = pickle,
        };

    private static ProductionBatch Batch(int id, string batchNo, BatchStatus status, decimal? weight,
        string? currentGroup, string? currentSection, bool? sectionCompleted, params ProcessGroup[] groups)
        => new()
        {
            Id = id,
            ProductionBatchNo = batchNo,
            Status = status,
            CurrentValidWeight = weight == null ? null : (int)weight.Value,
            CurrentGroupName = currentGroup,
            CurrentSectionName = currentSection,
            CurrentSectionCompleted = sectionCompleted,
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = "WO-1",
            SalesOrderNo = "SO001",
            Salesman = "业务员",
            MaterialName = "无缝管",
            SettlementMethod = "电汇",
            StandardCode = "GB/T13296",
            DeliveryState = "Fixed",
            LengthStatus = "Fixed",
            PlantGrade = "304",
            Specification = "219*8",
            TechnicalRequirements = "无",
            ProcessGroups = groups.ToList(),
        };

    // ===================== 节点表单源锁定 =====================

    [Fact]
    public void BuildNodeDefs_顺序键集与主工段映射()
    {
        var nodes = Nodes;

        nodes.Select(d => d.Key).Should().Equal(
            "RoughTubeProcessing", "InProcessRepair",
            "ColdRoll110", "ColdRoll90", "ColdRoll60", "ColdRoll50", "ColdRoll30", "ColdRoll20",
            "LD50", "ThreeRollColdRoll", "LD15",
            "ColdDraw", "PipeBending", "PipeCorrugating", "PipeFinning",
            "AdditionalFinalInspection");

        // 主工段（2026-12-03 对齐真库）：荒管处理→外抛、在制检→表检、9 档冷轧→冷轧、冷拔→冷拔、变形三模式→其它变形、成检→包装
        nodes.Single(d => d.Key == ProcessKeys.RoughTubeProcessing).MainSection.Should().Be(SectionKeys.OuterPolish);
        nodes.Single(d => d.Key == ProcessKeys.InProcessRepair).MainSection.Should().Be(SectionKeys.Inspection);
        nodes.Single(d => d.Key == ProcessKeys.ColdDraw).MainSection.Should().Be(SectionKeys.ColdDraw);
        nodes.Single(d => d.Key == ProcessKeys.AdditionalFinalInspection).MainSection.Should().Be(SectionKeys.Packing);

        var coldRollKeys = new[]
        {
            ProcessKeys.ColdRoll110, ProcessKeys.ColdRoll90, ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50,
            ProcessKeys.ColdRoll30, ProcessKeys.ColdRoll20, ProcessKeys.LD50, ProcessKeys.ThreeRollColdRoll,
            ProcessKeys.LD15,
        };
        nodes.Where(d => coldRollKeys.Contains(d.Key))
            .Should().OnlyContain(d => d.MainSection == SectionKeys.ColdRolling);

        foreach (var key in new[] { ProcessKeys.PipeBending, ProcessKeys.PipeCorrugating, ProcessKeys.PipeFinning })
            nodes.Single(d => d.Key == key).MainSection.Should().Be(SectionKeys.OtherDeformation);
    }

    [Fact]
    public void BuildNodeDefs_过滤禁用与空主工段_按DisplayOrder升序()
    {
        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = "B", ProcessName = "乙", DisplayOrder = 2, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
            new() { ProcessKey = "A", ProcessName = "甲", DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.OuterPolish },
            new() { ProcessKey = "C", ProcessName = "丙", DisplayOrder = 3, IsEnabled = false, MainSection = SectionKeys.Inspection },
            new() { ProcessKey = "D", ProcessName = "丁", DisplayOrder = 4, IsEnabled = true, MainSection = "" },
        };

        ProductionPendingNodeHelper.BuildNodeDefs(defs).Select(d => d.Key).Should().Equal("A", "B");
    }

    // ===================== ActiveBatches =====================

    [Fact]
    public void ActiveBatches_仅排除完成批次()
    {
        var batches = new List<ProductionBatch>
        {
            Batch(1, "B1", BatchStatus.InProgress, 100m, null, null, null),
            Batch(2, "B2", BatchStatus.InFinalInspection, 100m, null, null, null),
            Batch(3, "B3", BatchStatus.Completed, 100m, null, null, null),
            Batch(4, "B4", BatchStatus.None, 100m, null, null, null),
        };

        // 成检在产批次计入待量 → 仅 Completed 排除
        ProductionPendingNodeHelper.ActiveBatches(batches).Select(b => b.ProductionBatchNo)
            .Should().Equal("B1", "B2", "B4");
    }

    // ===================== 在产 / 在途 分段 =====================

    [Fact]
    public void Compute_未到达生产模式计在途_已在本生产模式计在产()
    {
        // 批次当前在 荒管处理（seq1）：荒管处理=在产（无当前工段 → 未到外抛），60冷轧（seq2）=在途
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m,
            currentGroup: ProcessKeys.RoughTubeProcessing, currentSection: null, sectionCompleted: null,
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
            Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: 1));

        var map = ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, Nodes);

        var rough = map[ProcessKeys.RoughTubeProcessing];
        rough.TotalKg.Should().Be(100m);
        rough.InProgress.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("B1");
        rough.InTransit.Should().BeEmpty();

        var roll60 = map[ProcessKeys.ColdRoll60];
        roll60.TotalKg.Should().Be(100m);
        roll60.InProgress.Should().BeEmpty();
        roll60.InTransit.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("B1");
    }

    [Fact]
    public void Compute_在产与在途两段合计恒等于节点总量()
    {
        var batches = new List<ProductionBatch>
        {
            Batch(1, "B1", BatchStatus.InProgress, 100m, ProcessKeys.RoughTubeProcessing, null, null,
                Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
                Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: 1),
                Pg(ProcessKeys.ColdDraw, 3, coldRollDraw: 1)),
            Batch(2, "B2", BatchStatus.InProgress, 250m, ProcessKeys.ColdRoll50, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll50, 1, coldRollDraw: 2)),
            Batch(3, "B3", BatchStatus.InProgress, 70m, ProcessKeys.ColdRoll60, SectionKeys.Straighten, false,
                Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
                Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: 1, outerPolish: 3, inspection: 4)),
            Batch(4, "B4", BatchStatus.None, 33m, null, null, null,
                Pg(ProcessKeys.ColdRoll30, 1, coldRollDraw: 1)),
        };

        var nodes = Nodes;
        var map = ProductionPendingNodeHelper.Compute(batches, nodes);

        map.Keys.Should().BeEquivalentTo(nodes.Select(d => d.Key));
        foreach (var def in nodes)
        {
            var node = map[def.Key];
            (node.InProgress.Sum(b => b.WeightKg) + node.InTransit.Sum(b => b.WeightKg))
                .Should().Be(node.TotalKg, $"{def.Key} 的分段只是对同一命中集合分区，不增不减");
        }
    }

    [Fact]
    public void Compute_同一批次在同一节点只落一段()
    {
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m, ProcessKeys.RoughTubeProcessing, null, null,
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
            Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: 1));

        var nodes = Nodes;
        var map = ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, nodes);

        foreach (var def in nodes)
        {
            var node = map[def.Key];
            (node.InProgress.Count + node.InTransit.Count).Should().Be(
                node.InProgress.Concat(node.InTransit).Select(b => b.BatchId).Distinct().Count());
        }
    }

    // ===================== 荒管处理 / 在制检：工段级到达判定 =====================

    [Fact]
    public void Compute_荒管处理_无当前工段计入在产()
    {
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.RoughTubeProcessing, null, null,
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5));

        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, Nodes)[ProcessKeys.RoughTubeProcessing]
            .InProgress.Should().ContainSingle();
    }

    [Fact]
    public void Compute_荒管处理_当前工段早于主工段计入在产_晚于主工段不计()
    {
        // 生产模式内：整直=3、外抛=5（主工段）、酸洗=7
        static ProcessGroup[] Groups() =>
        [
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5, straighten: 3, pickle: 7)
        ];

        var before = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.RoughTubeProcessing, SectionKeys.Straighten, null, Groups());
        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { before }, Nodes)[ProcessKeys.RoughTubeProcessing]
            .TotalKg.Should().Be(100m);

        var after = Batch(2, "B2", BatchStatus.InProgress, 100m,
            ProcessKeys.RoughTubeProcessing, SectionKeys.Pickle, null, Groups());
        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { after }, Nodes)[ProcessKeys.RoughTubeProcessing]
            .TotalKg.Should().Be(0m);
    }

    [Fact]
    public void Compute_荒管处理_批次当前已不在该生产模式不计()
    {
        // 当前生产模式 = 60冷轧（seq2）→ 已越过荒管处理（seq1）
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
            Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: 1));

        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, Nodes)[ProcessKeys.RoughTubeProcessing]
            .TotalKg.Should().Be(0m);
    }

    // ===================== 冷轧/冷拔：工段完成判定 + 生产模式不含目标工段 =====================

    [Fact]
    public void Compute_冷轧_正在主工段且未完成计入在产_已完成不计()
    {
        var running = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));
        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { running }, Nodes)[ProcessKeys.ColdRoll60]
            .InProgress.Should().ContainSingle();

        var done = Batch(2, "B2", BatchStatus.InProgress, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, true,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));
        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { done }, Nodes)[ProcessKeys.ColdRoll60]
            .TotalKg.Should().Be(0m);
    }

    [Fact]
    public void Compute_生产模式不含主工段不计入()
    {
        // 批次未到达 60冷轧（在途分支），但该生产模式未定义冷轧拔工段 → 无法判定 → 不计
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.RoughTubeProcessing, null, null,
            Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5),
            Pg(ProcessKeys.ColdRoll60, 2, coldRollDraw: null));

        ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, Nodes)[ProcessKeys.ColdRoll60]
            .TotalKg.Should().Be(0m);
    }

    // ===================== 边界：完成批次 / 空集合 / 无生产模式 =====================

    [Fact]
    public void Compute_已完成批次不参与()
    {
        var completed = Batch(1, "B1", BatchStatus.Completed, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));

        var map = ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { completed }, Nodes);

        map.Values.Should().OnlyContain(n => n.TotalKg == 0m);
    }

    [Fact]
    public void Compute_空集合与无生产模式批次_返回全0且不抛()
    {
        var nodes = Nodes;
        var empty = ProductionPendingNodeHelper.Compute(new List<ProductionBatch>(), nodes);
        empty.Should().HaveCount(16);
        empty.Values.Should().OnlyContain(n => n.TotalKg == 0m && n.InProgress.Count == 0 && n.InTransit.Count == 0);

        var noGroups = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false);
        var map = ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { noGroups }, nodes);
        map.Values.Should().OnlyContain(n => n.TotalKg == 0m);
    }

    [Fact]
    public void Compute_未填有效重量_按0计入名单()
    {
        var batch = Batch(1, "B1", BatchStatus.InProgress, null,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));

        var node = ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, Nodes)[ProcessKeys.ColdRoll60];

        node.TotalKg.Should().Be(0m);
        node.InProgress.Should().ContainSingle().Which.WeightKg.Should().Be(0m);
    }

    // ===================== 段内稳定序 =====================

    [Fact]
    public void Compute_段内按生产批号Ordinal升序()
    {
        var batches = new List<ProductionBatch>
        {
            Batch(1, "2603-300", BatchStatus.None, 1m, null, null, null, Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            Batch(2, "2603-100", BatchStatus.None, 1m, null, null, null, Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            Batch(3, "2603-200", BatchStatus.None, 1m, null, null, null, Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
        };

        ProductionPendingNodeHelper.Compute(batches, Nodes)[ProcessKeys.ColdRoll60]
            .InTransit.Select(b => b.ProductionBatchNo).Should().Equal("2603-100", "2603-200", "2603-300");
    }

    // ===================== 出口：Totals / ApplyTo =====================

    [Fact]
    public void Totals_按节点Key返回合计_大小写不敏感()
    {
        var batch = Batch(1, "B1", BatchStatus.InProgress, 100m,
            ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
            Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1));

        var nodes = Nodes;
        var totals = ProductionPendingNodeHelper.Totals(
            ProductionPendingNodeHelper.Compute(new List<ProductionBatch> { batch }, nodes), nodes);

        totals[ProcessKeys.ColdRoll60].Should().Be(100m);
        totals["coldroll60"].Should().Be(100m); // OrdinalIgnoreCase
        totals[ProcessKeys.ColdDraw].Should().Be(0m);
    }

    [Fact]
    public void ApplyTo_零值写null_正值按节点写对应字段()
    {
        // 每节点给互不相同的重量，任何字段错位/互换都会被断言抓住
        var batches = new List<ProductionBatch>
        {
            Batch(1, "B1", BatchStatus.InProgress, 11m, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll60, 1, coldRollDraw: 1)),
            Batch(2, "B2", BatchStatus.InProgress, 22m, ProcessKeys.ColdRoll50, SectionKeys.ColdRolling, false,
                Pg(ProcessKeys.ColdRoll50, 1, coldRollDraw: 1)),
            Batch(3, "B3", BatchStatus.InProgress, 33m, ProcessKeys.RoughTubeProcessing, null, null,
                Pg(ProcessKeys.RoughTubeProcessing, 1, outerPolish: 5)),
            Batch(4, "B4", BatchStatus.InProgress, 44m, ProcessKeys.InProcessRepair, null, null,
                Pg(ProcessKeys.InProcessRepair, 1, inspection: 2)),
        };

        var summary = new WorkOrderExecutionSummary();
        ProductionPendingNodeHelper.ApplyTo(summary, ProductionPendingNodeHelper.Compute(batches, Nodes));

        summary.PendingSections.Should().NotBeNull();
        var ps = summary.PendingSections!;
        ps.RoughTubeProcessing.Should().Be(33m);
        ps.InProcessRepair.Should().Be(44m);
        ps.ColdRoll60.Should().Be(11m);
        ps.ColdRoll50.Should().Be(22m);
        // 未命中的节点写 null（而非 0）
        ps.ColdRoll110.Should().BeNull();
        ps.ColdRoll90.Should().BeNull();
        ps.ColdRoll30.Should().BeNull();
        ps.ColdRoll20.Should().BeNull();
        ps.LD50.Should().BeNull();
        ps.ThreeRollColdRoll.Should().BeNull();
        ps.LD15.Should().BeNull();
        ps.ColdDraw.Should().BeNull();
        ps.PipeBending.Should().BeNull();
        ps.PipeCorrugating.Should().BeNull();
        ps.PipeFinning.Should().BeNull();
        ps.AdditionalFinalInspection.Should().BeNull();
    }
}
