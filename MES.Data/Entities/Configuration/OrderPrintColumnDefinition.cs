namespace MES.Data.Entities.Configuration;

/// <summary>
/// 订单上下文打印列布局配置表：销售订单项次明细表 + 技术要求五档字段的显示配置
/// （显示/隐藏、列名、列顺序、列宽权重），数据库全局共享（仿 CertificatePrintColumnDefinition 模式）。
/// 锚点 = BlockKey + FieldKey。
/// </summary>
public class OrderPrintColumnDefinition : BaseEntity
{
    /// <summary>区块：OrderItems / ReqFinalInspection / ReqSurfaceInspection / ReqPhysicochemical / ReqAdditional / ReqOther</summary>
    public string BlockKey { get; set; } = string.Empty;

    /// <summary>字段 Key（如 DeliveryDate / PmiInspection / Remark）</summary>
    public string FieldKey { get; set; } = string.Empty;

    /// <summary>显示名（可改中文）</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>是否显示（false = 整列/整字段不打印）</summary>
    public bool Visible { get; set; } = true;

    /// <summary>区块内列顺序（1 起）</summary>
    public int ColumnIndex { get; set; }

    /// <summary>列宽权重（相对比例，>0）</summary>
    public int ColumnWeight { get; set; } = 10;
}
