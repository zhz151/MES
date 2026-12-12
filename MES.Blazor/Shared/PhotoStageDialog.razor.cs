using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;

namespace MES.Blazor.Shared;

/// <summary>
/// 新建页照片暂存弹窗（2026-12-12）。
/// 只维护传入的 <see cref="Photos"/> 列表（父子共用实例），不调用服务端；
/// 主记录创建成功后由页面按返回 Id 串行上传（失败不阻断，可到列表补传）。
/// </summary>
public partial class PhotoStageDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>照片列表（父子共用同一实例，组件内直接增删）</summary>
    [Parameter] public List<ScanPhotoItem> Photos { get; set; } = new();

    /// <summary>弹窗标题</summary>
    [Parameter] public string Title { get; set; } = "照片";

    /// <summary>标题后缀（如设备名称、生产批号，仅展示）</summary>
    [Parameter] public string? TitleSuffix { get; set; }

    /// <summary>暂存说明文案</summary>
    [Parameter] public string Hint { get; set; } = "照片将在本行保存成功后自动上传；如上传失败，可到对应列表补传。";

    /// <summary>照片张数上限</summary>
    [Parameter] public int MaxCount { get; set; } = QualityPhotoLimits.PerRecord;

    private bool _rehydrating;

    /// <summary>
    /// 照片列表变化（新增 / 移除）→ 先补生成缺失的预览地址，再重渲染本组件，
    /// 保证「完成（N 张）」计数与缩略图正确。
    /// ⚠️ 本弹窗关闭时不 revoke Blob URL（照片在页面内存中继续使用），
    /// 仅当预览地址缺失时才重建。
    /// </summary>
    private async Task OnPhotosChanged()
    {
        await RehydratePreviewsAsync();
        await InvokeAsync(StateHasChanged);
    }

    protected override async Task OnInitializedAsync()
    {
        await RehydratePreviewsAsync();
    }

    private async Task RehydratePreviewsAsync()
    {
        if (_rehydrating) return;
        _rehydrating = true;
        try
        {
            foreach (var photo in Photos)
            {
                if (!string.IsNullOrEmpty(photo.PreviewUrl)) continue;
                if (string.IsNullOrEmpty(photo.Base64)) continue;

                try
                {
                    var url = await JS.InvokeAsync<string?>(
                        "MES.base64ToObjectUrl", photo.Base64, photo.ContentType);
                    if (!string.IsNullOrEmpty(url)) photo.PreviewUrl = url;
                }
                catch (JSException)
                {
                    Snackbar.Add("页面脚本未加载（页面版本过旧），请关闭本页重新打开，或按 Ctrl+Shift+R 强制刷新后再试", Severity.Warning);
                    break;
                }
            }
        }
        finally
        {
            _rehydrating = false;
        }
    }

    private void Close() => MudDialog.Close();
}
