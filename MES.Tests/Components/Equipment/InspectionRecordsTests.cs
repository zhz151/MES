using FluentAssertions;
using MES.Blazor.Pages.Equipment;
using MES.Blazor.Services;

namespace MES.Tests.Components;

public class InspectionRecordsTests : TestBase
{
    public InspectionRecordsTests()
    {
        RegisterServices(typeof(InspectionRecordService));
        ConfigureEmptyResponse("/api/inspection-record/list");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<InspectionRecords>();
        cut.Markup.Should().Contain("点检记录");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<InspectionRecords>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void Render_HasColumns()
    {
        var cut = RenderPage<InspectionRecords>();
        cut.Markup.Should().ContainAll("点检单号", "设备名称", "点检人");
    }
}
