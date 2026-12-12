using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Core.Models;
using MES.Blazor.Pages.Equipment;
using MES.Blazor.Services;
using MES.Core.DTOs.Equipment;
using MES.Core.Enums;

namespace MES.Tests.Components;

public class RepairOrdersTests : TestBase
{
    public RepairOrdersTests()
    {
        // 页头编辑态维修人下拉依赖 EmployeeService（2026-12-12 补注册，原测试漏挂导致本类全部渲染失败）
        RegisterServices(typeof(RepairOrderService), typeof(EmployeeService));
        ConfigureEmptyResponse("/api/repair-order/list");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<RepairOrders>();
        cut.Markup.Should().Contain("维修记录");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<RepairOrders>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Theory]
    [InlineData(RepairPriority.Normal, "普通")]
    [InlineData(RepairPriority.Urgent, "紧急")]
    [InlineData(RepairPriority.Emergency, "特急")]
    public void PriorityColumn_DisplaysCorrectText(RepairPriority priority, string expectedText)
    {
        ConfigureListResponse(priority, RepairOrderStatus.Pending);
        var cut = Ctx.RenderComponent<CascadingAuthenticationState>(p =>
            p.AddChildContent<RepairOrders>());
        cut.WaitForState(() => cut.Markup.Contains(expectedText));
        cut.Markup.Should().Contain(expectedText);
    }

    [Theory]
    [InlineData(RepairOrderStatus.Pending, "待维修")]
    [InlineData(RepairOrderStatus.InProgress, "维修中")]
    [InlineData(RepairOrderStatus.Completed, "完成")]
    public void StatusColumn_DisplaysCorrectText(RepairOrderStatus status, string expectedText)
    {
        ConfigureListResponse(RepairPriority.Normal, status);
        var cut = Ctx.RenderComponent<CascadingAuthenticationState>(p =>
            p.AddChildContent<RepairOrders>());
        cut.WaitForState(() => cut.Markup.Contains(expectedText));
        cut.Markup.Should().Contain(expectedText);
    }

    [Fact]
    public void InlineEdit_Save_RepairContent_SendsNewValueInPutBody()
    {
        ConfigureResponse("/api/repair-order/list", new ApiResponse<PagedResult<RepairOrderListDto>>
        {
            Success = true,
            Code = 200,
            Data = new PagedResult<RepairOrderListDto>
            {
                Items = new List<RepairOrderListDto>
                {
                    new()
                    {
                        Id = 1,
                        RepairOrderNo = "RO-001",
                        EquipmentName = "设备A",
                        EquipmentLocation = "一号车间",
                        EquipmentCode = "EQ-1",
                        FaultDescription = "测试故障",
                        Priority = RepairPriority.Normal,
                        RepairStatus = RepairOrderStatus.Pending,
                        ReportPerson = "张三",
                        ReportTime = new DateTime(2026, 12, 1, 8, 0, 0),
                        AcceptPerson = "李四",
                        RepairContent = "旧内容"
                    }
                },
                TotalCount = 1,
                PageIndex = 1,
                PageSize = 10
            }
        });
        ConfigureResponse("/api/repair-order/1",
            new ApiResponse<RepairOrderListDto> { Success = true, Code = 200, Data = new() { Id = 1, RepairOrderNo = "RO-001" } },
            "PUT");

        var cut = RenderPage<RepairOrders>();
        cut.WaitForState(() => cut.Markup.Contains("RO-001"), TimeSpan.FromSeconds(5));

        // 进入编辑态
        cut.FindAll("button").First(b => b.GetAttribute("title") == "编辑").Click();
        cut.WaitForState(() => cut.FindAll("button").Any(b => b.GetAttribute("title") == "保存"), TimeSpan.FromSeconds(5));

        // 文本字段（含页首搜索框）：从末尾数 = 故障描述/报修时间/开始时间/完成时间/维修内容
        var textFields = cut.FindComponents<MudTextField<string>>();
        textFields[^3].Find("input").Change("2026-12-02 09:30");   // 开始时间
        textFields[^2].Find("input").Change("2026-12-02 11:45");   // 完成时间
        textFields[^1].Find("input").Change("新维修内容XYZ");       // 维修内容

        // 保存
        cut.FindAll("button").First(b => b.GetAttribute("title") == "保存").Click();
        cut.WaitForState(() => HttpHandler.CapturedRequests.Any(r => r.Method == "PUT"), TimeSpan.FromSeconds(5));

        var put = HttpHandler.CapturedRequests.Single(r => r.Method == "PUT");
        put.Path.Should().Be("/api/repair-order/1");

        using var doc = System.Text.Json.JsonDocument.Parse(put.Body);
        var root = doc.RootElement;
        root.GetProperty("repairStartTime").GetString().Should().Be("2026-12-02T09:30:00");
        root.GetProperty("repairEndTime").GetString().Should().Be("2026-12-02T11:45:00");
        root.GetProperty("repairContent").GetString().Should().Be("新维修内容XYZ");
    }

    private void ConfigureListResponse(RepairPriority priority, RepairOrderStatus repairStatus)
    {
        ConfigureEmptyResponse("/api/repair-order/list");
        var pagedResult = new PagedResult<RepairOrderListDto>
        {
            Items = new List<RepairOrderListDto>
            {
                new()
                {
                    Id = 1,
                    RepairOrderNo = "RO-001",
                    EquipmentName = "设备A",
                    FaultDescription = "测试故障",
                    Priority = priority,
                    RepairStatus = repairStatus,
                    ReportPerson = "张三",
                    ReportTime = DateTime.Now
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/repair-order/list", new ApiResponse<PagedResult<RepairOrderListDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
