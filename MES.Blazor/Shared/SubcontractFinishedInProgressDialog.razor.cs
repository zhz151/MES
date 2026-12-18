using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.DTOs.Materials;
using MES.Core.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 「委外制成品未完成实时数据」二维汇总表单元格下钻弹窗：
/// 数值格（委外单位×工单紧急性）点击 → 该格对应的委外制成品单（WZ 单号）清单。
/// ⚠️ 数据由调用方（**报表总览 Tab4**）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染、无加载态
///    （与 <see cref="InProgressOrdersDialog"/> 同范式）。
/// ⚠️ 打印走当前 DOM（getElementHtml 取本表 outerHTML）→ 不重新请求；故内容必须是单张原生 HTML 表格。
/// ⚠️ 「在外未回量(kg)」与服务端同源同口径（未完成 + Max(0, 实发 − 已回收) + 同供应商/紧急性过滤）
///    → **弹窗合计 ≡ 所点单元格数值**。
/// </summary>
public partial class SubcontractFinishedInProgressDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题）</summary>
    [Parameter] public string Title { get; set; } = "委外制成品未完成实时数据";

    /// <summary>口径副标题（如「委外单位：华东钢管 · 工单紧急性：加急」）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格对应的行清单（调用方预取，与服务端格值同源同口径）</summary>
    [Parameter] public List<SubcontractFinishedInProgressOrderDto> Items { get; set; } = new();

    /// <summary>工单号点击 → 宿主弹「订单进度树」（弹窗自身不注入 IDialogService，遵循项目弹窗范式）</summary>
    [Parameter] public EventCallback<SubcontractFinishedInProgressOrderDto> OnViewProgressTree { get; set; }

    /// <summary>平铺清单（按 WZ 单号升序，与服务端投影排序一致）</summary>
    private List<SubcontractFinishedInProgressOrderDto> _rows = new();

    private decimal TotalPendingWeight => Items.Sum(r => r.PendingWeight);

    protected override void OnParametersSet()
    {
        _rows = (Items ?? new List<SubcontractFinishedInProgressOrderDto>())
            .OrderBy(r => r.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task PrintAsync()
    {
        try
        {
            // ⚠️ id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体
            var html = await JS.InvokeAsync<string>("getElementHtml", "#subcontract-finished-in-progress-table");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    /// <summary>原锁执行备注中文（字典配置优先 → RawMaterialLockRemark Key 兜底）</summary>
    private static string FormatLockRemark(string? lockRemarkKey)
        => string.IsNullOrEmpty(lockRemarkKey) ? "-"
            : (DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, lockRemarkKey) ?? "-");

    /// <summary>工单紧急性中文（字典 UrgencyLevelKey 解析）</summary>
    private static string FormatUrgency(string? urgencyKey)
        => string.IsNullOrEmpty(urgencyKey) ? "-"
            : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, urgencyKey) ?? "-");

    /// <summary>重量显示取整、不带小数位（与「在购」下钻弹窗同格式）</summary>
    private static string FormatWeight(decimal weightKg)
        => Math.Round(weightKg, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>kg → 吨，保留 1 位</summary>
    private static string FormatTons(decimal weightKg) => $"{weightKg / 1000m:F1}吨";
}
