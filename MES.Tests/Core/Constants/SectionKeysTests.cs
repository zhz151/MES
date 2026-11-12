using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 工段英文 Key 常量映射测试：Key↔中文双向转换、别名归一、幂等性。
/// </summary>
public class SectionKeysTests
{
    // ========== All 与 SectionDefs 一致性 ==========

    [Fact]
    public void All_包含39个工段Key_与SectionDefs一一对应()
    {
        SectionKeys.All.Should().HaveCount(39);
        SectionKeys.All.Should().HaveCount(SectionDefs.All.Length);
        for (int i = 0; i < SectionKeys.All.Length; i++)
        {
            // 对应位置的中文与 SectionDefs.All 一致（双表顺序契约）
            SectionKeys.ToChinese(SectionKeys.All[i]).Should().Be(SectionDefs.All[i]);
        }
    }

    [Fact]
    public void KeyToChinese_覆盖全部39键_值均为规范中文()
    {
        SectionKeys.KeyToChinese.Should().HaveCount(39);
        foreach (var kvp in SectionKeys.KeyToChinese)
        {
            SectionKeys.IsKey(kvp.Key).Should().BeTrue($"'{kvp.Key}' 应为合法 Key");
            SectionDefs.PropertyToName[kvp.Key].Should().Be(kvp.Value);
        }
    }

    // ========== IsKey ==========

    [Theory]
    [InlineData("CutToLength", true)]
    [InlineData("ColdRolling", true)]
    [InlineData("Cut", false)]                  // 2026-10-18 更名前的旧 Key，不再是合法 Key
    [InlineData("ColdRollDraw", false)]         // 2026-10-18 更名前的旧 Key，不再是合法 Key
    [InlineData("Extra2", true)]
    [InlineData("cut", false)]          // 大小写敏感
    [InlineData("CutToLength ", false)]         // 前后空格不算
    [InlineData("断切", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKey_判定是否合法Key(string? value, bool expected)
    {
        SectionKeys.IsKey(value).Should().Be(expected);
    }

    // ========== ToKey（归一为稳定 Key） ==========

    [Fact]
    public void ToKey_Key幂等()
    {
        SectionKeys.ToKey(SectionKeys.CutToLength).Should().Be("CutToLength");
        SectionKeys.ToKey(SectionKeys.ColdRolling).Should().Be("ColdRolling");
    }

    [Fact]
    public void ToKey_规范中文反查()
    {
        SectionKeys.ToKey(SectionDefs.CutToLength).Should().Be(SectionKeys.CutToLength);
        SectionKeys.ToKey(SectionDefs.ColdRolling).Should().Be(SectionKeys.ColdRolling);
        SectionKeys.ToKey(SectionDefs.Pickle).Should().Be(SectionKeys.Pickle);
        SectionKeys.ToKey(SectionDefs.Degrease).Should().Be(SectionKeys.Degrease);
    }

    [Fact]
    public void ToKey_别名归一()
    {
        SectionKeys.ToKey("切管").Should().Be(SectionKeys.OilPipeCut);
        SectionKeys.ToKey("脱脂").Should().Be(SectionKeys.Degrease);
        SectionKeys.ToKey("测厚").Should().Be(SectionKeys.ThicknessMeasure);
        SectionKeys.ToKey("外抛").Should().Be(SectionKeys.OuterPolish);
        SectionKeys.ToKey("内磨").Should().Be(SectionKeys.InnerGrinding);
        SectionKeys.ToKey("探伤").Should().Be(SectionKeys.Inspection);
        SectionKeys.ToKey("焊头").Should().Be(SectionKeys.WeldingHead);
        SectionKeys.ToKey("打焊头").Should().Be(SectionKeys.WeldingHead);
        SectionKeys.ToKey("喷砂丸").Should().Be(SectionKeys.SandBlasting);
    }

    [Fact]
    public void ToKey_未知值返回null()
    {
        SectionKeys.ToKey("不存在的工段").Should().BeNull();
        SectionKeys.ToKey("CutX").Should().BeNull();
    }

    [Fact]
    public void ToKey_null或空返回null()
    {
        SectionKeys.ToKey(null).Should().BeNull();
        SectionKeys.ToKey("").Should().BeNull();
    }

    [Fact]
    public void ToKey_全部39个规范中文均可反查()
    {
        foreach (var key in SectionKeys.All)
        {
            SectionKeys.ToKey(SectionKeys.ToChinese(key)!).Should().Be(key);
        }
    }

    // ========== ToChinese（归一为显示中文） ==========

    [Fact]
    public void ToChinese_Key转中文()
    {
        SectionKeys.ToChinese(SectionKeys.CutToLength).Should().Be(SectionDefs.CutToLength);
        SectionKeys.ToChinese(SectionKeys.CutToLength).Should().Be("定尺");
        SectionKeys.ToChinese(SectionKeys.ColdRolling).Should().Be("冷轧");
    }

    [Fact]
    public void ToChinese_中文原样返回()
    {
        SectionKeys.ToChinese("断切").Should().Be("断切");
        SectionKeys.ToChinese("冷轧拔").Should().Be("冷轧拔");
        // 别名也原样返回（兼容迁移前存量显示）
        SectionKeys.ToChinese("切管").Should().Be("切管");
    }

    [Fact]
    public void ToChinese_未知值原样返回()
    {
        SectionKeys.ToChinese("不存在的工段").Should().Be("不存在的工段");
    }

    [Fact]
    public void ToChinese_null或空返回null()
    {
        SectionKeys.ToChinese(null).Should().BeNull();
        SectionKeys.ToChinese("").Should().BeNull();
    }

    // ========== 「表检」双语义护栏（2026-11-01「中途检」并入「表检」） ==========

    /// <summary>
    /// 2026-11-02：检验项与生产工段并级后，检验记录的 SectionName 与过程记录的工段列一律存工段 Key，
    /// 不再存在「枚举名 vs 工段 Key」的双语义。本护栏确保 8 个检验项全部落在工段键空间内，
    /// 且存量枚举名（VisualInspection / PmiInspection）仍可归一到规范 Key。
    /// </summary>
    [Fact]
    public void 表检_检验项全部落入工段键空间且历史枚举名可归一()
    {
        InspectionItemDefs.Keys.Should().OnlyContain(k => SectionKeys.IsKey(k),
            "检验项与生产工段并级，键必须全部来自 SectionKeys");

        InspectionItemDefs.VisualInspectionFieldKey.Should().Be(SectionKeys.Inspection);
        InspectionItemDefs.ToSectionKey("VisualInspection").Should().Be(SectionKeys.Inspection);
        InspectionItemDefs.ToSectionKey("PmiInspection").Should().Be(SectionKeys.PMIInspection);
        InspectionItemDefs.ToSectionKey(SectionKeys.Inspection).Should().Be(SectionKeys.Inspection);
        SectionKeys.ToChinese(SectionKeys.Inspection).Should().Be("表检");
    }

    [Fact]
    public void InspectionItemDefs_检验项8项_不含已并入的旧中途检键()
    {
        InspectionItemDefs.Ordered.Should().HaveCount(8);
        InspectionItemDefs.Keys.Should().NotContain("InterProcessInspection");
        InspectionItemDefs.Keys[1].Should().Be(SectionKeys.Inspection);

        // 旧名「中途检」「尺寸」「检验」「探伤」一律归一到「表检」工段
        SectionKeys.ToKey("中途检").Should().Be(SectionKeys.Inspection);
        SectionKeys.ToKey("尺寸").Should().Be(SectionKeys.Inspection);
        SectionKeys.ToKey("检验").Should().Be(SectionKeys.Inspection);
        SectionKeys.ToKey("探伤").Should().Be(SectionKeys.Inspection);
    }
}
