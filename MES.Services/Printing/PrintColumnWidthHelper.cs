namespace MES.Services.Printing;

/// <summary>
/// 打印表格列宽分配助手。
/// 问题：列宽全部按权重比例分配（RelativeColumn）时，若权重总和很大且存在小权重列，
/// 「可用宽 ÷ 权重总和」会把小权重列压到不足「单字符 + 内边距 + 边框」的宽度，
/// QuestPDF 直接抛 DocumentLayoutException（前端表现为打印失败）。
/// 解决：按权重试算，分不到最小可用宽的列固定为最小绝对宽（ConstantColumn），
/// 其余列继续按原权重比例分配剩余宽度（RelativeColumn）。
/// </summary>
public static class PrintColumnWidthHelper
{
    /// <summary>
    /// 计算每列是否需要固定为最小绝对宽（water-filling 算法）。
    /// 返回与 weights 等长的数组：非 null = 该列固定此绝对宽（pt）；null = 该列保持原相对权重。
    /// 若全部列的最小宽合计已不小于可用宽（无论如何都放不下），则不做固定、保持原比例，
    /// 由调用方的字号自适应等其他兜底处理。
    /// </summary>
    public static float?[] Resolve(IReadOnlyList<float> weights, IReadOnlyList<float> minWidths, float availableWidth)
    {
        var n = weights.Count;
        var result = new float?[n];
        if (n == 0 || availableWidth <= 0f) return result;

        var sumMin = 0f;
        for (int i = 0; i < n; i++)
        {
            if (minWidths[i] > 0f) sumMin += minWidths[i];
        }
        if (sumMin >= availableWidth) return result;

        var clampedWeights = new float[n];
        for (int i = 0; i < n; i++) clampedWeights[i] = Math.Max(1f, weights[i]);

        var fixedSet = new bool[n];
        while (true)
        {
            var remainingWidth = availableWidth;
            var remainingWeight = 0f;
            for (int i = 0; i < n; i++)
            {
                if (fixedSet[i]) remainingWidth -= minWidths[i];
                else remainingWeight += clampedWeights[i];
            }
            if (remainingWeight <= 0f || remainingWidth <= 0f) break;

            var changed = false;
            for (int i = 0; i < n; i++)
            {
                if (fixedSet[i]) continue;
                var candidate = remainingWidth * clampedWeights[i] / remainingWeight;
                if (minWidths[i] > 0f && candidate < minWidths[i] - 0.01f)
                {
                    fixedSet[i] = true;
                    changed = true;
                }
            }
            if (!changed) break;
        }

        for (int i = 0; i < n; i++)
            result[i] = fixedSet[i] ? minWidths[i] : (float?)null;
        return result;
    }

    /// <summary>
    /// 最小列宽估算（含左右内边距与边框）：按「一个全角字符宽」的保守估算（字号 × 1.05）
    /// 加左右内边距、左右边框与少量余量，保证该列至少能放下一个汉字/字符不触发布局异常。
    /// </summary>
    public static float MinColumnWidth(float maxFontSize, float horizontalPaddingEachSide, float borderEachSide)
        => maxFontSize * 1.05f + horizontalPaddingEachSide * 2f + borderEachSide * 2f + 0.5f;
}
