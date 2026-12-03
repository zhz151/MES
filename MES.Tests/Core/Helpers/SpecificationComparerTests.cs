using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 规格文本等价比较（数值序列）测试。
/// 口径：忽略 Φ/×/*/X/空白等符号与实际分隔符，抽取全部数值段逐个按 decimal 比较；
/// 段数不同 → 不等；任一侧空或无数字 → null（无法判定）。
/// </summary>
public class SpecificationComparerTests
{
    [Theory]
    [InlineData("Φ108×6", "108*6")]
    [InlineData("Φ108×6", "108X6")]
    [InlineData("Φ108×6", "108 x 6")]
    [InlineData("Φ108×6", "108．0*6．0")]   // 全角小数点归一
    [InlineData("Φ１０８×６", "Φ108×6")]     // 全角数字归一
    [InlineData("108.50×6", "108.5×6")]
    public void AreEquivalent_符号与全半角差异_视为等价(string left, string right)
    {
        SpecificationComparer.AreEquivalent(left, right).Should().BeTrue();
    }

    [Theory]
    [InlineData("Φ108×6", "Φ108×5")]
    [InlineData("Φ108×6", "Φ89×6")]
    [InlineData("108", "108×6")]   // 段数不同
    public void AreEquivalent_数值不同或段数不同_视为不等价(string left, string right)
    {
        SpecificationComparer.AreEquivalent(left, right).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, "Φ108×6")]
    [InlineData("Φ108×6", null)]
    [InlineData("", "Φ108×6")]
    [InlineData("   ", "Φ108×6")]
    [InlineData("Φ×mm", "Φ108×6")]  // 无任何数值段
    [InlineData("Φ×mm", "无数字")]
    public void AreEquivalent_任一侧无有效数值_返回null(string? left, string? right)
    {
        SpecificationComparer.AreEquivalent(left, right).Should().BeNull();
    }

    [Fact]
    public void ExtractNumbers_按出现顺序抽取数值段()
    {
        var numbers = SpecificationComparer.ExtractNumbers("Φ108×6，长6000mm");

        numbers.Should().Equal(108m, 6m, 6000m);
    }

    [Fact]
    public void ExtractNumbers_空文本返回null()
    {
        SpecificationComparer.ExtractNumbers("Φ×mm").Should().BeNull();
    }
}
