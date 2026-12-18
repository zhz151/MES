// 文件路径: MES.Data/Entities/WorkOrder.cs

using MES.Core.Enums;

namespace MES.Data.Entities.WorkOrder;

/// <summary>
/// 工单实体
/// </summary>
public class WorkOrder : BaseEntity
{
    /// <summary>
    /// 工单号（业务唯一标识）
    /// 格式：{订单号}:{合项次}（半角冒号），如 D26Z2250001:1~2；原「主号+次号」规则已于 2026-10-12 废弃
    /// </summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>
    /// 源订单号（冗余字段，对应 SalesOrder.OrderNumber）
    /// </summary>
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>
    /// 合并的项次ID列表（逗号分隔）
    /// </summary>
    public string OrderItemIds { get; set; } = null!;

    /// <summary>
    /// 合项次（订单项次表达式，升序去重 + 连续段压缩，如 1~3 / 11,14~15 / 2）
    /// 由 OrderItemIds 派生（只读，服务层写入），已替代「主号+次号」（2026-10-12 Block 3）
    /// </summary>
    public string CombinedItemNos { get; set; } = string.Empty;

    /// <summary>
    /// 工单状态
    /// </summary>
    public WorkOrderStatus Status { get; set; }

    /// <summary>
    /// 乐观并发控制版本号
    /// </summary>
    public byte[] RowVersion { get; set; } = null!;

    // ========== 订单基本信息（冗余） ==========

    /// <summary>
    /// 签订日期
    /// </summary>
    public DateTime SignDate { get; set; }

    /// <summary>
    /// 业务员
    /// </summary>
    public string Salesman { get; set; } = null!;

    /// <summary>
    /// 客户简称
    /// </summary>
    public string? CustomerShortName { get; set; }

    // ========== 项次公共字段（从OrderItem合并） ==========

    /// <summary>
    /// 交货日期
    /// </summary>
    public DateTime DeliveryDate { get; set; }

    /// <summary>
    /// 是否延期罚款
    /// </summary>
    public bool DelayPenalty { get; set; }

    /// <summary>
    /// 钢管制造类别
    /// </summary>
    public PipeManufacturingType PipeManufacturingType { get; set; }

    /// <summary>
    /// 结算方式
    /// </summary>
    public SettlementMethod SettlementMethod { get; set; }

    /// <summary>
    /// 产品标准编码
    /// </summary>
    public string StandardCode { get; set; } = null!;

    /// <summary>
    /// 交货状态
    /// </summary>
    public DeliveryState DeliveryState { get; set; }

    /// <summary>
    /// 交态附录（自由文本，随订单项次带入）
    /// </summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>
    /// 标准牌号（随订单项次带入）
    /// </summary>
    public string? StandardGrade { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>
    /// 规格（外径*壁厚）
    /// </summary>
    public string Specification { get; set; } = null!;

    /// <summary>
    /// 外径-外径负公差
    /// </summary>
    public decimal OuterDiameterNegative { get; set; }

    /// <summary>
    /// 外径+外径正公差
    /// </summary>
    public decimal OuterDiameterPositive { get; set; }

    /// <summary>
    /// 壁厚-壁厚负公差
    /// </summary>
    public decimal WallThicknessNegative { get; set; }

    /// <summary>
    /// 壁厚+壁厚正公差
    /// </summary>
    public decimal WallThicknessPositive { get; set; }

    /// <summary>
    /// 壁厚类型（由壁厚上/下偏差自动推导：仅正公差=正、仅负公差=负、其余含双零=均）
    /// </summary>
    public WallThicknessType WallThicknessType { get; set; }

    /// <summary>
    /// 长度状态
    /// </summary>
    public LengthStatus LengthStatus { get; set; }

    // ========== 长度与汇总字段 ==========

    /// <summary>
    /// 最小长度（mm）
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度（mm）
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 总数量（支数）
    /// </summary>
    public int TotalQuantity { get; set; }

    /// <summary>
    /// 总米数
    /// </summary>
    public decimal TotalMeters { get; set; }

    /// <summary>
    /// 总重量
    /// </summary>
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// 总项次数
    /// </summary>
    public int TotalItemCount { get; set; }

    /// <summary>
    /// 明细（项次数 > 1 才生成；定尺族格式：#{项次}-{长度}mm,{支数}支；非定尺格式：#{项次},{合同重量}Kg；）
    /// </summary>
    public string? ItemDetails { get; set; }

    // ========== 技术要求 ==========

    /// <summary>
    /// 技术要求（Special=特殊，Normal=常规）
    /// </summary>
    public RequirementType TechnicalRequirements { get; set; } = RequirementType.Normal;
}