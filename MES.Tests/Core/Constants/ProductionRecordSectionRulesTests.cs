using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 生产记录唯一性分档护栏（2026-12-14）：
/// 凡「1生产 / 2生产备用」类工段，必须落且仅落 简单唯一 / 变形三工段 / 定尺 三档之一，
/// 防止生产记录创建/更新各自维护白名单导致口径漂移。
/// </summary>
public class ProductionRecordSectionRulesTests
{
    private static List<string> ProductionKeys()
        => SectionKeys.All
            .Where(k => SectionCategoryHelper.IsProductionSection(k, null))
            .ToList();

    [Fact]
    public void 生产类工段共27个()
    {
        // 39 键空间 - 8 检验项 - 2 检验备用 - 2 包装入库 = 27
        ProductionKeys().Should().HaveCount(27);
    }

    [Fact]
    public void 各档数量_简单23_变形3_定尺1()
    {
        var keys = ProductionKeys();

        keys.Count(k => ProductionRecordSectionRules.GetUniqueness(k) == ProductionSectionUniqueness.Simple)
            .Should().Be(23);
        keys.Count(k => ProductionRecordSectionRules.GetUniqueness(k) == ProductionSectionUniqueness.Deformation)
            .Should().Be(3);
        keys.Count(k => ProductionRecordSectionRules.GetUniqueness(k) == ProductionSectionUniqueness.CutToLength)
            .Should().Be(1);
    }

    [Fact]
    public void 每个生产工段恰落一档_三档集合互不重叠且并集完整()
    {
        var keys = ProductionKeys();
        var simple = ProductionRecordSectionRules.SimpleUniqueSections;
        var deformation = ProductionRecordSectionRules.DeformationSections;
        var cutToLength = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SectionKeys.CutToLength };

        // 三个集合两两不相交
        simple.Intersect(deformation).Should().BeEmpty();
        simple.Intersect(cutToLength).Should().BeEmpty();
        deformation.Intersect(cutToLength).Should().BeEmpty();

        // 并集恰等于 27 个生产工段（不遗漏、不多出）
        var union = new HashSet<string>(simple, StringComparer.OrdinalIgnoreCase);
        union.UnionWith(deformation);
        union.UnionWith(cutToLength);
        union.Should().BeEquivalentTo(keys);

        // 每个 Key 的 GetUniqueness 与其所属集合一致
        foreach (var key in keys)
        {
            var tier = ProductionRecordSectionRules.GetUniqueness(key);
            var inSet = tier switch
            {
                ProductionSectionUniqueness.Deformation => deformation.Contains(key),
                ProductionSectionUniqueness.CutToLength => cutToLength.Contains(key),
                ProductionSectionUniqueness.Simple => simple.Contains(key),
                _ => false
            };
            inSet.Should().BeTrue($"{key} 的档位与集合归属不一致");
        }
    }

    [Fact]
    public void 简单唯一档不含变形三工段与定尺()
    {
        ProductionRecordSectionRules.SimpleUniqueSections.Should().NotContain(SectionKeys.ColdRolling);
        ProductionRecordSectionRules.SimpleUniqueSections.Should().NotContain(SectionKeys.ColdDraw);
        ProductionRecordSectionRules.SimpleUniqueSections.Should().NotContain(SectionKeys.OtherDeformation);
        ProductionRecordSectionRules.SimpleUniqueSections.Should().NotContain(SectionKeys.CutToLength);
    }

    [Theory]
    [InlineData(SectionKeys.ColdRolling, ProductionSectionUniqueness.Deformation)]
    [InlineData(SectionKeys.ColdDraw, ProductionSectionUniqueness.Deformation)]
    [InlineData(SectionKeys.OtherDeformation, ProductionSectionUniqueness.Deformation)]
    [InlineData(SectionKeys.CutToLength, ProductionSectionUniqueness.CutToLength)]
    [InlineData(SectionKeys.Pickle, ProductionSectionUniqueness.Simple)]
    public void GetUniqueness_按Key分档(string key, ProductionSectionUniqueness expected)
    {
        ProductionRecordSectionRules.GetUniqueness(key).Should().Be(expected);
    }

    [Fact]
    public void GetUniqueness_支持中文名归一()
    {
        ProductionRecordSectionRules.GetUniqueness(SectionDefs.ColdRolling)
            .Should().Be(ProductionSectionUniqueness.Deformation);
        ProductionRecordSectionRules.GetUniqueness(SectionDefs.CutToLength)
            .Should().Be(ProductionSectionUniqueness.CutToLength);
    }
}
