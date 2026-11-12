using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Shared;

namespace MES.Services.Printing;

public static class EmployeePrintHelper
{
    /// <summary>
    /// 员工信息列表打印。SectionName/GroupName 为逗号分隔英文 Key 串。
    /// ⚠️ 必须传显示映射：工段/生产模式显示名以配置表为权威，仅靠 SectionKeys/ProcessKeys 兜底会让
    /// 配置表自定义工段（冷拔/切头尾/喷印/色标/倒角/其它变形，不在 SectionKeys.All）与被改名的工段显示英文 Key。
    /// </summary>
    public static byte[] GenerateBatchPdf(List<EmployeeDto> items, List<PrintColumnDef> columns,
        IReadOnlyDictionary<string, string>? sectionNameMap = null,
        IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        // SectionName/GroupName 逗号分隔英文 Key 串 → 中文
        var resolvers = new Dictionary<string, Func<object?, string>>
        {
            ["SectionName"] = v => FormatKeyList(v as string,
                k => SectionDisplayText(k, sectionNameMap)),
            ["GroupName"] = v => FormatKeyList(v as string,
                k => ProcessDisplayText(k, processNameMap))
        };
        return TablePrintHelper.GeneratePdf("员工信息列表", items, columns, resolvers);
    }

    /// <summary>逗号分隔 Key 串 → 逐项翻译后 "、" 连接；空串返回空</summary>
    private static string FormatKeyList(string? value, Func<string, string> translate)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join("、", value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => translate(x.Trim())));

    /// <summary>工段 Key → 中文：配置表 map 优先，兜底 SectionKeys 规范中文（未识别项原样保留）</summary>
    private static string SectionDisplayText(string keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
        => !string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn)
            ? cn
            : SectionKeys.ToChinese(keyOrName) ?? keyOrName;

    /// <summary>生产模式 Key → 中文：配置表 map 优先，兜底 ProcessKeys 规范中文（未识别项原样保留）</summary>
    private static string ProcessDisplayText(string keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
        => !string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn)
            ? cn
            : ProcessKeys.ToChinese(keyOrName) ?? keyOrName;
}
