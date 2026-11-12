using Microsoft.AspNetCore.Components;
using MES.Core.DTOs.Order;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 订单进度树弹窗（2026-09-16）：报表页「投料产出总况-订单数」下钻卡片内点「查看进度树」时**就地弹出**
/// （不跳转 /orders/progress、不离开报表页）。
/// 树本体复用 <see cref="OrderProgressTree"/>（Compact=true：全部工单默认折叠），取数由调用方完成后经
/// <see cref="Tree"/> 传入（先取后弹，弹窗只渲染）。
/// ⚠️ 本组件无打印按钮：树样式来自 scoped CSS（MES.Blazor.styles.css），打印窗口不加载该表会丢版式；
///    需要打印请到订单进度页 /orders/progress（该页保留所见即所得打印）。
/// </summary>
public partial class OrderProgressTreeDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>进度树数据（null = 该订单无工单数据，显示提示行）</summary>
    [Parameter] public OrderProgressTreeDto? Tree { get; set; }

    private void Close() => MudDialog.Close();
}
