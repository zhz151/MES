using FluentAssertions;
using MES.Blazor.Helpers;

namespace MES.Tests;

/// <summary>延迟时间格式化测试：x天y小时z分，分钟向下取整，负值按 0。</summary>
public class DelayTimeHelperTests
{
    [Fact]
    public void Format_按天时分输出_分钟向下取整()
    {
        var last = new DateTime(2026, 12, 1, 8, 0, 0);
        var now = new DateTime(2026, 12, 3, 10, 35, 59);
        DelayTimeHelper.Format(last, now).Should().Be("2天2小时35分");
    }

    [Fact]
    public void Format_不足一天_只有时分()
    {
        var last = new DateTime(2026, 12, 1, 8, 0, 0);
        var now = new DateTime(2026, 12, 1, 9, 5, 40);
        DelayTimeHelper.Format(last, now).Should().Be("0天1小时5分");
    }

    [Fact]
    public void Format_不足一分钟_显示0分()
    {
        var last = new DateTime(2026, 12, 1, 8, 0, 0);
        var now = new DateTime(2026, 12, 1, 8, 0, 59);
        DelayTimeHelper.Format(last, now).Should().Be("0天0小时0分");
    }

    [Fact]
    public void Format_负值按0()
    {
        var last = new DateTime(2026, 12, 1, 8, 0, 0);
        var now = new DateTime(2026, 12, 1, 7, 59, 59);
        DelayTimeHelper.Format(last, now).Should().Be("0天0小时0分");
    }
}
