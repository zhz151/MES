using Bunit;
using FluentAssertions;
using MES.Core.Models;
using MES.Blazor.Pages.Batches;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;

namespace MES.Tests.Components;

public class ProcessCardPrintTests : TestBase
{
    public ProcessCardPrintTests()
    {
        RegisterServices(typeof(BatchService), typeof(StandardWorkDayService), typeof(ProcessCardColumnDefinitionService), typeof(ProcessCardStyleDefinitionService));
        ConfigureEmptyResponse("/api/batch/list");
        // 工段列从参数表加载；未配置时 fallback 为预置 39 键（32 生产工段 + 7 检验项槽位），此处配置空响应触发降级路径
        ConfigureEmptyResponse("/api/standard-work-day/enabled-sections");
        // 格式设置面板从配置表加载；空响应触发 fallback 到默认列
        ConfigureEmptyResponse("/api/process-card-column-definition/all");
        // 打印版式配置从配置表加载；空响应触发 fallback 到默认字体/字号
        ConfigureEmptyResponse("/api/process-card-style-definition/all");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<ProcessCardPrint>();
        cut.Markup.Should().Contain("工艺流转卡打印");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<ProcessCardPrint>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void Render_DisplaysData()
    {
        ConfigureListResponse();
        var cut = RenderPage<ProcessCardPrint>();
        cut.WaitForState(() => cut.Markup.Contains("BATCH001"));
        cut.Markup.Should().Contain("BATCH001");
    }

    [Fact]
    public void Render_FormatSettingsPanel_加载数据库配置标签()
    {
        // 数据库配置：ProductionBatchNo 显示名改「生产批号（DB配置）」
        ConfigureResponse("/api/process-card-column-definition/all", new ApiResponse<List<ProcessCardColumnDefinitionDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<ProcessCardColumnDefinitionDto>
            {
                new()
                {
                    Id = 1,
                    BlockKey = "BatchInfo",
                    FieldKey = "ProductionBatchNo",
                    Label = "生产批号（DB配置）",
                    Visible = true,
                    RowIndex = 1,
                    ColumnIndex = 1,
                    ColumnWeight = 9
                }
            }
        });
        var cut = RenderPage<ProcessCardPrint>();

        // 展开格式设置面板
        var expandBtn = cut.FindAll("button").First(b => b.TextContent.Contains("展开"));
        expandBtn.Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("生产批号（DB配置）"));
        cut.Markup.Should().Contain("格式设置");
        cut.Markup.Should().Contain("保存格式设置");
        cut.Markup.Should().Contain("恢复默认");
    }

    [Fact]
    public void Render_FormatSettingsPanel_打印版式Tab加载数据库配置()
    {
        // 数据库版式配置：正文字体改「黑体」、主标题字号 24
        ConfigureResponse("/api/process-card-style-definition/all", new ApiResponse<List<ProcessCardStyleDefinitionDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<ProcessCardStyleDefinitionDto>
            {
                new() { Id = 1, Key = "PageFontFamily", Value = "黑体", DisplayName = "正文字体", Remark = "页面默认字体族" },
                new() { Id = 2, Key = "HeaderFontSize", Value = "24", DisplayName = "主标题字号", Remark = "工艺流转卡标题" }
            }
        });
        var cut = RenderPage<ProcessCardPrint>();

        // 展开格式设置面板，应出现「打印版式」Tab
        var expandBtn = cut.FindAll("button").First(b => b.TextContent.Contains("展开"));
        expandBtn.Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("打印版式"));

        // 切换至「打印版式」Tab：显示数据库配置的显示名与值
        var styleTab = cut.FindAll(".mud-tab").First(t => t.TextContent.Contains("打印版式"));
        styleTab.Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("主标题字号"));
        cut.Markup.Should().Contain("24");
        cut.Markup.Should().Contain("正文字体");
        cut.Markup.Should().Contain("黑体");
        cut.Markup.Should().Contain("保存版式设置");
        cut.Markup.Should().Contain("恢复默认");
    }

    [Fact]
    public void Render_FormatSettingsPanel_含技术要求区块()
    {
        // 技术要求区块（BlockKey=TechReq）默认列定义已并入格式设置面板（无 DB 配置时走前端默认列兜底）
        var cut = RenderPage<ProcessCardPrint>();

        var expandBtn = cut.FindAll("button").First(b => b.TextContent.Contains("展开"));
        expandBtn.Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("外径下差"));
        cut.Markup.Should().Contain("外径上差");
        cut.Markup.Should().Contain("PMI检验");
        // 射线探伤属焊管范畴，生产批次层已删除该字段（订单/工单/产品标准层保留）
        cut.Markup.Should().NotContain("射线探伤");
        cut.Markup.Should().Contain("喷印内容");
        cut.Markup.Should().Contain("色标要求");
    }

    [Fact]
    public void Render_FormatSettingsPanel_停用工段列不显示()
    {
        // 启用工段仅冷轧（测壁厚已停用）
        ConfigureResponse("/api/standard-work-day/enabled-sections", new ApiResponse<List<SectionInfoDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<SectionInfoDto>
            {
                new() { SectionKey = "ColdRolling", SectionName = "冷轧", DisplayOrder = 1, IsEnabled = true }
            }
        });
        // 数据库配置同时存在启用工段与停用工段的配置行
        ConfigureResponse("/api/process-card-column-definition/all", new ApiResponse<List<ProcessCardColumnDefinitionDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<ProcessCardColumnDefinitionDto>
            {
                new() { Id = 1, BlockKey = "ProcessGroup", FieldKey = "ColdRolling", Label = "冷轧（启用）", Visible = true, RowIndex = 1, ColumnIndex = 1, ColumnWeight = 1 },
                new() { Id = 2, BlockKey = "ProcessGroup", FieldKey = "ThicknessMeasure", Label = "测壁厚（停用）", Visible = true, RowIndex = 1, ColumnIndex = 2, ColumnWeight = 1 }
            }
        });
        var cut = RenderPage<ProcessCardPrint>();

        var expandBtn = cut.FindAll("button").First(b => b.TextContent.Contains("展开"));
        expandBtn.Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("冷轧（启用）"));
        cut.Markup.Should().NotContain("测壁厚（停用）");
    }

    private void ConfigureListResponse()
    {
        ConfigureEmptyResponse("/api/batch/list");
        var pagedResult = new PagedResult<ProductionBatchListDto>
        {
            Items = new List<ProductionBatchListDto>
            {
                new()
                {
                    Id = 1,
                    ProductionBatchNo = "BATCH001",
                    Status = BatchStatus.None,
                    WorkOrderNo = "WO001",
                    ManufacturingItem = OrderMatch.Order,
                    PlantGrade = "304",
                    Specification = "219*8",
                    TotalWeight = 2500m,
                    ProductionRatio = 1
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/batch/list", new ApiResponse<PagedResult<ProductionBatchListDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
