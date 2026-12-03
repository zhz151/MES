using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;
using MES.Data.Entities.Batch;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 检验记录 — 过程检验与成品检验合并后的统一记录表（2026-10-18）。
/// <para>
/// 合并口径：
/// 1) 原 <see cref="ProcessInspection"/> 行：<see cref="SectionName"/> = 生产工段键（如「表检」Inspection；
///    2026-11-01 起原「中途检」InterProcessInspection 已并入该工段）；
/// 2) 原 <see cref="FinalInspection"/> 行：<see cref="SectionName"/> = 检验工段 Key（如 HydrostaticPressure），
///    **不再保留 InspectionItem 列**，检验项一律由 SectionName 承载
///    （⚠️ 2026-11-02 起 InspectionItem 枚举已删除，检验项与生产工段并级，存量枚举名由
///    <see cref="MES.Core.Constants.InspectionItemDefs.ToSectionKey"/> 归一）；
/// 3) 人员字段统一为 <see cref="Inspector"/>（原成检侧名为 Operator）；
/// 4) 班次统一为强类型 <see cref="ShiftType"/>；
/// 5) 无损检测（涡流/超声波）的 14 项技术参数于 2026-11-01 迁至独立表 <see cref="NdtInspectionReport"/>；
/// 6) 2026-11-02：不合格口径收敛为单值 —— 原「返整/可入备库/入次品库」三档支数及其三档理论重量全部删除，
///    合并为 <see cref="DefectTotalQuantity"/>（严重次品支/次品总支数）；同批新增
///    <see cref="ConcessionQuantity"/>（让步支数，含在流转支数内）、<see cref="ConcessionDescription"/>、
///    <see cref="Remark"/>；次品重量不再计算落库。
/// </para>
/// </summary>
public class QualityInspectionRecord : BaseEntity
{
    // ========== 关联 ==========

    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 关联生产模式ID（过程检必填；成检记录可空）
    /// </summary>
    public int? ProcessGroupId { get; set; }

    // ========== 生产模式冗余字段 ==========

    /// <summary>
    /// 生产模式名称（ProcessKeys 英文 Key）
    /// </summary>
    [MaxLength(50)]
    public string? ProcessName { get; set; }

    /// <summary>
    /// 制造规格（从生产模式冗余）
    /// </summary>
    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    // ========== 执行信息 ==========

    /// <summary>
    /// 工段键 / 成品检验项目键（决定检验类型，见类注释）
    /// </summary>
    [MaxLength(50)]
    public string SectionName { get; set; } = null!;

    /// <summary>
    /// 执行序号（来自生产模式中该工段/检验项的步骤号；过程检验与成品检验一律取，无生产模式时回退 0）
    /// </summary>
    public int SequenceNumber { get; set; }

    /// <summary>
    /// 检验日期
    /// </summary>
    public DateTime InspectionDate { get; set; }

    /// <summary>
    /// 设备名称（2026-11-03 新增：手工录入，与生产记录「设备名称」同级）
    /// </summary>
    [MaxLength(100)]
    public string? EquipmentName { get; set; }

    /// <summary>
    /// 检验员 / 操作员
    /// </summary>
    [MaxLength(100)]
    public string? Inspector { get; set; }

    /// <summary>
    /// 班次
    /// </summary>
    public ShiftType? Shift { get; set; }

    // ========== 数量/重量 ==========

    /// <summary>
    /// 检验支数
    /// </summary>
    public int? Quantity { get; set; }

    /// <summary>
    /// 检验重量(kg)
    /// </summary>
    public decimal? Weight { get; set; }

    // ========== 检验结果 ==========

    /// <summary>
    /// 流转支数（合格并继续流转的支数；⚠️ 已包含让步支数）
    /// </summary>
    public int? QualifiedQuantity { get; set; }

    // ========== 不合格状况 ==========

    /// <summary>
    /// 让步支数（本质属不合格，但已并入流转支数，不单独参与支数平衡）
    /// </summary>
    public int? ConcessionQuantity { get; set; }

    /// <summary>
    /// 让步说明
    /// </summary>
    [MaxLength(500)]
    public string? ConcessionDescription { get; set; }

    /// <summary>
    /// 严重次品支数 / 次品总支数（原「返整 + 可入备库 + 入次品库」三档合计，2026-11-02 合并）
    /// </summary>
    public int? DefectTotalQuantity { get; set; }

    /// <summary>
    /// 次品情况描述
    /// </summary>
    [MaxLength(500)]
    public string? DefectDescription { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    [MaxLength(500)]
    public string? Remark { get; set; }

    // ========== 批次冗余字段 ==========

    /// <summary>
    /// 来料单位
    /// </summary>
    [MaxLength(200)]
    public string? SourceUnit { get; set; }

    /// <summary>
    /// 挂牌号
    /// </summary>
    [MaxLength(50)]
    public string? TagNo { get; set; }

    /// <summary>
    /// 生产批号（从 ProductionBatch 冗余，用于数据导入覆盖匹配）
    /// </summary>
    [MaxLength(50)]
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 规格（2026-11-17 起落库快照：新建/批量新建时取主生产批次，之后不随批次变动刷新）
    /// </summary>
    [MaxLength(100)]
    public string? Specification { get; set; }

    /// <summary>
    /// 产类（荒管/在制/成品）
    /// </summary>
    [MaxLength(20)]
    public string? ProductStatus { get; set; }

    // ========== 长度信息（2026-11-13 起：定尺标记全生产模式通用） ==========

    /// <summary>
    /// 是否定尺（2026-11-13 新增）。
    /// <para>
    /// 为 <c>true</c> 时 <see cref="FixedLength"/> 必填；为 <c>false</c> 时不参与任何定尺长度校验，定尺长度落库为空。
    /// 默认值由「批次所属工单的长度状态是否定尺族（定尺 / 多种定尺）」推导，用户可手工修改。
    /// </para>
    /// </summary>
    public bool IsFixedLength { get; set; }

    /// <summary>
    /// 定尺长度（<see cref="IsFixedLength"/> = true 时填写；过程检验亦可填写）
    /// </summary>
    [MaxLength(50)]
    public string? FixedLength { get; set; }

    // ========== 尺寸偏差范围（成检「表检」项填写） ==========

    /// <summary>
    /// 外径范围
    /// </summary>
    [MaxLength(100)]
    public string? OuterDiameterRange { get; set; }

    /// <summary>
    /// 壁厚范围
    /// </summary>
    [MaxLength(100)]
    public string? WallThicknessRange { get; set; }

    // ========== 水压/水下气压专用 ==========

    /// <summary>
    /// 压力Mpa
    /// </summary>
    public decimal? Pressure { get; set; }

    /// <summary>
    /// 保压时间s
    /// </summary>
    public int? HoldTime { get; set; }

    // ========== 其他 ==========

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入），默认 MANUAL
    /// </summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产批次
    /// </summary>
    public ProductionBatch ProductionBatch { get; set; } = null!;

    /// <summary>
    /// 所属生产模式
    /// </summary>
    public ProcessGroup? ProcessGroup { get; set; }

    /// <summary>
    /// 检验照片附件（每记录限 QualityPhotoLimits.PerRecord 张）
    /// </summary>
    public ICollection<QualityInspectionRecordAttachment> Attachments { get; set; } = new List<QualityInspectionRecordAttachment>();
}
