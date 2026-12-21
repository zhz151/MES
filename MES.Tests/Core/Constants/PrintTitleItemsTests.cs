using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 打印标题细类注册表护栏：Key 唯一、默认标题非空且同模式内唯一（2026-12-20 标题去空格后
/// 列表打印与单据打印存在跨模式同名默认标题：检验记录/巡检单/不合格报告/自检反馈单，
/// 默认标题匹配取先登记的列表打印项，单据打印侧由对应 PrintHelper 用 ResolveByKey 显式解析）、Mode 合法。
/// </summary>
public class PrintTitleItemsTests
{
    [Fact]
    public void 所有细类_Key唯一()
    {
        PrintTitleItems.All.Select(i => i.Key).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void 所有细类_默认标题非空且同模式内唯一()
    {
        PrintTitleItems.All.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.DefaultTitle));
        PrintTitleItems.All.Select(i => i.Mode + "|" + i.DefaultTitle.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
        // 跨模式同名时默认标题匹配取先登记的列表打印项
        PrintTitleItems.FindByDefaultTitle("检验记录")!.Key.Should().Be("list.quality-inspection-record");
    }

    [Fact]
    public void 所有细类_默认标题不含空白()
    {
        // 2026-12-20：打印标题默认值统一去空格（原「巡 检 单」等字间空格已删）
        PrintTitleItems.All.Should().OnlyContain(i => !i.DefaultTitle.Any(char.IsWhiteSpace));
    }

    [Fact]
    public void 所有细类_Key与显示名非空()
    {
        PrintTitleItems.All.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.Key));
        PrintTitleItems.All.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.DisplayName));
    }

    [Fact]
    public void 所有细类_Mode属于已登记打印模式()
    {
        var validModes = PrintTitleModes.All.Select(m => m.Key).ToList();

        PrintTitleItems.All.Should().OnlyContain(i => validModes.Contains(i.Mode));
        PrintTitleItems.All.Select(i => i.Mode).Distinct().Should().BeEquivalentTo(validModes); // 三个模式均有细类
        PrintTitleModes.All.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m.DisplayName));
    }

    [Fact]
    public void FindByKey_忽略大小写_未命中返回null()
    {
        var item = PrintTitleItems.FindByKey("LIST.PRODUCTION-RECORD");

        item.Should().NotBeNull();
        item!.DefaultTitle.Should().Be("生产记录");
        PrintTitleItems.FindByKey("not.exist").Should().BeNull();
        PrintTitleItems.FindByKey(null).Should().BeNull();
        PrintTitleItems.FindByKey("  ").Should().BeNull();
    }

    [Fact]
    public void FindByDefaultTitle_精确匹配忽略大小写_动态标题返回null()
    {
        PrintTitleItems.FindByDefaultTitle("生产记录")!.Key.Should().Be("list.production-record");
        PrintTitleItems.FindByDefaultTitle("无损检验报告-涡流探伤")!.Key.Should().Be("doc.ndt-eddy");
        // 动态标题（带批号后缀）不命中
        PrintTitleItems.FindByDefaultTitle("生产记录 2026-0001").Should().BeNull();
        PrintTitleItems.FindByDefaultTitle("批次执行进度").Should().BeNull();
        PrintTitleItems.FindByDefaultTitle(null).Should().BeNull();
    }
}
