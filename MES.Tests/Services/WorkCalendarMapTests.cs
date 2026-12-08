using FluentAssertions;
using MES.Services.Helpers;

namespace MES.Tests.Services;

/// <summary>
/// 工作日历换算测试（2026-12-09）：无配置回落「周日休息、其余工作」，
/// 配置行覆盖前后双向按工作日推进/回退。
/// </summary>
public class WorkCalendarMapTests
{
    // 2026-01-04 是周日、2026-01-05 是周一（基准日期）
    private static readonly DateTime Sunday = new(2026, 1, 4);
    private static readonly DateTime Monday = new(2026, 1, 5);

    [Fact]
    public void IsWorkday_无配置_周日休息其余工作()
    {
        var map = WorkCalendarMap.Empty;

        map.IsWorkday(Sunday).Should().BeFalse();
        map.IsWorkday(Monday).Should().BeTrue();
        map.IsWorkday(new DateTime(2026, 1, 10)).Should().BeTrue(); // 周六
    }

    [Fact]
    public void IsWorkday_配置覆盖_可改周日上班与周三休息()
    {
        var map = new WorkCalendarMap(new[]
        {
            (Sunday, true),                       // 周日调休上班
            (new DateTime(2026, 1, 7), false),    // 周三停产
        });

        map.IsWorkday(Sunday).Should().BeTrue();
        map.IsWorkday(new DateTime(2026, 1, 7)).Should().BeFalse();
        map.IsWorkday(Monday).Should().BeTrue();  // 未配置日期走回落
    }

    [Fact]
    public void AddWorkDays_推进跳过周日()
    {
        var map = WorkCalendarMap.Empty;

        // 周一 + 5 个工作日：周二③④⑤⑥ → 周六
        map.AddWorkDays(Monday, 5).Should().Be(new DateTime(2026, 1, 10));
        // 周一 + 6 个工作日：周六后跳过周日 → 下周一
        map.AddWorkDays(Monday, 6).Should().Be(new DateTime(2026, 1, 12));
    }

    [Fact]
    public void SubtractWorkDays_回退跳过周日()
    {
        var map = WorkCalendarMap.Empty;

        // 下周一(1/12) − 6 个工作日：周六⑤④③② → 本周一(1/5)
        map.SubtractWorkDays(new DateTime(2026, 1, 12), 6).Should().Be(Monday);
        // 周六(1/10) − 5 个工作日 → 本周一(1/5)
        map.SubtractWorkDays(new DateTime(2026, 1, 10), 5).Should().Be(Monday);
    }

    [Fact]
    public void AddWorkDays_零或负数_返回当天日期()
    {
        var map = WorkCalendarMap.Empty;

        map.AddWorkDays(Monday, 0).Should().Be(Monday);
        map.AddWorkDays(Monday, -3).Should().Be(Monday);
    }

    [Fact]
    public void 前进与回退_互相抵消()
    {
        var map = new WorkCalendarMap(new[] { (Sunday, true), (new DateTime(2026, 1, 7), false) });

        var target = map.AddWorkDays(Monday, 9);
        map.SubtractWorkDays(target, 9).Should().Be(Monday);
    }
}
