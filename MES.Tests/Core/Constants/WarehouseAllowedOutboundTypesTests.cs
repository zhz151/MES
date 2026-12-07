using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Tests;

/// <summary>
/// 各仓库允许的出库类型白名单护栏（2026-11-27 建；2026-12-07 外来成品待检区放开委外制成品出库）。
/// </summary>
public class WarehouseAllowedOutboundTypesTests
{
    [Fact]
    public void 外来成品待检区_允许委外制成品出库()
    {
        WarehouseAllowedOutboundTypes.IsAllowed(WarehouseCodes.ExternalFinished, OutboundType.SubcontractManufacturingOut)
            .Should().BeTrue();
        WarehouseAllowedOutboundTypes.GetAllowed(WarehouseCodes.ExternalFinished)
            .Should().Contain(OutboundType.SubcontractManufacturingOut);
    }

    [Fact]
    public void 外来成品待检区_仍不允许销售出库与委外穿孔与退货出库()
    {
        WarehouseAllowedOutboundTypes.IsAllowed(WarehouseCodes.ExternalFinished, OutboundType.SalesOut).Should().BeFalse();
        WarehouseAllowedOutboundTypes.IsAllowed(WarehouseCodes.ExternalFinished, OutboundType.SubcontractOut).Should().BeFalse();
        WarehouseAllowedOutboundTypes.IsAllowed(WarehouseCodes.ExternalFinished, OutboundType.ReturnOut).Should().BeFalse();
    }

    [Fact]
    public void 未知仓库_不校验且返回全部出库类型()
    {
        WarehouseAllowedOutboundTypes.IsKnown("NOT_EXISTS").Should().BeFalse();
        WarehouseAllowedOutboundTypes.IsAllowed("NOT_EXISTS", OutboundType.SalesOut).Should().BeTrue();
        WarehouseAllowedOutboundTypes.GetAllowed("NOT_EXISTS")
            .Should().BeEquivalentTo(Enum.GetValues<OutboundType>());
    }
}
