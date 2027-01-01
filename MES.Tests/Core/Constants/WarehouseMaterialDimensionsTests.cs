using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Tests;

/// <summary>
/// 仓库物料维度白名单护栏（2026-11-23：八库 = 形态 × 质量 × 入库来源；半成品库由荒管库拆出）。
/// 「其它」来源不参与互斥（手工兜底，落哪个库由录入页面决定）。
/// </summary>
public class WarehouseMaterialDimensionsTests
{
    [Fact]
    public void IsSourceOrderBound_仅外购委外为真()
    {
        InboundSourceKeys.IsSourceOrderBound(InboundSourceKeys.Purchase).Should().BeTrue();
        InboundSourceKeys.IsSourceOrderBound(InboundSourceKeys.Subcontract).Should().BeTrue();

        foreach (var key in InboundSourceKeys.All.Except(new[]
                 {
                     InboundSourceKeys.Purchase, InboundSourceKeys.Subcontract
                 }))
        {
            InboundSourceKeys.IsSourceOrderBound(key).Should().BeFalse($"{key} 不属于来源单绑定来源");
        }

        InboundSourceKeys.IsSourceOrderBound(null).Should().BeFalse();
        InboundSourceKeys.IsSourceOrderBound("").Should().BeFalse();
    }

    [Theory]
    // 未知仓库：不校验
    [InlineData("NOT_EXISTS", MaterialForm.Finished, QualityStatus.Scrap, true)]
    // 圆棒库：只认圆棒，质量不限
    [InlineData(WarehouseCodes.RoundBar, MaterialForm.RoundBar, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.RoundBar, MaterialForm.RoundBar, QualityStatus.Scrap, true)]
    [InlineData(WarehouseCodes.RoundBar, MaterialForm.Finished, QualityStatus.Qualified, false)]
    // 荒管库：仅荒管（2026-11-23 半成品已拆往半成品库）
    [InlineData(WarehouseCodes.Raw, MaterialForm.RoughTube, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.Raw, MaterialForm.SemiFinished, QualityStatus.Defect, false)]
    [InlineData(WarehouseCodes.Raw, MaterialForm.Finished, QualityStatus.Qualified, false)]
    // 半成品库：仅半成品，质量不限（逻辑与荒管库一致）
    [InlineData(WarehouseCodes.SemiFinished, MaterialForm.SemiFinished, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.SemiFinished, MaterialForm.SemiFinished, QualityStatus.Defect, true)]
    [InlineData(WarehouseCodes.SemiFinished, MaterialForm.RoughTube, QualityStatus.Qualified, false)]
    // 外来成品待检区 / 订单成品区 / 备料成品区：成品管 + 合格
    [InlineData(WarehouseCodes.ExternalFinished, MaterialForm.Finished, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.ExternalFinished, MaterialForm.Finished, QualityStatus.Defect, false)]
    [InlineData(WarehouseCodes.ExternalFinished, MaterialForm.RoughTube, QualityStatus.Qualified, false)]
    [InlineData(WarehouseCodes.FinishedGoods, MaterialForm.Finished, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.FinishedGoods, MaterialForm.Finished, QualityStatus.Defect, false)]
    [InlineData(WarehouseCodes.FinishedGoods, MaterialForm.RoughTube, QualityStatus.Qualified, false)]
    [InlineData(WarehouseCodes.FinishedStock, MaterialForm.Finished, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.FinishedStock, MaterialForm.Finished, QualityStatus.Scrap, false)]
    // 余料库：只认余料，质量不限
    [InlineData(WarehouseCodes.WorkInProgress, MaterialForm.Surplus, QualityStatus.Qualified, true)]
    [InlineData(WarehouseCodes.WorkInProgress, MaterialForm.Finished, QualityStatus.Qualified, false)]
    // 成品不合格区：成品管 + 次品 / 报废
    [InlineData(WarehouseCodes.Defect, MaterialForm.Finished, QualityStatus.Defect, true)]
    [InlineData(WarehouseCodes.Defect, MaterialForm.Finished, QualityStatus.Scrap, true)]
    [InlineData(WarehouseCodes.Defect, MaterialForm.Finished, QualityStatus.Qualified, false)]
    public void IsAllowedDimension_按形态与质量判定(
        string warehouseCode, MaterialForm form, QualityStatus quality, bool expected)
    {
        WarehouseMaterialDimensions.IsAllowedDimension(warehouseCode, form, quality)
            .Should().Be(expected);
    }

    [Theory]
    // 外来成品待检区：允许 外购 / 委外制成品 / 其它（2026-11-27 禁用委外穿孔）
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.Purchase, true)]
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.Subcontract, false)]
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.SubcontractManufacturing, true)]
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.Other, true)]
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.InspectionInbound, false)]
    [InlineData(WarehouseCodes.ExternalFinished, InboundSourceKeys.ProductionInbound, false)]
    // 订单成品区：允许 检验 / 其它（2026-11-27 启用「其它」）；备料成品区：允许 检验 / 其它
    [InlineData(WarehouseCodes.FinishedGoods, InboundSourceKeys.InspectionInbound, true)]
    [InlineData(WarehouseCodes.FinishedGoods, InboundSourceKeys.Other, true)]
    [InlineData(WarehouseCodes.FinishedGoods, InboundSourceKeys.Purchase, false)]
    [InlineData(WarehouseCodes.FinishedGoods, InboundSourceKeys.Subcontract, false)]
    [InlineData(WarehouseCodes.FinishedStock, InboundSourceKeys.InspectionInbound, true)]
    [InlineData(WarehouseCodes.FinishedStock, InboundSourceKeys.Purchase, false)]
    // 圆棒库：允许 外购 / 委外穿孔 / 委外制成品 / 其它（2026-11-27 启用委外制成品；2026-12-07 委外穿孔放开圆棒库）
    [InlineData(WarehouseCodes.RoundBar, InboundSourceKeys.Purchase, true)]
    [InlineData(WarehouseCodes.RoundBar, InboundSourceKeys.Subcontract, true)]
    [InlineData(WarehouseCodes.RoundBar, InboundSourceKeys.SubcontractManufacturing, true)]
    [InlineData(WarehouseCodes.RoundBar, InboundSourceKeys.Other, true)]
    // 余料库：允许 生产 / 检验 / 委外制成品 / 其它
    [InlineData(WarehouseCodes.WorkInProgress, InboundSourceKeys.ProductionInbound, true)]
    [InlineData(WarehouseCodes.WorkInProgress, InboundSourceKeys.InspectionInbound, true)]
    [InlineData(WarehouseCodes.WorkInProgress, InboundSourceKeys.SubcontractManufacturing, true)]
    [InlineData(WarehouseCodes.WorkInProgress, InboundSourceKeys.Purchase, false)]
    // 成品不合格区：允许 检验 / 生产 / 委外制成品 / 其它（2026-11-27 启用委外制成品）
    [InlineData(WarehouseCodes.Defect, InboundSourceKeys.InspectionInbound, true)]
    [InlineData(WarehouseCodes.Defect, InboundSourceKeys.ProductionInbound, true)]
    [InlineData(WarehouseCodes.Defect, InboundSourceKeys.SubcontractManufacturing, true)]
    [InlineData(WarehouseCodes.Defect, InboundSourceKeys.Subcontract, false)]
    // 荒管库：来源不限
    [InlineData(WarehouseCodes.Raw, InboundSourceKeys.Purchase, true)]
    [InlineData(WarehouseCodes.Raw, InboundSourceKeys.ProductionInbound, true)]
    // 半成品库：允许 外购 / 委外制成品 / 生产 / 检验 / 其它（2026-11-27 禁用委外穿孔）
    [InlineData(WarehouseCodes.SemiFinished, InboundSourceKeys.Purchase, true)]
    [InlineData(WarehouseCodes.SemiFinished, InboundSourceKeys.SubcontractManufacturing, true)]
    [InlineData(WarehouseCodes.SemiFinished, InboundSourceKeys.ProductionInbound, true)]
    [InlineData(WarehouseCodes.SemiFinished, InboundSourceKeys.Subcontract, false)]
    public void IsAllowedDimension_按入库来源判定(
        string warehouseCode, string source, bool expected)
    {
        var form = WarehouseMaterialDimensions.WarehouseAllowedDimensions[warehouseCode].Forms!.First();
        var quality = WarehouseMaterialDimensions.WarehouseAllowedDimensions[warehouseCode].Qualities?.First()
                      ?? QualityStatus.Qualified;

        WarehouseMaterialDimensions.IsAllowedDimension(warehouseCode, form, quality, source)
            .Should().Be(expected);
    }

    [Fact]
    public void IsAllowedDimension_形态或质量为空时不通过有规则的仓库()
    {
        WarehouseMaterialDimensions.IsAllowedDimension(WarehouseCodes.FinishedGoods, null, QualityStatus.Qualified)
            .Should().BeFalse();
        WarehouseMaterialDimensions.IsAllowedDimension(WarehouseCodes.FinishedGoods, MaterialForm.Finished, null)
            .Should().BeFalse();
    }
}
