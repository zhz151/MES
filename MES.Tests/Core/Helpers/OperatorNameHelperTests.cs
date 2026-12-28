using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 操作人显示串 拆分/解析/格式化 纯函数测试。
/// </summary>
public class OperatorNameHelperTests
{
    // ==================== Split ====================

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Split_空串返回空列表(string? text)
    {
        OperatorNameHelper.Split(text).Should().BeEmpty();
    }

    [Fact]
    public void Split_混合分隔符正确拆分()
    {
        OperatorNameHelper.Split("张三、李四,王五，赵六")
            .Should().Equal("张三", "李四", "王五", "赵六");
    }

    [Fact]
    public void Split_剔除空白段与首尾空白()
    {
        OperatorNameHelper.Split("张三、、,李四 ， 王五 ")
            .Should().Equal("张三", "李四", "王五");
    }

    // ==================== TryParseSegment ====================

    [Fact]
    public void TryParseSegment_含工号解析出姓名与工号()
    {
        OperatorNameHelper.TryParseSegment("张三(1001)", out var name, out var code).Should().BeTrue();
        name.Should().Be("张三");
        code.Should().Be("1001");
    }

    [Fact]
    public void TryParseSegment_纯姓名工号为null()
    {
        OperatorNameHelper.TryParseSegment("张三", out var name, out var code).Should().BeTrue();
        name.Should().Be("张三");
        code.Should().BeNull();
    }

    [Fact]
    public void TryParseSegment_全角括号按纯姓名处理()
    {
        // 全角括号「（）」不匹配半角正则 → 整段按纯姓名
        OperatorNameHelper.TryParseSegment("张三（1001）", out var name, out var code).Should().BeTrue();
        name.Should().Be("张三（1001）");
        code.Should().BeNull();
    }

    [Fact]
    public void TryParseSegment_首尾空格被剔除()
    {
        OperatorNameHelper.TryParseSegment(" 张三(1001) ", out var name, out var code).Should().BeTrue();
        name.Should().Be("张三");
        code.Should().Be("1001");
    }

    [Fact]
    public void TryParseSegment_空白段返回false()
    {
        OperatorNameHelper.TryParseSegment("   ", out _, out _).Should().BeFalse();
    }

    // ==================== Format ====================

    [Fact]
    public void Format_拼接姓名与工号()
    {
        OperatorNameHelper.Format("张三", "1001").Should().Be("张三(1001)");
    }

}
