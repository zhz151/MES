using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Api.Controllers.Infrastructure;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Shared.Constants;
using System.Reflection;

namespace MES.Tests;

/// <summary>
/// 操作日志查询 Controller 测试（参数转发 / 响应包装 / 授权策略）
/// </summary>
public class OperationLogControllerTests
{
    [Fact]
    public async Task GetPaged_转发全部查询参数并返回成功包装()
    {
        var service = new Mock<IOperationLogService>();
        var from = new DateTime(2026, 12, 1);
        var to = new DateTime(2026, 12, 25);
        var expected = new PagedResult<OperationLogDto>
        {
            Items = new List<OperationLogDto>
            {
                new() { Id = 1, Module = "Batch", EntityNo = "B001", OperationType = "创建", OperatorName = "zhangsan（张三）" }
            },
            TotalCount = 1,
            PageIndex = 2,
            PageSize = 50
        };
        service.Setup(x => x.GetPagedAsync(2, 50, "kw", "Batch", "创建", from, to, false))
            .ReturnsAsync(expected);
        var controller = new OperationLogController(service.Object);

        var action = await controller.GetPaged(2, 50, "kw", "Batch", "创建", from, to, false);

        var ok = action.Result.Should().BeOfType<OkObjectResult>().Subject;
        var resp = ok.Value.Should().BeOfType<ApiResponse<PagedResult<OperationLogDto>>>().Subject;
        resp.Success.Should().BeTrue();
        resp.Data.Should().NotBeNull();
        resp.Data!.TotalCount.Should().Be(1);
        resp.Data.Items.Single().OperatorName.Should().Be("zhangsan（张三）");
        service.VerifyAll();
    }

    [Fact]
    public void Controller_授权策略为UserView()
    {
        var attr = typeof(OperationLogController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>()
            .Single();
        attr.Roles.Should().Be(Roles.Policies.UserView);
    }
}
