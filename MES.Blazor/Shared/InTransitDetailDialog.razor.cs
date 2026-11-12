using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Blazor.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 「在途明细」下钻弹窗（2026-09-17）：工单用料列表点击「在途量」单元格 →
/// 该工单在途的采购单 + 圆棒穿孔委外单明细（12 列，字段集由用户指定）。
/// ⚠️ 数据由调用方（用料计划总览页）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染、无加载态
///    （与 <see cref="PendingMaterialOrdersDialog"/> 同范式）。
/// ⚠️ 打印走当前 DOM（getElementHtml 取本表本体）→ 不重新请求；故内容必须是单张原生 HTML 表格。
/// </summary>
public partial class InTransitDetailDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>所属工单号（标题显示 + 打印标题）</summary>
    [Parameter] public string WorkOrderNo { get; set; } = "";

    /// <summary>该工单在途单据清单（调用方预取）</summary>
    [Parameter] public List<InTransitDetailDto> Items { get; set; } = new();

    private int TotalRequiredQuantity => Items.Sum(r => r.RequiredQuantity ?? 0);

    private decimal TotalRequiredWeight => Items.Sum(r => r.RequiredWeight);

    private decimal TotalReceivedWeight => Items.Sum(r => r.ReceivedWeight);

    private decimal TotalReturnWeight => Items.Sum(r => r.ReturnWeight);

    private async Task PrintAsync()
    {
        try
        {
            // id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体；
            // getTableHtml 是「取容器内第一张表」，对 table 自身调用会因表内无嵌套表而恒返回空串
            var html = await JS.InvokeAsync<string>("getElementHtml", "#in-transit-detail-table");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, $"在途明细 - {WorkOrderNo}");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    /// <summary>来源标识（并入「采购/委外单号」列，不单列一列）</summary>
    private static string GetSourceLabel(InTransitSourceType sourceType)
        => sourceType == InTransitSourceType.Purchase ? "采购" : "委外";

    /// <summary>
    /// 执行状态中文：采购单与委外单状态枚举不同源，按 <see cref="InTransitDetailDto.SourceType"/> 选枚举类型解析。
    /// 未识别 Key 原样返回（EnumHelper 兜底），不抛错。
    /// </summary>
    private static string GetStatusText(InTransitDetailDto row)
        => row.SourceType == InTransitSourceType.Purchase
            ? EnumHelper.GetDisplayName(typeof(PurchaseOrderStatus), row.StatusKey)
            : EnumHelper.GetDisplayName(typeof(SubcontractOrderStatus), row.StatusKey);

    /// <summary>物料分类中文（DTO 只送 MaterialType 英文 Key）</summary>
    private static string GetMaterialCategoryText(string? materialCategoryKey)
        => DisplayHelper.GetMaterialTypeText(materialCategoryKey);

    private static string Dash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string FormatDate(DateTime? d) => d?.ToString("yyyy-MM-dd") ?? "-";

    /// <summary>重量显示取整、不带小数位（与 PendingMaterialOrdersDialog 同口径）</summary>
    private static string FormatWeight(decimal weightKg)
        => Math.Round(weightKg, 0, MidpointRounding.AwayFromZero).ToString("0");
}
