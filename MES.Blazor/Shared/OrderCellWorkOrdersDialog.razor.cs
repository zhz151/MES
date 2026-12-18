using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 业务总况单元格下钻弹窗（工单级口径：出库量 / 成品库存(工单完工) / 成品库存(工单未完工)，按业务员分组）。
/// ⚠️ 数据由调用方（报表总览页）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染（无加载态）。
/// ⚠️ 首列「工单号」点击 → 回调 <see cref="OnViewProgressTree"/> 开「工单进度树」（不设订单进度树图标，2026-12-19 用户指定）。
/// 打印走当前 DOM（getElementHtml + printRawHtml），不重新请求。
/// </summary>
public partial class OrderCellWorkOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题，含口径描述）</summary>
    [Parameter] public string Title { get; set; } = "工单清单";

    /// <summary>口径副标题（如「2026年3月」/「当前时点库存」）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格对应的工单清单（调用方预取，与单元格「（x工单）」同源同口径）</summary>
    [Parameter] public List<OrderCellWorkOrderDto> Items { get; set; } = new();

    /// <summary>
    /// 「查看工单进度树」回调（传 销售订单号 + 工单号）。取数与弹窗统一由调用方（报表总览页）处理——
    /// 本组件不注入 <see cref="IDialogService"/>（与 <see cref="OrderCellOrdersDialog"/> 同范式）。
    /// </summary>
    [Parameter] public EventCallback<(string SalesOrderNo, string WorkOrderNo)> OnViewProgressTree { get; set; }

    private List<SalesmanGroup> _groups = new();

    private decimal TotalWeightKg => Items.Sum(r => r.TotalWeight);

    protected override void OnParametersSet()
    {
        _groups = (Items ?? new List<OrderCellWorkOrderDto>())
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Salesman) ? "（未指定业务员）" : r.Salesman.Trim())
            .Select(g => new SalesmanGroup
            {
                Salesman = g.Key,
                // 组内按签订日期升序（早 → 晚）、无日期者列末；同日期按工单号 Ordinal 稳定排序（与服务端排序一致）
                Rows = g.OrderBy(r => r.SignDate ?? DateTime.MaxValue)
                        .ThenBy(r => r.WorkOrderNo, StringComparer.Ordinal)
                        .ToList(),
                WeightKg = g.Sum(r => r.TotalWeight)
            })
            // 组间：工单多者在前，同数按业务员名序
            .OrderByDescending(g => g.Rows.Count)
            .ThenBy(g => g.Salesman, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task PrintAsync()
    {
        try
        {
            // ⚠️ id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体
            var html = await JS.InvokeAsync<string>("getElementHtml", "#order-cell-workorders-table");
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

    /// <summary>「工单关注」列底色：沿用全站 5 档状态配色（与 <see cref="OrderCellOrdersDialog"/> 同款）</summary>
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

    /// <summary>业务员分组（组标题 + 组内工单）</summary>
    private sealed class SalesmanGroup
    {
        public string Salesman { get; init; } = "";
        public List<OrderCellWorkOrderDto> Rows { get; init; } = new();
        public decimal WeightKg { get; init; }
    }
}
