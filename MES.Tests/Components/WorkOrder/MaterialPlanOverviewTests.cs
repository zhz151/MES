using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Web;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor.Services;
using MES.Blazor.Pages.WorkOrders;
using MES.Blazor.Services;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Core.DTOs.WorkOrder;
using MES.Data.Entities.WorkOrder;

namespace MES.Tests.Components;

public class MaterialPlanOverviewTests : IDisposable
{
    private readonly TestContext _ctx = new();
    private readonly RequestSnapshot _captured = new();
    private readonly Mock<Blazored.LocalStorage.ILocalStorageService> _localStorage;
    private Action<PagedResult<WorkOrderListDto>>? _configureResponse;

    public MaterialPlanOverviewTests()
    {
        // ---- 全部服务在构造函数中注册，渲染前不可再注册 ----

        // MudBlazor
        _ctx.Services.AddMudServices();

        // 认证
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Name, "TestUser"),
            new Claim(ClaimTypes.Role, "WorkOrderEditor")
        }, "TestAuth");
        var principal = new ClaimsPrincipal(identity);
        _ctx.Services.AddSingleton<AuthenticationStateProvider>(
            new TestAuthStateProvider(principal));

        // 导航
        var fakeNav = new FakeNavigationManager(_ctx);
        _ctx.Services.AddSingleton<NavigationManager>(fakeNav);

        // localStorage mock
        _localStorage = new Mock<Blazored.LocalStorage.ILocalStorageService>();
        _localStorage.Setup(x => x.GetItemAsync<string>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _localStorage.Setup(x => x.GetItemAsStringAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _ctx.Services.AddSingleton(_localStorage.Object);

        // ColumnPrefsService（依赖 ILocalStorageService）
        _ctx.Services.AddSingleton(new ColumnPrefsService(_localStorage.Object));

        // PageStateService（依赖 ILocalStorageService）
        _ctx.Services.AddSingleton(new PageStateService(_localStorage.Object));

        // JS 运行时 stub（MudBlazor Popover 需要真实 IJSRuntime）
        _ctx.Services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(
            new SilentJsRuntime());

        // ISnackbar mock
        _ctx.Services.AddSingleton(new Mock<MudBlazor.ISnackbar>().Object);

        // Fake HttpClient → AuthHttpClient → WorkOrderService
        var handler = new FakeHandler(req =>
        {
            // 筛选上下文端点：返回空字典
            if (req.RequestUri!.AbsolutePath.Contains("/api/workorder/filter-contexts"))
            {
                var filterJson = JsonSerializer.Serialize(new ApiResponse<Dictionary<string, List<string>>>
                {
                    Success = true,
                    Code = 200,
                    Message = "OK",
                    Data = new Dictionary<string, List<string>>()
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(filterJson, new MediaTypeHeaderValue("application/json"))
                };
            }

            // 列表端点：捕获查询参数
            if (req.RequestUri!.AbsolutePath.Contains("/api/workorder/list"))
            {
                var q = HttpUtility.ParseQueryString(req.RequestUri.Query);
                _captured.PageIndex = int.TryParse(q["pageIndex"], out var pi) ? pi : -1;
                _captured.PageSize = int.TryParse(q["pageSize"], out var ps) ? ps : -1;
                _captured.MaterialPlanStatus = q["materialPlanStatus"] is { Length: > 0 } s
                    ? (MaterialPlanStatus)int.Parse(s) : null;
                _captured.SortBy = q["sortBy"] is { Length: > 0 } sb ? sb : null;
                _captured.IsDescending = q["isDescending"] is { Length: > 0 } d ? bool.Parse(d) : null;
            }

            var result = new PagedResult<WorkOrderListDto>
            {
                Items = new List<WorkOrderListDto>(),
                TotalCount = 0,
                PageIndex = 1,
                PageSize = 10
            };
            _configureResponse?.Invoke(result);

            var json = JsonSerializer.Serialize(new ApiResponse<PagedResult<WorkOrderListDto>>
            {
                Success = true,
                Code = 200,
                Message = "OK",
                Data = result
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, new MediaTypeHeaderValue("application/json"))
            };
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:7001") };
        var authHttpClient = new AuthHttpClient(httpClient, _localStorage.Object, fakeNav);
        _ctx.Services.AddSingleton(new WorkOrderService(authHttpClient));
        _ctx.Services.AddSingleton(new MaterialPlanService(authHttpClient));
        _ctx.Services.AddSingleton(new RawMaterialLockPlanAndExecutionService(authHttpClient));
    }

    private void ConfigureResponse(Action<PagedResult<WorkOrderListDto>> configure)
        => _configureResponse = configure;

    private IRenderedComponent<MaterialPlanOverview> Render()
        => _ctx.RenderComponent<MaterialPlanOverview>();

    // ========== 分页 ==========

    [Fact]
    public void PageIndex_FirstPage_IsOne()
    {
        var cut = Render();
        cut.WaitForState(() => _captured.PageIndex > 0);
        _captured.PageIndex.Should().Be(1);
    }

    [Fact]
    public void PageSize_MatchesRowsPerPage()
    {
        var cut = Render();
        cut.WaitForState(() => _captured.PageSize > 0);
        _captured.PageSize.Should().Be(10);
    }

    // ========== 筛选 ==========

    [Fact]
    public void NoFilters_SendsNullStatusParams()
    {
        var cut = Render();
        cut.WaitForState(() => _captured.PageIndex > 0);
        _captured.MaterialPlanStatus.Should().BeNull();
    }

    // ========== 渲染 ==========

    [Fact]
    public void Render_HasTitle()
    {
        var cut = Render();
        cut.Markup.Should().Contain("用料计划");
    }

    [Fact]
    public void Render_HasFilters()
    {
        var cut = Render();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void Render_WithData_ShowsRows()
    {
        ConfigureResponse(r =>
        {
            r.Items = new List<WorkOrderListDto>
            {
                new() { Id = 1, WorkOrderNo = "WO-TEST-001", SalesOrderNo = "SO-001",
                    MaterialPlanStatus = (MaterialPlanStatus)2,
                    MaterialPlanRate = 100 }
            };
            r.TotalCount = 1;
        });
        var cut = Render();
        cut.WaitForState(() => cut.Markup.Contains("WO-TEST-001"));
    }

    // ========== 状态文本 ==========

    [Theory]
    [InlineData(0, "未计划")]
    [InlineData(1, "部分")]
    [InlineData(2, "满足")]
    [InlineData(3, "超量")]
    public void StatusText_ShowsCorrectLabel(int status, string expected)
    {
        ConfigureResponse(r =>
        {
            r.Items = new List<WorkOrderListDto>
            {
                new() { Id = 1, WorkOrderNo = "WO-001", SalesOrderNo = "SO-001",
                    MaterialPlanStatus = (MaterialPlanStatus)status, MaterialPlanRate = 0 }
            };
            r.TotalCount = 1;
        });
        var cut = Render();
        cut.WaitForState(() => cut.Markup.Contains(expected));
    }

    // ========== 排序（原料未至两列 + 列定义护栏） ==========

    /// <summary>
    /// 跨表 / 计算列排序键（不在 WorkOrderListSummary/WorkOrderExecutionSummary 实体属性上）。
    /// ⚠️ 须与 WorkOrderService.GetPagedEnrichedAsync 排序段 `if (sortBy is ...)` 白名单同步：
    /// 后端对不在白名单且非实体属性的键会走 QueryableExtensions.ApplySort → 找不到属性**静默兜底为 CreatedTime**（不报错、排错序）。
    /// </summary>
    private static readonly HashSet<string> CrossTableSortKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScheduleStage", "RawMaterialLockRemark", "UrgencyLevel", "InputWeight",
        "InputOutputRatio", "InputStatus", "PendingInputWeight", "TotalMissingWeight",
        "UnpurchasedWeight", "InTransitWeight",
        // 批七十一 三字段：读模型无列，回查源 WorkOrder 排序
        "StandardGrade", "DeliveryStateAppendix", "WallThicknessType",
        // 投料执行实况：跨表计算列（后端 GetPagedEnrichedAsync 排序白名单内，无实体属性）
        // ⚠️ FlowStatus / FlowOutputRatio 是 WorkOrderExecutionSummary 实体属性，无需列此；
        //    PlanInputConsistency 为计算列（表达式树），NonBatchFlowRatio 为 DTO 计算列（委外制成比+备料出库工单比），必须列此。
        "PlanUnpurchasedWeight", "OrderedPendingWeight", "ArrivedPendingBatchWeight",
        "DivertedPlanWeight", "UnplannedUsedWeight", "UnplannedPendingWeight",
        "PlanMaterialInputWeight", "EstimatedInputRatio", "PlanInputConsistency", "NonBatchFlowRatio",
        // 2026-11-14 16 列重排新增：已投料总量 / 已投料流转比 / 已投量-非批次 / 待投料总量 / 待投料流转比（均 DTO 计算列，无实体属性）
        "TotalInputWeight", "InputFlowRatio", "NonBatchInputWeight", "PendingInputTotalWeight", "PendingFlowRatio"
    };

    private static List<ColumnDef> GetColumnDefs()
    {
        var method = typeof(MaterialPlanOverview).GetMethod("GetAllColumnDefs", BindingFlags.NonPublic | BindingFlags.Static);
        method.Should().NotBeNull("列定义工厂 GetAllColumnDefs 应为 private static");
        return (List<ColumnDef>)method!.Invoke(null, null)!;
    }

    [Theory]
    [InlineData("总料满足率", "EstimatedInputRatio")]
    [InlineData("总料状态", "EstimatedInputStatus")]
    public void Sort_投料执行实况两列_点表头发送排序键(string label, string expectedSortKey)
    {
        var cut = Render();
        cut.WaitForState(() => _captured.PageIndex > 0);

        var header = cut.FindAll("span.th-label").First(s => s.TextContent.Contains(label));
        header.Click();

        cut.WaitForState(() => _captured.SortBy == expectedSortKey);
        _captured.IsDescending.Should().BeFalse("首次点击该列应升序");
    }

    [Fact]
    public void Sort_全部列排序键_均能被后端识别()
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in new[] { typeof(WorkOrderListSummary), typeof(WorkOrderExecutionSummary) })
            foreach (var prop in entity.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                known.Add(prop.Name);
        known.UnionWith(CrossTableSortKeys);

        var unknown = GetColumnDefs()
            .Where(c => !string.IsNullOrEmpty(c.SortKey))
            .Where(c => !known.Contains(c.SortKey!))
            .Select(c => $"{c.Key}→{c.SortKey}")
            .ToList();

        unknown.Should().BeEmpty("排序键写错会被 ApplySort 静默兜底为 CreatedTime 排序");
    }

    [Fact]
    public void Sort_投料执行实况两列_已配置排序键()
    {
        var cols = GetColumnDefs();
        cols.Single(c => c.Key == "EstimatedInputRatio").SortKey.Should().Be("EstimatedInputRatio");
        cols.Single(c => c.Key == "EstimatedInputStatus").SortKey.Should().Be("EstimatedInputStatus");
    }

    // ========== 辅助 ==========

    private class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage r, CancellationToken ct) => Task.FromResult(_fn(r));
    }

    public class RequestSnapshot
    {
        public int PageIndex { get; set; } = -1;
        public int PageSize { get; set; } = -1;
        public MaterialPlanStatus? MaterialPlanStatus { get; set; }
        public string? SortBy { get; set; }
        public bool? IsDescending { get; set; }
    }

    public void Dispose() => _ctx.Dispose();
}
