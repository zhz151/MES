using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Core.Constants;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 工段显示辅助回归：配置表改名后，工段 Key、规范中文派生值、生产量汇总行标签都必须跟随配置中文名。
/// 汇总行由 <see cref="ProductionSummaryHelper.SummaryAllSectionTabs"/> 以规范中文产出，
/// 页面经 <c>GetSummarySectionText</c> 显示 —— 未改名时显示必须逐字不变。
/// </summary>
public class SectionDisplayHelperTests
{
    /// <summary>临时注入 OverrideMap 并在结束后还原（静态状态，避免污染其它测试）。</summary>
    private static void WithOverrideMap(Dictionary<string, string>? map, Action action)
    {
        var previous = SectionDisplayHelper.OverrideMap;
        try
        {
            SectionDisplayHelper.OverrideMap = map;
            action();
        }
        finally
        {
            SectionDisplayHelper.OverrideMap = previous;
        }
    }

    [Fact]
    public void 汇总行_未改名时显示逐字不变()
    {
        WithOverrideMap(null, () =>
        {
            foreach (var tab in ProductionSummaryHelper.SummaryAllSectionTabs)
                SectionDisplayHelper.GetSummarySectionText(tab).Should().Be(tab);
        });
    }

    [Fact]
    public void 纯工段_配置改名后_Key与规范中文都跟随()
    {
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.Pickle] = "酸洗A",
            [SectionKeys.ColdRolling] = "冷轧A",
        }, () =>
        {
            SectionDisplayHelper.GetSectionNameText(SectionKeys.Pickle).Should().Be("酸洗A");
            SectionDisplayHelper.GetSectionNameText(SectionDefs.Pickle).Should().Be("酸洗A");
            SectionDisplayHelper.GetSummarySectionText(SectionDefs.Pickle).Should().Be("酸洗A");
        });
    }

    [Fact]
    public void 冷轧分化行_只替换工段前缀_生产模式后缀不动()
    {
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.ColdRolling] = "冷轧A",
        }, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("冷轧-90冷轧").Should().Be("冷轧A-90冷轧");
            SectionDisplayHelper.GetSummarySectionText("冷轧-冷拔").Should().Be("冷轧A-冷拔");
        });
    }

    [Fact]
    public void 合并行_只替换改过名的组成工段_未改名保留原标签文字()
    {
        // 未改名：「内修磨」是历史别名，不得被改写成规范名「内修」
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.InnerPolish] = SectionDefs.InnerPolish,
            [SectionKeys.InnerGrinding] = SectionDefs.InnerGrinding,
        }, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("内抛+内修磨").Should().Be("内抛+内修磨");
        });

        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.InnerPolish] = "内抛A",
            [SectionKeys.InnerGrinding] = SectionDefs.InnerGrinding,
        }, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("内抛+内修磨").Should().Be("内抛A+内修磨");
        });
    }

    [Fact]
    public void 多工段区间行_两端分别跟随配置改名()
    {
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.Pickle] = "酸洗A",
            [SectionKeys.ColdRolling] = "冷轧A",
        }, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("冷轧 → 酸洗").Should().Be("冷轧A → 酸洗A");
        });

        WithOverrideMap(null, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("冷轧 → 酸洗").Should().Be("冷轧 → 酸洗");
        });
    }

    [Fact]
    public void 检验专行与合计行_原样返回()
    {
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.Inspection] = "表检A",
        }, () =>
        {
            SectionDisplayHelper.GetSummarySectionText("检验-荒管").Should().Be("检验-荒管");
            SectionDisplayHelper.GetSummarySectionText("检验-在制").Should().Be("检验-在制");
            SectionDisplayHelper.GetSummarySectionText("合计").Should().Be("合计");
        });
    }

    [Fact]
    public void 别名值不被反向改写成规范名()
    {
        WithOverrideMap(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SectionKeys.InnerGrinding] = SectionDefs.InnerGrinding,
        }, () =>
        {
            SectionDisplayHelper.GetSectionNameText("内修磨").Should().Be("内修磨");
        });
    }
}
