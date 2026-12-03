using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 「成检」生产模式默认工段测试（2026-11-15）：
/// 定尺族 = 表检 → 内窥 → 水压 → 包装入库；
/// 非定尺 = 表检 → 内窥 → 包装入库。
/// 「包装入库」与「普通入库」互斥（同一生产模式只能二选一），默认只填「包装入库」。
/// </summary>
public class FinalInspectionSectionDefaultsTests
{
    private static readonly string[] FixedFamilyExpected =
    [
        SectionDefs.Inspection,
        SectionDefs.Endoscopy,
        SectionDefs.HydrostaticPressure,
        SectionDefs.Packing
    ];

    private static readonly string[] NonFixedExpected =
    [
        SectionDefs.Inspection,
        SectionDefs.Endoscopy,
        SectionDefs.Packing
    ];

    [Fact]
    public void GetSectionKeys_定尺族_表检内窥水压包装入库()
    {
        FinalInspectionSectionDefaults.GetSectionKeys(true)
            .Should().Equal(FixedFamilyExpected);
    }

    [Fact]
    public void GetSectionKeys_非定尺_表检内窥包装入库()
    {
        FinalInspectionSectionDefaults.GetSectionKeys(false)
            .Should().Equal(NonFixedExpected);
    }

    [Theory]
    [InlineData(nameof(LengthStatus.Fixed))]
    [InlineData(nameof(LengthStatus.MultiFixed))]
    [InlineData("fixed")]
    [InlineData("MULTIFIXED")]
    public void GetSectionKeys_字符串定尺族_四工段(string lengthStatus)
    {
        FinalInspectionSectionDefaults.GetSectionKeys(lengthStatus)
            .Should().Equal(FixedFamilyExpected);
    }

    [Theory]
    [InlineData(nameof(LengthStatus.NonFixed))]
    [InlineData(nameof(LengthStatus.Range))]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("未知值")]
    public void GetSectionKeys_字符串非定尺族_三工段(string? lengthStatus)
    {
        FinalInspectionSectionDefaults.GetSectionKeys(lengthStatus)
            .Should().Equal(NonFixedExpected);
    }

    [Theory]
    [InlineData(LengthStatus.Fixed, true)]
    [InlineData(LengthStatus.MultiFixed, true)]
    [InlineData(LengthStatus.NonFixed, false)]
    [InlineData(LengthStatus.Range, false)]
    [InlineData(null, false)]
    public void GetSectionKeys_枚举重载_按定尺族分流(LengthStatus? lengthStatus, bool isFixedFamily)
    {
        var expected = isFixedFamily ? FixedFamilyExpected : NonFixedExpected;

        FinalInspectionSectionDefaults.GetSectionKeys(lengthStatus)
            .Should().Equal(expected);
    }

    [Fact]
    public void GetSectionKeys_默认只填包装入库且不含普通入库()
    {
        foreach (var isFixed in new[] { true, false })
        {
            var keys = FinalInspectionSectionDefaults.GetSectionKeys(isFixed).ToList();

            keys.Should().Contain(SectionDefs.Packing, "成检行必须含「包装入库」");
            keys.Should().NotContain(SectionDefs.Warehouse,
                "「包装入库」与「普通入库」互斥，默认只填「包装入库」");
            keys[^1].Should().Be(SectionDefs.Packing, "「包装入库」为默认末站");
        }
    }

    [Fact]
    public void GetSectionKeys_定尺族恒比非定尺族多水压一站()
    {
        var fixedKeys = FinalInspectionSectionDefaults.GetSectionKeys(true).ToList();
        var nonFixedKeys = FinalInspectionSectionDefaults.GetSectionKeys(false).ToList();

        fixedKeys.Should().Contain(SectionDefs.HydrostaticPressure);
        nonFixedKeys.Should().NotContain(SectionDefs.HydrostaticPressure);
        fixedKeys.Count.Should().Be(nonFixedKeys.Count + 1);
    }
}
