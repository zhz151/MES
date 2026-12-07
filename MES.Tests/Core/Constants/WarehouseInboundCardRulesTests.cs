using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 仓库入库页卡片适用矩阵：以 <see cref="WarehouseMaterialDimensions"/> 为单一真源，
/// 8 个仓库 × 5 类卡片逐库断言（形态约束叠加来源白名单）。
/// </summary>
public class WarehouseInboundCardRulesTests
{
    [Fact]
    public void 圆棒库_显示采购_委外穿孔与委外制成品()
    {
        // 2026-12-07：委外穿孔放开圆棒库 —— 承载「圆棒未加工退回」（无序号、形态=发出形态）
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.RoundBar)
            .Should().Equal(
                WarehouseInboundCardRules.Purchase,
                WarehouseInboundCardRules.Piercing,
                WarehouseInboundCardRules.SubcontractFinished);
    }

    [Fact]
    public void 荒管库_显示采购穿孔制成品_不显示包装与免检转入()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.Raw)
            .Should().Equal(
                WarehouseInboundCardRules.Purchase,
                WarehouseInboundCardRules.Piercing,
                WarehouseInboundCardRules.SubcontractFinished);
    }

    [Fact]
    public void 半成品库_显示采购与委外制成品()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.SemiFinished)
            .Should().Equal(
                WarehouseInboundCardRules.Purchase,
                WarehouseInboundCardRules.SubcontractFinished);
    }

    [Fact]
    public void 外来成品待检区_显示采购与委外制成品()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.ExternalFinished)
            .Should().Equal(
                WarehouseInboundCardRules.Purchase,
                WarehouseInboundCardRules.SubcontractFinished);
    }

    [Fact]
    public void 订单成品区_显示免检转入与成品包装()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.FinishedGoods)
            .Should().Equal(
                WarehouseInboundCardRules.ExemptTransferIn,
                WarehouseInboundCardRules.Packaging);
    }

    [Fact]
    public void 备料成品区_显示免检转入与成品包装()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.FinishedStock)
            .Should().Equal(
                WarehouseInboundCardRules.ExemptTransferIn,
                WarehouseInboundCardRules.Packaging);
    }

    [Fact]
    public void 余料库_只显示委外制成品()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.WorkInProgress)
            .Should().Equal(WarehouseInboundCardRules.SubcontractFinished);
    }

    [Fact]
    public void 成品不合格区_只显示委外制成品()
    {
        WarehouseInboundCardRules.GetApplicableCards(WarehouseCodes.Defect)
            .Should().Equal(WarehouseInboundCardRules.SubcontractFinished);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("NOT_EXISTS")]
    public void 未知仓库_返回空集合(string? code)
    {
        WarehouseInboundCardRules.GetApplicableCards(code).Should().BeEmpty();
    }

    [Theory]
    [InlineData(WarehouseCodes.FinishedGoods)]
    [InlineData(WarehouseCodes.FinishedStock)]
    public void 成品两库_解析包装去向(string code)
    {
        WarehouseInboundCardRules.TryResolvePackagingDestination(code).Should().NotBeNull();
    }

    [Fact]
    public void 非成品库_包装去向为空_大小写不敏感()
    {
        WarehouseInboundCardRules.TryResolvePackagingDestination("raw").Should().BeNull();
        WarehouseInboundCardRules.TryResolvePackagingDestination(" fg ").Should()
            .Be(MES.Core.Enums.PackagingDestination.FinishedGoods);
    }
}
