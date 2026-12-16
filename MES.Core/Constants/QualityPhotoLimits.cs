using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 质量上下文照片张数上限（默认值常量 + 配置表覆盖；前后端同源引用）。
/// 2026-12-16 起由 <see cref="QualityThresholdKeys.Category"/>（PhotoMaxPerRecord / PhotoMaxPerType）驱动：
/// 后端各质量服务经 IConfigParameterService 读取该类目（未配置 / 非法值回退默认 4）；
/// 前端由 DisplayMapPreloader 预加载后调用 <see cref="ApplyConfig"/> 注入（未注入即默认 4）。
/// 值经 2026-09-12 二次拍板（配合打印照片页「单列每页 2 张 / 290pt」版式）：
/// 客户端压缩后（最长边 1600px / JPEG q0.8）单张约 250~400KB，4 张/条 ≈ 1.6MB，服务器磁盘可长期承受。
/// </summary>
public static class QualityPhotoLimits
{
    /// <summary>按「记录」计数的默认上限（过程检验 / 成品检验 / 自检反馈 / 成品包装）</summary>
    public const int DefaultPerRecord = 4;

    /// <summary>按「照片类型」计数的默认上限（巡检单）</summary>
    public const int DefaultPerType = 4;

    /// <summary>按「记录」计数的当前上限（前端配置注入后生效）</summary>
    public static int PerRecord { get; private set; } = DefaultPerRecord;

    /// <summary>按「照片类型」计数的当前上限（前端配置注入后生效）</summary>
    public static int PerType { get; private set; } = DefaultPerType;

    /// <summary>按配置表映射注入上限（null / 缺项 / 非正 → 回退默认值）</summary>
    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        PerRecord = ResolvePerRecord(map != null && map.TryGetValue(QualityThresholdKeys.PhotoMaxPerRecordKey, out var r) ? r : null);
        PerType = ResolvePerType(map != null && map.TryGetValue(QualityThresholdKeys.PhotoMaxPerTypeKey, out var t) ? t : null);
    }

    /// <summary>解析「按记录」上限：非正回退默认 4，上限 1000</summary>
    public static int ResolvePerRecord(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 1000m) : DefaultPerRecord;

    /// <summary>解析「按类型」上限：非正回退默认 4，上限 1000</summary>
    public static int ResolvePerType(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 1000m) : DefaultPerType;
}
