using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.Batch;
using MES.Blazor.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 生产记录「定尺子表」只读弹窗。
/// 打印走当前 DOM（getElementHtml + printRawHtmlWithStyles 另开窗口，横版）。
/// </summary>
public partial class ProductionRecordCutLinesDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>定尺明细行</summary>
    [Parameter] public List<ProductionRecordCutLineDto> CutLines { get; set; } = new();

    /// <summary>生产批号（仅标题展示）</summary>
    [Parameter] public string? ProductionBatchNo { get; set; }

    private DateTime _printDate = DateTime.Now;

    private string PrintTitle
    {
        get
        {
            var baseTitle = PrintTitleDisplayHelper.Resolve("定尺子表");
            return string.IsNullOrWhiteSpace(ProductionBatchNo)
                ? baseTitle
                : $"{baseTitle} {ProductionBatchNo}";
        }
    }

    private async Task PrintAsync()
    {
        try
        {
            _printDate = DateTime.Now;
            StateHasChanged();
            await Task.Yield();
            var html = await JS.InvokeAsync<string>("getElementHtml", "#pr-cutlines-print-area");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtmlWithStyles", html, PrintTitle, "landscape");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();
}
