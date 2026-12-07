using FluentAssertions;
using MES.Core.DTOs.WorkOrder;

namespace MES.Tests;

/// <summary>
/// 工单执行状况 DTO「有效委外制成比」计算口径测试（2026-12-08 单值化）。
/// 有效委外制成比 = 生产侧 <see cref="WorkOrderExecutionSummaryDto.SubProdMadeRatio"/>
///               ?? 检验侧 <see cref="WorkOrderExecutionSummaryDto.SubInspMadeRatio"/>（生产侧优先）。
/// 完成态「实际回收合格量替换计划量」已在服务端落库时写入，DTO 只做单值回退。
/// </summary>
public class WorkOrderExecutionSummaryDtoTests
{
    [Fact]
    public void 生产侧存在_取生产侧()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = 80m,
            SubInspMadeRatio = 60m
        };

        dto.EffectiveSubProdMadeRatio.Should().Be(80m);
    }

    [Fact]
    public void 无生产侧_回退检验侧()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = null,
            SubInspMadeRatio = 60m
        };

        dto.EffectiveSubProdMadeRatio.Should().Be(60m);
    }

    [Fact]
    public void 两侧皆无_为空()
    {
        var dto = new WorkOrderExecutionSummaryDto
        {
            SubProdMadeRatio = null,
            SubInspMadeRatio = null
        };

        dto.EffectiveSubProdMadeRatio.Should().BeNull();
    }

    [Fact]
    public void 估算投料总比_计入委外制成比一次()
    {
        // F=40 + 委外制成比 60 = 100（不再有开卡/未开卡两段）
        var dto = new WorkOrderExecutionSummaryDto
        {
            FlowOutputRatio = 40m,
            SubProdMadeRatio = 60m,
            TotalQuantity = 100,
            LengthStatus = MES.Core.Enums.LengthStatus.Fixed
        };

        dto.EstimatedInputRatio.Should().Be(100m);
    }
}
