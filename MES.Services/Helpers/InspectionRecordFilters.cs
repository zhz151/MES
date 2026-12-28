using System.Linq.Expressions;
using MES.Core.Constants;
using MES.Data.Entities.Quality;

namespace MES.Services.Helpers;

/// <summary>
/// 检验记录「过程检验 / 成品检验」二分谓词 —— 全仓唯一口径（2026-11-03）。
/// <para>
/// 检验项与生产工段并级后，同一检验项（表检 / 内窥 / 水压 …）既可能挂在过程生产模式行
/// （穿孔 / 冷轧 / 冷拔 …），也可能挂在「成检」生产模式行，**不能按 SectionName 区分**，
/// 一律以所属生产模式行为判据：
/// </para>
/// <list type="bullet">
/// <item>过程检验 = 非「成检」生产模式行（无论其上是哪个检验项 / 生产工段）；</item>
/// <item>成品检验 = 「成检」生产模式行，或 ProcessName 为空的历史数据。</item>
/// </list>
/// <para>
/// ⚠️ 用法：EF 查询用 <see cref="Process"/> / <see cref="Final"/> 表达式（可翻译成 SQL，
/// 禁止改写为 Helper 方法调用）；内存判定用 <see cref="IsProcess"/> / <see cref="IsFinal"/>。
/// </para>
/// </summary>
public static class InspectionRecordFilters
{
    // 成检可能存英文 Key（历史）或配置显示名（如「成检」）：EF 表达式捕获 key+display 双比较
    private const string FinalInspectionKey = ProcessKeys.AdditionalFinalInspection;

    /// <summary>过程检验记录（EF 可翻译）</summary>
    public static Expression<Func<QualityInspectionRecord, bool>> Process
    {
        get
        {
            var finalKey = FinalInspectionKey;
            var finalDisplay = ProcessKeys.GetDisplayName(finalKey) ?? finalKey;
            return r => r.ProcessName != null
                        && r.ProcessName != ""
                        && r.ProcessName != finalKey
                        && r.ProcessName != finalDisplay;
        }
    }

    /// <summary>成品检验记录（EF 可翻译）</summary>
    public static Expression<Func<QualityInspectionRecord, bool>> Final
    {
        get
        {
            var finalKey = FinalInspectionKey;
            var finalDisplay = ProcessKeys.GetDisplayName(finalKey) ?? finalKey;
            return r => r.ProcessName == null
                        || r.ProcessName == ""
                        || r.ProcessName == finalKey
                        || r.ProcessName == finalDisplay;
        }
    }

    /// <summary>是否过程检验记录（内存判定）</summary>
    public static bool IsProcess(string? processName) =>
        !string.IsNullOrEmpty(processName)
        && !ProcessKeys.IsMode(processName, ProcessKeys.AdditionalFinalInspection);

    /// <summary>是否成品检验记录（内存判定）</summary>
    public static bool IsFinal(string? processName) => !IsProcess(processName);
}
