using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data.Entities.Batch;
using MES.Services.Helpers;

namespace MES.Tests.Services.Helpers;

/// <summary>
/// 产类计算共享单源 ProductStatusHelper 纯函数测试：
/// Calculate 各分支（成品优先于荒管 / 荒管处理直判 / 在制检→荒管回退及末道排除 / 默认在制）与 IsFinishedManufacturingItem 白名单。
/// </summary>
public class ProductStatusHelperTests
{
    private const string Spec = "Φ57×3";

    private static List<ProcessGroup> Groups(params ProcessGroup[] items)
        => items.ToList();

    private static ProcessGroup Pg(string name, int seq, string? spec = null)
        => new() { ProcessName = name, SequenceNumber = seq, ManufacturingSpec = spec };

    // ========== 成品（优先于荒管判定） ==========

    [Fact]
    public void Calculate_制造规格等于成品规格且制造物品为成品_返回Finished()
    {
        var groups = Groups(Pg(ProcessKeys.ColdRoll60, 1), Pg(ProcessKeys.ColdDraw, 2));

        var result = ProductStatusHelper.Calculate(
            ProcessKeys.ColdRoll60, Spec, OrderMatch.Stock, groups, Spec);

        result.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public void Calculate_规格匹配忽略大小写_返回Finished()
    {
        // 制造规格用小写希腊字母 φ，成品规格用大写 Φ：OrdinalIgnoreCase 应折叠命中
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.ColdRoll60, "φ57×3", OrderMatch.Order, new List<ProcessGroup>(), "Φ57×3");

        result.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public void Calculate_规格相等但制造物品非成品_不返回Finished()
    {
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.ColdRoll60, Spec, null, new List<ProcessGroup>(), Spec);

        result.Should().Be(ProductStatuses.InProgress);
    }

    [Fact]
    public void Calculate_成品规格非空但制造规格不匹配_不返回Finished()
    {
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.ColdDraw, "Φ60×3", OrderMatch.Stock, new List<ProcessGroup>(), Spec);

        result.Should().Be(ProductStatuses.InProgress);
    }

    [Fact]
    public void Calculate_荒管处理中规格等于成品规格_成品判定优先于荒管()
    {
        // 成品判定必须先于荒管判定：即使生产模式是荒管处理，规格达成品也返回 Finished
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.RoughTubeProcessing, Spec, OrderMatch.Stock, new List<ProcessGroup>(), Spec);

        result.Should().Be(ProductStatuses.Finished);
    }

    // ========== 荒管 ==========

    [Fact]
    public void Calculate_生产模式为荒管处理_返回RoughTube()
    {
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.RoughTubeProcessing, Spec, OrderMatch.Stock, new List<ProcessGroup>());

        result.Should().Be(ProductStatuses.RoughTube);
    }

    [Fact]
    public void Calculate_在制检非末道且存在荒管生产模式规格匹配_返回RoughTube()
    {
        var groups = Groups(Pg(ProcessKeys.RoughTubeProcessing, 1, Spec), Pg(ProcessKeys.ColdDraw, 2, "Φ60×3"));

        var result = ProductStatusHelper.Calculate(
            ProcessKeys.InProcessRepair, Spec, null, groups);

        result.Should().Be(ProductStatuses.RoughTube);
    }

    [Fact]
    public void Calculate_在制检为末道生产模式_不返回RoughTube()
    {
        var groups = Groups(Pg(ProcessKeys.RoughTubeProcessing, 1, Spec), Pg(ProcessKeys.InProcessRepair, 2, "Φ60×3"));

        var result = ProductStatusHelper.Calculate(
            ProcessKeys.InProcessRepair, "Φ60×3", null, groups);

        result.Should().Be(ProductStatuses.InProgress);
    }

    [Fact]
    public void Calculate_在制检非末道但荒管规格不匹配_不返回RoughTube()
    {
        var groups = Groups(Pg(ProcessKeys.RoughTubeProcessing, 1, Spec), Pg(ProcessKeys.ColdDraw, 2, "Φ60×3"));

        var result = ProductStatusHelper.Calculate(
            ProcessKeys.InProcessRepair, "Φ60×3", null, groups);

        result.Should().Be(ProductStatuses.InProgress);
    }

    [Fact]
    public void Calculate_在制检但无荒管处理生产模式_不返回RoughTube()
    {
        var groups = Groups(Pg(ProcessKeys.ColdDraw, 1, Spec), Pg(ProcessKeys.ColdRoll60, 2, Spec));

        var result = ProductStatusHelper.Calculate(
            ProcessKeys.InProcessRepair, Spec, null, groups);

        result.Should().Be(ProductStatuses.InProgress);
    }

    // ========== 默认在制 ==========

    [Fact]
    public void Calculate_普通生产模式无成品规格_返回InProgress()
    {
        var result = ProductStatusHelper.Calculate(
            ProcessKeys.ColdDraw, Spec, null, new List<ProcessGroup>());

        result.Should().Be(ProductStatuses.InProgress);
    }

    // ========== IsFinishedManufacturingItem 白名单 ==========

    [Fact]
    public void IsFinishedManufacturingItem_成品类物料_返回True()
    {
        ProductStatusHelper.IsFinishedManufacturingItem(OrderMatch.Order).Should().BeTrue();
        ProductStatusHelper.IsFinishedManufacturingItem(OrderMatch.Stock).Should().BeTrue();
        ProductStatusHelper.IsFinishedManufacturingItem(OrderMatch.Critical).Should().BeTrue();
    }

    [Fact]
    public void IsFinishedManufacturingItem_未填制造物品_返回False()
    {
        ProductStatusHelper.IsFinishedManufacturingItem(null).Should().BeFalse();
    }

    // ========== 配置显示名双口径（2026-12-29） ==========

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
    public void Calculate_配置显示名_荒抛检返回RoughTube()
    {
        RegisterConfigDisplayNames();

        var result = ProductStatusHelper.Calculate(
            "荒抛检", Spec, OrderMatch.Stock, new List<ProcessGroup>());

        result.Should().Be(ProductStatuses.RoughTube);
    }

    [Fact]
    public void Calculate_配置显示名_在制检非末道且荒抛检规格匹配_返回RoughTube()
    {
        RegisterConfigDisplayNames();
        var groups = Groups(Pg("荒抛检", 1, Spec), Pg("拉机", 2, "Φ60×3"));

        var result = ProductStatusHelper.Calculate("在制检", Spec, null, groups);

        result.Should().Be(ProductStatuses.RoughTube);
    }

    [Fact]
    public void Calculate_配置显示名_在制检为末道_不返回RoughTube()
    {
        RegisterConfigDisplayNames();
        var groups = Groups(Pg("荒抛检", 1, Spec), Pg("在制检", 2, "Φ60×3"));

        var result = ProductStatusHelper.Calculate("在制检", "Φ60×3", null, groups);

        result.Should().Be(ProductStatuses.InProgress);
    }
}
