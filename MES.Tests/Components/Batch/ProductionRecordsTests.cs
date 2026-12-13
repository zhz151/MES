using Bunit;
using FluentAssertions;
using MES.Core.Models;
using MES.Blazor.Pages.Batches;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;

namespace MES.Tests.Components;

public class ProductionRecordsTests : TestBase
{
    public ProductionRecordsTests()
    {
        // EquipmentService：页面生产设备下拉依赖（HEAD 已注入但测试漏注册）
        // OrderProgressService：列表内 ProgressLink 组件依赖（批次/工单/订单进度弹窗）
        RegisterServices(typeof(ProductionRecordService), typeof(ProductionSummaryService), typeof(EmployeeService), typeof(EquipmentService), typeof(OrderProgressService));
        ConfigureEmptyResponse("/api/production-record/all/records");
        // 操作人下拉候选（EmployeeService）——返回空列表，避免渲染时 NRE
        ConfigureEmptyResponse("/api/employee/list");
        // 月度/近日生产量汇总（ProductionSummaryService）——返回空列表，避免渲染时 NRE
        ConfigureResponse("/api/production-summary/recent", new ApiResponse<List<BatchPlanSummaryRowDto>>
        {
            Success = true, Code = 200, Data = new List<BatchPlanSummaryRowDto>()
        });
        ConfigureResponse("/api/production-summary/monthly", new ApiResponse<List<BatchPlanMonthlySummaryRowDto>>
        {
            Success = true, Code = 200, Data = new List<BatchPlanMonthlySummaryRowDto>()
        });
    }

    /// <summary>
    /// 分组标题栏与表头必须逐段对应。
    /// table-nav.js 的 initGroupHeaders 按 th 上连续的 data-group-key 切段，
    /// 再把每段实测宽度依次写回 .col-group-header-item；两边数量/顺序不一致即整条错位。
    /// ⚠️ 每个 th 都必须带 data-group-key：若回退到 CSS 类 col-gN，
    /// 「操作」列（GroupKey=-1）与「酸洗去油完工信息」（GroupKey=5，无 col-gN 类）会被并成一段。
    /// </summary>
    [Fact]
    public void GroupHeaderItems_MatchTableHeaderSegments()
    {
        var cut = RenderPage<ProductionRecords>();
        var keys = cut.FindAll("thead th")
            .Select(t => t.GetAttribute("data-group-key"))
            .ToList();

        keys.Should().OnlyContain(k => !string.IsNullOrEmpty(k));

        var segments = new List<string>();
        foreach (var k in keys)
        {
            if (segments.Count == 0 || segments[^1] != k) segments.Add(k!);
        }

        cut.FindAll(".col-group-header-item").Count.Should().Be(segments.Count);
        segments.Should().Equal("0", "1", "2", "-1", "5", "0");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<ProductionRecords>();
        cut.Markup.Should().Contain("生产记录");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<ProductionRecords>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Theory]
    [InlineData("成品")]
    [InlineData("荒管")]
    [InlineData("在制")]
    public void StatusColumn_DisplaysCorrectText(string productStatus)
    {
        ConfigureListResponse(productStatus);
        var cut = RenderPage<ProductionRecords>();
        cut.WaitForState(() => cut.Markup.Contains(productStatus));
        cut.Markup.Should().Contain(productStatus);
    }

    private void ConfigureListResponse(string productStatus)
    {
        ConfigureEmptyResponse("/api/production-record/all/records");
        var pagedResult = new PagedResult<ProductionRecordDto>
        {
            Items = new List<ProductionRecordDto>
            {
                new()
                {
                    Id = 1,
                    ProductionBatchId = 1,
                    ProcessGroupId = 1,
                    ProcessName = "60冷轧",
                    SectionName = "冷轧车间",
                    SequenceNumber = 1,
                    ExecDate = DateTime.Today,
                    ProductStatus = productStatus
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/production-record/all/records", new ApiResponse<PagedResult<ProductionRecordDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
