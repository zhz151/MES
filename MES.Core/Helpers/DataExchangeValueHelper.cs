using System;
using System.Linq;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 数据工具（DataExchange）「string 属性但存英文 Key/枚举名」字段的集中双向转换。
/// 导出：ToDisplay（英文 Key → 中文）；导入：ToKey（中文 → 英文 Key）。
/// 与 DataExchangeRegistry 中已标 isEnum 的列（走 EnumHelper）互补，覆盖无法用枚举表达的值域。
/// 未识别的属性/值返回 null，调用方原样兜底（不崩）。
/// </summary>
public static class DataExchangeValueHelper
{
    /// <summary>英文 Key/枚举名 → 中文（数据工具导出用）；未识别返回 null</summary>
    public static string? ToDisplay(string propertyName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return propertyName switch
        {
            // 2026-11-03：记录来源与完工来源共用同一取值域（SCAN/MANUAL）
            "DataSource" or "CompletedDataSource" => value is "SCAN" or "MANUAL" ? StringEnumDisplayHelper.GetDataSourceText(value) : null,
            "ProcessType" => value switch { "Piercing" => "穿孔", _ => null },
            "Module" => value switch { "Order" => "订单", "Batch" => "批次", "WorkOrder" => "工单", _ => null },
            "SourceInspectionItem" => ConvertInspectionItems(value, toKey: false),
            // 2026-11-02：检验项与生产工段并级，工位/无损检验/不合格反馈的检验项列存工段英文 Key
            "InspectionItem" => ConvertInspectionItems(value, toKey: false),
            "InspectionType" => ConvertInspectionItems(value, toKey: false),
            "CompletionType" => ConvertColdRollScheduleType(value, toKey: false),
            "RollType" => ConvertColdRollScheduleType(value, toKey: false),
            _ => null
        };
    }

    /// <summary>中文 → 英文 Key/枚举名（数据工具导入用）；未识别返回 null</summary>
    public static string? ToKey(string propertyName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return propertyName switch
        {
            "DataSource" or "CompletedDataSource" => value switch { "扫码" => "SCAN", "手动" => "MANUAL", _ => null },
            "ProcessType" => value switch { "穿孔" => "Piercing", _ => null },
            "Module" => value switch { "订单" => "Order", "批次" => "Batch", "工单" => "WorkOrder", _ => null },
            "SourceInspectionItem" => ConvertInspectionItems(value, toKey: true),
            "InspectionItem" => ConvertInspectionItems(value, toKey: true),
            "InspectionType" => ConvertInspectionItems(value, toKey: true),
            "CompletionType" => ConvertColdRollScheduleType(value, toKey: true),
            "RollType" => ConvertColdRollScheduleType(value, toKey: true),
            _ => null
        };
    }

    /// <summary>冷轧排程「完工要求 / 排程类型」档位：英文枚举名 ↔ 中文档位（与前端 DisplayHelper 选项一致）</summary>
    private static string? ConvertColdRollScheduleType(string value, bool toKey)
    {
        var map = new (string Key, string Display)[]
        {
            ("CrOnly", "优先急"), ("Urgent", "优先急/顺位急"), ("Partial2", "优先急/顺位急/待料急"),
            ("Partial3", "优先急/顺位急/待料急/顺"), ("All", "全量"), ("None", "-"),
        };
        foreach (var (key, display) in map)
        {
            if (toKey ? value == display : value == key)
                return toKey ? key : display;
        }
        return null;
    }

    /// <summary>逗号分隔的检验工段 Key 串 ↔ 中文串；无法识别的单项原样保留</summary>
    private static string? ConvertInspectionItems(string value, bool toKey)
    {
        var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return null;

        var converted = parts
            // 存量枚举名（VisualInspection / PmiInspection）先归一到工段 Key 再翻译
            .Select(p => InspectionItemDefs.ToSectionKey(p) ?? p)
            .Select(p => (toKey ? SectionKeys.ToKey(p) : SectionKeys.ToChinese(p)) ?? p)
            .ToList();
        return string.Join(",", converted);
    }
}
