// 文件路径: MES.Core/DTOs/UpdateSalesOrderRequest.cs
using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 更新订单请求
/// </summary>
public class UpdateSalesOrderRequest
{
    /// <summary>
    /// 订单号（仅新建时可录入；编辑时传入与库内不同的值会被拒绝）
    /// </summary>
    public string? OrderNumber { get; set; }

    /// <summary>
    /// 签订日期
    /// </summary>
    public DateTime? SignDate { get; set; }

    /// <summary>客户简称（手动输入）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>业务员（手动输入）</summary>
    public string? Salesman { get; set; }

    /// <summary>
    /// 订单状态
    /// </summary>
    public SalesOrderStatus? Status { get; set; }

    /// <summary>
    /// 乐观并发控制版本号
    /// </summary>
    [Required(ErrorMessage = "版本号不能为空")]
    public byte[] RowVersion { get; set; } = null!;
}