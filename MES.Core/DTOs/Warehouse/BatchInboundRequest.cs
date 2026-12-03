using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 批量入库请求
/// </summary>
public class BatchInboundRequest
{
    /// <summary>
    /// 仓库（必须，非公共）
    /// </summary>
    [Required]
    public int WarehouseId { get; set; }

    /// <summary>
    /// 明细行
    /// </summary>
    [Required, MinLength(1)]
    public List<InboundRow> Rows { get; set; } = new();

    // ========== 以下为公共字段，填写后自动应用到所有行 ==========

    public string? InboundSource { get; set; }
    public string? SourceName { get; set; }

    /// <summary>来源备注（自由文本，2026-11-19 新增）</summary>
    public string? SourceRemark { get; set; }

    /// <summary>生产类型（ProductionType 枚举名，2026-11-19 新增）</summary>
    public string? ProductionType { get; set; }

    public DateTime? InboundDate { get; set; }

    // ===== 物料维度（2026-11-16 阶段 6：形态/质量等级，来源见 InboundSource） =====
    public MaterialForm? MaterialForm { get; set; }
    public QualityStatus? QualityStatus { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public string? HeatNo { get; set; }
    public string? ProductionBatchNo { get; set; }

    /// <summary>包装编号（仅订单成品区 FG 使用，来源 = 成品包装记录）</summary>
    public string? PackagingNo { get; set; }
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public decimal? UnitWeight { get; set; }
    public decimal? Meters { get; set; }
    public string? ActualSpecification { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public string? LocationArea { get; set; }
    public string? LocationRack { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? SourceOrderNo { get; set; }
    public int? SourceOrderSequence { get; set; }

    /// <summary>
    /// 是否启用定尺切割长度匹配硬校验（仅自动填充第2种「检验入库」按生产批号时由前端置 true）。
    /// true：对 FG 成品库 + 检验入库(InspectionInbound) + 订单类成品 + 定尺 + 生产批号非空 + 工单号非空的行，
    /// 入库长度必须命中「本工单号」定尺长度集合，否则抛 BusinessException 禁止入库。
    /// 采购/委外（第1种自动填充）与手动填写行不受影响。
    /// </summary>
    public bool EnforceCutLengthMatch { get; set; }
}

/// <summary>
/// 单条入库行
/// </summary>
public class InboundRow
{
    [Range(1, int.MaxValue, ErrorMessage = "支数必须大于0")]
    public int InitialQuantity { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "重量必须大于等于0")]
    public decimal InitialWeight { get; set; }

    // 原有可覆盖字段
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public decimal? UnitWeight { get; set; }
    public decimal? Meters { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public string? LocationArea { get; set; }
    public string? LocationRack { get; set; }
    public string? Remark { get; set; }

    // ===== 物料维度（2026-11-16 阶段 6）：行级覆盖（row ?? common 回退） =====
    public MaterialForm? MaterialForm { get; set; }
    public QualityStatus? QualityStatus { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public string? HeatNo { get; set; }
    public string? InboundSource { get; set; }
    public string? SourceName { get; set; }
    public string? SourceRemark { get; set; }
    public string? ProductionType { get; set; }
    public string? ProductionBatchNo { get; set; }
    public string? PackagingNo { get; set; }
    public string? ActualSpecification { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? SourceOrderNo { get; set; }
    public int? SourceOrderSequence { get; set; }

    /// <summary>
    /// 附加生产批号明细（仅成品库 FG 使用）。
    /// 多个生产批号合并入库时，主批号填 ProductionBatchNo，其余批号及支数填此处。
    /// </summary>
    public List<AdditionalBatchEntryDto>? AdditionalBatchEntries { get; set; }
}

/// <summary>
/// 附加生产批号明细行
/// </summary>
public class AdditionalBatchEntryDto
{
    /// <summary>
    /// 生产批号
    /// </summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 该生产批号在本库存包中的支数（允许为空 = 不填写）
    /// </summary>
    public int? Quantity { get; set; }
}

/// <summary>
/// 批量入库结果
/// </summary>
public class BatchInboundResult
{
    public int SuccessCount { get; set; }
    public List<string> InventoryBatchNos { get; set; } = new();
}
