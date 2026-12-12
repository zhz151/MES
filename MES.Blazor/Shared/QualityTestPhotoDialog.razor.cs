using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Blazor.Shared;

/// <summary>
/// 理化检验 / 炉号登记记录照片弹窗 — 查看 / 补拍 / 删除。
/// 附件统一存 <c>QualityTestAttachment</c>，按 <see cref="QualityTestType"/> + 记录 Id 归属。
/// </summary>
public partial class QualityTestPhotoDialog
{
    private const string StaleClientHint = "页面脚本未加载（页面版本过旧），请关闭本页重新打开，或按 Ctrl+Shift+R 强制刷新后再试";

    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>记录类型（化学检验 / 硬度检验 / 炉号登记 …）</summary>
    [Parameter] public QualityTestType TestType { get; set; }

    /// <summary>记录主键</summary>
    [Parameter] public int RecordId { get; set; }

    /// <summary>生产批号（仅标题展示）</summary>
    [Parameter] public string? ProductionBatchNo { get; set; }

    /// <summary>弹窗标题（如「硬度检验照片」）</summary>
    [Parameter] public string Title { get; set; } = "照片";

    /// <summary>照片张数上限</summary>
    [Parameter] public int MaxCount { get; set; } = QualityPhotoLimits.PerRecord;

    /// <summary>只读查看（列表非编辑态点「照片」）：隐藏拍照/相册/删除与上传按钮</summary>
    [Parameter] public bool ReadOnly { get; set; }

    private readonly List<ScanPhotoItem> _photos = new();
    private bool _isLoading = true;
    private bool _isBusy;
    private string? _warningMessage;

    private int PendingCount => _photos.Count(p => p.AttachmentId == null);
    private bool HasPending => PendingCount > 0;

    private Task OnPhotosChanged() => InvokeAsync(StateHasChanged);

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var metas = await LoadMetaAsync();
            if (metas == null)
            {
                Snackbar.Add("加载照片失败", Severity.Error);
                return;
            }

            foreach (var m in metas)
            {
                var bytes = await DownloadAsync(m.Id);
                if (bytes is not { Length: > 0 }) continue;

                var base64 = Convert.ToBase64String(bytes);
                string? url;
                try
                {
                    url = await JS.InvokeAsync<string?>("MES.base64ToObjectUrl", base64, m.ContentType);
                }
                catch (JSException)
                {
                    Snackbar.Add(StaleClientHint, Severity.Warning);
                    break;
                }
                if (string.IsNullOrEmpty(url)) continue;

                _photos.Add(new ScanPhotoItem
                {
                    AttachmentId = m.Id,
                    FileName = m.FileName,
                    ContentType = m.ContentType,
                    Base64 = base64,
                    PreviewUrl = url
                });
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    /// <summary>上传全部待上传照片（逐张隔离：单张失败不阻断其余）</summary>
    private async Task UploadPendingAsync()
    {
        var pending = _photos.Where(p => p.AttachmentId == null).ToList();
        if (pending.Count == 0) return;

        _isBusy = true;
        _warningMessage = null;
        var failed = 0;

        foreach (var photo in pending)
        {
            try
            {
                var bytes = Convert.FromBase64String(photo.Base64);

                var r = await AttachmentService.UploadAttachmentAsync(
                    TestType, RecordId, bytes, photo.FileName, photo.ContentType);
                if (r.Success && r.Data != null) photo.AttachmentId = r.Data.Id;
                else { failed++; _warningMessage = r.Message ?? "上传失败"; }
            }
            catch (Exception ex)
            {
                failed++;
                _warningMessage = ErrorMessageHelper.ToChinese(ex);
            }
        }

        _isBusy = false;

        if (failed == 0) Snackbar.Add($"已上传 {pending.Count} 张照片", Severity.Success);
        else Snackbar.Add($"有 {failed} 张照片上传失败：{_warningMessage}", Severity.Warning);
    }

    /// <summary>删除既有照片（回调 ScanPhotoPicker，返回 true 后由组件移除本地项）</summary>
    private async Task<bool> DeleteExistingAsync(ScanPhotoItem photo)
    {
        if (!photo.AttachmentId.HasValue) return true;

        try
        {
            var r = await AttachmentService.DeleteAttachmentAsync(TestType, RecordId, photo.AttachmentId.Value);

            if (!r.Success)
            {
                Snackbar.Add(r.Message ?? "删除照片失败", Severity.Error);
                return false;
            }

            Snackbar.Add("照片已删除", Severity.Success);
            return true;
        }
        catch (Exception ex)
        {
            Snackbar.Add($"删除照片失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            return false;
        }
    }

    private async Task<List<PhotoMeta>?> LoadMetaAsync()
    {
        var r = await AttachmentService.GetAttachmentsAsync(TestType, RecordId);
        return r.Success
            ? r.Data?.Select(a => new PhotoMeta(a.Id, a.FileName, a.ContentType)).ToList()
            : null;
    }

    private Task<byte[]?> DownloadAsync(int attachmentId)
        => AttachmentService.GetAttachmentBytesAsync(TestType, RecordId, attachmentId);

    private void Close() => MudDialog.Close();

    public async ValueTask DisposeAsync()
    {
        try { await JS.InvokeVoidAsync("MES.revokeAllObjectUrls"); } catch { }
    }

    private sealed record PhotoMeta(int Id, string FileName, string ContentType);
}
