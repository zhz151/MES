using MES.Core.Helpers;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 「普通入库」完成判定共享口径（2026-11-29 用户拍板，三处消费同源）：
/// ① 生产记录实时进度卡（<c>ProductionRecordService.GetTrackingVisualAsync</c>）；
/// ② 单批次读模型刷新（<c>ProductionRecordService.UpdateBatchTrackingFromRecordsAsync</c>）；
/// ③ 批量读模型刷新（<c>ProductionRecordService.BatchUpdateTrackingFromRecordsAsync</c>）；
/// ④ 对外加工成品入库联动（<c>EntrustedInventoryService.MarkFinishedInboundBatchesCompletedAsync</c>）。
/// <para>
/// 批次含「普通入库」工段时，<b>入库记录 = 完成信号</b>，但须同时满足两个条件：
/// （1）<b>入库规格 ≡ 批次成品规格</b>（数值序列比较：67×5 的次品入库不算完成，须 38×3 成品入库）；
/// （2）<b>批次进度处于路线末端 <see cref="ProgressWindow"/> 个工位内</b>（防止早期原料入库误判完成）。
/// </para>
/// <para>
/// ⚠️ <b>无质量档门禁</b>：合格 / 次品 / 报废一律认（全不合格批次亦须能完成，用户明确「报废也认」）。
/// ⚠️ <b>「有效投料重=0 → 任意入库即完成」旧兜底已删除</b>（用户在批次中已禁用该分支）。
/// ⚠️ 包装入库与普通入库二选一（见 BatchService 校验），含普通入库工段的批次必无成品包装记录，
///    故进度计算**不计包装工位**不会遗漏。
/// </para>
/// </summary>
public static class WarehouseCompletionHelper
{
    /// <summary>进度窗口默认值：批次当前进度距路线末端不超过该工位数即视为「已进入收尾阶段」。</summary>
    public const int DefaultProgressWindow = 4;

    /// <summary>
    /// 进度窗口当前值（配置表 WarehouseThreshold / InboundCompleteProgressWindow 驱动，
    /// 由 API 启动 + ConfigParameterService 写操作刷新；未注入回退默认 4）。
    /// </summary>
    public static int ProgressWindow { get; private set; } = DefaultProgressWindow;

    /// <summary>按配置表映射注入进度窗口（null / 缺项 / 非正 → 回退默认值）</summary>
    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
        => ProgressWindow = MES.Core.Constants.WarehouseThresholdKeys.ResolveInboundCompleteProgressWindow(
            map != null && map.TryGetValue(MES.Core.Constants.WarehouseThresholdKeys.InboundCompleteProgressWindowKey, out var v) ? v : null);

    /// <summary>
    /// 是否对外加工批次（以「加工单号」为判据：<c>BatchService</c> 仅在
    /// <see cref="MES.Core.Constants.ProductionTypeKeys.ExternalProcessing"/> 时写入该字段）。
    /// <para>
    /// 2026-11-29 用户拍板：对外加工成品入 <c>EntrustedInventoryBatch</c> 台账，
    /// 普通批次入 <c>InventoryBatch</c> 台账，两条链各认自己的批次，
    /// 防止入库录错台账时跨链误置完成。
    /// </para>
    /// </summary>
    public static bool IsEntrustedProcessing(ProductionBatch batch)
        => !string.IsNullOrWhiteSpace(batch.ProcessingOrderNo);

    /// <summary>批次是否存在「普通入库」工位（任一生 产模式有 Warehouse 执行序号即可）。</summary>
    public static bool HasWarehouseSection(ProductionBatch batch)
        => batch.ProcessGroups != null && batch.ProcessGroups.Any(pg => pg.Warehouse.HasValue);

    /// <summary>路线的全局最后一个工位序号（空路线返回 -1）。</summary>
    public static int GetRouteLastGlobalSeq(ProductionBatch batch)
    {
        if (batch.ProcessGroups == null) return -1;
        var map = batch.ProcessGroups.BuildGlobalSectionSequenceMap();
        return map.Count > 0 ? map.Values.Max() : -1;
    }

    /// <summary>
    /// 进度是否已进入收尾阶段：<c>末位工位号 − 当前进度工位号 ≤ <see cref="ProgressWindow"/></c>。
    /// <paramref name="progressSeq"/> &lt; 0（尚未有任何执行）时，仅在路线本身很短（总工位数 ≤ 窗口）时成立。
    /// </summary>
    public static bool IsProgressNearRouteEnd(ProductionBatch batch, int progressSeq)
    {
        var last = GetRouteLastGlobalSeq(batch);
        if (last < 0) return false;
        return progressSeq < 0
            ? last + 1 <= ProgressWindow
            : last - progressSeq <= ProgressWindow;
    }

    /// <summary>
    /// 是否存在「规格与批次成品规格数值等价」的入库记录。
    /// 规格比较走 <see cref="SpecificationComparer.AreEquivalent(string?, string?)"/>（Φ108×6 ≡ 108*6，忽略符号/全角）。
    /// 批次成品规格为空时恒不成立（避免无规格批次误判完成）。
    /// <para>
    /// 2026-11-29 用户拍板：<b>材料形态（半成品/余料/成品等）不作门槛</b>，只按规格匹配
    /// （对外加工成品区入库常录为半成品/余料形态，但规格已是成品规格时亦应置完成）。
    /// </para>
    /// </summary>
    public static bool IsSpecificationMatched(
        ProductionBatch batch,
        IEnumerable<string?> inbounds)
    {
        var batchSpec = batch.Specification;
        if (string.IsNullOrWhiteSpace(batchSpec)) return false;
        return inbounds.Any(spec => SpecificationComparer.AreEquivalent(spec, batchSpec) == true);
    }

    /// <summary>
    /// 进度工位号 = 生产记录 / 工段委外（取截止工位）/ 检验记录 的最大全局工位号（空集取 -1）。
    /// 与 <c>ComputeBatchTrackingCore</c> 的 overallMaxSeq 同口径（包装工位因二选一互斥此处不计）。
    /// </summary>
    public static int ComputeProgressSeq(
        Dictionary<(int ProcessGroupId, string SectionKey), int> globalSeqMap,
        IEnumerable<(int ProcessGroupId, string? SectionName)> records,
        IEnumerable<(int ProcessGroupId, string? EndSectionName)> outsources,
        IEnumerable<(int? ProcessGroupId, string? SectionName)> inspections)
    {
        var maxRecord = records
            .Select(r => globalSeqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? -1)
            .DefaultIfEmpty(-1)
            .Max();
        var maxOutsource = outsources
            .Select(o => globalSeqMap.GetGlobalSectionSequence(o.ProcessGroupId, o.EndSectionName) ?? -1)
            .DefaultIfEmpty(-1)
            .Max();
        var maxInspection = inspections
            .Select(p => globalSeqMap.GetGlobalSectionSequence(p.ProcessGroupId ?? 0, p.SectionName) ?? -1)
            .DefaultIfEmpty(-1)
            .Max();
        return Math.Max(Math.Max(maxRecord, maxOutsource), maxInspection);
    }

    /// <summary>
    /// 综合判定：批次含普通入库工段 <b>且</b> 进度进入收尾 <b>且</b> 存在规格匹配的成品入库。
    /// </summary>
    public static bool IsWarehouseInboundCompletesBatch(
        ProductionBatch batch,
        int progressSeq,
        IEnumerable<string?> inbounds)
        => HasWarehouseSection(batch)
           && IsProgressNearRouteEnd(batch, progressSeq)
           && IsSpecificationMatched(batch, inbounds);
}
