using Microsoft.EntityFrameworkCore;
using MES.Data;

namespace MES.Services.Helpers;

/// <summary>
/// 设备物化状态计算器
/// 仅保留运行状态（RunningStatus）：由维修工单驱动，不随日期过期，仍落库供筛选/排序。
/// 点检状况 / 保养状况已改为查询时实时计算（依赖「今天」，见 EquipmentService）。
/// </summary>
public static class EquipmentStatusCalculator
{
    /// <summary>
    /// 重新计算并持久化指定设备的运行状态
    /// </summary>
    public static async Task RecalculateAndSaveAsync(AppDbContext context, int equipmentId)
    {
        await RecalculateRunningStatusAsync(context, equipmentId);
    }

    /// <summary>
    /// 重新计算并持久化指定设备的运行状态（仅维修相关操作后调用）
    /// </summary>
    public static async Task RecalculateRunningStatusAsync(AppDbContext context, int equipmentId)
    {
        var equipment = await context.Equipment.FirstOrDefaultAsync(e => e.Id == equipmentId);
        if (equipment == null) return;

        // 按「未完工维修单」判定（维修中优先于待维修），与设备台账「维修提醒」卡片同源：
        // 待维修单的 RepairStartTime/RepairEndTime 均为 null，若按时间排序会被历史已完工单挤掉。
        var openOrders = await context.RepairOrders
            .AsNoTracking()
            .Where(r => r.EquipmentId == equipmentId && r.RepairEndTime == null)
            .Select(r => new { r.RepairStartTime })
            .ToListAsync();

        equipment.RunningStatus = openOrders.Count == 0
            ? nameof(RunningStatus.Normal)
            : openOrders.Any(o => o.RepairStartTime != null)
                ? nameof(RunningStatus.InProgress)
                : nameof(RunningStatus.Pending);

        await context.SaveChangesAsync();
    }
}
