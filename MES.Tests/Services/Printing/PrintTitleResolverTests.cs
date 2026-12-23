using FluentAssertions;
using MES.Services.Printing;

namespace MES.Tests;

/// <summary>
/// 打印标题解析器测试（「系统-打印配置」）：细类覆盖优先、未登记/动态标题原样返回、
/// 空白标题原样返回（无统一前缀机制）。
/// </summary>
[Collection("PrintTitleConfig")]
public class PrintTitleResolverTests : IDisposable
{
    public void Dispose() => PrintTitleResolver.Reset();

    private static Dictionary<string, string> Override(string key, string title)
        => new(StringComparer.OrdinalIgnoreCase) { [key] = title };

    [Fact]
    public void Resolve_空快照_原样返回()
    {
        PrintTitleResolver.Reset();

        PrintTitleResolver.Resolve("生产记录").Should().Be("生产记录");
        PrintTitleResolver.Resolve("未登记标题").Should().Be("未登记标题");
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Resolve_空白标题_原样返回(string? input, string expected)
    {
        PrintTitleResolver.Update(null);

        PrintTitleResolver.Resolve(input).Should().Be(expected);
    }

    [Fact]
    public void Resolve_细类覆盖_仅该细类生效_其它原样返回()
    {
        PrintTitleResolver.Update(Override("list.production-record", "生产记录-定制"));

        PrintTitleResolver.Resolve("生产记录").Should().Be("生产记录-定制");
        PrintTitleResolver.Resolve("工单").Should().Be("工单");
        PrintTitleResolver.Resolve("未登记标题").Should().Be("未登记标题");
    }

    [Fact]
    public void Resolve_动态标题_原样返回()
    {
        PrintTitleResolver.Update(Override("list.production-record", "生产记录-定制"));

        PrintTitleResolver.Resolve("生产批次 - 2026-0001").Should().Be("生产批次 - 2026-0001");
        PrintTitleResolver.Resolve("批次执行进度 2026-0001").Should().Be("批次执行进度 2026-0001");
    }

    [Fact]
    public void Resolve_默认标题匹配忽略大小写()
    {
        // 英文默认标题（无损检验报告-涡流探伤），验证匹配忽略大小写
        PrintTitleResolver.Update(Override("doc.ndt-eddy", "涡流探伤-定制"));

        PrintTitleResolver.Resolve("无损检验报告-涡流探伤").Should().Be("涡流探伤-定制");
    }

    [Fact]
    public void ResolveByKey_优先覆盖_缺省回退fallback()
    {
        PrintTitleResolver.Update(Override("list.production-record", "生产记录-定制"));

        PrintTitleResolver.ResolveByKey("list.production-record", "生产记录").Should().Be("生产记录-定制");
        PrintTitleResolver.ResolveByKey("list.work-order", "工单").Should().Be("工单");
        PrintTitleResolver.ResolveByKey(null, "工单").Should().Be("工单");
    }

    [Fact]
    public void ResolveByKey_单据打印同名默认标题_与列表打印各自独立覆盖()
    {
        // 标题去空格后「检验记录」等 4 个标题在列表打印与单据打印跨模式同名，靠 Key 区分各自覆盖
        PrintTitleResolver.Update(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["list.quality-inspection-record"] = "列表检验记录",
            ["doc.quality-inspection-record"] = "单据检验记录",
        });

        PrintTitleResolver.Resolve("检验记录").Should().Be("列表检验记录");
        PrintTitleResolver.ResolveByKey("doc.quality-inspection-record", "检验记录").Should().Be("单据检验记录");
    }

    [Fact]
    public void Update_空白覆盖被忽略()
    {
        PrintTitleResolver.Update(new Dictionary<string, string>
        {
            ["list.production-record"] = "   ",
            ["list.work-order"] = " 工单-定制 ",
        });

        PrintTitleResolver.Resolve("生产记录").Should().Be("生产记录");
        PrintTitleResolver.Resolve("工单").Should().Be("工单-定制");
    }

    [Fact]
    public void Reset_恢复空快照()
    {
        PrintTitleResolver.Update(Override("list.production-record", "生产记录-定制"));
        PrintTitleResolver.Reset();

        PrintTitleResolver.Resolve("生产记录").Should().Be("生产记录");
    }
}
