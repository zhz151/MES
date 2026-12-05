using FluentAssertions;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;

namespace MES.Tests;

/// <summary>
/// 工单执行状况 DTO「未开卡委外制成比」计算口径测试（2026-11-26）。
/// 有效委外制成比按回收状态二分：未结束用计划目标量、已结束用实际回收量；
/// 再减「开卡委外制成比」（生产侧委外回厂批被本厂生产批次领用的量，SubProdOpenedMadeRatio）并钳制 ≥ 0。
/// ⚠️ 被减数是开卡委外制成比而非整体工单流转比——后者含纯自产产出，用它减会导致混合工单低估。
/// </summary>
public class WorkOrderExecutionSummaryDtoTests
{
    [Fact]
    public void 无委外制成品单_为空返回null()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = null,
            SubProdRecoveryStatus = SubcontractOrderStatus.Completed,
            SubProdOpenedMadeRatio = 30m
        };

        dto.SubProdUnopenedMadeRatio.Should().BeNull();
    }

    [Fact]
    public void 回收未结束_用计划目标量减开卡比()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 120m,
            SubProdRecoveryStatus = SubcontractOrderStatus.PartialReturned,
            SubProdRecoveredQty = 1,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed,
            SubProdOpenedMadeRatio = 30m
        };

        dto.SubProdUnopenedMadeRatio.Should().Be(90m);
    }

    [Fact]
    public void 已完成_定尺_用实际回收支比替换计划量()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 100m,
            SubProdRecoveryStatus = SubcontractOrderStatus.Completed,
            SubProdRecoveredQty = 95,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed,
            SubProdOpenedMadeRatio = 40m
        };

        // 实际回收比 = 95 ÷ 100 × 100 = 95；95 − 40 = 55
        dto.SubProdUnopenedMadeRatio.Should().Be(55m);
    }

    [Fact]
    public void 已完成_非定尺_用实际回收重比替换计划量()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 100m,
            SubProdRecoveryStatus = SubcontractOrderStatus.Completed,
            SubProdRecoveredWeight = 9500m,
            TotalWeight = 10000m,
            LengthStatus = LengthStatus.NonFixed,
            SubProdOpenedMadeRatio = 40m
        };

        // 实际回收比 = 9500 ÷ 10000 × 100 = 95；95 − 40 = 55
        dto.SubProdUnopenedMadeRatio.Should().Be(55m);
    }

    [Fact]
    public void 超量回收_视同回收已结束_用实际回收量()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 100m,
            SubProdRecoveryStatus = SubcontractOrderStatus.OverReceived,
            SubProdRecoveredQty = 105,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed,
            SubProdOpenedMadeRatio = 50m
        };

        // 实际回收比 = 105；105 − 50 = 55
        dto.SubProdUnopenedMadeRatio.Should().Be(55m);
    }

    [Fact]
    public void 开卡比大于有效制成比_钳制为零()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 100m,
            SubProdRecoveryStatus = SubcontractOrderStatus.Completed,
            SubProdRecoveredQty = 80,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed,
            SubProdOpenedMadeRatio = 120m
        };

        dto.SubProdUnopenedMadeRatio.Should().Be(0m);
    }

    [Fact]
    public void 已完成但回收量缺失_实际比记零_经钳制仍为零()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 100m,
            SubProdRecoveryStatus = SubcontractOrderStatus.Completed,
            SubProdRecoveredQty = null,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed,
            SubProdOpenedMadeRatio = 10m
        };

        dto.SubProdUnopenedMadeRatio.Should().Be(0m);
    }

    [Fact]
    public void 混合工单_自产流转比高但委外未开卡_未开卡比不被自产侵蚀()
    {
        // 委外目标 60%，委外回厂尚未开卡（开卡委外制成比 0），但自产已流转 40%（FlowOutputRatio=40）。
        // 被减数取「开卡委外制成比 0」→ 未开卡 = 60 − 0 = 60（若误用整体流转比 40 会得 20，把自产 40 减掉=低估）。
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 60m,
            SubProdRecoveryStatus = SubcontractOrderStatus.PartialReturned,
            SubProdOpenedMadeRatio = 0m,
            FlowOutputRatio = 40m,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed
        };

        dto.SubProdUnopenedMadeRatio.Should().Be(60m);
    }

    [Fact]
    public void 混合工单_委外已回厂开卡_只减开卡部分_自产与委外各计一次()
    {
        // 委外目标 60%、已回厂开卡 25%（开卡委外制成比 25）；自产已流转 30%（FlowOutputRatio=30）。
        // 未开卡 = 60 − 25 = 35（委外仅计未开卡的 35），自产 30 留在 A 中 → 合计不重复、不遗漏。
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 60m,
            SubProdRecoveryStatus = SubcontractOrderStatus.PartialReturned,
            SubProdOpenedMadeRatio = 25m,
            FlowOutputRatio = 30m,
            TotalQuantity = 100,
            LengthStatus = LengthStatus.Fixed
        };

        dto.SubProdUnopenedMadeRatio.Should().Be(35m);
    }
}
