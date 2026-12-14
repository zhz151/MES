using FluentAssertions;
using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Tests.Services.Extensions;

/// <summary>
/// ProcessGroup 工段提取扩展测试：GetNonEmptySectionKeys 与中文版一致、GetSectionSequence 归一。
/// </summary>
public class ProcessGroupExtensionsTests
{
    private static ProcessGroup CreatePg() => new()
    {
        ProcessName = "60冷轧",
        ColdRolling = 3,
        OilPipeCut = 5,
        CutToLength = 1,
        Pickle = 2,
        Inspection = 4,
    };

    // ========== GetNonEmptySectionKeys ==========

    [Fact]
    public void GetNonEmptySectionKeys_与GetNonEmptySections归一结果一致()
    {
        var pg = CreatePg();

        var keys = pg.GetNonEmptySectionKeys();
        var expected = pg.GetNonEmptySections()
            .Select(s => (SectionKeys.ToKey(s.SectionName)!, s.SequenceNumber))
            .Where(x => x.Item1 != null)
            .ToList();

        keys.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void GetNonEmptySectionKeys_返回Key并按序号排序()
    {
        var pg = CreatePg();

        var keys = pg.GetNonEmptySectionKeys();

        keys.Select(k => k.SectionKey).Should().Equal(
            SectionKeys.CutToLength, SectionKeys.Pickle, SectionKeys.ColdRolling, SectionKeys.Inspection, SectionKeys.OilPipeCut);
        keys.Select(k => k.SequenceNumber).Should().BeInAscendingOrder();
    }

    [Fact]
    public void GetNonEmptySectionKeys_空生产模式_返回空列表()
    {
        var pg = new ProcessGroup { ProcessName = "空" };

        pg.GetNonEmptySectionKeys().Should().BeEmpty();
    }

    // ========== GetSectionSequence ==========

    [Fact]
    public void GetSectionSequence_Key中文别名均可归一()
    {
        var pg = CreatePg();

        pg.GetSectionSequence(SectionKeys.CutToLength).Should().Be(1);
        pg.GetSectionSequence(SectionDefs.CutToLength).Should().Be(1);
        pg.GetSectionSequence("切管").Should().Be(5, "别名'切管'应归一到 OilPipeCut");
        pg.GetSectionSequence("脱脂").Should().BeNull("未设置的工段返回 null");
    }

    [Fact]
    public void GetSectionSequence_未知值返回null()
    {
        var pg = CreatePg();

        pg.GetSectionSequence("不存在的工段").Should().BeNull();
        pg.GetSectionSequence(null).Should().BeNull();
        pg.GetSectionSequence("").Should().BeNull();
    }

    // ========== 39 键空间全覆盖（防新键静默丢失） ==========

    [Fact]
    public void GetNonEmptySectionKeys_39键全集_无静默丢失()
    {
        var pg = new ProcessGroup { ProcessName = "全集" };
        for (var i = 0; i < SectionKeys.All.Length; i++)
            pg.SetSectionNumber(SectionKeys.All[i], i + 1);

        var keys = pg.GetNonEmptySectionKeys();

        keys.Should().HaveCount(SectionKeys.All.Length, "32 生产工段 + 7 检验项槽位必须全部可读可写");
        keys.Select(k => k.SectionKey).Should().Equal(SectionKeys.All);
        pg.GetNonEmptySections().Should().HaveCount(SectionKeys.All.Length);
        foreach (var key in SectionKeys.All)
            pg.GetSectionSequence(key).Should().NotBeNull($"'{key}' 应能被 GetSectionSequence 读出");
    }

    // ========== IsInspectionItem（9 项检验判定统一出口） ==========

    [Theory]
    [InlineData("Inspection", true)]
    [InlineData("表检", true)]            // 规范中文（原「检验」已改名）
    [InlineData("探伤", true)]            // 历史别名
    [InlineData("PMIInspection", true)]
    [InlineData("PMI检验", true)]
    [InlineData("EddyCurrent", true)]
    [InlineData("涡流", true)]
    [InlineData("PortColoring", true)]
    [InlineData("渗透", true)]
    [InlineData("CutToLength", false)]
    [InlineData("断切", false)]
    [InlineData("不存在的工段", false)]
    [InlineData(null, false)]
    public void IsInspectionItem_九项检验判定_含中文与别名(string? value, bool expected)
    {
        ProcessGroupExtensions.IsInspectionItem(value).Should().Be(expected);
    }

    // ========== GetInspectionPoint（组内 9 项取最大序号） ==========

    [Fact]
    public void GetInspectionPoint_取组内检验项最大序号()
    {
        var pg = new ProcessGroup { ProcessName = "焊接" };
        pg.SetSectionNumber(SectionKeys.CutToLength, 1);
        pg.SetSectionNumber(SectionKeys.Inspection, 4);
        pg.SetSectionNumber(SectionKeys.EddyCurrent, 9);

        var point = pg.GetInspectionPoint();

        point.Should().NotBeNull();
        point!.Value.SectionKey.Should().Be(SectionKeys.EddyCurrent);
        point.Value.SequenceNumber.Should().Be(9);
    }

    [Fact]
    public void GetInspectionPoint_只做非表检检验项_仍能定位()
    {
        // 「只做涡流」的组：原先按 pg.Inspection 单键判定会落到序号 0 / 查不到 → 必须命中
        var pg = new ProcessGroup { ProcessName = "涡流专组" };
        pg.SetSectionNumber(SectionKeys.CutToLength, 1);
        pg.SetSectionNumber(SectionKeys.EddyCurrent, 2);

        var point = pg.GetInspectionPoint();

        point.Should().NotBeNull();
        point!.Value.SectionKey.Should().Be(SectionKeys.EddyCurrent);
        point.Value.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public void GetInspectionPoint_无检验项_返回null()
    {
        var pg = new ProcessGroup { ProcessName = "纯生产" };
        pg.SetSectionNumber(SectionKeys.CutToLength, 1);

        pg.GetInspectionPoint().Should().BeNull();
    }

    // ========== 全局工位号映射 + 区间展开（多工段委外 / 进度卡区间命中） ==========

    [Fact]
    public void EnumerateSectionRange_跨生产模式_含中间工段且按全局序升序()
    {
        var pg1 = new ProcessGroup { Id = 1, SequenceNumber = 1, ProcessName = "60冷轧" };
        pg1.SetSectionNumber(SectionKeys.ColdRolling, 1);
        pg1.SetSectionNumber(SectionKeys.CutToLength, 2);
        var pg2 = new ProcessGroup { Id = 2, SequenceNumber = 2, ProcessName = "酸洗" };
        pg2.SetSectionNumber(SectionKeys.Pickle, 1);

        var map = new[] { pg1, pg2 }.BuildGlobalSectionSequenceMap();

        var range = map.EnumerateSectionRange(1, SectionKeys.ColdRolling, 2, SectionKeys.Pickle);

        // 中间「断切」属于区间内（透传展示，不跳过）
        range.Should().Equal(
            (1, SectionKeys.ColdRolling),
            (1, SectionKeys.CutToLength),
            (2, SectionKeys.Pickle));
    }

    [Fact]
    public void EnumerateSectionRange_截止早于起始_返回空()
    {
        var pg = new ProcessGroup { Id = 1, SequenceNumber = 1, ProcessName = "60冷轧" };
        pg.SetSectionNumber(SectionKeys.ColdRolling, 1);
        pg.SetSectionNumber(SectionKeys.CutToLength, 2);

        var map = new[] { pg }.BuildGlobalSectionSequenceMap();

        map.EnumerateSectionRange(1, SectionKeys.CutToLength, 1, SectionKeys.ColdRolling)
            .Should().BeEmpty();
    }
}
