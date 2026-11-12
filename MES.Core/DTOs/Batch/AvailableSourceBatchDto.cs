using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 可选源生产批次（「编号拆分」投料的源批次）
/// <para>
/// 候选范围：工单号=「非工单」且状态=「完成」且生产模式中无「入库」工段。
/// 拆分行表示「本批次把源批次的成品继续往下做」，故 Specification/LengthStatus/UnitWeight
/// 取源批次的<b>成品侧</b>值（最后生产模式的制造规格 / 成品长度状态 / 成品单支重），
/// 而非源批次当初领用的原料信息。
/// </para>
/// </summary>
public class AvailableSourceBatchDto
{
    /// <summary>
    /// 源生产批次ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 源生产批号
    /// </summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 源批次关联工单号
    /// </summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 源批次状态（候选恒为 Completed=完成）
    /// </summary>
    public BatchStatus Status { get; set; }

    /// <summary>
    /// 源批次投料炉号
    /// </summary>
    public string? HeatNo { get; set; }

    /// <summary>
    /// 源批次工厂牌号
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 源批次最后生产模式的制造规格（无生产模式时回退成品规格）
    /// </summary>
    public string? Specification { get; set; }

    /// <summary>
    /// 源批次投料原料类型
    /// </summary>
    public MaterialType? MaterialType { get; set; }

    /// <summary>
    /// 源批次来料单位
    /// </summary>
    public string? SourceName { get; set; }

    /// <summary>
    /// 源批次成品长度状态
    /// </summary>
    public LengthStatus? LengthStatus { get; set; }

    /// <summary>
    /// 源批次成品单支重(kg)
    /// </summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>
    /// 源批次现有效原料支数
    /// </summary>
    public int? CurrentValidQty { get; set; }

    /// <summary>
    /// 源批次现有效原料重量(kg)
    /// </summary>
    public decimal? CurrentValidWeight { get; set; }
}
