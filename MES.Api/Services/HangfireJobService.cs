// 文件路径: MES.Api/Services/HangfireJobService.cs

using MES.Data;
using MES.Core.Constants;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.WorkOrder;
using Microsoft.EntityFrameworkCore;

namespace MES.Api.Services;

/// <summary>
/// Hangfire 定时任务服务
/// </summary>
public class HangfireJobService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<HangfireJobService> _logger;

    public HangfireJobService(IServiceProvider serviceProvider, ILogger<HangfireJobService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <summary>
    /// 清理过期通知（保留30天）定时任务
    /// </summary>
    public async Task CleanupOldNotificationsJob()
    {
        _logger.LogInformation("开始执行清理过期通知定时任务");

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var cutoff = DateTimeOffset.Now.AddDays(-30);
            var oldNotifications = await context.Notifications
                .Where(n => n.CreatedTime < cutoff)
                .ToListAsync();
            var count = oldNotifications.Count;

            if (count > 0)
            {
                context.Notifications.RemoveRange(oldNotifications);
                await context.SaveChangesAsync();
            }

            _logger.LogInformation("清理过期通知完成，共删除 {Count} 条记录", count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清理过期通知定时任务执行失败");
            throw;
        }
    }

    /// <summary>
    /// 附件过期清理定时任务（每天凌晨 3:10）
    /// 按「系统参数 → AttachmentRetention」配置的保留年限，分批删除过期附件（数据库记录 + 磁盘文件）：
    /// 生产记录照片 / 检验记录照片 / 巡检（含整改验证）照片默认 1 年，自检反馈照片默认 5 年。
    /// </summary>
    public async Task CleanupExpiredAttachmentsJob()
    {
        _logger.LogInformation("开始执行附件过期清理定时任务");

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IAttachmentRetentionService>();
            var result = await service.CleanupExpiredAsync();

            if (!result.Enabled)
            {
                _logger.LogInformation("附件过期清理已停用，本次未删除任何附件");
                return;
            }

            _logger.LogInformation(
                "附件过期清理完成：生产记录 {Production} 条/{ProductionBytes} 字节，检验记录 {Quality} 条/{QualityBytes} 字节，" +
                "巡检 {Patrol} 条/{PatrolBytes} 字节，自检反馈 {Feedback} 条/{FeedbackBytes} 字节；" +
                "合计 {Total} 条/{TotalBytes} 字节，文件删除失败 {Failures} 次",
                result.ProductionRecordDeleted, result.ProductionRecordBytes,
                result.QualityInspectionDeleted, result.QualityInspectionBytes,
                result.InspectionPatrolDeleted, result.InspectionPatrolBytes,
                result.NonconformingFeedbackDeleted, result.NonconformingFeedbackBytes,
                result.TotalDeleted, result.TotalBytes, result.FileDeleteFailures);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "附件过期清理定时任务执行失败");
            throw;
        }
    }

    /// <summary>
    /// 登录日志过期清理定时任务（每天 03:40）：保留最近 365 天，分批删除更早记录。
    /// </summary>
    public async Task CleanupOldLoginLogsJob()
    {
        _logger.LogInformation("开始执行登录日志过期清理定时任务");

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var cutoff = DateTimeOffset.Now.AddDays(-365);
            const int batchSize = 500;
            var total = 0;

            while (true)
            {
                var batch = await context.LoginLogs
                    .Where(l => l.CreatedTime < cutoff)
                    .OrderBy(l => l.CreatedTime)
                    .Take(batchSize)
                    .ToListAsync();
                if (batch.Count == 0) break;

                context.LoginLogs.RemoveRange(batch);
                await context.SaveChangesAsync();
                total += batch.Count;
            }

            _logger.LogInformation("登录日志过期清理完成，共删除 {Count} 条记录（保留最近 365 天）", total);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "登录日志过期清理定时任务执行失败");
            throw;
        }
    }

    /// <summary>
    /// 操作日志过期清理定时任务（每天 03:50）：保留最近 365 天，分批删除更早记录。
    /// </summary>
    public async Task CleanupOldOperationLogsJob()
    {
        _logger.LogInformation("开始执行操作日志过期清理定时任务");

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var cutoff = DateTimeOffset.Now.AddDays(-365);
            const int batchSize = 500;
            var total = 0;

            while (true)
            {
                var batch = await context.OperationLogs
                    .Where(l => l.CreatedTime < cutoff)
                    .OrderBy(l => l.CreatedTime)
                    .Take(batchSize)
                    .ToListAsync();
                if (batch.Count == 0) break;

                context.OperationLogs.RemoveRange(batch);
                await context.SaveChangesAsync();
                total += batch.Count;
            }

            _logger.LogInformation("操作日志过期清理完成，共删除 {Count} 条记录（保留最近 365 天）", total);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "操作日志过期清理定时任务执行失败");
            throw;
        }
    }

    /// <summary>
    /// 全项目数据更新定时任务（中午 11:55 / 晚上 23:55 各一次）
    /// 兜底重建所有物化读模型 + 失效派生缓存，修复增量刷新漏网/异常数据导致的不同步。
    /// 执行顺序关键：WorkOrderExecutionSummary 先刷（数据源最广）→ OrderListSummary/WorkOrderListSummary（依赖执行读模型聚合）。
    /// </summary>
    public async Task FullProjectDataRefreshJob()
    {
        _logger.LogInformation("========== 开始全项目数据更新定时任务 ==========");

        try
        {
            // 每步独立 scope（独立 DbContext），隔离跟踪状态，避免连续刷新不同读模型共享 context 的实体跟踪冲突
            // 1. 工单执行状况读模型全量重建（WorkOrderExecutionSummary，其他读模型的数据源）
            await RunStepAsync("工单执行状况全量刷新",
                sp => sp.GetRequiredService<IWorkOrderExecutionService>().RefreshAllAsync());

            // 2. 订单列表读模型全量重建（OrderListSummary，从执行读模型聚合 ScheduleStage/UrgencyLevel 等）
            await RunStepAsync("订单列表全量刷新",
                sp => sp.GetRequiredService<IOrderService>().RefreshAllAsync());

            // 3. 用料计划总览读模型全量重建（WorkOrderListSummary，依赖批次有效产出 + 执行读模型排程档位）
            await RunStepAsync("用料计划总览全量刷新",
                sp => sp.GetRequiredService<IWorkOrderListSummaryRefreshService>().RefreshAllAsync());

            // 4. 失效派生缓存：冷轧排程三缓存键（MachineEstimate/ScheduleSuggestion/MachineGroup）
            await RunStepAsync("派生缓存失效", async sp =>
            {
                var cache = sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
                cache.Remove(CacheKeys.ColdRollPlanMachineEstimate);
                cache.Remove(CacheKeys.ColdRollPlanScheduleSuggestion);
                cache.Remove(CacheKeys.ColdRollPlanMachineGroups);
                await Task.CompletedTask;
            });

            _logger.LogInformation("========== 全项目数据更新定时任务完成 ==========");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "全项目数据更新定时任务失败");
            throw;
        }
    }

    /// <summary>
    /// 工作日历窗口续期（每月 1 日 04:20）：补齐「今日 −6 个月 ~ 今日 +12 个月」内缺失的自然日，
    /// 默认规则=周日休息、其余工作；已有记录（含现场手工调整）不覆盖。
    /// </summary>
    public async Task TopUpWorkCalendarJob()
    {
        _logger.LogInformation("开始执行工作日历窗口续期定时任务");

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<MES.Core.Interfaces.Configuration.IWorkCalendarService>();
            await service.EnsureWindowAsync();
            _logger.LogInformation("工作日历窗口续期完成");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "工作日历窗口续期定时任务执行失败");
            throw;
        }
    }

    /// <summary>执行单个刷新步骤（独立 scope）并记录成功/失败日志（单步失败不中断后续步骤）</summary>
    private async Task RunStepAsync(string stepName, Func<IServiceProvider, Task> action)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            await action(scope.ServiceProvider);
            _logger.LogInformation("全项目数据更新步骤成功: {Step}", stepName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "全项目数据更新步骤失败: {Step}", stepName);
        }
    }
}