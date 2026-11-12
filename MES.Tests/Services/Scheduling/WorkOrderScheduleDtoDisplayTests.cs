using FluentAssertions;
using MES.Core.DTOs.Scheduling;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 计划排程 DTO 的档位显示出口测试。
/// 2026-11-04 由 <c>IntStatusDisplayHelperTests</c> 迁出：该用例借用排程 DTO 作载体，
/// 属计划排程域，剥离后核心显示出口测试不再引用排程命名空间。
/// </summary>
public class WorkOrderScheduleDtoDisplayTests
{
    [Fact]
    public void WorkOrderScheduleDto_ScheduleStageText_走Helper()
    {
        var dto = new WorkOrderScheduleDto { ScheduleStage = 4 };
        dto.ScheduleStageText.Should().Be(IntStatusDisplayHelper.GetScheduleStageText(4));
    }
}
