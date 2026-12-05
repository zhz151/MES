using MudBlazor;
using MES.Blazor.Services;
using MES.Blazor.Shared;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「点订单号 / 工单号 → 就地弹订单进度树」的共用入口（先取数再弹；失败/无数据以 Snackbar 提示）。
/// 交互与「工单执行」页一致：workOrderNo 为空 → 整棵订单树；
/// 非空 → 只出该工单的二级卡及其下方内容（默认展开、内部可折叠），不渲染订单头与其它工单。
/// </summary>
public static class OrderProgressDialogHelper
{
    public static async Task ShowAsync(
        IDialogService dialogService,
        OrderProgressService orderProgressService,
        ISnackbar snackbar,
        string? salesOrderNo,
        string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
        {
            snackbar.Add("该行缺少订单号，无法查看进度树", Severity.Warning);
            return;
        }

        var resp = await orderProgressService.GetAsync(salesOrderNo);
        if (!resp.Success)
        {
            snackbar.Add(string.IsNullOrEmpty(resp.Message) ? "获取订单进度树失败" : resp.Message, Severity.Error);
            return;
        }
        if (resp.Data is null)
        {
            snackbar.Add("未找到该订单的工单数据", Severity.Info);
            return;
        }

        var parameters = new DialogParameters
        {
            ["Tree"] = resp.Data,
            ["WorkOrderNo"] = workOrderNo,
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = false, CloseButton = true };
        await dialogService.ShowAsync<OrderProgressTreeDialog>("订单进度树", parameters, options);
    }
}
