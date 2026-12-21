using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Printing;

namespace MES.Services.Configuration;

/// <summary>
/// 打印配置（「系统-打印配置」）服务：
/// 单行前缀（PrintTitleGlobalConfigs）+ 细类覆盖（PrintTitleConfigs，只存被覆盖行）。
/// 保存后刷新 PrintTitleResolver 静态快照；不涉及读模型刷新。
/// </summary>
public class PrintTitleConfigService : IPrintTitleConfigService
{
    private const int MaxPrefixLength = 50;
    private const int MaxTitleLength = 200;

    private readonly AppDbContext _context;

    public PrintTitleConfigService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PrintTitleConfigDto> GetAsync()
    {
        var global = await _context.PrintTitleGlobalConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();

        var overrides = await _context.PrintTitleConfigs
            .AsNoTracking()
            .ToListAsync();

        var overrideByKey = BuildOverrideMap(overrides);

        var items = PrintTitleItems.All.Select(i => new PrintTitleItemDto
        {
            PrintKey = i.Key,
            PrintMode = i.Mode,
            PrintModeDisplayName = PrintTitleModes.GetDisplayName(i.Mode),
            DisplayName = i.DisplayName,
            DefaultTitle = i.DefaultTitle,
            Title = overrideByKey.TryGetValue(i.Key, out var title) ? title : null,
        }).ToList();

        return new PrintTitleConfigDto
        {
            TitlePrefix = global?.TitlePrefix,
            Remark = global?.Remark,
            FooterShowOperator = global?.FooterShowOperator ?? PrintLayoutDefaults.FooterShowOperator,
            FooterShowPrintTime = global?.FooterShowPrintTime ?? PrintLayoutDefaults.FooterShowPrintTime,
            FooterShowPageNumber = global?.FooterShowPageNumber ?? PrintLayoutDefaults.FooterShowPageNumber,
            ListPageOrientation = PrintLayoutOrientations.Normalize(global?.ListPageOrientation ?? PrintLayoutDefaults.ListPageOrientation),
            ListMinFontSize = Math.Clamp(global?.ListMinFontSize ?? PrintLayoutDefaults.ListMinFontSize,
                PrintLayoutDefaults.ListMinFontSizeMin, PrintLayoutDefaults.ListMinFontSizeMax),
            ListShowSequenceColumn = global?.ListShowSequenceColumn ?? PrintLayoutDefaults.ListShowSequenceColumn,
            ListTitleFontSize = Math.Clamp(global?.ListTitleFontSize ?? PrintLayoutDefaults.ListTitleFontSize,
                PrintLayoutDefaults.ListTitleFontSizeMin, PrintLayoutDefaults.ListTitleFontSizeMax),
            ListHeaderFontSize = Math.Clamp(global?.ListHeaderFontSize ?? PrintLayoutDefaults.ListHeaderFontSize,
                PrintLayoutDefaults.ListHeaderFontSizeMin, PrintLayoutDefaults.ListHeaderFontSizeMax),
            ListDataFontSize = Math.Clamp(global?.ListDataFontSize ?? PrintLayoutDefaults.ListDataFontSize,
                PrintLayoutDefaults.ListDataFontSizeMin, PrintLayoutDefaults.ListDataFontSizeMax),
            ListHeaderAlign = PrintHeaderAligns.Normalize(global?.ListHeaderAlign ?? PrintLayoutDefaults.ListHeaderAlign),
            ListDataAlign = PrintDataAligns.Normalize(global?.ListDataAlign ?? PrintLayoutDefaults.ListDataAlign),
            ListFontFamily = PrintLayoutFonts.Normalize(global?.ListFontFamily ?? PrintLayoutDefaults.ListFontFamily),
            ListPageMargin = Math.Clamp(global?.ListPageMargin ?? PrintLayoutDefaults.ListPageMargin,
                PrintLayoutDefaults.ListPageMarginMin, PrintLayoutDefaults.ListPageMarginMax),
            ListNullDisplayText = global?.ListNullDisplayText ?? PrintLayoutDefaults.ListNullDisplayText,
            UpdatedTime = global?.UpdatedTime.DateTime,
            Items = items,
        };
    }

    public async Task<bool> SaveAsync(PrintTitleConfigDto dto)
    {
        var errors = new List<string>();

        var prefix = string.IsNullOrWhiteSpace(dto.TitlePrefix) ? null : dto.TitlePrefix.Trim();
        if (prefix != null && prefix.Length > MaxPrefixLength)
            errors.Add($"统一标题前缀不得超过 {MaxPrefixLength} 个字符");

        if (dto.ListMinFontSize < PrintLayoutDefaults.ListMinFontSizeMin
            || dto.ListMinFontSize > PrintLayoutDefaults.ListMinFontSizeMax)
        {
            errors.Add($"列表打印「最小字号」须在 {PrintLayoutDefaults.ListMinFontSizeMin}~{PrintLayoutDefaults.ListMinFontSizeMax} pt 之间");
        }
        if (!string.IsNullOrWhiteSpace(dto.ListPageOrientation) && !PrintLayoutOrientations.IsValid(dto.ListPageOrientation))
        {
            errors.Add("列表打印「纸张方向」取值非法");
        }
        if (dto.ListTitleFontSize < PrintLayoutDefaults.ListTitleFontSizeMin
            || dto.ListTitleFontSize > PrintLayoutDefaults.ListTitleFontSizeMax)
        {
            errors.Add($"列表打印「标题字号」须在 {PrintLayoutDefaults.ListTitleFontSizeMin}~{PrintLayoutDefaults.ListTitleFontSizeMax} pt 之间");
        }
        if (dto.ListHeaderFontSize < PrintLayoutDefaults.ListHeaderFontSizeMin
            || dto.ListHeaderFontSize > PrintLayoutDefaults.ListHeaderFontSizeMax)
        {
            errors.Add($"列表打印「表头字号」须在 {PrintLayoutDefaults.ListHeaderFontSizeMin}~{PrintLayoutDefaults.ListHeaderFontSizeMax} pt 之间");
        }
        if (dto.ListDataFontSize < PrintLayoutDefaults.ListDataFontSizeMin
            || dto.ListDataFontSize > PrintLayoutDefaults.ListDataFontSizeMax)
        {
            errors.Add($"列表打印「数据字号」须在 {PrintLayoutDefaults.ListDataFontSizeMin}~{PrintLayoutDefaults.ListDataFontSizeMax} pt 之间");
        }
        if (!string.IsNullOrWhiteSpace(dto.ListHeaderAlign) && !PrintHeaderAligns.IsValid(dto.ListHeaderAlign))
        {
            errors.Add("列表打印「表头对齐」取值非法");
        }
        if (!string.IsNullOrWhiteSpace(dto.ListDataAlign) && !PrintDataAligns.IsValid(dto.ListDataAlign))
        {
            errors.Add("列表打印「数据对齐」取值非法");
        }
        if (!string.IsNullOrWhiteSpace(dto.ListFontFamily) && !PrintLayoutFonts.IsValid(dto.ListFontFamily))
        {
            errors.Add("列表打印「字体族」取值非法");
        }
        if (dto.ListPageMargin < PrintLayoutDefaults.ListPageMarginMin
            || dto.ListPageMargin > PrintLayoutDefaults.ListPageMarginMax)
        {
            errors.Add($"列表打印「页边距」须在 {PrintLayoutDefaults.ListPageMarginMin}~{PrintLayoutDefaults.ListPageMarginMax} pt 之间");
        }
        if (!string.IsNullOrWhiteSpace(dto.ListNullDisplayText)
            && dto.ListNullDisplayText.Trim().Length > PrintLayoutDefaults.ListNullDisplayTextMaxLength)
        {
            errors.Add($"列表打印「空值占位符」不得超过 {PrintLayoutDefaults.ListNullDisplayTextMaxLength} 个字符");
        }

        foreach (var item in dto.Items ?? new List<PrintTitleItemDto>())
        {
            var def = PrintTitleItems.FindByKey(item.PrintKey);
            if (def == null)
            {
                errors.Add($"未知打印细类：{item.PrintKey}");
                continue;
            }
            if (!string.IsNullOrWhiteSpace(item.Title) && item.Title.Trim().Length > MaxTitleLength)
                errors.Add($"「{def.DisplayName}」配置标题不得超过 {MaxTitleLength} 个字符");
        }

        if (errors.Count > 0)
            throw new BusinessException(string.Join("；", errors));

        var orientation = PrintLayoutOrientations.Normalize(dto.ListPageOrientation);
        var headerAlign = PrintHeaderAligns.Normalize(dto.ListHeaderAlign);
        var dataAlign = PrintDataAligns.Normalize(dto.ListDataAlign);
        var fontFamily = PrintLayoutFonts.Normalize(dto.ListFontFamily);
        var nullDisplayText = string.IsNullOrWhiteSpace(dto.ListNullDisplayText)
            ? null
            : dto.ListNullDisplayText.Trim();

        // 单行全局配置 upsert
        var global = await _context.PrintTitleGlobalConfigs.OrderBy(e => e.Id).FirstOrDefaultAsync();
        if (global == null)
        {
            global = new PrintTitleGlobalConfig
            {
                TitlePrefix = prefix,
                Remark = dto.Remark,
                FooterShowOperator = dto.FooterShowOperator,
                FooterShowPrintTime = dto.FooterShowPrintTime,
                FooterShowPageNumber = dto.FooterShowPageNumber,
                ListPageOrientation = orientation,
                ListMinFontSize = dto.ListMinFontSize,
                ListShowSequenceColumn = dto.ListShowSequenceColumn,
                ListTitleFontSize = dto.ListTitleFontSize,
                ListHeaderFontSize = dto.ListHeaderFontSize,
                ListDataFontSize = dto.ListDataFontSize,
                ListHeaderAlign = headerAlign,
                ListDataAlign = dataAlign,
                ListFontFamily = fontFamily,
                ListPageMargin = dto.ListPageMargin,
                ListNullDisplayText = nullDisplayText,
            };
            _context.PrintTitleGlobalConfigs.Add(global);
        }
        else
        {
            global.TitlePrefix = prefix;
            global.Remark = dto.Remark;
            global.FooterShowOperator = dto.FooterShowOperator;
            global.FooterShowPrintTime = dto.FooterShowPrintTime;
            global.FooterShowPageNumber = dto.FooterShowPageNumber;
            global.ListPageOrientation = orientation;
            global.ListMinFontSize = dto.ListMinFontSize;
            global.ListShowSequenceColumn = dto.ListShowSequenceColumn;
            global.ListTitleFontSize = dto.ListTitleFontSize;
            global.ListHeaderFontSize = dto.ListHeaderFontSize;
            global.ListDataFontSize = dto.ListDataFontSize;
            global.ListHeaderAlign = headerAlign;
            global.ListDataAlign = dataAlign;
            global.ListFontFamily = fontFamily;
            global.ListPageMargin = dto.ListPageMargin;
            global.ListNullDisplayText = nullDisplayText;
        }

        // 细类覆盖：upsert / 清空即删行
        var existing = await _context.PrintTitleConfigs.ToListAsync();
        var existingByKey = existing
            .GroupBy(e => e.PrintKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var item in dto.Items ?? new List<PrintTitleItemDto>())
        {
            var def = PrintTitleItems.FindByKey(item.PrintKey);
            if (def == null) continue;

            var title = string.IsNullOrWhiteSpace(item.Title) ? null : item.Title.Trim();
            existingByKey.TryGetValue(def.Key, out var row);

            if (title == null)
            {
                if (row != null)
                    _context.PrintTitleConfigs.Remove(row);
            }
            else if (row == null)
            {
                _context.PrintTitleConfigs.Add(new PrintTitleConfig { PrintKey = def.Key, Title = title });
            }
            else if (row.Title != title)
            {
                row.Title = title;
            }
        }

        var changed = await _context.SaveChangesAsync() > 0;
        await RefreshSnapshotAsync();
        return changed;
    }

    public async Task RefreshSnapshotAsync()
    {
        var global = await _context.PrintTitleGlobalConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();
        var rows = await _context.PrintTitleConfigs.AsNoTracking().ToListAsync();
        PrintTitleResolver.Update(global?.TitlePrefix, BuildOverrideMap(rows));
        PrintLayoutResolver.Update(
            global?.FooterShowOperator ?? PrintLayoutDefaults.FooterShowOperator,
            global?.FooterShowPrintTime ?? PrintLayoutDefaults.FooterShowPrintTime,
            global?.FooterShowPageNumber ?? PrintLayoutDefaults.FooterShowPageNumber,
            global?.ListPageOrientation ?? PrintLayoutDefaults.ListPageOrientation,
            global?.ListMinFontSize ?? PrintLayoutDefaults.ListMinFontSize,
            global?.ListShowSequenceColumn ?? PrintLayoutDefaults.ListShowSequenceColumn,
            global?.ListTitleFontSize ?? PrintLayoutDefaults.ListTitleFontSize,
            global?.ListHeaderFontSize ?? PrintLayoutDefaults.ListHeaderFontSize,
            global?.ListDataFontSize ?? PrintLayoutDefaults.ListDataFontSize,
            global?.ListHeaderAlign ?? PrintLayoutDefaults.ListHeaderAlign,
            global?.ListDataAlign ?? PrintLayoutDefaults.ListDataAlign,
            global?.ListFontFamily ?? PrintLayoutDefaults.ListFontFamily,
            global?.ListPageMargin ?? PrintLayoutDefaults.ListPageMargin,
            global?.ListNullDisplayText ?? PrintLayoutDefaults.ListNullDisplayText);
    }

    private static Dictionary<string, string> BuildOverrideMap(IEnumerable<PrintTitleConfig> rows)
    {
        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.PrintKey) && !string.IsNullOrWhiteSpace(r.Title))
            .GroupBy(r => r.PrintKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Title!.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}
