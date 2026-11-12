using FluentAssertions;
using MES.Core.DTOs.Configuration;
using MES.Core.Helpers;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 操作人候选「生产工段 + 生产模式」双条件匹配纯函数测试（扫码端与 PC 手工录入端共享）。
/// </summary>
public class OperatorMatchHelperTests
{
    private static EmployeeDto Emp(string? sectionName = null, string? groupName = null) => new()
    {
        Id = 1,
        Code = "1001",
        Name = "张三",
        SectionName = sectionName,
        GroupName = groupName,
        IsActive = true
    };

    // ==================== MatchesSection ====================

    [Fact]
    public void MatchesSection_单工段命中()
    {
        OperatorMatchHelper.MatchesSection(Emp("CutToLength"), "CutToLength").Should().BeTrue();
    }

    [Fact]
    public void MatchesSection_多工段逗号串任一命中()
    {
        OperatorMatchHelper.MatchesSection(Emp("CutToLength,Pickle"), "Pickle").Should().BeTrue();
    }

    [Fact]
    public void MatchesSection_不命中()
    {
        OperatorMatchHelper.MatchesSection(Emp("CutToLength"), "Pickle").Should().BeFalse();
    }

    [Fact]
    public void MatchesSection_员工未配工段不匹配()
    {
        OperatorMatchHelper.MatchesSection(Emp(null), "CutToLength").Should().BeFalse();
    }

    [Fact]
    public void MatchesSection_大小写不敏感()
    {
        OperatorMatchHelper.MatchesSection(Emp("ColdRolling"), "coldrolling").Should().BeTrue();
    }

    [Fact]
    public void MatchesSection_目标工段为空不匹配()
    {
        // MatchesSection 只在目标工段非空时被调用（GetRowOperatorOptions 空工段外层通配）
        OperatorMatchHelper.MatchesSection(Emp("CutToLength"), null).Should().BeFalse();
    }

    [Fact]
    public void MatchesSection_逗号串剔除空段与首尾空白()
    {
        OperatorMatchHelper.MatchesSection(Emp(" CutToLength ,, Pickle "), "Pickle").Should().BeTrue();
        OperatorMatchHelper.MatchesSection(Emp(" CutToLength ,, "), "Pickle").Should().BeFalse();
    }

    // ==================== MatchesProcessGroup ====================

    [Fact]
    public void MatchesProcessGroup_员工生产模式为空_通配()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", null), "ColdRoll60").Should().BeTrue();
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "   "), "ColdRoll60").Should().BeTrue();
    }

    [Fact]
    public void MatchesProcessGroup_生产模式命中()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "ColdRoll60"), "ColdRoll60").Should().BeTrue();
    }

    [Fact]
    public void MatchesProcessGroup_多生产模式逗号串任一命中()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "ColdRoll60,ColdRoll80"), "ColdRoll80").Should().BeTrue();
    }

    [Fact]
    public void MatchesProcessGroup_不命中()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "ColdRoll60"), "Piercing").Should().BeFalse();
    }

    [Fact]
    public void MatchesProcessGroup_大小写不敏感()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "ColdRoll60"), "coldroll60").Should().BeTrue();
    }

    [Fact]
    public void MatchesProcessGroup_目标生产模式为空_仅空生产模式通配()
    {
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", null), null).Should().BeTrue();
        OperatorMatchHelper.MatchesProcessGroup(Emp("CutToLength", "ColdRoll60"), null).Should().BeFalse();
    }
}
