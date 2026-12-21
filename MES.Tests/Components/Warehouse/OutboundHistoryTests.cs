using Bunit;
using FluentAssertions;
using MES.Core.Models;
using MES.Blazor.Pages.Warehouse;
using MES.Blazor.Services;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;

namespace MES.Tests.Components;

public class OutboundHistoryTests : TestBase
{
    public OutboundHistoryTests()
    {
        RegisterServices(typeof(InventoryService), typeof(WarehouseService));
        ConfigureEmptyResponse("/api/inventory/outbound-records");
        ConfigureEmptyResponse("/api/warehouse/all");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<OutboundHistory>();
        cut.Markup.Should().Contain("出库历史记录查询及更正");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<OutboundHistory>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void Render_DisplaysData()
    {
        ConfigureListResponse();
        var cut = RenderPage<OutboundHistory>();
        cut.WaitForState(() => cut.Markup.Contains("WO-OB-001"));
        cut.Markup.Should().Contain("WO-OB-001");
    }

    private void ConfigureListResponse()
    {
        ConfigureEmptyResponse("/api/inventory/outbound-records");
        ConfigureEmptyResponse("/api/warehouse/all");
        var pagedResult = new PagedResult<OutboundRecordDto>
        {
            Items = new List<OutboundRecordDto>
            {
                new()
                {
                    Id = 1,
                    InventoryBatchId = 1,
                    InventoryBatchNo = "BATCH-OB-001",
                    WorkOrderNo = "WO-OB-001",
                    OutboundType = OutboundType.ProductionPick,
                    OutboundQuantity = 50,
                    OutboundWeight = 2500m,
                    OutboundDate = DateTime.Today
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/inventory/outbound-records", new ApiResponse<PagedResult<OutboundRecordDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
