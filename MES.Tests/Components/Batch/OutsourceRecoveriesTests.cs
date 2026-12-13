using Bunit;
using FluentAssertions;
using MES.Core.Models;
using MES.Blazor.Pages.Batches;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;

namespace MES.Tests.Components;

public class OutsourceRecoveriesTests : TestBase
{
    public OutsourceRecoveriesTests()
    {
        // EmployeeService：页面操作人下拉依赖（HEAD 已注入但测试漏注册）
        // OrderProgressService：列表内 ProgressLink 组件依赖（批次/工单/订单进度弹窗）
        RegisterServices(typeof(SectionOutsourceService), typeof(EmployeeService), typeof(OrderProgressService));
        ConfigureEmptyResponse("/api/section-outsource/recoveries/list");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<OutsourceRecoveries>();
        cut.Markup.Should().Contain("委外回收");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<OutsourceRecoveries>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void Render_DisplaysData()
    {
        ConfigureListResponse();
        var cut = RenderPage<OutsourceRecoveries>();
        cut.WaitForState(() => cut.Markup.Contains("BATCH-OR-001"));
        cut.Markup.Should().Contain("BATCH-OR-001");
    }

    private void ConfigureListResponse()
    {
        ConfigureEmptyResponse("/api/section-outsource/recoveries/list");
        var pagedResult = new PagedResult<OutsourceRecoveryDto>
        {
            Items = new List<OutsourceRecoveryDto>
            {
                new()
                {
                    Id = 1,
                    SectionOutsourceId = 1,
                    ProductionBatchNo = "BATCH-OR-001",
                    RecoveryDate = DateTime.Today,
                    RecoveryQuantity = 80,
                    RecoveryWeight = 3000m,
                    OutsourceVendor = "测试供应商",
                    ProcessName = "60冷轧"
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/section-outsource/recoveries/list", new ApiResponse<PagedResult<OutsourceRecoveryDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
