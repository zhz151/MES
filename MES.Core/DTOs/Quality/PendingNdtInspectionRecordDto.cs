namespace MES.Core.DTOs.Quality;

/// <summary>
/// 待建无损检验报告的检验记录（涡流/超声波，且按成品检验唯一性同口径：同生产批号 + 检验项目 + 检验日期 + 检验员 + 定尺长度尚无报告）。
/// 字段取自检验记录 + 生产批次/工单/子标准速览衍生值，供新建页「无损检验记录」卡片一键添加。
/// </summary>
public class PendingNdtInspectionRecordDto
{
    /// <summary>检验记录 Id（前端防重复添加用）</summary>
    public int RecordId { get; set; }

    public string ProductionBatchNo { get; set; } = string.Empty;

    public DateTime InspectionDate { get; set; }

    /// <summary>检验项目（涡流 EddyCurrent / 超声波 Ultrasonic）</summary>
    public string InspectionType { get; set; } = string.Empty;

    public string? Inspector { get; set; }

    public string? ManufacturingSpec { get; set; }

    /// <summary>产类（英文 Key，见 <see cref="MES.Core.Constants.ProductStatuses"/>）</summary>
    public string? ProductStatus { get; set; }

    public bool IsFixedLength { get; set; }

    public string? FixedLength { get; set; }

    public int? Quantity { get; set; }

    public int? QualifiedQuantity { get; set; }

    public int? DefectTotalQuantity { get; set; }

    public string? DefectDescription { get; set; }

    // ===== 衍生带出字段 =====

    public string? WorkOrderNo { get; set; }

    public string? FurnaceNo { get; set; }

    public string? PlantGrade { get; set; }

    public string? StandardGrade { get; set; }

    /// <summary>产品标准（工单优先，批次兜底）</summary>
    public string? ProductStandard { get; set; }

    /// <summary>资格等级（默认 Ⅰ）</summary>
    public string? QualificationLevel { get; set; }

    /// <summary>检验标准（子标准速览对应项目值按最后一个 "-" 拆分左侧）</summary>
    public string? InspectionStandard { get; set; }

    /// <summary>检验等级（子标准速览对应项目值按最后一个 "-" 拆分右侧）</summary>
    public string? InspectionGrade { get; set; }

    /// <summary>标样尺寸（制造规格 + "*3000mm"）</summary>
    public string? StandardSampleSize { get; set; }
}
