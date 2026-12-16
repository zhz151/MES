using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 订单项次「系统自动计算字段」的推导单一出口。
/// <para>系统自动计算字段共 5 个：规格、工厂牌号、密度、理算重量、壁厚类型。</para>
/// <para>消费方三处，共用本 helper 保证口径完全一致（杜绝页面与数据工具导入两条路径漂移）：</para>
/// <list type="bullet">
///   <item><c>OrderService.SetOrderItemFields</c>（页面新建/编辑订单）</item>
///   <item><c>DataImportService</c>（数据工具 Excel 导入，导入时按同一口径重算覆盖）</item>
///   <item>数据工具导出（这 5 列放在列尾，仅供人工核对）</item>
/// </list>
/// </summary>
public static class OrderItemDerivationHelper
{
    /// <summary>
    /// 数值去零归一化（<c>G29</c>）：与页面保存口径一致，避免 57.00 与 57 生成两种规格串。
    /// </summary>
    public static decimal NormalizeDecimal(decimal value) => decimal.Parse(value.ToString("G29"));

    /// <summary>
    /// 规格 = 「外径*壁厚」（两侧数值均去零归一化）。
    /// </summary>
    public static string ComputeSpecification(decimal outerDiameter, decimal wallThickness)
        => $"{NormalizeDecimal(outerDiameter)}*{NormalizeDecimal(wallThickness)}";

    /// <summary>
    /// 规格（按物料名称分档）：<see cref="PipeManufacturingType.RoundBar"/>（圆棒）为实心料，无壁厚，
    /// 规格只取外径（如「50」）；其余物料仍为「外径*壁厚」。
    /// </summary>
    public static string ComputeSpecification(
        PipeManufacturingType pipeManufacturingType, decimal outerDiameter, decimal wallThickness)
        => pipeManufacturingType == PipeManufacturingType.RoundBar
            ? NormalizeDecimal(outerDiameter).ToString("G29")
            : ComputeSpecification(outerDiameter, wallThickness);

    /// <summary>
    /// 米数取值口径：定尺按「最大长度×支数/1000」推算（缺支数或长度则返回 null）；
    /// 范围/不定尺沿用录入的米数；其余返回 0。
    /// </summary>
    public static decimal? ComputeMeters(LengthStatus lengthStatus, decimal? maxLength, int? quantity, decimal? meters)
    {
        switch (lengthStatus)
        {
            case LengthStatus.Fixed:
                if (quantity.HasValue && quantity > 0 && maxLength.HasValue && maxLength > 0)
                    return maxLength.Value * quantity.Value / 1000;
                return null;

            case LengthStatus.Range:
            case LengthStatus.NonFixed:
                return meters ?? 0;

            default:
                return 0;
        }
    }

    /// <summary>
    /// 理算重量（kg）：密度 × π × 有效壁厚 × (有效外径 − 有效壁厚) × 米数 / 1000，
    /// 四舍五入 1 位小数（AwayFromZero）。有效壁厚/外径按上/下偏差各取半。
    /// </summary>
    public static decimal ComputeTheoreticalWeight(
        decimal density,
        decimal outerDiameter,
        decimal wallThickness,
        decimal outerDiameterNegative,
        decimal outerDiameterPositive,
        decimal wallThicknessNegative,
        decimal wallThicknessPositive,
        decimal meters)
    {
        const decimal pi = MathConstants.Pi;
        var effectiveWallThickness = wallThickness - 0.5m * wallThicknessNegative + 0.5m * wallThicknessPositive;
        var effectiveOuterDiameter = outerDiameter - 0.5m * outerDiameterNegative + 0.5m * outerDiameterPositive;

        if (effectiveWallThickness < 0) effectiveWallThickness = 0;
        if (effectiveOuterDiameter <= effectiveWallThickness)
            effectiveOuterDiameter = effectiveWallThickness + 0.001m;

        var weight = density * pi * effectiveWallThickness * (effectiveOuterDiameter - effectiveWallThickness) * meters / 1000;
        if (weight < 0) weight = 0;
        return Math.Round(weight, 1, MidpointRounding.AwayFromZero);
    }
}
