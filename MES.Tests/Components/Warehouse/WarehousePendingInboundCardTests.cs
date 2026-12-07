using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using MES.Blazor.Shared;
using MES.Core.DTOs.Warehouse;
using MudBlazor;

namespace MES.Tests.Components;

/// <summary>
/// 「未完成待入库」卡片（共享容器）搜索行为回归：
/// 输入关键字后回车 / 点击搜索图标，必须把「最新」关键字交给 OnSearch。
/// 历史缺陷：MudTextField 用 Immediate="false" 时回车先于值提交触发，
/// 导致传给宿主页面的关键字为空，呈现「搜索没作用」。
/// </summary>
public class WarehousePendingInboundCardTests : TestBase
{
    private sealed class SearchCapture
    {
        public int Calls;
        public string? Keyword;
    }

    private IRenderedComponent<WarehousePendingInboundCard<PendingPurchaseInboundDto>> RenderCard(SearchCapture capture)
    {
        RenderFragment<PendingPurchaseInboundDto> cells = _ => __ => { };
        return Ctx.RenderComponent<WarehousePendingInboundCard<PendingPurchaseInboundDto>>(ps => ps
            .Add(p => p.Title, "物料采购")
            .Add(p => p.Items, new List<PendingPurchaseInboundDto>())
            .Add(p => p.Cells, cells)
            .Add(p => p.OnSearch, (string? kw) =>
            {
                capture.Calls++;
                capture.Keyword = kw;
            }));
    }

    [Fact]
    public void 输入关键字后回车_以最新关键字触发搜索()
    {
        var capture = new SearchCapture();
        var cut = RenderCard(capture);

        var input = cut.Find("input");
        input.Input("CG001");
        input.KeyDown(Key.Enter);

        capture.Calls.Should().Be(1);
        capture.Keyword.Should().Be("CG001");
    }

    [Fact]
    public void 输入关键字后点击搜索图标_以最新关键字触发搜索()
    {
        var capture = new SearchCapture();
        var cut = RenderCard(capture);

        cut.Find("input").Input("CG001");

        var searchButton = cut.FindComponents<MudIconButton>()
            .Single(b => b.Instance.Icon == Icons.Material.Filled.Search);
        searchButton.Find("button").Click();

        capture.Calls.Should().Be(1);
        capture.Keyword.Should().Be("CG001");
    }

    [Fact]
    public void 未输入回车_关键字为空()
    {
        var capture = new SearchCapture();
        var cut = RenderCard(capture);

        cut.Find("input").KeyDown(Key.Enter);

        capture.Calls.Should().Be(1);
        capture.Keyword.Should().BeNullOrWhiteSpace();
    }
}
