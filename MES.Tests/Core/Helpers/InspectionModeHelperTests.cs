using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;

namespace MES.Tests;

/// <summary>
/// 成检模式判定与检验记录二分谓词测试：
/// 兼容「成检」配置显示名、英文 Key、规范中文；Process/Final 表达式与 IsProcess/IsFinal 同口径。
/// </summary>
public class InspectionModeHelperTests
{
    private static void RegisterConfigDisplayNames()
        => ProcessKeys.RegisterDisplayNames(new[]
        {
            new KeyValuePair<string, string>(ProcessKeys.RoughTubeProcessing, "荒抛检"),
            new KeyValuePair<string, string>(ProcessKeys.InProcessRepair, "在制检"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll60, "LG60"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll50, "LG50"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll30, "LG30"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll20, "LG15"),
            new KeyValuePair<string, string>(ProcessKeys.ThreeRollColdRoll, "LD30"),
            new KeyValuePair<string, string>(ProcessKeys.ColdDraw, "拉机"),
            new KeyValuePair<string, string>(ProcessKeys.AdditionalFinalInspection, "成检"),
        });

    [Fact]
    public void IsFinalInspectionMode_兼容英文Key与配置显示名成检()
    {
        RegisterConfigDisplayNames();

        InspectionModeHelper.IsFinalInspectionMode(ProcessKeys.AdditionalFinalInspection).Should().BeTrue();
        InspectionModeHelper.IsFinalInspectionMode("成检").Should().BeTrue();
        InspectionModeHelper.IsFinalInspectionMode("成检 ").Should().BeTrue();
        InspectionModeHelper.IsFinalInspectionMode(null).Should().BeTrue();   // 空值保守按成检
        InspectionModeHelper.IsFinalInspectionMode("").Should().BeTrue();
    }

    [Fact]
    public void IsFinalInspectionMode_配置显示名其它生产模式返回False()
    {
        RegisterConfigDisplayNames();

        InspectionModeHelper.IsFinalInspectionMode("拉机").Should().BeFalse();
        InspectionModeHelper.IsFinalInspectionMode("LG60").Should().BeFalse();
        InspectionModeHelper.IsFinalInspectionMode("荒抛检").Should().BeFalse();
        InspectionModeHelper.IsFinalInspectionMode("在制检").Should().BeFalse();
        InspectionModeHelper.IsFinalInspectionMode("不存在的生产模式").Should().BeFalse();
    }

    [Fact]
    public void InspectionRecordFilters_Process与Final表达式_兼容成检显示名()
    {
        RegisterConfigDisplayNames();
        var isProcess = InspectionRecordFilters.Process.Compile();
        var isFinal = InspectionRecordFilters.Final.Compile();

        var finalByDisplay = new QualityInspectionRecord { ProcessName = "成检" };
        var finalByKey = new QualityInspectionRecord { ProcessName = ProcessKeys.AdditionalFinalInspection };
        var finalByNull = new QualityInspectionRecord { ProcessName = null };
        var processByDisplay = new QualityInspectionRecord { ProcessName = "LG60" };
        var processByKey = new QualityInspectionRecord { ProcessName = ProcessKeys.ColdRoll60 };

        isProcess(finalByDisplay).Should().BeFalse();
        isFinal(finalByDisplay).Should().BeTrue();
        isProcess(finalByKey).Should().BeFalse();
        isFinal(finalByKey).Should().BeTrue();
        isFinal(finalByNull).Should().BeTrue();
        isProcess(processByDisplay).Should().BeTrue();
        isFinal(processByDisplay).Should().BeFalse();
        isProcess(processByKey).Should().BeTrue();
        isFinal(processByKey).Should().BeFalse();
    }

    [Fact]
    public void InspectionRecordFilters_IsProcess与IsFinal_兼容成检显示名()
    {
        RegisterConfigDisplayNames();

        InspectionRecordFilters.IsProcess("成检").Should().BeFalse();
        InspectionRecordFilters.IsFinal("成检").Should().BeTrue();
        InspectionRecordFilters.IsProcess(ProcessKeys.AdditionalFinalInspection).Should().BeFalse();
        InspectionRecordFilters.IsProcess("LG60").Should().BeTrue();
        InspectionRecordFilters.IsProcess("拉机").Should().BeTrue();
        InspectionRecordFilters.IsProcess(null).Should().BeFalse();
        InspectionRecordFilters.IsProcess("").Should().BeFalse();
        InspectionRecordFilters.IsFinal(null).Should().BeTrue();
        InspectionRecordFilters.IsFinal("").Should().BeTrue();
    }
}
