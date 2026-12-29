using MES.Core.Enums;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 用料计划详情（用于点击工单号自动填充采购订单行）
/// </summary>
public class PlanDetailDto
{
    /// <summary>
    /// 工单号
    /// </summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>
    /// 物料分类（MaterialForm 枚举名）
    /// </summary>
    public MaterialForm? MaterialCategory { get; set; }

    /// <summary>
    /// 物料分类中文名
    /// </summary>

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 规格
    /// </summary>
    public string? Specification { get; set; }

    /// <summary>
    /// 单重(kg/支)
    /// </summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>
    /// 数量（支数）
    /// </summary>
    public int? Quantity { get; set; }

    /// <summary>
    /// 重量(kg)
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 要求到货日期
    /// </summary>
    public DateTime? RequiredDate { get; set; }

    /// <summary>
    /// 投料倍率(1制几)
    /// </summary>
    public int? InputMultiple { get; set; }

    /// <summary>
    /// 成材率(%)（原料类计划有值；成品采购无此列 → null，由前端按默认 100% 填充）
    /// </summary>
    public decimal? YieldRate { get; set; }
}
