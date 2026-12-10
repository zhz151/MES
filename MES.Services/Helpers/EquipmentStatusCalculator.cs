using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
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

        var latestRepair = await context.RepairOrders
            .AsNoTracking()
            .Where(r => r.EquipmentId == equipmentId)
            .OrderByDescending(r => r.RepairStartTime ?? r.RepairEndTime)
            .Select(r => new { r.RepairStartTime, r.RepairEndTime })
            .FirstOrDefaultAsync();

        equipment.RunningStatus = latestRepair == null
            ? nameof(RunningStatus.Normal)
            : latestRepair.RepairEndTime != null
                ? nameof(RunningStatus.Normal)
                : latestRepair.RepairStartTime != null
                    ? nameof(RunningStatus.InProgress)
                    : nameof(RunningStatus.Pending);

        await context.SaveChangesAsync();
    }
}
