using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 维修记录照片张数上限（默认值常量 + 配置表覆盖；前后端同源引用）。
/// 2026-12-16 起由 <see cref="EquipmentThresholdKeys"/>（EquipmentThreshold / PhotoMaxPerRecord）驱动：
/// 后端由 API 启动 + ConfigParameterService 写操作刷新静态快照；前端由 DisplayMapPreloader 预加载注入。
/// 未注入/缺项/非法值回退默认 4。
/// </summary>
public static class RepairOrderPhotoLimits
{
    /// <summary>默认上限</summary>
    public const int DefaultPerRecord = 4;

    /// <summary>按「维修记录」计数的当前上限（配置注入后生效）</summary>
    public static int PerRecord { get; private set; } = DefaultPerRecord;

    /// <summary>按配置表映射注入上限（null / 缺项 / 非正 → 回退默认值）</summary>
    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        PerRecord = ResolvePerRecord(map != null && map.TryGetValue(EquipmentThresholdKeys.PhotoMaxPerRecordKey, out var v) ? v : null);
    }

    /// <summary>解析上限：非正回退默认 4，上限 1000</summary>
    public static int ResolvePerRecord(decimal? configured)
        => EquipmentThresholdKeys.ResolvePhotoMaxPerRecord(configured);
}
