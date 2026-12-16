using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 生产记录照片张数上限（默认值常量 + 配置表覆盖；前后端同源引用）。
/// 2026-12-16 起由 ProductionThreshold 类目 ProductionThreshold / PhotoMaxPerRecord 驱动：
/// 后端由 API 启动 + ConfigParameterService 写操作刷新静态快照；前端由 DisplayMapPreloader 预加载注入。
/// 未注入/缺项/非法值回退默认 4。
/// 客户端压缩后单张约 250~400KB，4 张/条 ≈ 1.6MB。
/// </summary>
public static class ProductionRecordPhotoLimits
{
    /// <summary>默认上限</summary>
    public const int DefaultPerRecord = 4;

    /// <summary>配置类目（ProductionThreshold）与键（PhotoMaxPerRecord）</summary>
    public const string ConfigCategory = "ProductionThreshold";
    public const string ConfigKey = "PhotoMaxPerRecord";

    /// <summary>按「生产记录」计数的当前上限（配置注入后生效）</summary>
    public static int PerRecord { get; private set; } = DefaultPerRecord;

    /// <summary>按配置表映射注入上限（null / 缺项 / 非正 → 回退默认值）</summary>
    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        PerRecord = ResolvePerRecord(map != null && map.TryGetValue(ConfigKey, out var v) ? v : null);
    }

    /// <summary>解析上限：非正回退默认 4，上限 1000</summary>
    public static int ResolvePerRecord(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 1000m) : DefaultPerRecord;
}
