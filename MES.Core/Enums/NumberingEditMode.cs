namespace MES.Core.Enums;

/// <summary>
/// 单据编号方式：控制系统按规则生成单号后是否允许在「新建」时手工改号。
/// 仅白名单规则（销售订单、生产批号）可设为 Editable，其余规则固定 ReadOnly。
/// </summary>
public enum NumberingEditMode
{
    /// <summary>只读：按规则系统生成，不可手工修改</summary>
    ReadOnly,

    /// <summary>编辑：仍按规则生成，但新建时可手工录入自由文本编号（补账用）</summary>
    Editable
}
