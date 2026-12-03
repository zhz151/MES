using FluentAssertions;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 订单符合度（OrderMatch）实时推导规则测试。
/// 口径：仅成品参与判定（非成品或形态为空 → null，前端显示「-」）；无工单号或工单不存在 → 备料；
/// 状态与附录均一致 → 订单成品；否则 → 临界成品。
/// </summary>
public class OrderMatchHelperTests
{
    private const string WorkOrderNo = "D26Z2250001:1";

    [Theory]
    [InlineData(MaterialForm.RoughTube)]
    [InlineData(MaterialForm.SemiFinished)]
    [InlineData(MaterialForm.RoundBar)]
    public void Resolve_非成品_返回null(MaterialForm form)
    {
        var result = OrderMatchHelper.Resolve(
            form, WorkOrderNo,
            DeliveryState.Bright, null,
            DeliveryState.Bright, null);

        result.Should().BeNull();
    }

    [Fact]
    public void Resolve_形态为空_返回null()
    {
        var result = OrderMatchHelper.Resolve(
            null, WorkOrderNo,
            DeliveryState.Bright, null,
            DeliveryState.Bright, null);

        result.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_成品但无工单号_备料(string? workOrderNo)
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, workOrderNo,
            DeliveryState.Bright, null,
            DeliveryState.Bright, null);

        result.Should().Be(OrderMatch.Stock);
    }

    [Fact]
    public void Resolve_有工单号但工单不存在_备料()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Bright, "光亮",
            null, null);

        result.Should().Be(OrderMatch.Stock);
    }

    [Fact]
    public void Resolve_状态与附录均一致_订单成品()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Bright, "光亮",
            DeliveryState.Bright, "光亮");

        result.Should().Be(OrderMatch.Order);
    }

    [Fact]
    public void Resolve_状态一致但附录不一致_临界成品()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Bright, "光亮",
            DeliveryState.Bright, "盘管");

        result.Should().Be(OrderMatch.Critical);
    }

    [Fact]
    public void Resolve_状态不一致_临界成品()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Hard, null,
            DeliveryState.SolutionAnnealedAndPickled, null);

        result.Should().Be(OrderMatch.Critical);
    }

    [Fact]
    public void Resolve_批次制造状态为空_临界成品()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            null, null,
            DeliveryState.Bright, null);

        result.Should().Be(OrderMatch.Critical);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(" 光亮 ", "光亮")]
    public void Resolve_附录空值与空白视为相等_订单成品(string? batchAppendix, string? workOrderAppendix)
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Bright, batchAppendix,
            DeliveryState.Bright, workOrderAppendix);

        result.Should().Be(OrderMatch.Order);
    }

    [Fact]
    public void Resolve_附录大小写不敏感_订单成品()
    {
        var result = OrderMatchHelper.Resolve(
            MaterialForm.Finished, WorkOrderNo,
            DeliveryState.Bright, "U型管",
            DeliveryState.Bright, "u型管");

        result.Should().Be(OrderMatch.Order);
    }
}
