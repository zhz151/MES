namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 冷轧排程排机估算 DTO — 按轧机类型聚合（冷轧5060/冷轧2030/冷轧三辊/冷拔）
/// 流转总量口径与排程汇总一致：仅已排程批次、近6天（在轧+待轧，PositionDiff≤6，不含远日）
/// 在制品/成品按产类（ProductStatus）拆分：产类=成品记成品，其余（在制）记在制品，成品+在制=流转总量
/// 流转总量再按轧制时间拆在轧（PositionDiff=0）与待轧（PositionDiff 1~6）
/// 机台需求数 = Σ(规格流转量 ÷ 单机单日量) ÷ 6天，四舍五入得每日台数
/// </summary>
public class ColdRollMachineEstimateDto
{
    /// <summary>轧机类型显示名（冷轧5060/冷轧2030/冷轧三辊/冷拔）</summary>
    public string MachineType { get; set; } = "";

    /// <summary>流转总量(kg)：该轧机类型排程批次近6天量（在轧+待轧）</summary>
    public decimal FlowTotalWeight { get; set; }

    /// <summary>在轧量(kg)：PositionDiff=0（批次当前正在该生产模式冷轧）的流转量</summary>
    public decimal InRollWeight { get; set; }

    /// <summary>待轧量(kg)：PositionDiff 1~6（近6天待投产）的流转量，满足 在轧+待轧=流转总量</summary>
    public decimal WaitRollWeight { get; set; }

    /// <summary>在制品(kg)：产类≠成品的流转量之和（按 ProductStatus 计算，非最后生产模式判定）</summary>
    public decimal InProcessWeight { get; set; }

    /// <summary>成品(kg)：产类=成品的流转量之和（制造规格=成品规格且制造物品含成品含义）</summary>
    public decimal FinishedWeight { get; set; }

    /// <summary>机台需求数（每日台数，四舍五入）</summary>
    public int MachineCount { get; set; }

    /// <summary>日产流转量(kg)：6天流转总量 ÷ 6，即日均需处理量（与机台需求数同口径，便于对照）</summary>
    public decimal DailyFlowWeight { get; set; }
}
