using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;

namespace MES.Tests;

/// <summary>
/// 生产委外 ← 坯料称重 自动填充匹配测试：
/// 1) 变形工段按「下生产模式序号」匹配；
/// 2) 非变形工段按「称重所在生产模式序号」匹配（含同名模式多道按制造规格推导）；
/// 3) 多条命中取最近一次；无匹配返回 null（前端留空手填）。
/// </summary>
public class OutsourceWeighingFillHelperTests
{
    private static ProcessGroupDto Pg(int id, int seq, string name, string? spec)
        => new() { Id = id, SequenceNumber = seq, ProcessName = name, ManufacturingSpec = spec };

    private static BatchWeighingDto W(
        int id, int seq, string weighProcessName, string? weighProcessSpec,
        int qty, decimal weight, DateTime weighDate)
        => new()
        {
            Id = id,
            SequenceNumber = seq,
            WeighProcessName = weighProcessName,
            WeighProcessSpec = weighProcessSpec,
            Quantity = qty,
            Weight = weight,
            WeighDate = weighDate
        };

    // ========== 工段判定 ==========

    [Theory]
    [InlineData(SectionKeys.ColdRolling, true)]
    [InlineData(SectionKeys.ColdDraw, true)]
    [InlineData(SectionKeys.OtherDeformation, true)]
    [InlineData(SectionKeys.Pickle, false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsDeformationSection_按工段键判定(string? sectionKey, bool expected)
        => OutsourceWeighingFillHelper.IsDeformationSection(sectionKey).Should().Be(expected);

    // ========== 变形工段：按下生产模式序号匹配 ==========

    [Fact]
    public void 变形工段_道次相等_填充坯料规格支数重量()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5")
        };
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        var r = OutsourceWeighingFillHelper.Resolve(weighings, pgs, 2, SectionKeys.ColdRolling);

        r.Should().NotBeNull();
        r!.OutsourceSpec.Should().Be("76*6");
        r.Quantity.Should().Be(45);
        r.Weight.Should().Be(1310m);
        r.Matched.Id.Should().Be(10);
    }

    [Fact]
    public void 变形工段_道次不符_返回null()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5"),
            Pg(3, 3, "ColdRoll30", "40*3")
        };
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        OutsourceWeighingFillHelper.Resolve(weighings, pgs, 3, SectionKeys.ColdRolling).Should().BeNull();
    }

    [Fact]
    public void 变形工段_多条命中_取最近一次()
    {
        var pgs = new List<ProcessGroupDto> { Pg(2, 2, "ColdRoll50", "60*5") };
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1)),
            W(11, 2, "RoughTubeProcessing", "76*6", 40, 1200m, new DateTime(2026, 11, 3))
        };

        var r = OutsourceWeighingFillHelper.Resolve(weighings, pgs, 2, SectionKeys.ColdDraw);

        r!.Matched.Id.Should().Be(11);
        r.Quantity.Should().Be(40);
    }

    // ========== 非变形工段：按称重所在生产模式序号匹配 ==========

    [Fact]
    public void 非变形工段_按称重所在道次匹配()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5")
        };
        // 称重完成的是 seq1（RoughTubeProcessing），下生产模式 seq2 → 称重所在道次 = 1
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        var r = OutsourceWeighingFillHelper.Resolve(weighings, pgs, 1, SectionKeys.Pickle);

        r.Should().NotBeNull();
        r!.OutsourceSpec.Should().Be("76*6");
        r.Quantity.Should().Be(45);
        r.Weight.Should().Be(1310m);
    }

    [Fact]
    public void 非变形工段_道次不符_返回null()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5")
        };
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        OutsourceWeighingFillHelper.Resolve(weighings, pgs, 2, SectionKeys.Pickle).Should().BeNull();
    }

    [Fact]
    public void 非变形工段_同名模式多道_按制造规格推导所在道次()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "ColdRoll60", "76*6"),
            Pg(2, 2, "InProcessRepair", "70*6"),
            Pg(3, 3, "ColdRoll60", "60*5")
        };
        // 称重完成 seg3 的 ColdRoll60 前 → 下模式 seq3；称重所在模式应是 seq1（规格 76*6）而非 seq3 自身
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 3, "ColdRoll60", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        OutsourceWeighingFillHelper.ResolveWeighSequence(weighings[0], pgs).Should().Be(1);
        OutsourceWeighingFillHelper.Resolve(weighings, pgs, 1, SectionKeys.Pickle).Should().NotBeNull();
        OutsourceWeighingFillHelper.Resolve(weighings, pgs, 2, SectionKeys.Pickle).Should().BeNull();
    }

    [Fact]
    public void 非变形工段_多条称重命中同一声称道次_取最近一次()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5")
        };
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1)),
            W(11, 2, "RoughTubeProcessing", "76*6", 42, 1250m, new DateTime(2026, 11, 5))
        };

        var r = OutsourceWeighingFillHelper.Resolve(weighings, pgs, 1, SectionKeys.BrightAnnealing);

        r!.Matched.Id.Should().Be(11);
        r.Weight.Should().Be(1250m);
    }

    // ========== 无匹配 / 边界 ==========

    [Fact]
    public void 无称重记录_返回null()
    {
        var pgs = new List<ProcessGroupDto> { Pg(1, 1, "RoughTubeProcessing", "76*6") };
        OutsourceWeighingFillHelper.Resolve(new List<BatchWeighingDto>(), pgs, 1, SectionKeys.Pickle).Should().BeNull();
        OutsourceWeighingFillHelper.Resolve(null, pgs, 1, SectionKeys.Pickle).Should().BeNull();
    }

    [Fact]
    public void 无生产模式列表_非变形工段无法推导_返回null()
    {
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 2, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        OutsourceWeighingFillHelper.Resolve(weighings, null, 1, SectionKeys.Pickle).Should().BeNull();
        // 变形工段不依赖生产模式列表推导
        OutsourceWeighingFillHelper.Resolve(weighings, null, 2, SectionKeys.ColdRolling).Should().NotBeNull();
    }

    [Fact]
    public void 序号非正_返回null()
    {
        var weighings = new List<BatchWeighingDto>
        {
            W(10, 0, "RoughTubeProcessing", "76*6", 45, 1310m, new DateTime(2026, 11, 1))
        };

        OutsourceWeighingFillHelper.Resolve(weighings, null, 0, SectionKeys.ColdRolling).Should().BeNull();
    }

    // ========== 无称重记录时的委外规格回退 ==========

    [Fact]
    public void 回退规格_变形工段_取上一个生产模式的制造规格()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "ColdRoll50", "60*5")
        };

        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 2, SectionKeys.ColdRolling).Should().Be("76*6");
        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 2, SectionKeys.ColdDraw).Should().Be("76*6");
        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 2, SectionKeys.OtherDeformation).Should().Be("76*6");
    }

    [Fact]
    public void 回退规格_非变形工段_取当前生产模式的制造规格()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "Pickle", "70*5")
        };

        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 2, SectionKeys.Pickle).Should().Be("70*5");
    }

    [Fact]
    public void 回退规格_变形工段落在首个模式_返回null()
    {
        var pgs = new List<ProcessGroupDto> { Pg(1, 1, "ColdRoll50", "60*5") };

        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 1, SectionKeys.ColdRolling).Should().BeNull();
    }

    [Fact]
    public void 回退规格_当前模式无数值_不误取其他模式_返回null()
    {
        var pgs = new List<ProcessGroupDto>
        {
            Pg(1, 1, "RoughTubeProcessing", "76*6"),
            Pg(2, 2, "Pickle", null)
        };

        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 2, SectionKeys.Pickle).Should().BeNull();
    }

    [Fact]
    public void 回退规格_空生产模式列表或序号非正_返回null()
    {
        var pgs = new List<ProcessGroupDto> { Pg(1, 1, "RoughTubeProcessing", "76*6") };

        OutsourceWeighingFillHelper.ResolveFallbackSpec(null, 1, SectionKeys.ColdRolling).Should().BeNull();
        OutsourceWeighingFillHelper.ResolveFallbackSpec(new List<ProcessGroupDto>(), 1, SectionKeys.ColdRolling).Should().BeNull();
        OutsourceWeighingFillHelper.ResolveFallbackSpec(pgs, 0, SectionKeys.ColdRolling).Should().BeNull();
    }
}
