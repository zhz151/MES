using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 成品包装记录（2026-11-15 新增）—— 一条记录 = 一包。
///
/// <para>基础组：日期 / 班次 / 操作人 / 生产批号 / 附加批次 / 入库向 / 支数 / 重量 / 米数 / 理算重量 / 包装备注。</para>
/// <para>落库组：炉号 / 归属工单号 / 长度状态 / 工厂牌号 / 名义规格 / 实际规格 / 制造状态 / 制态附录
/// （2026-11-24 起「工厂牌号 / 名义规格 / 制造状态 / 制态附录」由实时取数改为落库快照，见各属性注释）。</para>
/// <para>不落库：订单号 / 标准牌号 / 产品标准 / 生产工单号 —— 2026-11-24 起包装单据不再承载生产追溯，
/// 来源工单经生产批号反查生产批次可得。</para>
/// <para>定尺族（Fixed / MultiFixed）时支数与米数由 <see cref="CutLines"/> 子表驱动（只读），
/// 理算重量按公式自动计算（只读）；非定尺族三者可手工录入。</para>
/// </summary>
public class FinishedPackagingRecord : BaseEntity
{
    // ========== 基础组 ==========

    /// <summary>包装日期</summary>
    public DateTime PackagingDate { get; set; }

    /// <summary>包装编号（创建时自动生成：P + yyMMdd + "-" + 3 位当日流水号，如 P261115-001）</summary>
    [MaxLength(20)]
    public string PackagingNo { get; set; } = null!;

    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>操作人（员工档案下拉）</summary>
    /// <summary>操作人（多人包装时存「姓名(工号)、姓名(工号)」）</summary>
    [MaxLength(200)]
    public string? Operator { get; set; }

    /// <summary>生产批号（主批号）</summary>
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 附加批次（含主批号，按录入顺序「；」拼接）。
    /// 存库保留主批号（为后续与批次联动），列表页展示时排除主批号。
    /// </summary>
    [MaxLength(500)]
    public string? AdditionalBatchNos { get; set; }

    /// <summary>
    /// 入库向：这一包进入「成品库」还是「备料库」（2026-11-19 新增）。
    /// <para>一包一去向，入库时据此校验目标仓库；备料库时工单号 / 订单号 / 标准牌号 / 产品标准一律为空。</para>
    /// </summary>
    [MaxLength(20)]
    public PackagingDestination PackagingDestination { get; set; }

    /// <summary>支数（定尺族必填，非定尺可空）</summary>
    public int? Quantity { get; set; }

    /// <summary>重量（kg，必填）</summary>
    public decimal Weight { get; set; }

    /// <summary>包装备注</summary>
    [MaxLength(500)]
    public string? PackageRemark { get; set; }

    // ========== 填充组（生产批次带出，可手工再改） ==========

    /// <summary>炉号</summary>
    [MaxLength(100)]
    public string? HeatNo { get; set; }

    /// <summary>
    /// 归属工单号（2026-11-24 起禁止借料）：成品库 = 主生产批次工单，备料库（多余料）为空；
    /// 由服务端按「入库向 + 生产批次」强制派生，不采信客户端值。
    /// </summary>
    [MaxLength(100)]
    public string? WorkOrderNo { get; set; }

    /// <summary>长度状态（枚举名：Fixed / MultiFixed / NonFixed / Range）</summary>
    [MaxLength(20)]
    public string? LengthStatus { get; set; }

    /// <summary>最小长度(mm)（落库快照，来自主生产批次；范围尺入库校验依据，2026-12-27 新增）</summary>
    public decimal? MinLength { get; set; }

    /// <summary>最大长度(mm)（落库快照，来自主生产批次；范围尺入库校验依据，2026-12-27 新增）</summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 工厂牌号（落库快照，2026-11-24 起）：成品库由生产批次强制覆写（只读）；
    /// 备料库允许手工修改。
    /// </summary>
    [MaxLength(100)]
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 名义规格（落库快照，2026-11-24 起）：成品库由生产批次强制覆写（只读）；备料库允许手工修改。
    /// </summary>
    [MaxLength(100)]
    public string? Specification { get; set; }

    /// <summary>
    /// 实际规格（落库快照，2026-11-24 起）：生产批次无该字段、无自动快照源，默认空；
    /// 两种入库向均允许手工录入。
    /// </summary>
    [MaxLength(100)]
    public string? ActualSpecification { get; set; }

    /// <summary>
    /// 制造状态（落库快照，2026-11-24 起）：成品库由生产批次强制覆写（只读）；备料库允许手工修改。
    /// </summary>
    [MaxLength(50)]
    public string? ManufacturingStatus { get; set; }

    /// <summary>
    /// 制态附录（落库快照，2026-11-24 起）：成品库由生产批次强制覆写（只读）；备料库允许手工修改。
    /// </summary>
    [MaxLength(100)]
    public string? ManufacturingStatusAppendix { get; set; }

    /// <summary>米数（定尺族 = 子表合计，非定尺族可手工录入）</summary>
    public decimal? Meters { get; set; }

    /// <summary>理算重量（kg，可空；定尺族按公式自动计算，非定尺族可手工录入）</summary>
    public decimal? TheoreticalWeight { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码登记，MANUAL=手工登记），默认 MANUAL
    /// </summary>
    public string? DataSource { get; set; }

    // ========== 导航属性 ==========

    /// <summary>定尺明细（仅定尺族有值）</summary>
    public ICollection<FinishedPackagingCutLine> CutLines { get; set; } = new List<FinishedPackagingCutLine>();

    public ICollection<FinishedPackagingAttachment> Attachments { get; set; } = new List<FinishedPackagingAttachment>();
}
