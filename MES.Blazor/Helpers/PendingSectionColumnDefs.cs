using MES.Core.Constants;

namespace MES.Blazor.Helpers;

/// <summary>
/// G18「在产节点待量」16 个生产模式列的共享定义。
/// <para>
/// 顺序同 ProcessDefinitions 配置表 DisplayOrder，含「成检」；
/// Key = 生产模式英文 Key = DTO 属性名 = 可排序/筛选字段；DefaultName 为配置缺失时的中文兜底。
/// </para>
/// <para>
/// ⚠️ 抽自「工单执行」页（<c>WorkOrderExecution</c>），供「工单排程」页（<c>WorkOrderSchedules</c>）共用，
/// 避免两页列集漂移。注意 <see cref="ProcessKeys.All"/> 只含 9 个 Key，不能作为本 16 列表来源。
/// </para>
/// </summary>
public static class PendingSectionColumnDefs
{
    /// <summary>16 个生产模式待量列定义（Key = DTO 属性名 = 实体 <c>PendingSectionValues</c> 属性名）</summary>
    public static readonly (string Key, string DefaultName)[] Items =
    {
        (ProcessKeys.RoughTubeProcessing, "荒管处理"),
        (ProcessKeys.InProcessRepair,     "在制检"),
        (ProcessKeys.ColdRoll110,         "LG110"),
        (ProcessKeys.ColdRoll90,          "LG90"),
        (ProcessKeys.ColdRoll60,          "LG60"),
        (ProcessKeys.ColdRoll50,          "LG50"),
        (ProcessKeys.ColdRoll30,          "LG30"),
        (ProcessKeys.ColdRoll20,          "LG20"),
        (ProcessKeys.LD50,                "LD50"),
        (ProcessKeys.ThreeRollColdRoll,   "LD30"),
        (ProcessKeys.LD15,                "LD15"),
        (ProcessKeys.ColdDraw,            "冷拔"),
        (ProcessKeys.AdditionalFinalInspection, "成检"),
        (ProcessKeys.PipeBending,         "弯管"),
        (ProcessKeys.PipeCorrugating,     "打波"),
        (ProcessKeys.PipeFinning,         "打翅"),
    };

    /// <summary>G18 待量列显示名：优先 ProcessDefinitions 配置表（ProcessDisplayHelper.OverrideMap），缺省回落内置中文</summary>
    public static string ResolveName(string key, string fallback)
        => ProcessDisplayHelper.OverrideMap != null
           && ProcessDisplayHelper.OverrideMap.TryGetValue(key, out var cn)
           && !string.IsNullOrEmpty(cn)
            ? cn
            : fallback;
}
