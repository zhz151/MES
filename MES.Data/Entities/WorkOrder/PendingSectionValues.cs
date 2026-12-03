namespace MES.Data.Entities.WorkOrder;

/// <summary>
/// 「在产节点待量」16 个生产模式的待量(kg)集合（值 = 未到达 + 正在该生产模式且未完成批次的 CurrentValidWeight 累加）。
/// <para>
/// 作为 <see cref="WorkOrderExecutionSummary"/> 的拥有类型，经 EF Core 8 <c>OwnsOne(...).ToJson()</c>
/// 存为单列 JSON（列名 <c>PendingSections</c>，nvarchar(max)）。
/// </para>
/// <para>
/// 16 个成员名 = 生产模式英文 Key（<c>ProcessKeys</c>），与 <c>ProcessDefinitions</c> 配置表逐行对应（含「成检」）。
/// 显示名称/顺序由配置表 <c>ProcessName</c>/<c>DisplayOrder</c> 决定；本类成员集是程序契约，
/// 供服务端排序/筛选取值。值 &gt; 0 才有意义，0 一律存 null（与原 <c>PendingSection*</c> 字段一致）。
/// </para>
/// </summary>
public class PendingSectionValues
{
    /// <summary>荒管处理 待量(kg)</summary>
    public decimal? RoughTubeProcessing { get; set; }

    /// <summary>在制检 待量(kg)</summary>
    public decimal? InProcessRepair { get; set; }

    /// <summary>LG110 待量(kg)</summary>
    public decimal? ColdRoll110 { get; set; }

    /// <summary>LG90 待量(kg)</summary>
    public decimal? ColdRoll90 { get; set; }

    /// <summary>LG60 待量(kg)</summary>
    public decimal? ColdRoll60 { get; set; }

    /// <summary>LG50 待量(kg)</summary>
    public decimal? ColdRoll50 { get; set; }

    /// <summary>LG30 待量(kg)</summary>
    public decimal? ColdRoll30 { get; set; }

    /// <summary>LG20 待量(kg)</summary>
    public decimal? ColdRoll20 { get; set; }

    /// <summary>LD50 待量(kg)</summary>
    public decimal? LD50 { get; set; }

    /// <summary>LD30（三辊冷轧）待量(kg)</summary>
    public decimal? ThreeRollColdRoll { get; set; }

    /// <summary>LD15 待量(kg)</summary>
    public decimal? LD15 { get; set; }

    /// <summary>冷拔 待量(kg)</summary>
    public decimal? ColdDraw { get; set; }

    /// <summary>弯管 待量(kg)</summary>
    public decimal? PipeBending { get; set; }

    /// <summary>打波 待量(kg)</summary>
    public decimal? PipeCorrugating { get; set; }

    /// <summary>打翅 待量(kg)</summary>
    public decimal? PipeFinning { get; set; }

    /// <summary>成检 待量(kg)</summary>
    public decimal? AdditionalFinalInspection { get; set; }
}
