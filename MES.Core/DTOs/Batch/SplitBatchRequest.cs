using System.ComponentModel.DataAnnotations;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批次拆分请求（在编辑页拆分模式下提交：以原批次为基础创建新子批次）
/// <para>
/// 语义：先拆再改 —— 子批次默认复制原批次全部字段，请求中带值的字段覆盖之；
/// 投料来源固定为一条「来自原批次」的编号拆分行；不扣减原批次领料量。
/// </para>
/// </summary>
public class SplitBatchRequest : SaveBatchRequest
{
    /// <summary>子批次生产批号（必须为原生产批号 + 单个大写字母，如 2612-0010A）</summary>
    [Required(ErrorMessage = "拆分生产批号不能为空")]
    [MaxLength(60)]
    public string ProductionBatchNo { get; set; } = string.Empty;
}

/// <summary>
/// 批次拆分通知（列表页实时派生，不落库、不可手动消除）
/// </summary>
public class SplitAlertDto
{
    /// <summary>原生产批次ID</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>原生产批号</summary>
    public string ProductionBatchNo { get; set; } = string.Empty;
    /// <summary>X：原批次领料重量(kg)</summary>
    public decimal OriginalWeight { get; set; }
    /// <summary>Y：直接子批次个数（去重）</summary>
    public int SplitCount { get; set; }
    /// <summary>Z：直接子批次领料重量合计(kg)</summary>
    public decimal SplitWeight { get; set; }
    /// <summary>原批次不是「非工单」或不是「完成」状态</summary>
    public bool MustBeNotWorkOrderAndCompleted { get; set; }
    /// <summary>Z &gt; X*1.1 或 Z &lt; X*0.8</summary>
    public bool QuantitySuspicious { get; set; }
}
