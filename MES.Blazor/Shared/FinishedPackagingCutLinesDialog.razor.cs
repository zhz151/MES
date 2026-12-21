using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.Quality;
using MES.Blazor.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 成品包装定尺明细只读弹窗。
/// 打印走当前 DOM（getElementHtml + printRawHtmlWithStyles 另开窗口，横版）。
/// </summary>
public partial class FinishedPackagingCutLinesDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>明细行（行内入口 = 本行；页面级入口 = 全库汇总）</summary>
    [Parameter] public List<FinishedPackagingCutLineSummaryDto> CutLines { get; set; } = new();

    /// <summary>是否显示「包装日期 / 生产批号」列（页面级汇总时为 true）</summary>
    [Parameter] public bool ShowRecordInfo { get; set; }

    /// <summary>标题</summary>
    [Parameter] public string Title { get; set; } = "定尺明细";

    /// <summary>行内入口的批号标签</summary>
    [Parameter] public string? BatchLabel { get; set; }

    private DateTime _printDate = DateTime.Now;

    private string PrintTitle
    {
        get
        {
            var baseTitle = PrintTitleDisplayHelper.Resolve(Title);
            return !ShowRecordInfo && !string.IsNullOrWhiteSpace(BatchLabel)
                ? $"{baseTitle} {BatchLabel}"
                : baseTitle;
        }
    }

    private async Task PrintAsync()
    {
        try
        {
            _printDate = DateTime.Now;
            StateHasChanged();
            await Task.Yield();
            var html = await JS.InvokeAsync<string>("getElementHtml", "#fp-cutlines-print-area");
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
