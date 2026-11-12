using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;

namespace MES.Services.Helpers;

/// <summary>
/// 「生产参数」周期系数类配置（工段标准天数 / 默认工艺周期）变更后刷新受影响读模型。
/// 工量、工艺周期、理论截日、紧急性均由这些参数推导 → 改动后必须全量重算工单执行读模型
/// （级联订单读模型）并按全部销售订单重刷用料计划总览。
///
/// ⚠️ 调用方不得直接注入 IWorkOrderExecutionService / IWorkOrderListSummaryRefreshService：
/// 二者依赖这些配置服务（DI 循环），必须经 IServiceScopeFactory 运行时懒解析
/// （与 DailyOutputEstimateService / ConfigParameterService 同模式）。
/// 失败不影响配置保存主流程。
/// </summary>
public static class ConfigurationReadModelRefresher
{
    public static async Task RefreshAllAsync(IServiceScopeFactory scopeFactory, AppDbContext context)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var workOrderExecutionService = scope.ServiceProvider.GetRequiredService<IWorkOrderExecutionService>();
            await workOrderExecutionService.RefreshAllAsync();

            var listSummaryService = scope.ServiceProvider.GetRequiredService<IWorkOrderListSummaryRefreshService>();
            var salesOrderNos = await context.WorkOrders
                .AsNoTracking()
                .Select(wo => wo.SalesOrderNo)
                .Distinct()
                .ToListAsync();
            foreach (var soNo in salesOrderNos)
            {
                if (!string.IsNullOrWhiteSpace(soNo))
                    await listSummaryService.RefreshBySalesOrderAsync(soNo);
            }
        }
        catch (Exception ex)
        {
            // 全局配置改动属低频操作，刷新失败不影响保存结果
            System.Diagnostics.Debug.WriteLine($"读模型刷新失败: {ex.Message}");
        }
    }
}
