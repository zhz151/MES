using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Order;

public class UpdateCustomerRequest
{
    public string? CustomerCode { get; set; }
    public string? Salesman { get; set; }

    public string? CustomerUnit { get; set; }

    public string? EndCustomer { get; set; }

    /// <summary>
    /// 客户简称（传 null 表示不修改；传空白视为非法）
    /// </summary>
    public string? CustomerShortName { get; set; }

    public string? ContactPerson { get; set; }
    public string? ContactPhone { get; set; }

    public string? Address { get; set; }

    public MES.Core.Enums.CustomerBusinessType? BusinessType { get; set; }

    public CustomerStatus? Status { get; set; }

    public string? Remark { get; set; }
}