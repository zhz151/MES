using Microsoft.AspNetCore.Components;
using MudBlazor;
using MES.Core.DTOs.Batch;

namespace MES.Blazor.Shared;

/// <summary>
/// 生产记录「定尺明细」编辑弹窗（整组替换）：成品长度 / 切后支数 / 预成切 / 备注。
/// 仅「定尺」工段使用；确定时返回 <see cref="SaveProductionRecordCutLineRequest"/> 列表（空列表=清空明细）。
/// </summary>
public partial class ProductionRecordCutLinesEditDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>初始明细行（弹窗内部深拷贝，取消不影响调用方）</summary>
    [Parameter] public List<SaveProductionRecordCutLineRequest>? CutLines { get; set; }

    /// <summary>生产批号（仅标题展示）</summary>
    [Parameter] public string? ProductionBatchNo { get; set; }

    /// <summary>工段 Key（仅标题展示）</summary>
    [Parameter] public string? SectionName { get; set; }

    private class EditCutLine
    {
        public decimal? FinishedCutLength { get; set; }
        public int? PostCutQuantity { get; set; }
        public bool IsPreCut { get; set; }
        public string? Remark { get; set; }
    }

    private List<EditCutLine> _rows = new();
    private string _error = string.Empty;

    protected override void OnInitialized()
    {
        if (CutLines is { Count: > 0 })
        {
            _rows = CutLines
                .OrderBy(c => c.SortOrder)
                .Select(c => new EditCutLine
                {
                    FinishedCutLength = c.FinishedCutLength,
                    PostCutQuantity = c.PostCutQuantity,
                    IsPreCut = c.IsPreCut == true,
                    Remark = c.Remark
                })
                .ToList();
        }

        if (_rows.Count == 0)
            _rows.Add(new EditCutLine());
    }

    private void AddRow()
    {
        _error = string.Empty;
        _rows.Add(new EditCutLine());
    }

    private void RemoveRow(EditCutLine row)
    {
        _error = string.Empty;
        _rows.Remove(row);
    }

    private void Confirm()
    {
        _error = string.Empty;
        var errors = new List<string>();
        var lengths = new HashSet<decimal>();
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            if (r.FinishedCutLength is null or <= 0)
            {
                errors.Add($"第{i + 1}行：成品长度必须大于 0");
                continue;
            }
            // 父记录支数 = 各行切后支数合计，留空会被服务端按 0 汇总 → 有明细行时必填且 > 0
            if (r.PostCutQuantity is null or <= 0)
                errors.Add($"第{i + 1}行：切后支数必须大于 0");
            if (!lengths.Add(r.FinishedCutLength.Value))
                errors.Add($"第{i + 1}行：成品长度 {r.FinishedCutLength.Value.ToString("G29")} 重复");
        }

        if (errors.Count > 0)
        {
            _error = string.Join("；", errors);
            return;
        }

        var result = _rows.Select((r, i) => new SaveProductionRecordCutLineRequest
        {
            FinishedCutLength = r.FinishedCutLength!.Value,
            PostCutQuantity = r.PostCutQuantity,
            IsPreCut = r.IsPreCut ? true : (bool?)null,
            SortOrder = i + 1,
            Remark = string.IsNullOrWhiteSpace(r.Remark) ? null : r.Remark.Trim()
        }).ToList();

        MudDialog.Close(DialogResult.Ok(result));
    }

    private void Close() => MudDialog.Cancel();
}
