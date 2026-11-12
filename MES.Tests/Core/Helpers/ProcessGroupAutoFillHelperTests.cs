using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 生产模式行自动填充纯函数测试：
/// 1) 制造规格「外径*壁厚」解析（含小数 / 兼容 × x X / 格式不符）；
/// 2) 内模规 = 外径 − 2 × 壁厚（1 位小数去尾零）；
/// 3) 热处理保温 = 壁厚 × 2.5 四舍五入取整；
/// 4) 热处理温度 = 建议固溶温度 + ±10℃ 标注。
/// </summary>
public class ProcessGroupAutoFillHelperTests
{
    // ========== 制造规格解析 ==========

    [Theory]
    [InlineData("48*4", 48, 4)]
    [InlineData("48.5*3.5", 48.5, 3.5)]
    [InlineData("48.5×3.5", 48.5, 3.5)]
    [InlineData("48.5x3.5", 48.5, 3.5)]
    [InlineData("  48 * 4  ", 48, 4)]
    public void TryParseSpecification_合法规格_解析出外径壁厚(string spec, decimal expectedOd, decimal expectedWt)
    {
        ProcessGroupAutoFillHelper.TryParseSpecification(spec, out var od, out var wt).Should().BeTrue();
        od.Should().Be(expectedOd);
        wt.Should().Be(expectedWt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("48")]           // 只有外径
    [InlineData("48*")]          // 壁厚缺失
    [InlineData("*4")]           // 外径缺失
    [InlineData("48*4*2")]       // 三段
    [InlineData("48-4")]         // 分隔符不符
    [InlineData("abc*4")]        // 非数字
    public void TryParseSpecification_格式不符_返回false(string? spec)
    {
        ProcessGroupAutoFillHelper.TryParseSpecification(spec, out var od, out var wt).Should().BeFalse();
        od.Should().Be(0m);
        wt.Should().Be(0m);
    }

    // ========== 内模规 ==========

    [Theory]
    [InlineData("48*4", "40")]        // 48 − 8 = 40
    [InlineData("48.5*3.5", "41.5")]  // 48.5 − 7 = 41.5
    [InlineData("50*3", "44")]
    [InlineData("25.3*2.2", "20.9")]  // 25.3 − 4.4 = 20.9
    public void BuildInnerDieSpec_合法规格_外径减两倍壁厚(string spec, string expected)
    {
        ProcessGroupAutoFillHelper.BuildInnerDieSpec(spec).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("48-4")]
    public void BuildInnerDieSpec_规格不可解析_返回null(string? spec)
    {
        ProcessGroupAutoFillHelper.BuildInnerDieSpec(spec).Should().BeNull();
    }

    // ========== 热处理保温 ==========

    [Theory]
    [InlineData("48*4", "10")]        // 4 × 2.5 = 10
    [InlineData("48*3", "8")]         // 3 × 2.5 = 7.5 → 8（AwayFromZero 进位）
    [InlineData("48*2.5", "6")]       // 2.5 × 2.5 = 6.25 → 6
    [InlineData("48*2.2", "6")]       // 2.2 × 2.5 = 5.5 → 6
    [InlineData("48*0.5", "1")]       // 0.5 × 2.5 = 1.25 → 1
    public void BuildHeatTreatmentSoak_按壁厚乘二点五取整(string spec, string expected)
    {
        ProcessGroupAutoFillHelper.BuildHeatTreatmentSoak(spec).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("48-4")]
    public void BuildHeatTreatmentSoak_规格不可解析_返回null(string? spec)
    {
        ProcessGroupAutoFillHelper.BuildHeatTreatmentSoak(spec).Should().BeNull();
    }

    // ========== 热处理温度 ==========

    [Theory]
    [InlineData(925, "925±10℃")]
    [InlineData(1060, "1060±10℃")]
    [InlineData(1075.5, "1075.5±10℃")]
    [InlineData(1075.55, "1075.6±10℃")]  // 保留 1 位小数（AwayFromZero）
    public void BuildHeatTreatmentTemp_有建议固溶温度_带正负十度标注(decimal temp, string expected)
    {
        ProcessGroupAutoFillHelper.BuildHeatTreatmentTemp(temp).Should().Be(expected);
    }

    [Fact]
    public void BuildHeatTreatmentTemp_无建议固溶温度_返回null()
    {
        ProcessGroupAutoFillHelper.BuildHeatTreatmentTemp(null).Should().BeNull();
    }
}
