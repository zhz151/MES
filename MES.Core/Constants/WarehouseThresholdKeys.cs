namespace MES.Core.Constants;

/// <summary>
/// 仓库阈值配置键（ConfigParameter 类目 WarehouseThreshold，仓库上下文，2026-12-16 新增）。
/// 注意：与 2026-11-04 拆分的 WorkOrderWarehouseThreshold（工单-入库完结阈值）不是同一类目，勿混。
/// </summary>
public static class WarehouseThresholdKeys
{
    public const string Category = "WarehouseThreshold";

    /// <summary>普通入库完成判定进度窗口（批次当前进度距路线末端不超过该工位数即视为收尾阶段）</summary>
    public const string InboundCompleteProgressWindowKey = "InboundCompleteProgressWindow";
    public const decimal InboundCompleteProgressWindowDefault = 4m;

    /// <summary>解析进度窗口：非正回退默认 4，上限 100</summary>
    public static int ResolveInboundCompleteProgressWindow(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 100m) : (int)InboundCompleteProgressWindowDefault;
}
