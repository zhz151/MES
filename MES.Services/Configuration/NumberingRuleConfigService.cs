using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 单据编号规则配置服务（2026-12-21 独立配置表 NumberingRuleConfigs）。
/// 编号拼装：{Prefix}{PrefixDateSeparator}{日期}{SeqSeparator}{补零流水}。
/// 每次直读数据库、无缓存（与 ConfigParameterService 同口径）；编号规则不参与读模型计算，
/// 保存后无需刷新读模型。
/// </summary>
public class NumberingRuleConfigService : INumberingRuleConfigService
{
    private readonly AppDbContext _context;

    public NumberingRuleConfigService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<NumberingRuleConfigDto>> GetAllAsync()
    {
        var rows = await _context.NumberingRuleConfigs.AsNoTracking().ToListAsync();
        var map = rows.ToDictionary(r => r.RuleKey, StringComparer.OrdinalIgnoreCase);

        var result = new List<NumberingRuleConfigDto>();
        foreach (var def in NumberingRuleKeys.Defaults.OrderBy(d => d.DisplayOrder))
        {
            if (map.TryGetValue(def.RuleKey, out var row))
            {
                var effective = BuildEffective(def, row);
                result.Add(new NumberingRuleConfigDto
                {
                    Id = row.Id,
                    RuleKey = def.RuleKey,
                    DisplayName = def.DisplayName,
                    Prefix = row.Prefix,
                    DateFormat = row.DateFormat,
                    PrefixDateSeparator = row.PrefixDateSeparator,
                    SeqSeparator = row.SeqSeparator,
                    SeqDigits = row.SeqDigits,
                    EditMode = effective.EditMode,
                    SupportsEditMode = NumberingRuleKeys.IsManualEditable(def.RuleKey),
                    DisplayOrder = row.DisplayOrder,
                    Remark = row.Remark,
                    MaxLength = def.MaxLength,
                    SampleText = effective.FormatSample(DateTime.Now, 1),
                });
            }
            else
            {
                result.Add(new NumberingRuleConfigDto
                {
                    Id = 0,
                    RuleKey = def.RuleKey,
                    DisplayName = def.DisplayName,
                    Prefix = def.Prefix,
                    DateFormat = def.DateFormat,
                    PrefixDateSeparator = def.PrefixDateSeparator,
                    SeqSeparator = def.SeqSeparator,
                    SeqDigits = def.SeqDigits,
                    EditMode = def.EditMode,
                    SupportsEditMode = NumberingRuleKeys.IsManualEditable(def.RuleKey),
                    DisplayOrder = def.DisplayOrder,
                    Remark = def.Remark,
                    MaxLength = def.MaxLength,
                    SampleText = def.FormatSample(DateTime.Now, 1),
                });
            }
        }
        return result;
    }

    public async Task<NumberingRuleConfigDto> SaveAsync(NumberingRuleConfigSaveRequest request)
    {
        var def = NumberingRuleKeys.Find(request.RuleKey)
            ?? throw new BusinessException($"未知的编号规则：{request.RuleKey}");

        var prefix = (request.Prefix ?? "").Trim();
        var dateFormat = (request.DateFormat ?? "").Trim();
        var prefixDateSep = (request.PrefixDateSeparator ?? "").Trim();
        var seqSep = (request.SeqSeparator ?? "").Trim();
        var seqDigits = request.SeqDigits;
        var remark = string.IsNullOrWhiteSpace(request.Remark) ? null : request.Remark.Trim();

        if (prefix.Length > 20 || !prefix.All(char.IsAsciiLetterOrDigit))
            throw new BusinessException($"规则「{def.DisplayName}」的前缀只能包含字母或数字（最长 20 位）");
        if (!NumberingRuleKeys.AllowedDateFormats.Contains(dateFormat, StringComparer.Ordinal))
            throw new BusinessException($"规则「{def.DisplayName}」的日期格式仅支持：无 / yy / yyMM / yyMMdd / yyyyMMdd");
        if (!NumberingRuleKeys.AllowedSeparators.Contains(prefixDateSep, StringComparer.Ordinal))
            throw new BusinessException($"规则「{def.DisplayName}」的前缀日期分隔符仅支持：空 / - / _ / /");
        if (!NumberingRuleKeys.AllowedSeparators.Contains(seqSep, StringComparer.Ordinal))
            throw new BusinessException($"规则「{def.DisplayName}」的流水分隔符仅支持：空 / - / _ / /");
        if (seqDigits < 1 || seqDigits > 9)
            throw new BusinessException($"规则「{def.DisplayName}」的流水号位数须在 1~9 之间");
        if (remark != null && remark.Length > 200)
            throw new BusinessException($"规则「{def.DisplayName}」的备注最长 200 字符");
        if (!Enum.IsDefined(typeof(NumberingEditMode), request.EditMode))
            throw new BusinessException($"规则「{def.DisplayName}」的编号方式无效");
        if (request.EditMode == NumberingEditMode.Editable && !NumberingRuleKeys.IsManualEditable(def.RuleKey))
            throw new BusinessException($"规则「{def.DisplayName}」不支持设为编辑（仅销售订单与生产批号支持新建时手工录号）");

        // 列宽校验（按最坏情况：日期段按格式满位长度）
        var dateMaxLen = dateFormat switch { "yy" => 2, "yyMM" => 4, "yyMMdd" => 6, "yyyyMMdd" => 8, _ => 0 };
        var maxLen = prefix.Length + (dateMaxLen > 0 ? prefixDateSep.Length + dateMaxLen : 0) + seqSep.Length + seqDigits;
        if (maxLen > def.MaxLength)
            throw new BusinessException($"规则「{def.DisplayName}」拼装后编号最大长度 {maxLen} 超过对应字段列宽上限 {def.MaxLength}，请缩短前缀/分隔符/位数");

        var entity = await _context.NumberingRuleConfigs
            .FirstOrDefaultAsync(r => r.RuleKey == def.RuleKey);
        if (entity == null)
        {
            entity = new NumberingRuleConfig
            {
                RuleKey = def.RuleKey,
                DisplayName = def.DisplayName,
                DisplayOrder = def.DisplayOrder,
            };
            _context.NumberingRuleConfigs.Add(entity);
        }
        entity.DisplayName = def.DisplayName;
        entity.Prefix = prefix;
        entity.DateFormat = dateFormat;
        entity.PrefixDateSeparator = dateMaxLen > 0 ? prefixDateSep : "";
        entity.SeqSeparator = seqSep;
        entity.SeqDigits = seqDigits;
        entity.EditMode = NumberingRuleKeys.IsManualEditable(def.RuleKey) ? request.EditMode : NumberingEditMode.ReadOnly;
        entity.Remark = remark;

        await _context.SaveChangesAsync();

        var effective = BuildEffective(def, entity);
        return new NumberingRuleConfigDto
        {
            Id = entity.Id,
            RuleKey = def.RuleKey,
            DisplayName = def.DisplayName,
            Prefix = entity.Prefix,
            DateFormat = entity.DateFormat,
            PrefixDateSeparator = entity.PrefixDateSeparator,
            SeqSeparator = entity.SeqSeparator,
            SeqDigits = entity.SeqDigits,
            EditMode = effective.EditMode,
            SupportsEditMode = NumberingRuleKeys.IsManualEditable(def.RuleKey),
            DisplayOrder = entity.DisplayOrder,
            Remark = entity.Remark,
            MaxLength = def.MaxLength,
            SampleText = effective.FormatSample(DateTime.Now, 1),
        };
    }

    public async Task<NumberingRuleDefinition> GetRuleAsync(string ruleKey)
    {
        var def = NumberingRuleKeys.Find(ruleKey);
        if (def == null)
            return NumberingRuleKeys.GetDefault(ruleKey);

        var row = await _context.NumberingRuleConfigs.AsNoTracking()
            .FirstOrDefaultAsync(r => r.RuleKey == def.RuleKey);
        return row == null ? def : BuildEffective(def, row);
    }

    public async Task<Dictionary<string, NumberingEditMode>> GetEditModesAsync()
    {
        var rows = await _context.NumberingRuleConfigs.AsNoTracking().ToListAsync();
        var map = rows.ToDictionary(r => r.RuleKey, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, NumberingEditMode>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in NumberingRuleKeys.Defaults)
        {
            var mode = map.TryGetValue(def.RuleKey, out var row)
                ? BuildEffective(def, row).EditMode
                : def.EditMode;
            result[def.RuleKey] = mode;
        }
        return result;
    }

    /// <summary>把库内行转成生效规则（非法值逐项回落默认，防脏配置永久破坏编号生成）</summary>
    private static NumberingRuleDefinition BuildEffective(NumberingRuleDefinition def, NumberingRuleConfig row)
    {
        var dateFormat = NumberingRuleKeys.AllowedDateFormats.Contains(row.DateFormat ?? "", StringComparer.Ordinal)
            ? (row.DateFormat ?? "") : def.DateFormat;
        var prefixDateSep = NumberingRuleKeys.AllowedSeparators.Contains(row.PrefixDateSeparator ?? "", StringComparer.Ordinal)
            ? (row.PrefixDateSeparator ?? "") : def.PrefixDateSeparator;
        var seqSep = NumberingRuleKeys.AllowedSeparators.Contains(row.SeqSeparator ?? "", StringComparer.Ordinal)
            ? (row.SeqSeparator ?? "") : def.SeqSeparator;
        var digits = row.SeqDigits is >= 1 and <= 9 ? row.SeqDigits : def.SeqDigits;
        var prefix = (row.Prefix ?? "").All(char.IsAsciiLetterOrDigit) && (row.Prefix?.Length ?? 0) <= 20
            ? (row.Prefix ?? "") : def.Prefix;
        // 编号方式：仅白名单规则可为编辑，非白名单库内脏值回落只读
        var editMode = row.EditMode == NumberingEditMode.Editable && NumberingRuleKeys.IsManualEditable(def.RuleKey)
            ? NumberingEditMode.Editable : NumberingEditMode.ReadOnly;

        return new NumberingRuleDefinition
        {
            RuleKey = def.RuleKey,
            DisplayName = def.DisplayName,
            Prefix = prefix,
            DateFormat = dateFormat,
            PrefixDateSeparator = prefixDateSep,
            SeqSeparator = seqSep,
            SeqDigits = digits,
            EditMode = editMode,
            DisplayOrder = def.DisplayOrder,
            Remark = def.Remark,
            MaxLength = def.MaxLength,
        };
    }
}
