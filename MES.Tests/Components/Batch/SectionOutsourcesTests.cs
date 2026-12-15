using Bunit;
using FluentAssertions;
using MES.Core.Models;
using MES.Blazor.Pages.Batches;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;

namespace MES.Tests.Components;

public class SectionOutsourcesTests : TestBase
{
    public SectionOutsourcesTests()
    {
        // EmployeeService：页面操作人下拉依赖（HEAD 已注入但测试漏注册）
        // OrderProgressService：列表内 ProgressLink 组件依赖（批次/工单/订单进度弹窗）
        RegisterServices(typeof(SectionOutsourceService), typeof(OutsourceVendorService), typeof(ProductionRecordService), typeof(BatchService), typeof(EmployeeService), typeof(OrderProgressService));
        ConfigureEmptyResponse("/api/section-outsource/list");
        ConfigureEmptyResponse("/api/section-outsource/recoveries/filter-contexts");
        // 列表行内编辑「委外单位」改从档案 active 下拉（GetActiveAsync）
        ConfigureEmptyResponse("/api/outsource-vendor/active");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<SectionOutsources>();
        cut.Markup.Should().Contain("工段委外");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<SectionOutsources>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Theory]
    [InlineData(SectionOutsourceStatus.PendingRecovery, "待回收")]
    [InlineData(SectionOutsourceStatus.Recovered, "已回收")]
    [InlineData(SectionOutsourceStatus.PartialRecovery, "部分回收")]
    [InlineData(SectionOutsourceStatus.Virtual, "厂内委外")]
    public void StatusColumn_DisplaysCorrectText(SectionOutsourceStatus status, string expectedText)
    {
        ConfigureListResponse(status);
        var cut = RenderPage<SectionOutsources>();
        cut.WaitForState(() => cut.Markup.Contains(expectedText));
        cut.Markup.Should().Contain(expectedText);
    }

    [Fact]
    public void PartialRecoveryAlert_显示不可消除通知()
    {
        ConfigureListResponse(SectionOutsourceStatus.PendingRecovery);
        ConfigureResponse("/api/section-outsource/partial-recovery-alerts", new ApiResponse<List<PartialRecoveryAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<PartialRecoveryAlertDto>
            {
                new() { ProductionBatchId = 1, ProductionBatchNo = "BATCH001" }
            }
        });
        var cut = RenderPage<SectionOutsources>();
        cut.WaitForState(() => cut.Markup.Contains("部分回收，禁止流转"));
        cut.Markup.Should().Contain("生产批次：BATCH001，部分回收，禁止流转！如需流转，必须拆分原批次，本委外及回收，改为以分批次流转！");
    }

    [Fact]
    public void AbnormalRecoveryAlert_显示不可消除通知()
    {
        ConfigureListResponse(SectionOutsourceStatus.PendingRecovery);
        ConfigureResponse("/api/section-outsource/abnormal-recovery-alerts", new ApiResponse<List<AbnormalRecoveryAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<AbnormalRecoveryAlertDto>
            {
                new() { ProductionBatchId = 2, ProductionBatchNo = "BATCH002" }
            }
        });
        var cut = RenderPage<SectionOutsources>();
        cut.WaitForState(() => cut.Markup.Contains("异常回收，禁止流转"));
        cut.Markup.Should().Contain("生产批次：BATCH002，异常回收，禁止流转！如需流转，必须拆分原批次，本委外及回收，改为以分批次流转！");
    }

    [Fact]
    public void PendingCard_扁平3列_委外单位工段现在产_含厂内()
    {
        // 「实时委外在产」：扁平 3 列（委外单位 / 工段 / 现在产），厂内车间由后端单独成行，末行「合计」
        ConfigureResponse("/api/section-outsource/pending-summary", new ApiResponse<SectionOutsourcePendingDto>
        {
            Success = true,
            Code = 200,
            Data = new SectionOutsourcePendingDto
            {
                Rows = new List<SectionOutsourcePendingRowDto>
                {
                    new() { OutsourceUnit = "委外厂A", SectionName = "冷轧-60冷轧", NowInProduction = 1000m },
                    new() { OutsourceUnit = "一车间", SectionName = "酸洗", NowInProduction = 500m },
                    new() { OutsourceUnit = "合计", SectionName = "合计", NowInProduction = 1500m }
                }
            }
        });

        var cut = RenderPage<SectionOutsources>();
        cut.FindAll("button").First(b => b.TextContent.Contains("实时委外在产")).Click();

        cut.WaitForAssertion(() =>
        {
            var headers = cut.FindAll("#section-outsources-pending-table thead th")
                .Select(h => h.TextContent.Trim()).ToList();
            headers.Should().Equal("委外单位", "工段", "现在产(t)");
            var rows = cut.FindAll("#section-outsources-pending-table tbody tr");
            rows.Count.Should().Be(3);
            rows[0].TextContent.Should().Contain("委外厂A").And.Contain("冷轧(60冷轧)").And.Contain("1.0");
            rows[1].TextContent.Should().Contain("一车间").And.Contain("酸洗").And.Contain("0.5");
            rows[2].TextContent.Should().Contain("合计").And.Contain("1.5");
            cut.Markup.Should().Contain("委外单位");
            cut.Markup.Should().Contain("现在产(t)");
            cut.Markup.Should().NotContain("委外类型");
        });
    }

    [Fact]
    public void MonthlyCard_现在产列_显示未回收重量_橙色底()
    {
        // 月度委外数据：一行（委外厂A/冷轧拔-60冷轧），发 1200/回 800/退 0，现在产=未回收发出重量 1200kg → 1.2t
        ConfigureResponse("/api/section-outsource/monthly-summary", new ApiResponse<List<SectionOutsourceMonthlyRowDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<SectionOutsourceMonthlyRowDto>
            {
                new()
                {
                    OutsourceVendor = "委外厂A",
                    SectionName = "冷轧拔-60冷轧",
                    Months = Enumerable.Range(0, 12).Select(i => new SectionOutsourceMonthValueDto
                    {
                        Send = i == 0 ? 1200m : 0m,
                        Recover = i == 0 ? 800m : 0m,
                        Unprocessed = 0m
                    }).ToList(),
                    TotalSend = 1200m,
                    TotalRecover = 800m,
                    TotalUnprocessed = 0m,
                    NowInProduction = 1200m
                }
            }
        });

        var cut = RenderPage<SectionOutsources>();
        cut.FindAll("button").First(b => b.TextContent.Contains("月度委外数据")).Click();

        cut.WaitForAssertion(() =>
        {
            var monthlyTable = cut.Markup;                     // 整页标记（这些断言内容仅月度卡片包含，等效限定表格）
            monthlyTable.Should().Contain("现在产(t)");          // 表头存在
            monthlyTable.Should().Contain("background:#ffe0b2"); // 表头橙色底
            monthlyTable.Should().Contain("background:#fff3e0"); // 单元格橙色底
            monthlyTable.Should().Contain(">1.2<");              // 现在产 = 未回收发出重量 1200kg → 1.2t（标签边界精确匹配）
        });
    }

    private void ConfigureListResponse(SectionOutsourceStatus status)
    {
        ConfigureEmptyResponse("/api/section-outsource/list");
        ConfigureEmptyResponse("/api/section-outsource/recoveries/filter-contexts");
        var pagedResult = new PagedResult<SectionOutsourceDto>
        {
            Items = new List<SectionOutsourceDto>
            {
                new()
                {
                    Id = 1,
                    ProductionBatchId = 1,
                    ProcessGroupId = 1,
                    ProductionBatchNo = "BATCH001",
                    ProcessName = "60冷轧",
                    SectionName = "冷轧拔",
                    SequenceNumber = 1,
                    OutsourceVendor = "测试供应商",
                    SendOutDate = DateTime.Today,
                    Status = status
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/section-outsource/list", new ApiResponse<PagedResult<SectionOutsourceDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
