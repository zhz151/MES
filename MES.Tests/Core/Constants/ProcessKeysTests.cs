using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 生产模式英文 Key 常量映射测试：Key↔中文双向转换、幂等性、冷轧类判定。
/// </summary>
public class ProcessKeysTests
{
    // ========== All 与 ProcessNames 一致性 ==========

    [Fact]
    public void All_包含9个生产模式Key_与ProcessNames一一对应()
    {
        ProcessKeys.All.Should().HaveCount(9);
        ProcessKeys.All.Should().HaveCount(ProcessNames.All.Length);
        for (int i = 0; i < ProcessKeys.All.Length; i++)
        {
            // 对应位置的中文与 ProcessNames.All 一致（双表顺序契约）
            ProcessKeys.ToChinese(ProcessKeys.All[i]).Should().Be(ProcessNames.All[i]);
        }
    }

    [Fact]
    public void KeyToChinese_覆盖全部9键_值均为规范中文()
    {
        ProcessKeys.KeyToChinese.Should().HaveCount(9);
        foreach (var kvp in ProcessKeys.KeyToChinese)
        {
            ProcessKeys.IsKey(kvp.Key).Should().BeTrue($"'{kvp.Key}' 应为合法 Key");
            ProcessNames.PropertyToName[kvp.Key].Should().Be(kvp.Value);
        }
    }

    // ========== IsKey ==========

    [Theory]
    [InlineData("ColdRoll60", true)]
    [InlineData("ColdDraw", true)]
    [InlineData("AdditionalFinalInspection", true)]
    [InlineData("coldroll60", false)]        // 大小写敏感
    [InlineData("ColdRoll60 ", false)]       // 前后空格不算
    [InlineData("60冷轧", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKey_判定是否合法Key(string? value, bool expected)
    {
        ProcessKeys.IsKey(value).Should().Be(expected);
    }

    // ========== ToKey（归一为稳定 Key） ==========

    [Fact]
    public void ToKey_Key幂等()
    {
        ProcessKeys.ToKey(ProcessKeys.ColdRoll60).Should().Be("ColdRoll60");
        ProcessKeys.ToKey(ProcessKeys.ColdDraw).Should().Be("ColdDraw");
    }

    [Fact]
    public void ToKey_规范中文反查()
    {
        ProcessKeys.ToKey(ProcessNames.ColdRoll60).Should().Be(ProcessKeys.ColdRoll60);
        ProcessKeys.ToKey(ProcessNames.ColdRoll50).Should().Be(ProcessKeys.ColdRoll50);
        ProcessKeys.ToKey(ProcessNames.ColdDraw).Should().Be(ProcessKeys.ColdDraw);
        ProcessKeys.ToKey(ProcessNames.AdditionalFinalInspection).Should().Be(ProcessKeys.AdditionalFinalInspection);
    }

    [Fact]
    public void ToKey_未知值返回null()
    {
        ProcessKeys.ToKey("不存在的生产模式").Should().BeNull();
        ProcessKeys.ToKey("ColdRollX").Should().BeNull();
    }

    [Fact]
    public void ToKey_null或空返回null()
    {
        ProcessKeys.ToKey(null).Should().BeNull();
        ProcessKeys.ToKey("").Should().BeNull();
    }

    [Fact]
    public void ToKey_全部9个规范中文均可反查()
    {
        foreach (var key in ProcessKeys.All)
        {
            ProcessKeys.ToKey(ProcessKeys.ToChinese(key)!).Should().Be(key);
        }
    }

    // ========== ToChinese（归一为显示中文） ==========

    [Fact]
    public void ToChinese_Key转中文()
    {
        ProcessKeys.ToChinese(ProcessKeys.ColdRoll60).Should().Be(ProcessNames.ColdRoll60);
        ProcessKeys.ToChinese("ColdRoll60").Should().Be("60冷轧");
        ProcessKeys.ToChinese(ProcessKeys.ColdDraw).Should().Be("冷拔");
    }

    [Fact]
    public void ToChinese_中文原样返回()
    {
        ProcessKeys.ToChinese("60冷轧").Should().Be("60冷轧");
        ProcessKeys.ToChinese("冷拔").Should().Be("冷拔");
    }

    [Fact]
    public void ToChinese_未知值原样返回()
    {
        ProcessKeys.ToChinese("不存在的生产模式").Should().Be("不存在的生产模式");
    }

    [Fact]
    public void ToChinese_null或空返回null()
    {
        ProcessKeys.ToChinese(null).Should().BeNull();
        ProcessKeys.ToChinese("").Should().BeNull();
    }

    // ========== 冷轧类判定 ==========

    [Fact]
    public void IsColdRoll_五档冷轧判定()
    {
        ProcessKeys.IsColdRoll(ProcessKeys.ColdRoll60).Should().BeTrue();
        ProcessKeys.IsColdRoll(ProcessKeys.ColdRoll50).Should().BeTrue();
        ProcessKeys.IsColdRoll(ProcessKeys.ColdRoll30).Should().BeTrue();
        ProcessKeys.IsColdRoll(ProcessKeys.ColdRoll20).Should().BeTrue();
        ProcessKeys.IsColdRoll(ProcessKeys.ThreeRollColdRoll).Should().BeTrue();
        // 冷拔/荒管/在制/附加成检非冷轧
        ProcessKeys.IsColdRoll(ProcessKeys.ColdDraw).Should().BeFalse();
        ProcessKeys.IsColdRoll(ProcessKeys.RoughTubeProcessing).Should().BeFalse();
        ProcessKeys.IsColdRoll(ProcessKeys.InProcessRepair).Should().BeFalse();
        ProcessKeys.IsColdRoll(ProcessKeys.AdditionalFinalInspection).Should().BeFalse();
        ProcessKeys.IsColdRoll(null).Should().BeFalse();
        ProcessKeys.IsColdRoll("").Should().BeFalse();
        // 中文名不判冷轧（匹配基于 Key）
        ProcessKeys.IsColdRoll("60冷轧").Should().BeFalse();
    }

    [Fact]
    public void IsColdRollOrColdDraw_冷轧加冷拔()
    {
        ProcessKeys.IsColdRollOrColdDraw(ProcessKeys.ColdRoll60).Should().BeTrue();
        ProcessKeys.IsColdRollOrColdDraw(ProcessKeys.ColdDraw).Should().BeTrue();
        ProcessKeys.IsColdRollOrColdDraw(ProcessKeys.RoughTubeProcessing).Should().BeFalse();
        ProcessKeys.IsColdRollOrColdDraw(null).Should().BeFalse();
    }

    // ========== 静态显示名注册表（配置表 ProcessDefinition.ProcessName 与 Key 的映射） ==========

    /// <summary>与真库 ProcessDefinitions 一致的配置显示名映射</summary>
    private static readonly KeyValuePair<string, string>[] ConfigDisplayNames =
    [
        new(ProcessKeys.RoughTubeProcessing, "荒抛检"),
        new(ProcessKeys.InProcessRepair, "在制检"),
        new(ProcessKeys.ColdRoll60, "LG60"),
        new(ProcessKeys.ColdRoll50, "LG50"),
        new(ProcessKeys.ColdRoll30, "LG30"),
        new(ProcessKeys.ColdRoll20, "LG15"),
        new(ProcessKeys.ThreeRollColdRoll, "LD30"),
        new(ProcessKeys.ColdDraw, "拉机"),
        new(ProcessKeys.AdditionalFinalInspection, "成检"),
    ];

    [Fact]
    public void RegisterDisplayNames_配置显示名可归一为稳定Key()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        ProcessKeys.ToKey("LG60").Should().Be(ProcessKeys.ColdRoll60);
        ProcessKeys.ToKey("LG15").Should().Be(ProcessKeys.ColdRoll20);
        ProcessKeys.ToKey("拉机").Should().Be(ProcessKeys.ColdDraw);
        ProcessKeys.ToKey("荒抛检").Should().Be(ProcessKeys.RoughTubeProcessing);
        ProcessKeys.ToKey("在制检").Should().Be(ProcessKeys.InProcessRepair);
        ProcessKeys.ToKey("成检").Should().Be(ProcessKeys.AdditionalFinalInspection);
        ProcessKeys.ToKey("ld30").Should().Be(ProcessKeys.ThreeRollColdRoll);   // 注册表忽略大小写
        // 规范中文反查不受影响
        ProcessKeys.ToKey("60冷轧").Should().Be(ProcessKeys.ColdRoll60);
    }

    [Fact]
    public void GetDisplayName_优先已登记显示名_未登记回落规范中文()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        ProcessKeys.GetDisplayName(ProcessKeys.ColdRoll60).Should().Be("LG60");
        ProcessKeys.GetDisplayName(ProcessKeys.RoughTubeProcessing).Should().Be("荒抛检");
        ProcessKeys.GetDisplayName(ProcessKeys.AdditionalFinalInspection).Should().Be("成检");
        // 未注册的 Key 回落 KeyToChinese
        ProcessKeys.GetDisplayName(ProcessKeys.ColdRoll110).Should().Be(ProcessKeys.ColdRoll110);
        ProcessKeys.GetDisplayName(null).Should().BeNull();
    }

    [Fact]
    public void IsMode_支持Key规范中文与配置显示名()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        ProcessKeys.IsMode("成检", ProcessKeys.AdditionalFinalInspection).Should().BeTrue();
        ProcessKeys.IsMode(ProcessKeys.AdditionalFinalInspection, ProcessKeys.AdditionalFinalInspection).Should().BeTrue();
        ProcessKeys.IsMode("成检", ProcessKeys.ColdRoll60).Should().BeFalse();
        ProcessKeys.IsMode("荒抛检", ProcessKeys.RoughTubeProcessing).Should().BeTrue();
        ProcessKeys.IsMode("LG60", ProcessKeys.ColdRoll60).Should().BeTrue();
        ProcessKeys.IsMode("拉机", ProcessKeys.ColdDraw).Should().BeTrue();
        ProcessKeys.IsMode(null, ProcessKeys.ColdDraw).Should().BeFalse();
        ProcessKeys.IsMode("不存在的生产模式", ProcessKeys.ColdDraw).Should().BeFalse();
    }

    [Fact]
    public void IsSameMode_双口径指向同一生产模式()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        ProcessKeys.IsSameMode("LG60", "60冷轧").Should().BeTrue();
        ProcessKeys.IsSameMode("荒抛检", ProcessKeys.RoughTubeProcessing).Should().BeTrue();
        ProcessKeys.IsSameMode("成检", "成检").Should().BeTrue();
        ProcessKeys.IsSameMode("拉机", "LG60").Should().BeFalse();
        ProcessKeys.IsSameMode(null, null).Should().BeTrue();
        ProcessKeys.IsSameMode(null, "LG60").Should().BeFalse();
    }

    [Fact]
    public void IsColdRollMode_与IsColdRollOrColdDrawMode_支持配置显示名()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        ProcessKeys.IsColdRollMode("LG60").Should().BeTrue();
        ProcessKeys.IsColdRollMode("LG15").Should().BeTrue();
        ProcessKeys.IsColdRollMode(ProcessKeys.ColdRoll50).Should().BeTrue();
        ProcessKeys.IsColdRollMode("拉机").Should().BeFalse();        // 冷拔不属于冷轧
        ProcessKeys.IsColdRollMode("荒抛检").Should().BeFalse();
        ProcessKeys.IsColdRollMode(null).Should().BeFalse();

        ProcessKeys.IsColdRollOrColdDrawMode("拉机").Should().BeTrue();
        ProcessKeys.IsColdRollOrColdDrawMode("LG60").Should().BeTrue();
        ProcessKeys.IsColdRollOrColdDrawMode("荒抛检").Should().BeFalse();
        // 既有 IsColdRoll("60冷轧")==false 契约保持
        ProcessKeys.IsColdRoll("60冷轧").Should().BeFalse();
    }

    [Fact]
    public void RegisterDisplayNames_显示名与英文Key同名时不覆盖Key识别()
    {
        ProcessKeys.RegisterDisplayNames(new[]
        {
            new KeyValuePair<string, string>(ProcessKeys.ColdDraw, ProcessKeys.ColdDraw),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll60, "LG60"),
        });
        try
        {
            ProcessKeys.ToKey(ProcessKeys.ColdDraw).Should().Be(ProcessKeys.ColdDraw);
            ProcessKeys.ToKey("LG60").Should().Be(ProcessKeys.ColdRoll60);
            ProcessKeys.GetDisplayName(ProcessKeys.ColdDraw).Should().Be(ProcessKeys.ColdDraw);
        }
        finally
        {
            // 还原真库口径，避免影响其它并发测试类
            ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);
        }
    }

    [Fact]
    public void RegisterDisplayNames_历史显示名保留为别名_当前显示名最新为准()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);
        ProcessKeys.RegisterDisplayNames(new[]
        {
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll60, "新显示名"),
        });
        try
        {
            // 当前显示名为最新登记值
            ProcessKeys.GetDisplayName(ProcessKeys.ColdRoll60).Should().Be("新显示名");
            ProcessKeys.ToKey("新显示名").Should().Be(ProcessKeys.ColdRoll60);
            // 历史显示名（LG60）仍可作为别名归一（只增不删，防同一生产模式裂成两个值）
            ProcessKeys.ToKey("LG60").Should().Be(ProcessKeys.ColdRoll60);
            ProcessKeys.IsMode("LG60", ProcessKeys.ColdRoll60).Should().BeTrue();
        }
        finally
        {
            ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);
        }
    }

    [Fact]
    public void GetEquivalentNames_返回等价写法集合_兼容Key与显示名混存()
    {
        ProcessKeys.RegisterDisplayNames(ConfigDisplayNames);

        var fromDisplay = ProcessKeys.GetEquivalentNames("LG60");
        var fromKey = ProcessKeys.GetEquivalentNames(ProcessKeys.ColdRoll60);
        var fromChinese = ProcessKeys.GetEquivalentNames("60冷轧");

        fromDisplay.Should().Contain(ProcessKeys.ColdRoll60);
        fromDisplay.Should().Contain("LG60");
        fromDisplay.Should().Contain(ProcessNames.ColdRoll60);
        fromDisplay.Should().BeEquivalentTo(fromKey);
        fromDisplay.Should().BeEquivalentTo(fromChinese);
    }

    [Fact]
    public void GetEquivalentNames_未知值只返回原值_空值返回空集合()
    {
        ProcessKeys.GetEquivalentNames("不存在的生产模式").Should().Equal("不存在的生产模式");
        ProcessKeys.GetEquivalentNames(null).Should().BeEmpty();
        ProcessKeys.GetEquivalentNames("").Should().BeEmpty();
    }
}
