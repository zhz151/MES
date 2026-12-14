using FluentAssertions;
using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;

namespace MES.Tests;

/// <summary>
/// 支数锚点解析器单测（2026-12-13，2026-12-14 增补第 5 类）：5 个支数点位
/// （投料 / 称重 / 断切 / 定尺 / 过程检流转支数）取「最近且不晚于目标」的锚点。
/// </summary>
public class QuantityAnchorResolverTests
{
    private static ProductionBatch Batch(decimal? inputWeight = null, int? inputQty = null)
        => new()
        {
            InputWeight = inputWeight,
            InputQuantity = inputQty,
            ProductUnitWeight = null,
            TheoreticalUnitWeight = null
        };

    private static ProcessGroup Group(
        int id, int seq, bool withCut = true, bool withDegrease = true, int? cuttingTreatment = null,
        int? inspectionSeq = null, int? endoscopySeq = null)
        => new()
        {
            Id = id,
            SequenceNumber = seq,
            ColdRolling = 1,
            OilPipeCut = withCut ? 2 : null,
            Degrease = withDegrease ? 3 : null,
            CutToLength = 4,
            Pickle = 5,
            CuttingTreatment = cuttingTreatment,
            Inspection = inspectionSeq,
            Endoscopy = endoscopySeq
        };

    private static QualityInspectionRecord Inspection(
        int groupId, string section, int seq, int? quantity, int? qualified, decimal? weight,
        string? processName = "ColdRolling")
        => new()
        {
            ProcessGroupId = groupId,
            ProcessName = processName,
            SectionName = section,
            SequenceNumber = seq,
            Quantity = quantity,
            QualifiedQuantity = qualified,
            Weight = weight
        };

    private static ProductionRecord CutRecord(int groupId, string section, int seq, int qty, decimal weight)
        => new()
        {
            ProcessGroupId = groupId,
            SectionName = section,
            SequenceNumber = seq,
            Quantity = qty,
            Weight = weight
        };

    private static BatchWeighing Weighing(int groupId, int qty, decimal weight, int id = 1)
        => new()
        {
            Id = id,
            ProcessGroupId = groupId,
            Quantity = qty,
            Weight = weight,
            WeighDate = DateTime.Today.AddDays(-id)
        };

    [Fact]
    public void Resolve_仅投料锚点_任意工段取投料()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(inputWeight: 1000m, inputQty: 50),
            new[] { g }, Array.Empty<ProductionRecord>(), Array.Empty<BatchWeighing>(),
            g.Id, SectionKeys.ColdRolling);

        r.Quantity.Should().Be(50);
        r.Weight.Should().Be(1000m);
        r.UnitWeight.Should().Be(20m);
        r.Source.Should().Be("投料");
    }

    [Fact]
    public void Resolve_称重覆盖投料_取最近称重()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(inputWeight: 1000m, inputQty: 50),
            new[] { g }, Array.Empty<ProductionRecord>(),
            new[] { Weighing(g.Id, 39, 990m) },
            g.Id, SectionKeys.ColdRolling);

        r.Quantity.Should().Be(39);
        r.Weight.Should().Be(990m);
        r.Source.Should().Be("称重");
    }

    [Fact]
    public void Resolve_断切之后的下游工段_取断切累计锚点()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            new[] { CutRecord(g.Id, SectionKeys.OilPipeCut, 2, 78, 990m) },
            new[] { Weighing(g.Id, 39, 990m) },
            g.Id, SectionKeys.Degrease);

        r.Quantity.Should().Be(78);
        r.Weight.Should().Be(990m);
        r.Source.Should().Be("断切");
    }

    [Fact]
    public void Resolve_断切之前的上游工段_取称重而非断切()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            new[] { CutRecord(g.Id, SectionKeys.OilPipeCut, 2, 78, 990m) },
            new[] { Weighing(g.Id, 39, 990m) },
            g.Id, SectionKeys.ColdRolling);

        r.Quantity.Should().Be(39);
        r.Source.Should().Be("称重");
    }

    [Fact]
    public void Resolve_目标为断切本行_跳过自身累计_取前序锚点()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            new[] { CutRecord(g.Id, SectionKeys.OilPipeCut, 2, 78, 990m) },
            new[] { Weighing(g.Id, 39, 990m) },
            g.Id, SectionKeys.OilPipeCut);

        // 跳过本行 78，取前序称重 39，由调用方 × 断切倍率得建议值
        r.Quantity.Should().Be(39);
        r.Source.Should().Be("称重");
    }

    [Fact]
    public void Resolve_跨模式取之前模式的断切锚点()
    {
        var g1 = Group(1, 1);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            new[] { CutRecord(g1.Id, SectionKeys.OilPipeCut, 2, 80, 1000m) },
            Array.Empty<BatchWeighing>(),
            g2.Id, SectionKeys.Degrease);

        r.Quantity.Should().Be(80);
        r.Weight.Should().Be(1000m);
        r.Source.Should().Be("断切");
    }

    [Fact]
    public void Resolve_无任何锚点_返回空结果()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(), new[] { g }, Array.Empty<ProductionRecord>(), Array.Empty<BatchWeighing>(),
            g.Id, SectionKeys.ColdRolling);

        r.HasAnchor.Should().BeFalse();
        r.Quantity.Should().BeNull();
    }

    [Fact]
    public void Resolve_定尺按累计取锚点_后续工段取定尺值()
    {
        var g = Group(1, 1);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            new[] { CutRecord(g.Id, SectionKeys.CutToLength, 4, 80, 1000m) },
            new[] { Weighing(g.Id, 39, 990m) },
            g.Id, SectionKeys.Pickle);

        r.Quantity.Should().Be(80);
        r.Weight.Should().Be(1000m);
        r.Source.Should().Be("定尺");
    }

    [Theory]
    [InlineData("OilPipeCut", true)]
    [InlineData("CutToLength", true)]
    [InlineData("断切", true)]
    [InlineData("定尺", true)]
    [InlineData("Degrease", false)]
    [InlineData(null, false)]
    public void IsQuantityChangeSection_仅断切与定尺为真(string? section, bool expected)
    {
        QuantityAnchorResolver.IsQuantityChangeSection(section).Should().Be(expected);
    }

    [Fact]
    public void SuggestBranchQuantity_前序支数乘断切倍率()
    {
        QuantityAnchorResolver.SuggestBranchQuantity(39, Group(1, 1, cuttingTreatment: 2))
            .Should().Be(78);
        // 无倍率按 1
        QuantityAnchorResolver.SuggestBranchQuantity(39, Group(1, 1))
            .Should().Be(39);
        // 无前序锚点返回 null
        QuantityAnchorResolver.SuggestBranchQuantity(null, Group(1, 1, cuttingTreatment: 2))
            .Should().BeNull();
    }

    [Fact]
    public void SuggestTheoreticalQuantity_目标在最早支数变化工段之后乘倍率()
    {
        var g = Group(1, 1, cuttingTreatment: 2);

        // 冷轧（1）在断切（2）之前 → 不放大
        QuantityAnchorResolver.SuggestTheoreticalQuantity(g, 40, SectionKeys.ColdRolling)
            .Should().Be(40);
        // 去油（3）在断切（2）之后 → 40 × 2
        QuantityAnchorResolver.SuggestTheoreticalQuantity(g, 40, SectionKeys.Degrease)
            .Should().Be(80);
    }

    [Fact]
    public void ResolveSuggestedUnitWeight_产品单支重优先于理论单支重与锚点单支重()
    {
        var batch = Batch();
        batch.ProductUnitWeight = 12.5m;
        batch.TheoreticalUnitWeight = 11m;
        QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, 10m).Should().Be(12.5m);

        batch.ProductUnitWeight = null;
        QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, 10m).Should().Be(11m);

        batch.TheoreticalUnitWeight = null;
        QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, 10m).Should().Be(10m);
    }

    // ===== 2026-12-14 第 5 类锚点：过程检流转支数 =====

    [Fact]
    public void Resolve_前序模式过程检流转支数_作为下游工段锚点_重量按单支重折算()
    {
        // 模式 1 表检（序号 2）之后，模式 2 的下游工段 → 取流转支数 78；重量 = 990 ÷ 80 × 78 ≈ 965.3
        var g1 = Group(1, 1, withCut: false, inspectionSeq: 2);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g2.Id, SectionKeys.Degrease,
            inspections: new[] { Inspection(g1.Id, SectionKeys.Inspection, 2, 80, 78, 990m) });

        r.Quantity.Should().Be(78);
        r.Weight.Should().Be(965.3m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
        r.IsSameModeInspectionAnchor.Should().BeFalse();
    }

    [Fact]
    public void Resolve_成检记录不参与锚点()
    {
        var g1 = Group(1, 1, withCut: false, inspectionSeq: 2);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g2.Id, SectionKeys.Degrease,
            inspections: new[]
            {
                Inspection(g1.Id, SectionKeys.Inspection, 2, 80, 78, 990m,
                    ProcessKeys.AdditionalFinalInspection)
            });

        r.HasAnchor.Should().BeFalse();
    }

    [Fact]
    public void Resolve_流转记录缺重量_回退前序锚点单支重()
    {
        // 模式 1 称重 39 支 / 990kg（单支重 25.3846…），流转 28 支无重量 → 28 × 25.3846 ≈ 710.8
        var g1 = Group(1, 1, withCut: false, inspectionSeq: 2);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            new[] { Weighing(g1.Id, 39, 990m) },
            g2.Id, SectionKeys.Degrease,
            inspections: new[] { Inspection(g1.Id, SectionKeys.Inspection, 2, 30, 28, null) });

        r.Quantity.Should().Be(28);
        r.Weight.Should().Be(710.8m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
    }

    [Fact]
    public void Resolve_流转支数大于检验支数_按异常忽略()
    {
        var g1 = Group(1, 1, withCut: false, inspectionSeq: 2);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g2.Id, SectionKeys.Degrease,
            inspections: new[] { Inspection(g1.Id, SectionKeys.Inspection, 2, 10, 20, 200m) });

        r.HasAnchor.Should().BeFalse();
    }

    [Fact]
    public void Resolve_同模式前序过程检记录_作为下游工段锚点并标记()
    {
        // 2026-12-14 修订：同模式前序过程检记录参与锚点；目标工段 Degrease(3) 晚于表检(2)
        var g = Group(1, 1, withCut: false, inspectionSeq: 2);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g.Id, SectionKeys.Degrease,
            inspections: new[] { Inspection(g.Id, SectionKeys.Inspection, 2, 80, 78, 990m) });

        r.Quantity.Should().Be(78);
        r.Weight.Should().Be(965.3m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
        r.IsSameModeInspectionAnchor.Should().BeTrue();
    }

    [Fact]
    public void Resolve_同模式过程检记录_目标为模式末尾_作为锚点并标记()
    {
        // 检验记录取模式末尾（targetSectionName = null）时，本模式过程检记录参与锚点
        var g = Group(1, 1, withCut: false, inspectionSeq: 2);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g.Id, null,
            quantityChangeOnly: true,
            inspections: new[] { Inspection(g.Id, SectionKeys.Inspection, 2, 80, 78, 990m) });

        r.Quantity.Should().Be(78);
        r.Weight.Should().Be(965.3m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
        r.IsSameModeInspectionAnchor.Should().BeTrue();
    }

    [Fact]
    public void Resolve_同模式断切与过程检_取位置更晚的流转锚点()
    {
        // 本模式断切累计 95 支 / 950kg（工段 2），过程检记录 80 检 / 78 流转 / 760kg（工段 3）→ 目标模式末尾取位置更晚的流转
        var g = Group(1, 1, withCut: true, withDegrease: false, inspectionSeq: 3);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            new[] { CutRecord(g.Id, SectionKeys.OilPipeCut, 2, 95, 950m) },
            Array.Empty<BatchWeighing>(),
            g.Id, null,
            quantityChangeOnly: true,
            inspections: new[] { Inspection(g.Id, SectionKeys.Inspection, 3, 80, 78, 760m) });

        // 单支重 = 760 ÷ 80 = 9.5；重量 = 9.5 × 78 = 741
        r.Quantity.Should().Be(78);
        r.Weight.Should().Be(741m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
        r.IsSameModeInspectionAnchor.Should().BeTrue();
    }

    [Fact]
    public void Resolve_目标工段为该检验项自身_跳过同工段记录()
    {
        // 目标就是表检工段本身 → 跳过同模式同工段记录（不把本工段已登记记录当作本行默认值）
        var g = Group(1, 1, withCut: false, withDegrease: false, inspectionSeq: 2);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g.Id, SectionKeys.Inspection,
            inspections: new[] { Inspection(g.Id, SectionKeys.Inspection, 2, 80, 78, 990m) });

        r.HasAnchor.Should().BeFalse();
    }

    [Fact]
    public void Resolve_同模式PMI_取上一表检流转支数与单支重折算重量()
    {
        // 2612-0006 场景：同模式 内窥(6) 50/50/1269、表检(7) 检验 50 / 流转 48 / 重量 1269（单支重 25.38）
        // → PMI(8) 锚点 48 支 / 1218.2kg
        var g = Group(1, 1, withCut: false, withDegrease: false, inspectionSeq: 7, endoscopySeq: 6);
        g.PMIInspection = 8;
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g.Id, SectionKeys.PMIInspection,
            inspections: new[]
            {
                Inspection(g.Id, SectionKeys.Endoscopy, 6, 50, 50, 1269m),
                Inspection(g.Id, SectionKeys.Inspection, 7, 50, 48, 1269m)
            });

        r.Quantity.Should().Be(48);
        r.Weight.Should().Be(1218.2m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
        r.IsSameModeInspectionAnchor.Should().BeTrue();
    }

    [Fact]
    public void Resolve_前序模式多个检验项_取位置更晚的流转锚点()
    {
        // 模式 1 表检（2）与内窥（3），目标为模式 2 的下游 → 取内窥 79
        var g1 = Group(1, 1, withCut: false, withDegrease: false, inspectionSeq: 2, endoscopySeq: 3);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            Array.Empty<BatchWeighing>(),
            g2.Id, SectionKeys.Degrease,
            inspections: new[]
            {
                Inspection(g1.Id, SectionKeys.Inspection, 2, 80, 80, 800m),
                Inspection(g1.Id, SectionKeys.Endoscopy, 3, 79, 79, 790m)
            });

        r.Quantity.Should().Be(79);
        r.Weight.Should().Be(790m);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
    }

    [Fact]
    public void Resolve_quantityChangeOnly_仍采纳前序模式流转锚点()
    {
        var g1 = Group(1, 1, withCut: false, inspectionSeq: 2);
        var g2 = Group(2, 2, withCut: false);
        var r = QuantityAnchorResolver.Resolve(
            Batch(inputWeight: 1000m, inputQty: 50),
            new[] { g1, g2 },
            Array.Empty<ProductionRecord>(),
            new[] { Weighing(g1.Id, 39, 990m) },
            g2.Id, SectionKeys.Degrease,
            quantityChangeOnly: true,
            inspections: new[] { Inspection(g1.Id, SectionKeys.Inspection, 2, 80, 78, 990m) });

        // 投料/称重被忽略，仅断切/定尺/流转参与
        r.Quantity.Should().Be(78);
        r.Source.Should().Be(QuantityAnchorResolver.SourceTransfer);
    }
}
