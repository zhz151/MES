using FluentAssertions;
using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Helpers;

namespace MES.Tests;

/// <summary>
/// 支数锚点解析器单测（2026-12-13）：4 个支数点位（投料/称重/断切/定尺）取「最近且不晚于目标」的锚点。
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
        int id, int seq, bool withCut = true, bool withDegrease = true, int? cuttingTreatment = null)
        => new()
        {
            Id = id,
            SequenceNumber = seq,
            ColdRolling = 1,
            OilPipeCut = withCut ? 2 : null,
            Degrease = withDegrease ? 3 : null,
            CutToLength = 4,
            Pickle = 5,
            CuttingTreatment = cuttingTreatment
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
}
