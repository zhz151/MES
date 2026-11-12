namespace MES.Core.Enums;

/// <summary>
/// 物料名称（订单项次的物料/制造类别，对应 DB 列 MaterialName）。
/// <para>除钢管两类外，另有「圆棒」= 外购后车床轻加工再销售，属**只登记不生产**：不生成工单、不进排产/用料/成检。</para>
/// </summary>
public enum PipeManufacturingType
{
    /// <summary>无缝管</summary>
    SeamlessPipe,
    /// <summary>焊管</summary>
    WeldedPipe,
    /// <summary>圆棒（外购车削后转售，只登记不生产）</summary>
    RoundBar
}
