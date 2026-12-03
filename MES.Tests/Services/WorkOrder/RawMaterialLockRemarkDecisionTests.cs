using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 原锁类型三档判定（2026-11-13 判据由「用料计划状态」改为「估算用料状态」）：
/// ① 工单投料状态 ≥ 2（满足/超量）→ 质量补料；
/// ② 否则 估算用料状态 ≥ 2（满足/超量）→ 执行用料；
/// ③ 否则（估算用料状态 0/1）→ 完善用料。
/// 判定方法为 <c>WorkOrderExecutionService.BuildRawMaterialLockRemark</c>（private static，全量/增量两路径共用）。
/// </summary>
public class RawMaterialLockRemarkDecisionTests
{
    private static string? Invoke(int inputStatus, int estimatedInputStatus)
    {
        var method = typeof(MES.Services.WorkOrder.WorkOrderExecutionService)
            .GetMethod("BuildRawMaterialLockRemark",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        method.Should().NotBeNull("BuildRawMaterialLockRemark 应存在（原锁类型三档判定唯一出口）");
        return (string?)method!.Invoke(null, new object[] { inputStatus, estimatedInputStatus });
    }

    [Theory]
    [InlineData(2, 0)]   // 投料满足（估算用料未计划）→ 仍是质量补料
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 0)]   // 投料超量
    [InlineData(3, 3)]
    public void 投料满足或超量_一律质量补料(int inputStatus, int estimatedInputStatus)
    {
        Invoke(inputStatus, estimatedInputStatus)
            .Should().Be(RawMaterialLockRemarkKeys.QualityReplenish);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    public void 投料未满足且估算用料满足或超量_执行用料(int inputStatus, int estimatedInputStatus)
    {
        Invoke(inputStatus, estimatedInputStatus)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void 投料未满足且估算用料未计划或部分_完善用料(int inputStatus, int estimatedInputStatus)
    {
        Invoke(inputStatus, estimatedInputStatus)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
    }

    /// <summary>
    /// 防回退护栏：判据是「估算用料状态」而非「用料计划状态」——
    /// 旧口径（用料计划状态 ∈ {满足, 超量} → 执行用料）下，本组数据会落到执行档，新口径必须落完善档。
    /// </summary>
    [Fact]
    public void 判据为估算用料状态_不是用料计划状态()
    {
        // 估算用料状态 = 0（未计划）→ 即便用料计划状态为「满足」也不得判为执行用料
        Invoke(1, 0).Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        // 估算用料状态 = 2（满足）→ 即便用料计划状态为「未计划」也应判为执行用料
        Invoke(1, 2).Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
    }
}
