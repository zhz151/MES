// 文件路径: MES.Core/DTOs/CreateOrderItemRequest.cs
using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 创建项次请求
/// </summary>
public class CreateOrderItemRequest
{
    /// <summary>
    /// 交货日期
    /// </summary>
    public DateTime DeliveryDate { get; set; }

    /// <summary>
    /// 是否延期罚款（默认false）
    /// </summary>
    public bool DelayPenalty { get; set; }

    /// <summary>
    /// 结算方式
    /// </summary>
    public SettlementMethod SettlementMethod { get; set; }

    /// <summary>
    /// 钢管制造类别
    /// </summary>
    public PipeManufacturingType PipeManufacturingType { get; set; }

    /// <summary>
    /// 标准号
    /// </summary>
    [Required(ErrorMessage = "标准号不能为空")]
    public string StandardNo { get; set; } = null!;

    /// <summary>
    /// 交货状态
    /// </summary>
    public DeliveryState DeliveryState { get; set; }

    /// <summary>
    /// 交货状态附录（自由文本，可空）
    /// </summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>
    /// 标准牌号
    /// </summary>
    [Required(ErrorMessage = "标准牌号不能为空")]
    public string StandardGrade { get; set; } = null!;

    /// <summary>
    /// 外径
    /// </summary>
    [Range(0.01, double.MaxValue, ErrorMessage = "外径必须大于0")]
    public decimal OuterDiameter { get; set; }

    /// <summary>
    /// 壁厚
    /// <para>⚠️ 不在此挂模型校验：物料名称为「圆棒」（<see cref="PipeManufacturingType.RoundBar"/>）时为实心料、无壁厚，
    /// 允许为 0；「壁厚必须大于0」由服务层按物料名称判定（<c>OrderService</c>），避免模型校验先于服务层拦截。</para>
    /// </summary>
    public decimal WallThickness { get; set; }

    /// <summary>
    /// 外径下偏差（默认0）
    /// </summary>
    public decimal OuterDiameterNegative { get; set; }

    /// <summary>
    /// 外径上偏差（默认0）
    /// </summary>
    public decimal OuterDiameterPositive { get; set; }

    /// <summary>
    /// 壁厚下偏差（默认0）
    /// </summary>
    public decimal WallThicknessNegative { get; set; }

    /// <summary>
    /// 壁厚上偏差（默认0）
    /// </summary>
    public decimal WallThicknessPositive { get; set; }

    /// <summary>
    /// 长度状态
    /// </summary>
    public LengthStatus LengthStatus { get; set; }

    /// <summary>
    /// 最小长度（Fixed/Range时必填）
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度（Range时必填，Fixed时自动等于MinLength）
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 数量（默认0）
    /// </summary>
    public int? Quantity { get; set; }

    /// <summary>
    /// 米数（Range/NonFixed时必填）
    /// </summary>
    public decimal? Meters { get; set; }

    /// <summary>
    /// 合同重量
    /// </summary>
    [Range(0.01, double.MaxValue, ErrorMessage = "合同重量必须大于0")]
    public decimal ContractWeight { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 计价单位（决定总价取量：元/Kg→合同重量、元/米→米数、元/支→支数）
    /// </summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>
    /// 单价（元）
    /// </summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>
    /// 总价（元，自动=单价×取量，可手动覆盖）
    /// </summary>
    public decimal? TotalPrice { get; set; }
}