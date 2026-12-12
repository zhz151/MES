using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 通用照片查看器 — 默认原始尺寸（100%），可放大/缩小/适应屏幕，拖动平移。
/// 舞台固定定位 + overflow:hidden，放大后不产生滚动条（用拖动查看超出部分）。
/// </summary>
public partial class PhotoViewerDialog
{
    private const double MinZoom = 0.5;
    private const double MaxZoom = 4.0;
    private const double WheelStep = 0.25;

    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>图片地址（Blob URL）</summary>
    [Parameter] public string Url { get; set; } = "";

    /// <summary>文件名（顶部说明，可空）</summary>
    [Parameter] public string? FileName { get; set; }

    private double _zoom = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _fitMode;
    private bool _dragging;
    private double _dragStartX;
    private double _dragStartY;
    private double _dragOffsetX;
    private double _dragOffsetY;

    private string ZoomText => _fitMode ? "适应" : $"{Math.Round(_zoom * 100):0}%";

    private string ImageStyle => _fitMode
        ? ""
        : $"transform: translate({_offsetX.ToString("0.##", CultureInfo.InvariantCulture)}px, {_offsetY.ToString("0.##", CultureInfo.InvariantCulture)}px) " +
          $"scale({_zoom.ToString("0.##", CultureInfo.InvariantCulture)});";

    private void ZoomBy(double delta)
    {
        _fitMode = false;
        _zoom = Math.Clamp(Math.Round(_zoom + delta, 2), MinZoom, MaxZoom);
    }

    /// <summary>恢复原始尺寸（100%），并清除平移</summary>
    private void ResetTo100()
    {
        _fitMode = false;
        _zoom = 1;
        _offsetX = 0;
        _offsetY = 0;
    }

    /// <summary>按容器自适应（保持比例、不放大）</summary>
    private void FitToScreen()
    {
        _fitMode = true;
        _offsetX = 0;
        _offsetY = 0;
    }

    private void ToggleFit()
    {
        if (_fitMode) ResetTo100();
        else FitToScreen();
    }

    private void OnWheel(WheelEventArgs e)
    {
        // 向上滚（DeltaY < 0）放大；按 100% 为基准逐档缩放
        ZoomBy(e.DeltaY < 0 ? WheelStep : -WheelStep);
    }

    private void StartDrag(MouseEventArgs e)
    {
        _dragging = true;
        _dragStartX = e.ClientX;
        _dragStartY = e.ClientY;
        _dragOffsetX = _offsetX;
        _dragOffsetY = _offsetY;
    }

    private void OnDrag(MouseEventArgs e)
    {
        if (!_dragging || _fitMode) return;
        _offsetX = _dragOffsetX + (e.ClientX - _dragStartX);
        _offsetY = _dragOffsetY + (e.ClientY - _dragStartY);
    }

    private void EndDrag(MouseEventArgs e) => _dragging = false;

    private void Close() => MudDialog.Close();
}
