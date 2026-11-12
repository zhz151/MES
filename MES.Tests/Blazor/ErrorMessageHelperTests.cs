using System.Text.Json;
using FluentAssertions;
using MES.Blazor;

namespace MES.Tests;

/// <summary>
/// 前端异常提示中文化（2026-11-06）：用户要求「所有的前端验证警告提示均需用中文表述」。
/// 核心纪律：后端业务异常已是中文 → 必须原样显示；纯英文的技术异常 → 必须翻译成中文可读提示。
/// </summary>
public class ErrorMessageHelperTests
{
    [Fact]
    public void ToChinese_业务异常中文消息_原样返回()
    {
        var ex = new InvalidOperationException("生产批次不存在 (Id=1)");

        ErrorMessageHelper.ToChinese(ex).Should().Be("生产批次不存在 (Id=1)");
    }

    [Fact]
    public void ToChinese_外层英文内层中文_取内层中文消息()
    {
        var ex = new Exception(
            "An error occurred while saving the entity changes.",
            new InvalidOperationException("该批次已存在相同挂牌号，请修改后重试。"));

        ErrorMessageHelper.ToChinese(ex).Should().Be("该批次已存在相同挂牌号，请修改后重试。");
    }

    [Fact]
    public void ToChinese_网络异常_翻译为中文()
    {
        var ex = new HttpRequestException("An error occurred while sending the request.");

        ErrorMessageHelper.ToChinese(ex).Should().Contain("网络连接失败");
    }

    [Fact]
    public void ToChinese_请求超时_翻译为中文()
    {
        var ex = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

        ErrorMessageHelper.ToChinese(ex).Should().Contain("请求超时");
    }

    [Fact]
    public void ToChinese_返回数据格式异常_翻译为中文()
    {
        var ex = new JsonException("The JSON value could not be converted to System.Int32.");

        ErrorMessageHelper.ToChinese(ex).Should().Contain("返回数据格式");
    }

    [Fact]
    public void ToChinese_未知英文异常_返回中文兜底提示()
    {
        var ex = new Exception("Object reference not set to an instance of an object.");

        var message = ErrorMessageHelper.ToChinese(ex);

        message.Should().Be("系统处理异常，请稍后重试。");
        message.Should().NotContain("Object reference");
    }

    [Fact]
    public void ToChinese_空异常_返回中文提示()
    {
        ErrorMessageHelper.ToChinese(null).Should().Be("操作失败，请稍后重试。");
    }
}
