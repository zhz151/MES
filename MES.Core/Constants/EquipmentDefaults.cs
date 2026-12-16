using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 新建设备默认点检/保养周期天数（默认值常量 + 配置表覆盖）。
/// 由 EquipmentThreshold 类目（DefaultInspectionCycleDays 默认 7 / DefaultMaintCycleDays 默认 30）驱动：
/// 后端由 API 启动 + ConfigParameterService 写操作刷新静态快照；前端由 DisplayMapPreloader 预加载注入。
/// </summary>
public static class EquipmentDefaults
{
    /// <summary>当前默认点检周期(天)</summary>
    public static int InspectionCycleDays { get; private set; } = (int)EquipmentThresholdKeys.DefaultInspectionCycleDaysDefault;

    /// <summary>当前默认保养周期(天)</summary>
    public static int MaintCycleDays { get; private set; } = (int)EquipmentThresholdKeys.DefaultMaintCycleDaysDefault;

    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        InspectionCycleDays = EquipmentThresholdKeys.ResolveCycleDays(
            map != null && map.TryGetValue(EquipmentThresholdKeys.DefaultInspectionCycleDaysKey, out var i) ? i : null,
            EquipmentThresholdKeys.DefaultInspectionCycleDaysDefault);
        MaintCycleDays = EquipmentThresholdKeys.ResolveCycleDays(
            map != null && map.TryGetValue(EquipmentThresholdKeys.DefaultMaintCycleDaysKey, out var m) ? m : null,
            EquipmentThresholdKeys.DefaultMaintCycleDaysDefault);
    }
}
