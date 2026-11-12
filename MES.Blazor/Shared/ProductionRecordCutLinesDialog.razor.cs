using Microsoft.AspNetCore.Components;
using MudBlazor;
using MES.Core.DTOs.Batch;

namespace MES.Blazor.Shared;

/// <summary>
/// 生产记录「定尺子表」只读弹窗。
/// </summary>
public partial class ProductionRecordCutLinesDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>定尺明细行</summary>
    [Parameter] public List<ProductionRecordCutLineDto> CutLines { get; set; } = new();

    /// <summary>生产批号（仅标题展示）</summary>
    [Parameter] public string? ProductionBatchNo { get; set; }

    private void Close() => MudDialog.Close();
}
