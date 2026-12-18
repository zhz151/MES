using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 业务总况单元格下钻弹窗（点击数值格 → 该格对应订单清单，按业务员分组）。
/// ⚠️ 数据由调用方（报表总览页）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染：
///    2026-09-16 修正——原先由弹窗自取数据（OnInitializedAsync + 加载圈），用户反馈「一直有圈在转动」，
///    改为预取后弹窗打开即有数据、无任何加载态。
/// 打印走当前 DOM（getElementHtml + printRawHtml），不重新请求。
/// ⚠️ 2026-09-17：改用 getElementHtml（剔除 .print-hide 后取本表 outerHTML）——
///    ① 原 getTableHtml 语义是「取容器内第一张表」，而 id 挂在 table 自身、表内无嵌套表 → 恒返回空串 → 打印静默无效；
///    ② 新增的「进度树」图标按钮须挂 .print-hide，打印时剔除。
/// </summary>
public partial class OrderCellOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题，含口径描述）</summary>
    [Parameter] public string Title { get; set; } = "订单清单";

    /// <summary>口径副标题（如「2026年3月」/「交期 ≤26/9/16」）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格对应的订单清单（调用方预取，与单元格「z单」同源同口径）</summary>
    [Parameter] public List<OrderCellOrderDto> Items { get; set; } = new();

    /// <summary>
    /// 组内日期排序维度（用户 2026-09-16 指定，按卡片区分）：
    /// false（默认，卡 A：接单量 / 出库量 / 成品库存两档）= 按**签订日期**升序；
    /// true（卡 B：订单负荷量(实时) / 两张交期预估桶表）= 按**交期截止**升序。
    /// 两者均为「早 → 晚」、无日期者列末。
    /// </summary>
    [Parameter] public bool SortByDeliveryEnd { get; set; }

    /// <summary>
    /// 「查看进度树」回调（传订单号）。取数与弹窗统一由调用方（报表总览页）处理——
    /// 本组件不注入 <see cref="IDialogService"/>，避免「弹窗内再弹窗」的层级依赖集中在页面一处
    /// （与 <see cref="ThroughputOrdersDialog"/> 同范式）。
    /// </summary>
    [Parameter] public EventCallback<string> OnViewProgressTree { get; set; }

    private List<SalesmanGroup> _groups = new();

    private decimal TotalWeightKg => Items.Sum(r => (decimal)r.TotalContractWeight);

    protected override void OnParametersSet()
    {
        _groups = (Items ?? new List<OrderCellOrderDto>())
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Salesman) ? "（未指定业务员）" : r.Salesman.Trim())
            .Select(g => new SalesmanGroup
            {
                Salesman = g.Key,
                // 组内日期升序（早 → 晚）：卡 B 按交期截止、卡 A 按签订日期（2026-09-16 用户指定）；无日期者列末
                // 同日期按订单号 Ordinal 稳定排序（与服务端投影排序一致）
                Rows = (SortByDeliveryEnd
                            ? g.OrderBy(r => r.DeliveryEnd ?? DateTime.MaxValue)
                            : g.OrderBy(r => r.SignDate ?? DateTime.MaxValue))
                        .ThenBy(r => r.OrderNumber, StringComparer.Ordinal)
                        .ToList(),
                WeightKg = g.Sum(r => (decimal)r.TotalContractWeight)
            })
            // 组间：单数多者在前，同数按业务员名序
            .OrderByDescending(g => g.Rows.Count)
            .ThenBy(g => g.Salesman, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task PrintAsync()
    {
        try
        {
            // ⚠️ id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体；
            //    getTableHtml 是「取容器内第一张表」，对 table 自身调用会因表内无嵌套表而恒返回空串
            var html = await JS.InvokeAsync<string>("getElementHtml", "#order-cell-orders-table");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    private static string FormatDate(DateTime? d) => d?.ToString("yyyy-MM-dd") ?? "-";

    /// <summary>
    /// 紧急性中文（与订单列表页同源出口：字典配置优先 → UrgencyLevelKeys 兜底）。
    /// ⚠️ 在页面侧（前端）解析而非 DTO 计算属性——字典 OverrideMap 由前端 MainLayout 注入，服务端序列化时不可靠。
    /// </summary>
    private static string FormatUrgency(string? urgencyKey)
        => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, urgencyKey) ?? "-";

    /// <summary>
    /// 「执行阶段」列底色（2026-12-19）：沿用全站 5 档状态配色语义
    /// （与 DisplayHelper.GetScheduleStageColor 的 Error/Success/Warning/Info/Primary 对应），
    /// 取浅色底以便与表中文字同屏可读；未排产（null）用灰底。
    /// </summary>
    private static string StageBgColor(int? stage) => stage switch
    {
        0 => "#ffebee", // 工单暂停（红）
        1 => "#e8f5e9", // 工单完成（绿）
        2 => "#fff3e0", // 原料锁定（橙）
        3 => "#e3f2fd", // 生产执行（蓝）
        4 => "#f3e5f5", // 成品检验（紫）
        _ => "#f5f5f5"  // 未排产（灰）
    };

    /// <summary>kg → 吨（四舍五入取整，与业务总况卡片口径一致）</summary>
    private static string FormatTons(decimal weightKg)
        => $"{Math.Round(weightKg / 1000m, 0, MidpointRounding.AwayFromZero)}吨";

    /// <summary>业务员分组（组标题 + 组内订单）</summary>
    private sealed class SalesmanGroup
    {
        public string Salesman { get; init; } = "";
        public List<OrderCellOrderDto> Rows { get; init; } = new();
        public decimal WeightKg { get; init; }
    }
}
