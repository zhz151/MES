namespace MES.Data.Entities.Materials;

public class SupplierProfile : BaseEntity
{
    /// <summary>
    /// 供应商编码（SU + 4位数字流水）
    /// </summary>
    public string SupplierCode { get; set; } = null!;

    /// <summary>
    /// 供应商全称（工商注册名）。对外展示/匹配一律用简称 <see cref="SupplierName"/>。
    /// </summary>
    public string SupplierFullName { get; set; } = null!;

    /// <summary>
    /// 供应商（简称，如「江苏德龙」）。全站对外一律使用简称，为空时回退全称 SupplierFullName。
    /// 允许重复（同一家单位供应不同物料会建多条档案，如「湖州明利」两条），故不建唯一索引。
    /// </summary>
    public string? SupplierName { get; set; }

    /// <summary>
    /// 统一展示/匹配名：简称优先，无简称回退全称。不映射数据库列。
    /// 采购/委外单的 SupplierName 快照与数据工具导入导出的名称列均以此为准。
    /// </summary>
    public string MatchName => string.IsNullOrWhiteSpace(SupplierName) ? SupplierFullName : SupplierName;

    /// <summary>
    /// 物料分类（MaterialType 枚举名，用于采购时按物料筛选供应商）
    /// </summary>
    public string? MaterialCategory { get; set; }

    /// <summary>
    /// 联系人
    /// </summary>
    public string? ContactPerson { get; set; }

    /// <summary>
    /// 联系电话
    /// </summary>
    public string? ContactPhone { get; set; }

    /// <summary>
    /// 地址
    /// </summary>
    public string? Address { get; set; }

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }
}
