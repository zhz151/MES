using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 可用库存批次 DTO（展示给用户选择）
/// </summary>
public class AvailableInventoryBatchDto
{
    /// <summary>
    /// 批次ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 入库号
    /// </summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>
    /// 物料形态（2026-11-16 阶段 6：原「物料名称」旧枚举改为三维）
    /// </summary>
    public MaterialForm? MaterialForm { get; set; }
    public string? MaterialFormDisplay => MaterialForm.HasValue ? EnumHelper.GetDisplayName(MaterialForm.Value) : null;

    /// <summary>
    /// 物料质量等级
    /// </summary>
    public QualityStatus? QualityStatus { get; set; }
    public string? QualityStatusDisplay => QualityStatus.HasValue ? EnumHelper.GetDisplayName(QualityStatus.Value) : null;

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>
    /// 规格
    /// </summary>
    public string Specification { get; set; } = null!;

    /// <summary>
    /// 实际规格（原实测外径/实测壁厚已删除，实测值由实际规格解析）
    /// </summary>
    public string? ActualSpecification { get; set; }

    /// <summary>
    /// 长度状态
    /// </summary>
    public LengthStatus? LengthStatus { get; set; }

    /// <summary>
    /// 最小长度(mm)
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度(mm)
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 剩余支数（物理剩余）
    /// </summary>
    public int RemainingQuantity { get; set; }

    /// <summary>
    /// 剩余重量(kg)（物理剩余）
    /// </summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>
    /// 单重(kg/支)
    /// </summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>
    /// 制造状态
    /// </summary>
    public DeliveryState? ManufacturingStatus { get; set; }

    /// <summary>
    /// 放置区域
    /// </summary>
    public string? LocationArea { get; set; }

    /// <summary>
    /// 放置架号
    /// </summary>
    public string? LocationRack { get; set; }
}
