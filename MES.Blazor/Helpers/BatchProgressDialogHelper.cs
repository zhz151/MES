using MudBlazor;
using MES.Blazor.Shared;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「点生产批号 → 就地弹批次执行进度」的共用入口（不跳转批次详情页）。
/// 卡片数据来自 api/batch/{id}/tracking（仅需登录），无额外权限门禁。
/// </summary>
public static class BatchProgressDialogHelper
{
    public static async Task ShowAsync(IDialogService dialogService, int batchId, string? batchNo)
    {
        if (batchId <= 0) return;

        var parameters = new DialogParameters
        {
            { nameof(BatchProgressDialog.BatchId), batchId },
            { nameof(BatchProgressDialog.ProductionBatchNo), batchNo }
        };
        // ⚠️ MudBlazor 6.19：MaxWidth.ExtraLarge=1920px 再叠 FullWidth 会几乎满屏，
        // 卡片是 inline-flex 定宽 → 右侧大片留白；用 Large(1280px) 且不开 FullWidth。
        var options = new DialogOptions
        {
            MaxWidth = MaxWidth.Large,
            CloseOnEscapeKey = true
        };
        await dialogService.ShowAsync<BatchProgressDialog>("批次执行进度", parameters, options);
    }
}
