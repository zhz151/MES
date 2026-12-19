namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 订单上下文打印列布局配置 DTO（「字段布局」面板批量保存/加载用）。
/// BlockKey+FieldKey 为唯一锚点；Visible=false 该列/字段不打印；ColumnIndex 区块内排序键；ColumnWeight 列宽相对权重（>0）。
/// </summary>
public class OrderPrintColumnDefinitionDto
{
    public int Id { get; set; }

    /// <summary>区块：OrderItems / ReqFinalInspection / ReqSurfaceInspection / ReqPhysicochemical / ReqAdditional / ReqOther</summary>
    public string BlockKey { get; set; } = string.Empty;

    /// <summary>字段 Key</summary>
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
