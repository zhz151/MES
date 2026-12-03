using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 工厂牌号替代（高代低）单一出口测试：候选集拼装与可替代校验同源。
/// 用料计划「可用料 / 改制可用料」两处筛选共用 <see cref="GradeSubstitutes.GetEligibleGrades"/>。
/// </summary>
public class GradeSubstitutesTests
{
    [Fact]
    public void GetEligibleGrades_无替代映射_仅含工单牌号本身()
    {
        GradeSubstitutes.GetEligibleGrades("Q345B").Should().Equal("Q345B");
    }

    [Fact]
    public void GetEligibleGrades_有高级替代_含工单牌号与高级牌号()
    {
        GradeSubstitutes.GetEligibleGrades("30400").Should().Equal("30400", "304L0");
    }

    [Fact]
    public void GetEligibleGrades_高级牌号作基准_不纳入低级牌号()
    {
        // 304L0 是高级，Mapping 无该键 → 候选集只有它自己，低级 30400 不会被纳入
        var grades = GradeSubstitutes.GetEligibleGrades("304L0");

        grades.Should().Equal("304L0");
        grades.Should().NotContain("30400");
    }

    [Fact]
    public void GetEligibleGrades_牌号为空_返回空集()
    {
        GradeSubstitutes.GetEligibleGrades(null).Should().BeEmpty();
        GradeSubstitutes.GetEligibleGrades("  ").Should().BeEmpty();
    }

    [Fact]
    public void IsSubstitutable_与候选集口径一致()
    {
        GradeSubstitutes.IsSubstitutable("30400", "304L0").Should().BeTrue();   // 高代低放行
        GradeSubstitutes.IsSubstitutable("304L0", "30400").Should().BeFalse();  // 低代高拒绝
        GradeSubstitutes.IsSubstitutable("30400", "30400").Should().BeTrue();   // 一致放行
        GradeSubstitutes.IsSubstitutable("30400", null).Should().BeTrue();      // 任一为空放行
    }
}
