using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.DTOs.Materials;
using MES.Core.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 「在购 / 在穿孔」二维汇总表单元格下钻弹窗（2026-09-17）：
/// 报表总览 Tab4「物料执行」三张二维表（荒管在购 / 成品在购：供应商×厂内钢种；圆钢在穿孔：委外单位×加工规格）
/// 的数值格点击 → 该格对应「工单 × 物料分类」清单。
/// ⚠️ 数据由调用方（**报表总览 Tab4**）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染、无加载态
///    （与 <see cref="PendingMaterialOrdersDialog"/> 同范式）。
/// ⚠️ 打印走当前 DOM（getElementHtml 取本表 outerHTML）→ 不重新请求；故内容必须是单张原生 HTML 表格。
/// ⚠️ 列序（用户 2026-09-17 指定）：工单号 / 业务员 / 客户简称 / 工单执行阶段 / 原锁执行 / 工单紧急性 / 物料分类 / 厂内钢种 / 规格 / 在途量(kg)。
/// ⚠️ 「在途量(kg)」与服务端同源同口径（采购=逐单 采购重量+退货量−已到货量；委外=逐子项 Max(0,需求−净回收)）
///    → **弹窗合计 ≡ 所点单元格数值**。
/// </summary>
public partial class InProgressOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题，如「荒管在购 · 华东钢管 × 20#」）</summary>
    [Parameter] public string Title { get; set; } = "在途清单";

    /// <summary>口径副标题（如「供应商：华东钢管 × 厂内钢种：20#」）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格对应的行清单（调用方预取，与服务端格值同源同口径）</summary>
    [Parameter] public List<InProgressOrderDto> Items { get; set; } = new();

    /// <summary>工单号点击 → 宿主弹「订单进度树」（弹窗自身不注入 IDialogService，遵循项目弹窗范式）</summary>
    [Parameter] public EventCallback<InProgressOrderDto> OnViewProgressTree { get; set; }

    /// <summary>平铺清单（按工单号 + 物料分类升序，与服务端投影排序一致）</summary>
    private List<InProgressOrderDto> _rows = new();

    private decimal TotalInTransitWeight => Items.Sum(r => r.InTransitWeight);

    protected override void OnParametersSet()
    {
        _rows = (Items ?? new List<InProgressOrderDto>())
            .OrderBy(r => r.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.MaterialCategory)
            .ToList();
    }

    private async Task PrintAsync()
    {
        try
        {
            // ⚠️ id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体
            var html = await JS.InvokeAsync<string>("getElementHtml", "#in-progress-orders-table");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    /// <summary>
    /// 原锁执行备注中文（与工单用料页同源出口：字典配置优先 → RawMaterialLockRemark Key 兜底）。
    /// ⚠️ 在页面侧（前端）解析而非 DTO 计算属性——字典 OverrideMap 由前端 MainLayout 注入，服务端序列化时不可靠。
    /// </summary>
    private static string FormatLockRemark(string? lockRemarkKey)
        => string.IsNullOrEmpty(lockRemarkKey) ? "-"
            : (DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, lockRemarkKey) ?? "-");

    /// <summary>工单紧急性中文（字典 UrgencyLevelKey 解析）</summary>
    private static string FormatUrgency(string? urgencyKey)
        => string.IsNullOrEmpty(urgencyKey) ? "-"
            : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, urgencyKey) ?? "-");

    /// <summary>重量显示取整、不带小数位（与「原料需求」下钻弹窗同格式）</summary>
    private static string FormatWeight(decimal weightKg)
        => Math.Round(weightKg, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>kg → 吨，保留 1 位</summary>
    private static string FormatTons(decimal weightKg) => $"{weightKg / 1000m:F1}吨";
}
