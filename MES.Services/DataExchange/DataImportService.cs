using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OfficeOpenXml;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Services.Configuration;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据导入服务（仅管理员可导入）
/// </summary>
public class DataImportService : IDataImportService
{
    protected readonly AppDbContext _context;
    private readonly ILogger<DataImportService> _logger;

    /// <summary>跨上下文读模型刷新懒解析（Excel 导入直写 DbContext 未走增量刷新路径，导入成功后全量兜底刷新）</summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>字典配置表反向映射（DictKey → DisplayName → Value），供导入 Excel 中文 → 英文 Key；可加值字典的加值项也能转回 Key</summary>
    private Dictionary<string, Dictionary<string, string>>? _dictReverseMaps;

    /// <summary>生产模式配置表反向映射（ProcessName 显示名 → ProcessKey），供导入不在静态 ProcessKeys 的配置生产模式名（如 ColdRoll90/110）转回 Key</summary>
    private Dictionary<string, string>? _processNameToKey;

    /// <summary>生产模式配置表正向映射（ProcessKey → ProcessName 显示名），供导入归一目标为配置表显示名</summary>
    private Dictionary<string, string>? _processKeyToName;

    /// <summary>牌号对照表缓存（标准牌号 → 工厂牌号/密度），供订单项次系统自动计算字段一次性加载；每次导入前重置</summary>
    private Dictionary<string, StandardGradeMapping>? _gradeMap;

    /// <summary>编号规则配置服务（2026-12-21 起档案编码生成改读 NumberingRuleConfigs 独立配置表）</summary>
    private readonly INumberingRuleConfigService _numberingRuleService;

    /// <summary>字典配置表反向映射（懒加载，配置表优先；与导出 GetText 配置表优先语义对称）</summary>
    private Dictionary<string, Dictionary<string, string>> GetDictReverseMaps()
    {
        if (_dictReverseMaps == null)
        {
            // 先 ToList 再内存分组：GroupBy 不可翻译到所有提供程序（InMemory 测试抛异常，SQL Server 可翻译但行为需一致）
            _dictReverseMaps = _context.DictValueDefinitions
                .AsNoTracking()
                .ToList()
                .GroupBy(x => x.DictKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.ToDictionary(x => x.DisplayName, x => x.Value, StringComparer.OrdinalIgnoreCase),
                    StringComparer.OrdinalIgnoreCase);
        }
        return _dictReverseMaps;
    }

    /// <summary>把 Excel 中文（或英文）经字典配置表反向解析为英文 Key；未命中返回 null（调用方再静态兜底）</summary>
    private string? ResolveDictValueKey(string dictKey, string value)
    {
        if (GetDictReverseMaps().TryGetValue(dictKey, out var map) && map.TryGetValue(value, out var key))
            return key;
        return null;
    }

    // ========== Key 列表解析辅助（导入 Excel 中文 → 英文 Key，员工多选字段兼容顿号/逗号） ==========

    /// <summary>列表分隔符：兼容导出顿号连接的中文串与存储/手工输入的英文逗号串/全角逗号</summary>
    private static readonly char[] ImportListSeparators = { ',', '、', '，' };

    /// <summary>检验记录「定尺」列的表头（须与 DataExchangeRegistry 注册的 ColumnDef.Header 一致）</summary>
    private const string IsFixedLengthHeader = "定尺";

    /// <summary>按分隔符拆分并 trim 列表 token（去空项）</summary>
    private static List<string> SplitKeyList(string value) =>
        value.Split(ImportListSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

    /// <summary>工段 Key 列表/中文列表 → 英文逗号串；单项原样（未知值保留，防置 NULL）</summary>
    private static string NormalizeKeyList(string value, Func<string, string?> toKey)
    {
        var parts = SplitKeyList(value);
        if (parts.Count == 0) return value;
        return string.Join(",", parts.Select(t => toKey(t) ?? t));
    }

    /// <summary>工段：已是 Key 原样，中文经 SectionDefs/别名反查；未知返回 null</summary>
    private static string? ResolveSectionKey(string token) => SectionKeys.ToKey(token);

    /// <summary>懒加载生产模式配置表双向映射（ProcessName ↔ ProcessKey），一次查询同时填充正反向；表内无配置行时为空字典（调用方走静态 ProcessKeys 兜底）</summary>
    private void EnsureProcessMaps()
    {
        if (_processNameToKey != null && _processKeyToName != null) return;

        // ToList 后内存分组：GroupBy 不可翻译到所有提供程序（InMemory 测试）；同名多行取首行
        var defs = _context.ProcessDefinitions
            .AsNoTracking()
            .Where(p => p.ProcessKey != null && p.ProcessName != null)
            .ToList();
        _processNameToKey = defs
            .GroupBy(p => p.ProcessName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ProcessKey!, StringComparer.OrdinalIgnoreCase);
        _processKeyToName = defs
            .GroupBy(p => p.ProcessKey!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ProcessName!, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>生产模式：静态 ProcessKeys 反查优先；静态未命中再查配置表 ProcessName 反向；未知返回 null</summary>
    private string? ResolveProcessKey(string token)
    {
        if (ProcessKeys.ToKey(token) is { } staticKey)
            return staticKey;

        EnsureProcessMaps();
        return _processNameToKey!.TryGetValue(token, out var key) ? key : null;
    }

    /// <summary>
    /// 生产模式归一为「配置表显示名」（ProcessDefinitions.ProcessName，如 LG60/荒抛检）：
    /// 配置 Key → 对应显示名；静态 Key/规范中文/别名 → 查配置显示名（无配置行回落 ProcessKeys 规范中文）；
    /// 已是配置显示名 → 规范写法；未知值原样保留（不置 NULL）。
    /// </summary>
    private string ResolveProcessDisplayName(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return token;

        EnsureProcessMaps();
        // 已是配置 Key（含 ColdRoll90/110 等不在静态 ProcessKeys.All 的配置 Key）→ 配置显示名
        if (_processKeyToName!.TryGetValue(token, out var keyName))
            return keyName;
        // 静态 Key / 规范中文 / 别名 → 配置显示名优先，无配置行回落静态规范中文
        if (ProcessKeys.ToKey(token) is { } staticKey)
            return _processKeyToName.TryGetValue(staticKey, out var cn) ? cn : ProcessKeys.ToChinese(token) ?? token;
        // 已是配置显示名 → 规范为配置表写法（大小写等）
        if (_processNameToKey!.TryGetValue(token, out var key) && _processKeyToName.TryGetValue(key, out var name))
            return name;
        return token;
    }

    public DataImportService(AppDbContext context, ILogger<DataImportService> logger, IServiceScopeFactory? scopeFactory = null, INumberingRuleConfigService? numberingRuleService = null)
    {
        _context = context;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _numberingRuleService = numberingRuleService ?? new NumberingRuleConfigService(context);
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
    }

    #region 预览

    /// <summary>
    /// 预览导入结果（验证但不写入数据库）
    /// </summary>
    public async Task<ImportPreviewResult> PreviewAsync(string entityKey, byte[] fileData, string? userName)
    {
        if (!DataExchangeRegistry.Registry.TryGetValue(entityKey, out var def))
            throw new BusinessException($"不支持的实体类型: {entityKey}");

        var rows = ParseExcel(fileData, def);
        var result = new ImportPreviewResult { TotalRows = rows.Count };

        // 构建FK查询缓存
        var fkCache = await BuildFkCacheAsync(def);

        // 出库记录候选（仅 ProductionBatchInventory）：按「入库号+日期+支数+重量」四元组定位
        var outboundCandidates = await BuildOutboundRecordCandidatesAsync(def, rows);

        // 查询已存在的记录（用于重复检测）
        var existingKeys = await LoadExistingKeysAsync(def);

        // 投料来源明细：出库记录四元组在库内可能重复 → 带 ID 覆盖行沿用库内原 OutboundRecordId 消歧（与导入同口径）
        Dictionary<int, long>? existingPbiOutboundIds = null;
        if (entityKey == "ProductionBatchInventory")
        {
            existingPbiOutboundIds = (await _context.ProductionBatchInventories.AsNoTracking()
                    .Where(p => p.OutboundRecordId != null)
                    .Select(p => new { p.Id, p.OutboundRecordId })
                    .ToListAsync())
                .ToDictionary(p => p.Id, p => p.OutboundRecordId!.Value);
        }

        foreach (var row in rows)
        {
            var errors = new List<string>();

            // 验证必填字段
            foreach (var colDef in def.Columns.Where(c => c.IsRequired && !c.IsFkColumn && !c.IsSystem))
            {
                if (!row.Values.TryGetValue(colDef.Header, out var val) || string.IsNullOrWhiteSpace(val))
                    errors.Add($"{colDef.Header} 不能为空");
            }

            // 验证FK列：用户提供了值但在FK缓存中找不到对应的引用记录
            foreach (var colDef in def.Columns.Where(c => c.IsFkColumn && c.FkEntityKey != null && !c.FkRequiresJoin))
            {
                if (!row.Values.TryGetValue(colDef.Header, out var fkVal) || string.IsNullOrWhiteSpace(fkVal))
                    continue;

                if (!fkCache.TryGetValue(colDef.FkEntityKey!, out var lookup) || !lookup.ContainsKey(fkVal))
                {
                    var entityName = DataExchangeRegistry.Registry.TryGetValue(colDef.FkEntityKey!, out var fkDef)
                        ? fkDef.DisplayName
                        : colDef.FkEntityKey!;
                    errors.Add($"{colDef.Header} 的值 \"{fkVal}\" 在 {entityName} 表中不存在");
                }
            }

            // 验证复合键FK列（FkRequiresJoin）：与导入共用同一解析逻辑，解析失败记为行错误（避免预览"通过"而导入静默留空）
            // 仅收集复合键FK的解析失败，常规FK已在上面验证过，避免重复报错
            long? preferredOutboundId = null;
            if (existingPbiOutboundIds != null)
            {
                var previewRowKey = GetRowKey(def, row);
                if (previewRowKey != null && previewRowKey.StartsWith("__ID__:")
                    && int.TryParse(previewRowKey[7..], out var previewRowId)
                    && existingPbiOutboundIds.TryGetValue(previewRowId, out var existingOutboundId))
                    preferredOutboundId = existingOutboundId;
            }
            ResolveForeignKeys(def, row, fkCache, outboundCandidates, BuildPropertyCache(def), out var unresolvedFk, preferredOutboundId);
            foreach (var header in unresolvedFk.Where(h => def.Columns.Any(c => c.Header == h && c.FkRequiresJoin)))
            {
                var fkCol = def.Columns.FirstOrDefault(c => c.Header == header);
                var fkEntityName = fkCol != null && DataExchangeRegistry.Registry.TryGetValue(fkCol.FkEntityKey!, out var fkDef2)
                    ? fkDef2.DisplayName
                    : fkCol?.FkEntityKey ?? "";
                errors.Add(fkCol?.FkEntityKey == "OutboundRecord"
                    ? "出库日期 未匹配到唯一一条出库记录（按「入库号 + 出库日期 + 领料支数 + 领料重量」核对；仓库投料行必填，原批次拆分行留空）"
                    : $"{header} 的值在 {fkEntityName} 中找不到对应的引用记录");
            }

            // 判定该行将被如何处理
            var rowKey = GetRowKey(def, row);
            var idCol = def.Columns.FirstOrDefault(c => c.Property == "Id");
            var hasId = idCol != null
                && row.Values.TryGetValue(idCol.Header, out var idVal)
                && !string.IsNullOrWhiteSpace(idVal);

            string rowAction;
            string? actionNote;
            if (rowKey == null)
            {
                // 新增：分三类说明原因，让「无ID将新增」对重复风险可见
                rowAction = "新增";
                if (def.KeyColumn == null && def.CompositeKeyColumns == null)
                    actionNote = "该实体无业务键，无ID上传将新增记录（重复上传会重复插入）";
                else if (hasId)
                    actionNote = "带ID但ID在库中不存在，将新增记录";
                else
                    actionNote = "无ID且业务键为空，将新增记录";
            }
            else if (existingKeys.Contains(rowKey))
            {
                rowAction = "覆盖";
                actionNote = rowKey.StartsWith("__ID__:") ? "按ID覆盖" : "按业务键覆盖（无ID）";
            }
            else if (rowKey.StartsWith("__ID__:"))
            {
                if (IsGroupReplacedEntity(def.Type))
                {
                    // 整组替换实体（生产模式/订单项次/技术要求/委外子项/投料来源明细）：
                    // 导入清理块按业务范围先删后插，行 ID 会变更；再次上传旧导出文件时旧 ID 已不在库
                    rowAction = "新增";
                    actionNote = "整组替换实体：ID在库中已不存在，导入时按业务键匹配更新或新增重建";
                }
                else
                {
                    rowAction = "ID不存在";
                    actionNote = "ID在库中不存在，无法覆盖";
                    errors.Add($"ID 为 {rowKey[7..]} 的记录在数据库中不存在");
                }
            }
            else
            {
                rowAction = "新增";
                actionNote = hasId ? "带ID但ID在库中不存在，将新增记录" : "无ID且业务键未命中，将新增记录";
            }

            result.RowResults.Add(new ImportRowResult
            {
                RowNumber = row.RowNumber,
                Key = rowKey,
                Errors = errors,
                IsDuplicate = rowKey != null && existingKeys.Contains(rowKey),
                IsValid = errors.Count == 0,
                RowAction = rowAction,
                HasId = hasId,
                ActionNote = actionNote,
                Data = row,
            });
        }

        result.ValidCount = result.RowResults.Count(r => r.IsValid);
        result.ErrorCount = result.RowResults.Count(r => !r.IsValid);
        result.DuplicateCount = result.RowResults.Count(r => r.IsDuplicate);
        result.AddCount = result.RowResults.Count(r => r.RowAction == "新增");
        result.OverwriteCount = result.RowResults.Count(r => r.RowAction == "覆盖");
        result.InvalidIdCount = result.RowResults.Count(r => r.RowAction == "ID不存在");

        return result;
    }

    #endregion

    #region 导入

    /// <summary>
    /// 执行导入（EF Core事务：禁约束 → 累积写入 → 批量保存 → 校验约束 → 提交/回滚）
    /// </summary>
    public async Task<ImportResult> ImportAsync(string entityKey, byte[] fileData, string? userName)
    {
        if (!DataExchangeRegistry.Registry.TryGetValue(entityKey, out var def))
            throw new BusinessException($"不支持的实体类型: {entityKey}");

        var rows = ParseExcel(fileData, def);
        var result = new ImportResult { TotalRows = rows.Count };

        // 每次导入重置派生字段基础资料缓存（同一 scope 内可能连续导入多个实体）
        _gradeMap = null;

        // 构建FK查询缓存
        var fkCache = await BuildFkCacheAsync(def);

        // 出库记录候选（仅 ProductionBatchInventory）：按「入库号+日期+支数+重量」四元组定位
        var outboundCandidates = await BuildOutboundRecordCandidatesAsync(def, rows);

        // 预加载已存在记录缓存（用于重复检测）
        var existingCache = await LoadExistingEntitiesAsync(def);

        // 使用EF Core管理事务（避免MARS/savepoint冲突）
        var (transaction, dbTransaction) = await BeginImportTransactionAsync();

        using (transaction)
        {
            try
            {
                // 1. 禁用所有外键约束（非关系型提供程序如 InMemory 无 dbTransaction，跳过）
                if (dbTransaction != null)
                    await DisableAllConstraintsAsync(dbTransaction.Connection!, dbTransaction!);

                // 2. 逐行累积到DbContext（不逐行保存）
                // 跟踪批次内已分配的系统编码，避免重复
                var pendingCodes = def.Columns
                    .Where(c => c.IsSystem && c.Property != null
                        && (DataExchangeRegistry.EntityScopedCodeRuleMap.ContainsKey($"{entityKey}.{c.Property}")
                            || DataExchangeRegistry.CodeRuleKeyMap.ContainsKey(c.Property)))
                    .ToDictionary(c => c.Property!, _ => new HashSet<string>());

                // "先删后插"类型实体（生产模式/订单项次/技术要求/委外子项）在下方清理块中删除旧记录。
                // 被删记录的 ID 在此登记：导入文件中带这些 ID 的行表示"原记录将被整组替换重建"，
                // 应按新增写入，而不是报"ID 不存在"（否则清理已落库、重建全失败 → 静默删数据）。
                var replacedIds = new HashSet<int>();

                // 来源工单号变更登记（采购单覆盖 / 委外退货项整组替换）→ 提交前级联同步非成品库库存批的工单号
                var sourceWorkOrderChanges = new List<SourceWorkOrderChange>();
                var priorReturnItemSourceWos = new Dictionary<(int SubOrderId, int Sequence), string?>();
                var newReturnItems = new List<(int SubOrderId, int Sequence, string? SourceWorkOrderNo)>();

                // ProcessGroup 特殊处理：有子记录引用的生产模式原地更新（保留ID），无引用的安全删除
                // 避免 FK 约束冲突
                if (entityKey == "ProcessGroup")
                {
                    var batchNoCol = def.Columns.FirstOrDefault(c => c.FkEntityKey == "ProductionBatch");
                    if (batchNoCol != null && fkCache.TryGetValue("ProductionBatch", out var batchLookup))
                    {
                        var batchNos = rows
                            .Select(r => r.Values.GetValueOrDefault(batchNoCol.Header, ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        var batchIds = batchNos
                            .Select(bn => batchLookup.GetValueOrDefault(bn))
                            .Where(id => id > 0)
                            .ToList();
                        // 分批 IN 查询，避免 SQL Server 2100 参数上限（超大导入文件）
                        var existing = await QueryByIdsChunkedAsync(
                            _context.Set<ProcessGroup>(), batchIds, pg => pg.ProductionBatchId);

                        if (existing.Count > 0)
                        {
                            // 检查哪些生产模式有子记录引用
                            var existingIds = existing.Select(e => e.Id).ToList();
                            var referencedIds = new HashSet<int>();

                            var prodRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<ProductionRecord>(), existingIds, r => r.ProcessGroupId))
                                .Select(r => r.ProcessGroupId).Distinct();
                            foreach (var id in prodRefs) referencedIds.Add(id);

                            var soRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<SectionOutsource>(), existingIds, s => s.ProcessGroupId))
                                .Select(s => s.ProcessGroupId).Distinct();
                            foreach (var id in soRefs) referencedIds.Add(id);

                            // 多工段：截止生产模式同样被引用，不得按"无引用"删除（否则 EndProcessGroupId 悬空）
                            var soEndRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<SectionOutsource>(), existingIds, s => s.EndProcessGroupId))
                                .Select(s => s.EndProcessGroupId).Distinct();
                            foreach (var id in soEndRefs) referencedIds.Add(id);

                            // 2026-10-18：过程检/成品检已合并为 QualityInspectionRecord，ProcessGroupId 可空
                            var piRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<QualityInspectionRecord>().Where(r => r.ProcessGroupId != null),
                                    existingIds, p => p.ProcessGroupId!.Value))
                                .Select(p => p.ProcessGroupId!.Value).Distinct();
                            foreach (var id in piRefs) referencedIds.Add(id);

                            // 2026-12-21：补齐其余引用 ProcessGroup 的外键表，否则「无引用」删除会触发外键约束冲突
                            var weighingRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<BatchWeighing>(), existingIds, w => w.ProcessGroupId))
                                .Select(w => w.ProcessGroupId).Distinct();
                            foreach (var id in weighingRefs) referencedIds.Add(id);

                            var cutLineRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<ProductionRecordCutLine>(), existingIds, c => c.ProcessGroupId))
                                .Select(c => c.ProcessGroupId).Distinct();
                            foreach (var id in cutLineRefs) referencedIds.Add(id);

                            var feedbackRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<NonconformingFeedback>(), existingIds, f => f.ProcessGroupId))
                                .Select(f => f.ProcessGroupId).Distinct();
                            foreach (var id in feedbackRefs) referencedIds.Add(id);

                            var patrolRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<InspectionPatrol>(), existingIds, p => p.ProcessGroupId))
                                .Select(p => p.ProcessGroupId).Distinct();
                            foreach (var id in patrolRefs) referencedIds.Add(id);

                            var firstInspectionRefs = (await QueryByIdsChunkedAsync(
                                    _context.Set<ColdRollDrawFirstInspection>(), existingIds, f => f.ProcessGroupId))
                                .Select(f => f.ProcessGroupId).Distinct();
                            foreach (var id in firstInspectionRefs) referencedIds.Add(id);

                            // 导入文件内的 (ProductionBatchId, SequenceNumber) 集合：
                            // 无引用但文件内存在的生产模式也应原地更新（保留ID），
                            // 否则先删后插会换新ID，再次导入同一文件时旧ID全部报「不存在」
                            var seqCol = def.Columns.FirstOrDefault(c => c.Property == "SequenceNumber");
                            var fileKeys = new HashSet<(int, int)>();
                            foreach (var row in rows)
                            {
                                var rowBatchId = batchLookup.GetValueOrDefault(row.Values.GetValueOrDefault(batchNoCol.Header, ""));
                                if (rowBatchId <= 0) continue;
                                var rowSeqStr = seqCol != null ? row.Values.GetValueOrDefault(seqCol.Header, "") : "";
                                if (int.TryParse(rowSeqStr, out var rowSeq)) fileKeys.Add((rowBatchId, rowSeq));
                            }

                            // 有引用的 + 文件内出现的生产模式：保留ID，按 (ProductionBatchId, SequenceNumber) 索引
                            var referencedPgs = existing
                                .Where(e => referencedIds.Contains(e.Id) || fileKeys.Contains((e.ProductionBatchId, e.SequenceNumber)))
                                .ToList();
                            var pgByKey = referencedPgs.ToDictionary(
                                pg => (pg.ProductionBatchId, pg.SequenceNumber));

                            // 无引用且不在导入文件中的旧生产模式：安全删除
                            var unreferencedPgs = existing
                                .Where(e => !referencedIds.Contains(e.Id) && !fileKeys.Contains((e.ProductionBatchId, e.SequenceNumber)))
                                .ToList();
                            if (unreferencedPgs.Count > 0)
                            {
                                _context.Set<ProcessGroup>().RemoveRange(unreferencedPgs);
                                await _context.SaveChangesAsync();
                                replacedIds.UnionWith(RemoveFromExistingCache(existingCache, def, unreferencedPgs));
                                _logger.LogInformation("已清理 {Count} 个无引用的旧生产模式记录", unreferencedPgs.Count);
                            }

                            // 对有引用/文件内的生产模式，从导入行中匹配并原地更新属性
                            if (referencedPgs.Count > 0)
                            {
                                var propertyCache = BuildPropertyCache(def);
                                var now = DateTimeOffset.Now;
                                var rowsToSkip = new List<ImportRowData>();

                                foreach (var row in rows)
                                {
                                    var batchNo = row.Values.GetValueOrDefault(batchNoCol.Header, "");
                                    var batchId = batchLookup.GetValueOrDefault(batchNo);
                                    if (batchId <= 0) continue;

                                    var seqStr = seqCol != null ? row.Values.GetValueOrDefault(seqCol.Header, "") : "";
                                    if (!int.TryParse(seqStr, out var seq)) continue;

                                    if (pgByKey.TryGetValue((batchId, seq), out var existingPg))
                                    {
                                        foreach (var colDef in def.Columns)
                                        {
                                            // 跳过系统列、FK列、SequenceNumber（匹配键不更新）
                                            if (colDef.IsSystem || colDef.IsFkColumn) continue;
                                            if (colDef.Property == "SequenceNumber") continue;
                                            if (colDef.Property == null || !propertyCache.TryGetValue(colDef.Property, out var prop)) continue;
                                            if (!row.Values.TryGetValue(colDef.Header, out var cellValue)) continue;

                                            if (string.IsNullOrWhiteSpace(cellValue))
                                            {
                                                if (prop.PropertyType.IsGenericType &&
                                                    prop.PropertyType.GetGenericTypeDefinition() == typeof(Nullable<>))
                                                    prop.SetValue(existingPg, null);
                                                continue;
                                            }

                                            var value = ConvertValue(cellValue, prop.PropertyType, colDef);
                                            // 与常规导入路径同口径：生产模式名称归一为配置表显示名（原地更新分支绕过了 ImportRowAsync 的归一）
                                            if (colDef.Property == "ProcessName" && value is string processNameValue)
                                                value = NormalizeKeyList(processNameValue, ResolveProcessDisplayName);
                                            prop.SetValue(existingPg, value);
                                        }

                                        // 更新审计字段
                                        if (existingPg is BaseEntity be)
                                        {
                                            be.UpdatedTime = now;
                                            be.UpdatedBy = userName ?? "system";
                                        }

                                        rowsToSkip.Add(row);
                                    }
                                }

                                // 从导入行中移除已原地更新的行，避免重复创建
                                foreach (var row in rowsToSkip)
                                    rows.Remove(row);
                                // 原地更新行同样计入成功数（否则成功数 < 总行数且失败为 0，易误判丢数据）
                                result.SuccessCount += rowsToSkip.Count;

                                _logger.LogInformation("已原地更新 {Count} 个有引用的生产模式记录", referencedPgs.Count);
                            }
                        }
                    }
                }

                // OrderItem 特殊处理：避免唯一键冲突 UK_OrderItem_Sequence_Active
                if (entityKey == "OrderItem")
                {
                    var orderNoCol = def.Columns.FirstOrDefault(c => c.FkEntityKey == "SalesOrder");
                    var seqCol = def.Columns.FirstOrDefault(c => c.Property == "Sequence");
                    if (orderNoCol != null && seqCol != null && fkCache.TryGetValue("SalesOrder", out var salesOrderLookup))
                    {
                        // 先删除关联的 ProductRequirement（避免 FK 约束冲突），再删 OrderItem
                        var orderNos = rows
                            .Select(r => r.Values.GetValueOrDefault(orderNoCol.Header, ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        var salesOrderIds = orderNos
                            .Select(no => salesOrderLookup.GetValueOrDefault(no))
                            .Where(id => id > 0)
                            .ToList();
                        var existing = await QueryByIdsChunkedAsync(
                            _context.Set<OrderItem>(), salesOrderIds, oi => oi.SalesOrderId);
                        if (existing.Count > 0)
                        {
                            var existingOiIds = existing.Select(oi => oi.Id).ToList();
                            var existingPr = await QueryByIdsChunkedAsync(
                                _context.Set<ProductRequirement>(), existingOiIds, pr => pr.OrderItemId);
                            if (existingPr.Count > 0)
                            {
                                _context.Set<ProductRequirement>().RemoveRange(existingPr);
                                _logger.LogInformation("已级联清理 {Count} 个关联的技术要求记录", existingPr.Count);
                            }
                            _context.Set<OrderItem>().RemoveRange(existing);
                            await _context.SaveChangesAsync();
                            // 从缓存精确移除被删记录（保留其它订单的条目），并登记为"整组替换"ID
                            replacedIds.UnionWith(RemoveFromExistingCache(existingCache, def, existing));
                            _logger.LogInformation("已清理 {Count} 个旧的订单项次记录", existing.Count);
                        }
                    }
                }

                // ProductRequirement 特殊处理：避免唯一键冲突 UK_ProductRequirement_OrderItemId
                if (entityKey == "ProductRequirement")
                {
                    var orderNoCol = def.Columns.FirstOrDefault(c => c.FkEntityKey == "OrderItem" && c.FkLookupProperty == "Id");
                    var seqCol = def.Columns.FirstOrDefault(c => c.FkEntityKey == "OrderItem" && c.FkLookupProperty == "Sequence");
                    if (orderNoCol != null && seqCol != null && fkCache.TryGetValue("OrderItem", out var oiCache))
                    {
                        var compositeKeys = rows
                            .Select(r =>
                            {
                                var orderNo = r.Values.GetValueOrDefault(orderNoCol.Header, "");
                                var seq = r.Values.GetValueOrDefault(seqCol.Header, "");
                                return string.IsNullOrWhiteSpace(orderNo) || string.IsNullOrWhiteSpace(seq) ? null : $"{orderNo}|{seq}";
                            })
                            .Where(k => k != null)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList()!;
                        var orderItemIds = compositeKeys
                            .Select(k => oiCache.GetValueOrDefault(k!))
                            .Where(id => id > 0)
                            .ToList();

                        // 删除已有技术要求，再重新导入
                        var existing = await QueryByIdsChunkedAsync(
                            _context.Set<ProductRequirement>(), orderItemIds, pr => pr.OrderItemId);
                        if (existing.Count > 0)
                        {
                            _context.Set<ProductRequirement>().RemoveRange(existing);
                            await _context.SaveChangesAsync();
                            replacedIds.UnionWith(RemoveFromExistingCache(existingCache, def, existing));
                            _logger.LogInformation("已清理 {Count} 个旧的技术要求记录", existing.Count);
                        }
                    }
                }

                // SubcontractReturnItem 特殊处理：避免唯一键冲突 UK_ReturnItem_Seq
                if (entityKey == "SubcontractReturnItem")
                {
                    var orderNoCol = def.Columns.FirstOrDefault(c => c.FkEntityKey == "SubcontractOrder");
                    var seqCol = def.Columns.FirstOrDefault(c => c.Property == "Sequence");
                    if (orderNoCol != null && seqCol != null && fkCache.TryGetValue("SubcontractOrder", out var subOrderLookup))
                    {
                        var orderNos = rows
                            .Select(r => r.Values.GetValueOrDefault(orderNoCol.Header, ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        var subOrderIds = orderNos
                            .Select(no => subOrderLookup.GetValueOrDefault(no))
                            .Where(id => id > 0)
                            .ToList();

                        // 删除关联委外单下已有的退货项，再重新导入
                        var existing = await QueryByIdsChunkedAsync(
                            _context.Set<SubcontractReturnItem>(), subOrderIds, sri => sri.SubcontractOrderId);
                        if (existing.Count > 0)
                        {
                            // 删除前快照旧来源工单号，供重建后比对并级联库存批次
                            foreach (var old in existing)
                                priorReturnItemSourceWos[(old.SubcontractOrderId, old.Sequence)] = old.SourceWorkOrderNo;

                            _context.Set<SubcontractReturnItem>().RemoveRange(existing);
                            await _context.SaveChangesAsync();
                            replacedIds.UnionWith(RemoveFromExistingCache(existingCache, def, existing));
                            _logger.LogInformation("已清理 {Count} 个旧的委外退货项记录", existing.Count);
                        }
                    }
                }

                // ProductionBatchInventory 特殊处理：投料来源明细无业务键（KeyColumn=null），
                // 按「本文件出现的生产批次」整组先删后插 —— 既避免重复上传重复插入，也让这些批次
                // 原占用的出库记录重新可用（出库记录 → 投料明细 为一对一，见筛选唯一索引）。
                List<int> pbiTargetBatchIds = new();
                // 出库记录四元组在库内可能重复（同一入库号同日同支数同重量多次出库）→
                // 记录被删行的「原ID → OutboundRecordId」，供带旧ID回导行精确沿用原出库记录
                var priorPbiOutboundIds = new Dictionary<int, long>();
                if (entityKey == "ProductionBatchInventory")
                {
                    var batchNoCol = def.Columns.FirstOrDefault(c =>
                        c.IsFkColumn && c.FkEntityKey == "ProductionBatch" && c.FkTargetProperty == "ProductionBatchId");
                    if (batchNoCol != null && fkCache.TryGetValue("ProductionBatch", out var batchLookup))
                    {
                        var batchNos = rows
                            .Select(r => r.Values.GetValueOrDefault(batchNoCol.Header, ""))
                            .Where(v => !string.IsNullOrWhiteSpace(v))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        pbiTargetBatchIds = batchNos
                            .Select(bn => batchLookup.GetValueOrDefault(bn))
                            .Where(id => id > 0)
                            .Distinct()
                            .ToList();

                        if (pbiTargetBatchIds.Count > 0)
                        {
                            var existing = await QueryByIdsChunkedAsync(
                                _context.ProductionBatchInventories, pbiTargetBatchIds, p => p.ProductionBatchId);
                            if (existing.Count > 0)
                            {
                                foreach (var old in existing)
                                {
                                    if (old.OutboundRecordId.HasValue)
                                        priorPbiOutboundIds[old.Id] = old.OutboundRecordId.Value;
                                }
                                _context.ProductionBatchInventories.RemoveRange(existing);
                                await _context.SaveChangesAsync();
                                replacedIds.UnionWith(RemoveFromExistingCache(existingCache, def, existing));
                                _logger.LogInformation(
                                    "已清理 {Count} 条旧的投料来源明细（涉及 {Batches} 个生产批次）",
                                    existing.Count, pbiTargetBatchIds.Count);
                            }
                        }
                    }
                }

                // 库存记录导入时收集受影响生产批号（旧值 ∪ 新值）：提交后须重判这些批次的完成状态
                var affectedProductionBatchNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var row in rows)
                {
                    try
                    {
                        var processed = await ImportRowAsync(entityKey, def, row, fkCache, outboundCandidates, userName, existingCache, pendingCodes, replacedIds, result.Warnings,
                            affectedProductionBatchNos, sourceWorkOrderChanges, newReturnItems, priorPbiOutboundIds);
                        if (processed)
                            result.SuccessCount++;
                    }
                    catch (Exception ex)
                    {
                        result.FailedCount++;
                        result.Errors.Add(new ImportRowError
                        {
                            RowNumber = row.RowNumber,
                            Message = ex.Message,
                        });
                    }
                }

                // 安全网：全部行失败时回滚而不提交。
                // 否则"先删后插"清理块已删除的旧记录会被一并提交，造成静默丢失数据。
                if (result.SuccessCount == 0 && result.FailedCount > 0)
                    throw new BusinessException($"共 {result.TotalRows} 行全部导入失败，已回滚，数据库中的数据保持不变");

                // 3. 批量保存所有累积的变更
                await _context.SaveChangesAsync();

                // 3.2 来源工单号变更 → 级联同步非成品库库存批的工单号
                //     （与采购/委外单页面保存路径同口径：订单成品区排除，出库记录一律不动）
                await CascadeSourceWorkOrderChangesAsync(
                    entityKey, sourceWorkOrderChanges, priorReturnItemSourceWos, newReturnItems, result);

                // 3.5 投料来源明细：回填 7 个来源快照字段 + 生产批次「投料信息」区（与 BatchService 保存路径同口径，
                //     均为「为空才回填」，不覆盖用户已有数据）
                if (entityKey == "ProductionBatchInventory" && pbiTargetBatchIds.Count > 0)
                {
                    await FillBatchInventorySnapshotsAsync(pbiTargetBatchIds);
                    await _context.SaveChangesAsync();
                }

                // 4. 启用并验证所有外键约束（非关系型提供程序如 InMemory 无 dbTransaction，跳过）
                var checkErrors = new List<string>();
                if (dbTransaction != null)
                    checkErrors = await EnableAndCheckConstraintsAsync(dbTransaction.Connection!, dbTransaction!);
                if (checkErrors.Count > 0)
                {
                    throw new BusinessException("外键约束验证失败，共 " + checkErrors.Count + " 个错误");
                }

                // 5. 提交事务
                await transaction.CommitAsync();
                _logger.LogInformation(
                    "导入 {Entity} 完成: 共 {Total} 行, 成功 {Success}, 失败 {Failed}",
                    entityKey, result.TotalRows, result.SuccessCount, result.FailedCount);

                // 6. 提交成功后先重判受影响生产批次的完成状态（附加生产批号增删会改变「是否已入库」判定），
                //    再兜底全量刷新读模型（Excel 直写 DbContext 未走各服务增量刷新路径；顺序不可颠倒，
                //    否则列表汇总/执行摘要会按旧批次状态重算）
                await TryRefreshBatchTrackingAfterImportAsync(affectedProductionBatchNos);
                await TryRefreshReadModelsAfterImportAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "导入 {Entity} 失败，已回滚: {Message}", entityKey, ex.Message);
                await transaction.RollbackAsync();
                result.SuccessCount = 0;
                result.FailedCount = result.TotalRows;
                result.HasRolledBack = true;
                result.RollbackReason = GetRollbackReason(ex);
            }

            return result;
        }
    }

    #endregion

    #region 私有方法

    /// <summary>
    /// 导入提交成功后兜底全量刷新所有读模型（Excel 直写 DbContext 未走各服务增量刷新路径）。
    /// 依赖懒解析（IServiceScopeFactory）避免与各读模型服务形成构造环；失败仅记日志不影响导入结果。
    /// 顺序关键：工单执行 → 订单列表 → 用料计划总览 → 质量过程跟踪（前者是后者的数据源）。
    /// </summary>
    /// <summary>库存批次「来源工单号」级联变更项</summary>
    private sealed record SourceWorkOrderChange(
        string? OrderNo, int? Sequence, string? OldWorkOrderNo, string? NewWorkOrderNo);

    /// <summary>
    /// Excel 直改采购单 / 委外退货项导致的「来源工单号」变更 → 级联同步由该单据入库的库存批次工单号。
    /// 与采购/委外单页面保存路径同口径：订单成品区（FG）的归属工单由人工指定、不随物料单据变动，故排除；
    /// 出库记录一律不动（已出库部分按出库记录自身的工单号归属，保历史账不漂移）。
    /// </summary>
    private async Task CascadeSourceWorkOrderChangesAsync(
        string entityKey,
        List<SourceWorkOrderChange> purchaseChanges,
        Dictionary<(int SubOrderId, int Sequence), string?> priorReturnItemSourceWos,
        List<(int SubOrderId, int Sequence, string? SourceWorkOrderNo)> newReturnItems,
        ImportResult result)
    {
        var changes = new List<SourceWorkOrderChange>(purchaseChanges);

        // 委外退货项：整组先删后插，按 (委外单Id, 序号) 比对重建前后的来源工单号
        if (entityKey == "SubcontractReturnItem" && newReturnItems.Count > 0)
        {
            var subOrderIds = newReturnItems.Select(i => i.SubOrderId).Distinct().ToList();
            var idToOrderNo = await _context.SubcontractOrders.AsNoTracking()
                .Where(o => subOrderIds.Contains(o.Id))
                .Select(o => new { o.Id, o.OrderNo })
                .ToDictionaryAsync(o => o.Id, o => o.OrderNo);

            foreach (var item in newReturnItems)
            {
                priorReturnItemSourceWos.TryGetValue((item.SubOrderId, item.Sequence), out var oldWo);
                if (string.Equals(oldWo ?? string.Empty, item.SourceWorkOrderNo ?? string.Empty,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!idToOrderNo.TryGetValue(item.SubOrderId, out var orderNo) || string.IsNullOrWhiteSpace(orderNo))
                    continue;
                changes.Add(new SourceWorkOrderChange(orderNo, item.Sequence, oldWo, item.SourceWorkOrderNo));
            }
        }

        if (changes.Count == 0) return;

        var affectedCount = 0;
        decimal affectedWeight = 0m;
        foreach (var ch in changes)
        {
            if (string.IsNullOrWhiteSpace(ch.OrderNo)) continue;

            var query = _context.InventoryBatches
                .Where(b => b.SourceOrderNo == ch.OrderNo && b.Warehouse.Code != WarehouseCodes.FinishedGoods);
            if (ch.Sequence.HasValue)
                query = query.Where(b => b.SourceOrderSequence == ch.Sequence.Value);

            var batches = await query.ToListAsync();
            foreach (var b in batches)
            {
                b.WorkOrderNo = ch.NewWorkOrderNo;
                affectedCount++;
                affectedWeight += b.RemainingWeight;
            }
        }

        if (affectedCount <= 0) return;

        await _context.SaveChangesAsync();
        result.Warnings.Add(new ImportRowError
        {
            RowNumber = 0,
            Message = $"来源工单号变更：已同步 {affectedCount} 个库存批次的工单号（涉及重量 {affectedWeight.ToString("G29")} kg）",
        });
        _logger.LogInformation(
            "导入级联库存批次工单号完成: {Count} 个批次, 重量 {Weight}", affectedCount, affectedWeight);
    }

    /// <summary>
    /// 库存记录导入提交后：按受影响生产批号（旧值 ∪ 新值）重判批次完成状态。
    /// 依赖懒解析（IServiceScopeFactory）避免与批次服务形成构造环；失败仅记日志不影响导入结果。
    /// </summary>
    private async Task TryRefreshBatchTrackingAfterImportAsync(HashSet<string> productionBatchNos)
    {
        if (_scopeFactory == null || productionBatchNos.Count == 0) return;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var services = scope.ServiceProvider;
            var ctx = services.GetRequiredService<AppDbContext>();
            var batchNos = productionBatchNos.ToList();

            var batchIds = await ctx.ProductionBatches.AsNoTracking()
                .Where(b => batchNos.Contains(b.ProductionBatchNo))
                .Select(b => b.Id)
                .ToListAsync();
            if (batchIds.Count == 0) return;

            var recordService = services.GetRequiredService<IProductionRecordService>();
            await recordService.BatchUpdateBatchTrackingAsync(batchIds);
            _logger.LogInformation("导入后批次完成状态重判完成: {Count} 个批次", batchIds.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "导入后批次完成状态重判失败（不影响导入结果）");
        }
    }

    /// <summary>收集库存包涉及的生产批号（主批号 + 附加批号）。</summary>
    private static IEnumerable<string> CollectInventoryBatchProductionBatchNos(
        string? mainProductionBatchNo, string? additionalBatchEntries)
    {
        if (!string.IsNullOrWhiteSpace(mainProductionBatchNo))
            yield return mainProductionBatchNo;

        foreach (var entry in BatchEntryHelper.Parse(additionalBatchEntries))
        {
            if (!string.IsNullOrWhiteSpace(entry.ProductionBatchNo))
                yield return entry.ProductionBatchNo;
        }
    }

    private async Task TryRefreshReadModelsAfterImportAsync()
    {
        if (_scopeFactory == null) return;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var services = scope.ServiceProvider;

            var execService = services.GetRequiredService<IWorkOrderExecutionService>();
            await execService.RefreshAllAsync();

            var orderService = services.GetRequiredService<IOrderService>();
            await orderService.RefreshAllAsync();

            var listSummaryService = services.GetRequiredService<IWorkOrderListSummaryRefreshService>();
            await listSummaryService.RefreshAllAsync();

            // 若导入内容含 MaterialPlanTolerance 类目，同步刷新静态容差快照（与 ConfigParameterService 写操作同口径），
            // 使缺口降噪容差（未购量 / 原料未至 / 理论缺失）导入后即生效，无需重启/再保存
            // 工段名/生产模式名显示映射缓存也必须失效：Excel 直写 DbContext，未走
            // StandardWorkDayService / ProcessDefinitionService 的写路径失效逻辑（2026-09-26）
            var memoryCache = services.GetRequiredService<IMemoryCache>();
            memoryCache.Remove(CacheKeys.SectionNameDisplayMap);
            memoryCache.Remove(CacheKeys.ProcessNameDisplayMap);

            // 生产模式显示名映射经 Excel 导入变更后，立即重建缓存与 ProcessKeys 静态注册表
            var processDefService = services.GetRequiredService<IProcessDefinitionService>();
            await processDefService.GetProcessNameMapAsync();

            var configService = services.GetRequiredService<IConfigParameterService>();
            var toleranceMap = await configService.GetConfigMapAsync("MaterialPlanTolerance");
            MaterialPlanToleranceProvider.Apply(toleranceMap.GetValueOrDefault("InputConsistencyTolerance"),
                toleranceMap.GetValueOrDefault("GapMinWeight"));

            _logger.LogInformation("导入完成后读模型全量刷新完成");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "导入完成后读模型全量刷新失败（不影响导入结果）");
        }
    }

    private async Task<List<object>> QueryAllAsync(Type entityType)
    {
        var dbSet = _context.GetType().GetMethod("Set", Type.EmptyTypes)!
            .MakeGenericMethod(entityType)
            .Invoke(_context, null)!;

        var query = (IQueryable)dbSet;
        var result = await Task.Run(() =>
        {
            var list = new List<object>();
            foreach (var item in (IEnumerable)query)
                list.Add(item);
            return list;
        });

        return result;
    }

    private Dictionary<string, PropertyInfo> BuildPropertyCache(EntityDef def)
    {
        var cache = new Dictionary<string, PropertyInfo>();
        foreach (var prop in def.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.CanRead && prop.CanWrite)
                cache[prop.Name] = prop;
        }
        return cache;
    }

    private List<ImportRowData> ParseExcel(byte[] fileData, EntityDef def)
    {
        var rows = new List<ImportRowData>();

        using var stream = new MemoryStream(fileData);
        using var package = new ExcelPackage(stream);
        var sheet = package.Workbook.Worksheets[0];
        if (sheet == null || sheet.Dimension == null)
            return rows;

        // 读取表头（第一行）
        var headerCount = sheet.Dimension.Columns;
        var headers = new List<string>();
        for (int c = 1; c <= headerCount; c++)
        {
            var header = sheet.Cells[1, c].Text?.Trim();
            headers.Add(header ?? "");
        }

        // 映射表头到列定义
        var columnMapping = new List<(int colIndex, ColumnDef? colDef)>();
        foreach (var header in headers)
        {
            var colDef = def.Columns.FirstOrDefault(c => c.Header == header);
            columnMapping.Add((headers.IndexOf(header), colDef));
        }

        // 读取数据行（从第2行开始）
        for (int r = 2; r <= sheet.Dimension.Rows; r++)
        {
            var hasData = false;
            var data = new Dictionary<string, string>();
            var rowNumber = r;

            foreach (var (colIndex, colDef) in columnMapping)
            {
                if (colDef == null) continue;
                var cellValue = sheet.Cells[r, colIndex + 1]?.Text?.Trim();
                data[colDef.Header] = cellValue ?? "";
                if (!string.IsNullOrEmpty(cellValue))
                    hasData = true;
            }

            if (hasData)
                rows.Add(new ImportRowData { RowNumber = rowNumber, Values = data });
        }

        return rows;
    }

    private async Task<Dictionary<string, Dictionary<string, int>>> BuildFkCacheAsync(EntityDef def)
    {
        var cache = new Dictionary<string, Dictionary<string, int>>();

        foreach (var colDef in def.Columns.Where(c => c.IsFkColumn && !c.FkRequiresJoin))
        {
            if (colDef.FkEntityKey == null || !DataExchangeRegistry.Registry.TryGetValue(colDef.FkEntityKey, out var fkDef))
                continue;

            var key = colDef.FkEntityKey;
            if (cache.ContainsKey(key)) continue;

            var fkData = await QueryAllAsync(fkDef.Type);
            var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var idProp = fkDef.Type.GetProperty("Id");
            var lookupProp = fkDef.Type.GetProperty(colDef.FkLookupProperty!);

            if (idProp != null && lookupProp != null)
            {
                foreach (var item in fkData)
                {
                    var id = (int)idProp.GetValue(item)!;
                    var val = lookupProp.GetValue(item)?.ToString();
                    if (val != null && !lookup.ContainsKey(val))
                        lookup[val] = id;
                    else if (val != null)
                        _logger.LogWarning("FK缓存发现重复键: 实体 {Entity}, 字段 {Field}, 值 {Value}",
                            colDef.FkEntityKey, colDef.FkLookupProperty, val);
                }
            }

            cache[key] = lookup;
        }

        // 特殊处理：OrderItem FK 解析（需要 SalesOrderNo + Sequence）
        if (def.Columns.Any(c => c.FkRequiresJoin))
        {
            var orderItems = await _context.Set<OrderItem>()
                .Include(oi => oi.SalesOrder)
                .ToListAsync();

            var orderItemLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var oi in orderItems)
            {
                var key = $"{oi.SalesOrder.OrderNumber}|{oi.Sequence}";
                if (!orderItemLookup.ContainsKey(key))
                    orderItemLookup[key] = oi.Id;
            }

            cache["OrderItem"] = orderItemLookup;
        }

        // 特殊处理：ProcessGroup FK 解析（需要 ProductionBatchNo + SequenceNumber）
        if (def.Columns.Any(c => c.FkEntityKey == "ProcessGroup"))
        {
            var processGroups = await _context.Set<ProcessGroup>()
                .Include(pg => pg.ProductionBatch)
                .ToListAsync();

            var pgLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var pg in processGroups)
            {
                var key = $"{pg.ProductionBatch.ProductionBatchNo}|{pg.SequenceNumber}";
                if (!pgLookup.ContainsKey(key))
                    pgLookup[key] = pg.Id;
            }

            cache["ProcessGroup"] = pgLookup;

            // 按工段名称查找生产模式的缓存（用于按"生产批号+生产模式名称+制造规格+工段名称"匹配）
            var pgIdBySectionLk = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var pgSeqBySectionLk = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            void AddSectionLk(Dictionary<string, int> idLk, Dictionary<string, int> seqLk,
                string batchNo, string processName, string manufacturingSpec, string sectionName, int? orderVal, int pgId)
            {
                if (!orderVal.HasValue) return;
                var key = $"{batchNo}|{processName}|{manufacturingSpec}|{sectionName}";
                if (!idLk.ContainsKey(key))
                {
                    idLk[key] = pgId;
                    seqLk[key] = orderVal.Value;
                }
            }
            foreach (var pg in processGroups)
            {
                var bn = pg.ProductionBatch.ProductionBatchNo;
                // 与导入行拼键同口径归一为配置显示名（库内混存英文 Key 的旧数据也能与显示名入参对齐）
                var pn = ResolveProcessDisplayName(pg.ProcessName ?? "");
                var ms = pg.ManufacturingSpec ?? "";
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.ColdRolling, pg.ColdRolling, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.OilPipeCut, pg.OilPipeCut, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Degrease, pg.Degrease, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.EmulsionWash, pg.EmulsionWash, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.UltrasonicWash, pg.UltrasonicWash, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.ClothPolish, pg.ClothPolish, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.BrightAnnealing, pg.BrightAnnealing, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Solution, pg.Solution, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Straighten, pg.Straighten, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.CutToLength, pg.CutToLength, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.ThicknessMeasure, pg.ThicknessMeasure, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Pickle, pg.Pickle, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.OuterPolish, pg.OuterPolish, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.InnerPolish, pg.InnerPolish, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.InnerGrinding, pg.InnerGrinding, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.OuterSpotGrinding, pg.OuterSpotGrinding, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.SandBlasting, pg.SandBlasting, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.ShotBlasting, pg.ShotBlasting, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Inspection, pg.Inspection, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.WeldingHead, pg.WeldingHead, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Welding, pg.Welding, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Lubrication, pg.Lubrication, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Packing, pg.Packing, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Warehouse, pg.Warehouse, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Extra1, pg.Extra1, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Extra2, pg.Extra2, pg.Id);
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.ColdDraw, pg.ColdDraw, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.EndCutting, pg.EndCutting, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.InspectionSpare1, pg.InspectionSpare1, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.InspectionSpare2, pg.InspectionSpare2, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Chamfering, pg.Chamfering, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.OtherDeformation, pg.OtherDeformation, pg.Id);
                // 检验项（7 项；第 8 项「表检」= Inspection，见上）
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.PMIInspection, pg.PMIInspection, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Endoscopy, pg.Endoscopy, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.HydrostaticPressure, pg.HydrostaticPressure, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.UnderwaterPneumatic, pg.UnderwaterPneumatic, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.EddyCurrent, pg.EddyCurrent, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.Ultrasonic, pg.Ultrasonic, pg.Id);
                AddSectionLk(pgIdBySectionLk, pgSeqBySectionLk, bn, pn, ms, SectionDefs.PortColoring, pg.PortColoring, pg.Id);
            }
            cache["ProcessGroupIdBySection"] = pgIdBySectionLk;
            cache["ProcessGroupSeqBySection"] = pgSeqBySectionLk;
        }

        // 特殊处理：SectionOutsource FK 解析
        // 2027-01-01 复合键消歧：生产批号|起始组内序号|起始工段|截止组内序号|截止工段|委外单位
        // （与 DB 唯一索引 UK_SectionOutsource_Range_Vendor 同口径；同批次可有多条同工段区间/同委外单位、
        //  但生产模式（组内序号）不同的委外记录）
        if (def.Columns.Any(c => c.FkEntityKey == "SectionOutsource"))
        {
            var sectionOutsources = await _context.Set<SectionOutsource>()
                .Include(so => so.ProductionBatch)
                .ToListAsync();
            var pgSeqById = (await _context.Set<ProcessGroup>()
                    .AsNoTracking()
                    .Select(pg => new { pg.Id, pg.SequenceNumber })
                    .ToListAsync())
                .ToDictionary(x => x.Id, x => x.SequenceNumber);

            var soLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // 旧模板（无「组内序号」列）回退用 4 段键：仅唯一命中可用，多命中视为歧义（不落缓存 → 行错误）
            var soLegacyLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var legacyAmbiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var so in sectionOutsources)
            {
                var startSeq = pgSeqById.TryGetValue(so.ProcessGroupId, out var ss) ? ss.ToString() : "";
                var endSeq = pgSeqById.TryGetValue(so.EndProcessGroupId, out var es) ? es.ToString() : startSeq;
                var key = $"{so.ProductionBatch.ProductionBatchNo}|{startSeq}|{so.SectionName}|{endSeq}|{so.EndSectionName}|{so.OutsourceVendor}";
                if (!soLookup.ContainsKey(key))
                    soLookup[key] = so.Id;
                else
                    soLookup.Remove(key); // 同键多行视为歧义，不静默取一条

                var legacyKey = $"{so.ProductionBatch.ProductionBatchNo}|{so.SectionName}|{so.EndSectionName}|{so.OutsourceVendor}";
                if (legacyAmbiguous.Contains(legacyKey)) continue;
                if (!soLegacyLookup.TryAdd(legacyKey, so.Id))
                {
                    soLegacyLookup.Remove(legacyKey);
                    legacyAmbiguous.Add(legacyKey);
                }
            }

            cache["SectionOutsource"] = soLookup;
            cache["SectionOutsourceLegacy"] = soLegacyLookup;
        }

        return cache;
    }

    /// <summary>
    /// 构建出库记录候选缓存（仅 <c>ProductionBatchInventory</c> 使用）。
    /// 键 = <c>入库号|出库日期(yyyy-MM-dd)|支数|重量(G29)</c>，值 = 候选 OutboundRecord.Id 列表
    /// （列表长度 &gt; 1 表示四元组重复 → 视为歧义，不解析）。
    /// ⚠️ 同一入库号可「分批多次出库」，故单靠入库号无法定位；且一条出库记录只能归属一张生产批次，
    /// 已归属于「本次导入文件中未出现」的其它生产批次的出库记录会被排除。
    /// 文件中出现的批次其旧投料明细会先删后插，故这些批次原占用的出库记录会重新可用（保证重复上传幂等）。
    /// </summary>
    private async Task<Dictionary<string, List<long>>> BuildOutboundRecordCandidatesAsync(
        EntityDef def, List<ImportRowData> rows)
    {
        var result = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);

        if (!def.Columns.Any(c => c.FkRequiresJoin && c.FkEntityKey == "OutboundRecord"))
            return result;

        // 本次文件中出现的生产批号（用于放开这些批次自己占用的出库记录）
        var batchNoCol = def.Columns.FirstOrDefault(c =>
            c.IsFkColumn && c.FkEntityKey == "ProductionBatch" && c.FkTargetProperty == "ProductionBatchId");
        var fileBatchNos = rows
            .Select(r => batchNoCol != null ? r.Values.GetValueOrDefault(batchNoCol.Header, "") : "")
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 已被「文件外批次」占用的出库记录 → 不得再被领用
        var blockedOutboundIds = (await _context.ProductionBatchInventories
                .Where(p => p.OutboundRecordId != null)
                .Select(p => new { p.OutboundRecordId, p.ProductionBatch.ProductionBatchNo })
                .ToListAsync())
            .Where(p => !fileBatchNos.Contains(p.ProductionBatchNo))
            .Select(p => p.OutboundRecordId!.Value)
            .ToHashSet();

        var outbounds = await _context.Set<MES.Data.Entities.Warehouse.OutboundRecord>()
            .Select(o => new { o.Id, o.InventoryBatchNo, o.OutboundDate, o.OutboundQuantity, o.OutboundWeight })
            .ToListAsync();

        foreach (var o in outbounds)
        {
            if (blockedOutboundIds.Contains(o.Id)) continue;

            var key = BuildOutboundCandidateKey(o.InventoryBatchNo, o.OutboundDate, o.OutboundQuantity, o.OutboundWeight);
            if (!result.TryGetValue(key, out var ids))
                result[key] = ids = new List<long>();
            ids.Add(o.Id);
        }

        return result;
    }

    private static string BuildOutboundCandidateKey(string? inventoryBatchNo, DateTime outboundDate,
        int quantity, decimal weight)
        => $"{(inventoryBatchNo ?? "").Trim()}|{outboundDate:yyyy-MM-dd}|{quantity}|{weight.ToString("G29")}";

    /// <summary>
    /// 投料来源明细导入后回填来源快照（7 个 Snapshot* 字段）+ 生产批次主表「投料信息」区。
    /// 仓库投料行快照取自库存批次（含仓库名）；原批次拆分行取自源批次的「投料信息」区字段、批号取源生产批号。
    /// 快照字段一律直接覆写（派生列，Excel 不带）；生产批次主表 6 个来源字段仅「为空才回填」，不覆盖用户已有数据。
    /// </summary>
    private async Task FillBatchInventorySnapshotsAsync(List<int> productionBatchIds)
    {
        var items = await _context.ProductionBatchInventories
            .Where(p => productionBatchIds.Contains(p.ProductionBatchId))
            .ToListAsync();

        // 仓库投料行：反查库存批次（含仓库名）
        var ibIds = items
            .Where(i => i.SourceType == MES.Core.Enums.BatchInputType.Warehouse && i.InventoryBatchId.HasValue)
            .Select(i => i.InventoryBatchId!.Value).Distinct().ToList();
        var ibs = await _context.InventoryBatches
            .Where(ib => ibIds.Contains(ib.Id))
            .Include(ib => ib.Warehouse)
            .ToDictionaryAsync(ib => ib.Id);

        // 原批次拆分行：反查源生产批次
        var srcBatchIds = items
            .Where(i => i.SourceType == MES.Core.Enums.BatchInputType.SplitFromNumber && i.SourceProductionBatchId.HasValue)
            .Select(i => i.SourceProductionBatchId!.Value).Distinct().ToList();
        var srcBatches = await _context.ProductionBatches
            .Where(b => srcBatchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id);

        foreach (var src in items)
        {
            if (src.SourceType == MES.Core.Enums.BatchInputType.SplitFromNumber)
            {
                srcBatches.TryGetValue(src.SourceProductionBatchId ?? 0, out var sb);
                src.SnapshotInventoryBatchNo = sb?.ProductionBatchNo;
                src.SnapshotHeatNo = sb?.SourceHeatNo;
                src.SnapshotPlantGrade = sb?.SourcePlantGrade;
                src.SnapshotSpecification = sb?.SourceSpecification;
                // 2026-11-16 阶段 6：快照改二维；拆分来源只有物料形态，质量等级不可判留空
                src.SnapshotMaterialForm = sb?.SourceMaterialType?.ToString();
                src.SnapshotQualityStatus = null;
                src.SnapshotSourceName = sb?.SourceName;
                src.SnapshotWarehouseName = null;
            }
            else
            {
                ibs.TryGetValue(src.InventoryBatchId ?? 0, out var ib);
                src.SnapshotInventoryBatchNo = ib?.InventoryBatchNo;
                src.SnapshotHeatNo = ib?.HeatNo;
                src.SnapshotPlantGrade = ib?.PlantGrade;
                src.SnapshotSpecification = ib?.Specification;
                // 2026-11-16 阶段 6：快照改二维（直接取库存批形态/质量等级）
                src.SnapshotMaterialForm = ib?.MaterialForm.ToString();
                src.SnapshotQualityStatus = ib?.QualityStatus?.ToString();
                src.SnapshotSourceName = ib?.SourceName;
                src.SnapshotWarehouseName = ib?.Warehouse?.Name;
            }
        }

        // 生产批次主表「投料信息」区：取明细首行非空快照，仅回填空值
        var batches = await _context.ProductionBatches
            .Where(b => productionBatchIds.Contains(b.Id))
            .ToListAsync();
        foreach (var batch in batches)
        {
            var first = items.FirstOrDefault(i => i.ProductionBatchId == batch.Id
                                                  && !string.IsNullOrWhiteSpace(i.SnapshotInventoryBatchNo));
            if (first == null) continue;

            if (string.IsNullOrWhiteSpace(batch.SourceInventoryBatchNo))
                batch.SourceInventoryBatchNo = first.SnapshotInventoryBatchNo;
            if (string.IsNullOrWhiteSpace(batch.SourceHeatNo))
                batch.SourceHeatNo = first.SnapshotHeatNo;
            if (string.IsNullOrWhiteSpace(batch.SourcePlantGrade))
                batch.SourcePlantGrade = first.SnapshotPlantGrade;
            if (string.IsNullOrWhiteSpace(batch.SourceSpecification))
                batch.SourceSpecification = first.SnapshotSpecification;
            if (!batch.SourceMaterialType.HasValue)
                batch.SourceMaterialType = EnumHelper.TryParse<MaterialForm>(first.SnapshotMaterialForm);
            if (string.IsNullOrWhiteSpace(batch.SourceName))
                batch.SourceName = first.SnapshotSourceName;
        }
    }

    /// <summary>该行是否为「仓库投料」行（无「投料类型」列或值为空时按实体默认值 Warehouse 处理）</summary>
    private static bool IsWarehouseInputRow(ImportRowData row)
    {
        var raw = row.Values.GetValueOrDefault("投料类型", "");
        if (string.IsNullOrWhiteSpace(raw)) return true;

        try
        {
            return EnumHelper.Parse(raw, typeof(MES.Core.Enums.BatchInputType))
                   is MES.Core.Enums.BatchInputType.Warehouse;
        }
        catch
        {
            return false;
        }
    }

    private async Task<HashSet<string>> LoadExistingKeysAsync(EntityDef def)
    {
        var keyProps = GetKeyProperties(def);
        var idProp = def.Type.GetProperty("Id");
        if (keyProps.Count == 0 && idProp == null) return new HashSet<string>();

        var data = await QueryAllAsync(def.Type);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in data)
        {
            // 优先按主键 ID 缓存，实现精确覆盖
            if (idProp != null)
            {
                var idVal = idProp.GetValue(item)?.ToString();
                if (idVal != null)
                    keys.Add("__ID__:" + idVal);
            }
            if (keyProps.Count == 1)
            {
                var val = keyProps[0].GetValue(item)?.ToString();
                if (val != null)
                    keys.Add(val);
            }
            else if (keyProps.Count > 1)
            {
                var key = BuildEntityKey(item, keyProps);
                if (key != null)
                    keys.Add(key);
            }
        }
        return keys;
    }

    private async Task<Dictionary<string, object>> LoadExistingEntitiesAsync(EntityDef def)
    {
        var cache = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var keyProps = GetKeyProperties(def);
        var idProp = def.Type.GetProperty("Id");
        if (keyProps.Count == 0 && idProp == null) return cache;

        var data = await QueryAllAsync(def.Type);
        foreach (var item in data)
        {
            // 优先按主键 ID 缓存，实现精确覆盖
            if (idProp != null)
            {
                var idVal = idProp.GetValue(item)?.ToString();
                if (!string.IsNullOrWhiteSpace(idVal))
                    cache["__ID__:" + idVal] = item;
            }
            var key = keyProps.Count > 0 ? BuildEntityKey(item, keyProps) : null;
            if (key != null && !cache.ContainsKey(key))
                cache[key] = item;
        }
        return cache;
    }

    /// <summary>
    /// 从已存在记录缓存中精确移除被删除的记录（主键 ID 键 + 业务键），
    /// 保留缓存中其它记录的条目。用于"先删后插"类型的实体清理。
    /// </summary>
    private static HashSet<int> RemoveFromExistingCache(Dictionary<string, object> cache, EntityDef def, IEnumerable<object> removed)
    {
        var idProp = def.Type.GetProperty("Id");
        var keyProps = GetKeyProperties(def);
        var removedIds = new HashSet<int>();

        foreach (var item in removed)
        {
            if (idProp != null)
            {
                var idVal = idProp.GetValue(item);
                if (idVal is int id)
                {
                    removedIds.Add(id);
                    cache.Remove("__ID__:" + id);
                }
            }
            if (keyProps.Count > 0)
            {
                var key = BuildEntityKey(item, keyProps);
                if (key != null)
                    cache.Remove(key);
            }
        }
        return removedIds;
    }

    private static List<PropertyInfo> GetKeyProperties(EntityDef def)
    {
        var props = new List<PropertyInfo>();
        if (def.KeyColumn != null)
        {
            var prop = def.Type.GetProperty(def.KeyColumn);
            if (prop != null) props.Add(prop);
        }
        else if (def.CompositeKeyColumns != null)
        {
            foreach (var col in def.CompositeKeyColumns)
            {
                var prop = def.Type.GetProperty(col);
                if (prop != null) props.Add(prop);
            }
        }
        return props;
    }

    /// <summary>
    /// 从Excel行数据中提取业务键值（将属性名映射到Excel表头名）
    /// </summary>
    private string? GetRowKey(EntityDef def, ImportRowData row)
    {
        // 优先按主键 ID 匹配（导出时携带的系统列），精确覆盖单行
        var idCol = def.Columns.FirstOrDefault(c => c.Property == "Id");
        if (idCol != null && row.Values.TryGetValue(idCol.Header, out var idVal) && !string.IsNullOrWhiteSpace(idVal))
            return "__ID__:" + idVal;

        if (def.KeyColumn != null)
        {
            var header = def.Columns.FirstOrDefault(c => c.Property == def.KeyColumn)?.Header;
            if (header != null && row.Values.TryGetValue(header, out var val) && !string.IsNullOrWhiteSpace(val))
                return val;
            return null;
        }
        if (def.CompositeKeyColumns != null)
        {
            var parts = def.CompositeKeyColumns
                .Select(propName =>
                {
                    var header = def.Columns.FirstOrDefault(c => c.Property == propName)?.Header;
                    var val = header != null ? row.Values.GetValueOrDefault(header, "")?.Trim() ?? "" : "";
                    // 复合键中 ProcessName 已归一为配置表显示名（检验记录），Excel 中文/Key 输入需同口径归一后再拼键
                    if (propName == "ProcessName") val = ResolveProcessDisplayName(val);
                    else if (propName == "SectionName") val = SectionKeys.ToKey(val);
                    else
                    {
                        // 复合键中枚举列（如 BusinessType）：Excel 为中文显示名、实体 ToString 为英文名，需归一后再拼键
                        var propType = def.Type.GetProperty(propName)?.PropertyType;
                        var enumType = propType == null ? null : (Nullable.GetUnderlyingType(propType) ?? propType);
                        if (enumType != null && enumType.IsEnum)
                        {
                            if (val.Length == 0)
                            {
                                // 缺失该列（如旧模板无「业务类型」）时取枚举默认值，与库默认值一致（BusinessType 默认 Sales），
                                // 避免旧模板重导时拼键失败被当成新增导致重复建档
                                val = Activator.CreateInstance(enumType)?.ToString() ?? "";
                            }
                            else
                            {
                                try { val = EnumHelper.Parse(val, enumType).ToString() ?? ""; }
                                catch { /* 无法识别时保留原值，后续按新增处理 */ }
                            }
                        }
                    }
                    return val;
                })
                .ToArray();
            return parts.All(p => p is { Length: > 0 }) ? string.Join("|", parts) : null;
        }
        return null;
    }

    private static string? BuildEntityKey(object entity, List<PropertyInfo> keyProps)
    {
        if (keyProps.Count == 1)
            return keyProps[0].GetValue(entity)?.ToString();
        var parts = keyProps.Select(p => p.GetValue(entity)?.ToString() ?? "");
        return string.Join("|", parts);
    }

    /// <summary>
    /// 导入时解析 OrderItemIds 单元格 → 内部存储值（项次号逗号串，如 "1,2,5"）。
    /// <para>支持两种格式（2026-10-15 起导出改为纯项次号，旧格式继续兼容）：</para>
    /// <list type="bullet">
    /// <item>纯项次号：<c>1,2,5</c>（分隔符容错 , ; 、 ，）—— 订单域取本行的「订单号」列；</item>
    /// <item>旧复合键：<c>订单号|项次号;订单号|项次号</c> —— 订单域取单元格自带的订单号。</item>
    /// </list>
    /// <para>⚠️ 单元格自带的订单号不必与本行「订单号」一致，旧格式按单元格为准（向后兼容）。</para>
    /// <para>⚠️ 任何解析不出来的项次一律写入行级警告（不阻断导入），不再像旧实现那样静默丢弃。</para>
    /// </summary>
    private async Task<string> ResolveOrderItemIdsForImportAsync(
        string cellValue, string? salesOrderNo, List<ImportRowError>? warnings, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(cellValue))
            return "";

        var raw = cellValue.Trim();

        // 【旧格式】订单号|项次号;订单号|项次号
        if (raw.Contains('|'))
        {
            var sequences = new List<int>();
            foreach (var pair in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = pair.Split('|', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !int.TryParse(parts[1].Trim(), out var sequence))
                {
                    warnings?.Add(new ImportRowError
                    {
                        RowNumber = rowNumber,
                        Message = $"关联项次「{pair.Trim()}」格式无法识别，已忽略"
                                  + "（应为「订单号|项次号」或纯项次号，如 1,2,5）",
                    });
                    continue;
                }

                await AppendOrderItemSequenceAsync(parts[0].Trim(), sequence, sequences, warnings, rowNumber);
            }

            return string.Join(",", sequences);
        }

        // 【新格式】纯项次号，订单域取本行订单号
        if (string.IsNullOrWhiteSpace(salesOrderNo))
        {
            warnings?.Add(new ImportRowError
            {
                RowNumber = rowNumber,
                Message = "关联项次只填了项次号，但本行「订单号」为空，无法定位项次；"
                          + "本行关联项次按空处理（可改填「订单号|项次号」格式）",
            });
            return "";
        }

        var result = new List<int>();
        foreach (var token in raw.Split(new[] { ',', ';', '、', '，' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(token.Trim(), out var sequence))
            {
                warnings?.Add(new ImportRowError
                {
                    RowNumber = rowNumber,
                    Message = $"关联项次「{token.Trim()}」不是合法的项次号，已忽略",
                });
                continue;
            }

            await AppendOrderItemSequenceAsync(salesOrderNo.Trim(), sequence, result, warnings, rowNumber);
        }

        return string.Join(",", result);
    }

    /// <summary>
    /// 校验「订单号 + 项次号」在库中存在后追加到结果集（去重）；不存在则记行级警告。
    /// </summary>
    private async Task AppendOrderItemSequenceAsync(
        string orderNo, int sequence, List<int> target,
        List<ImportRowError>? warnings, int rowNumber)
    {
        var exists = await _context.Set<OrderItem>()
            .AnyAsync(o => o.SalesOrder.OrderNumber == orderNo && o.Sequence == sequence);

        if (!exists)
        {
            warnings?.Add(new ImportRowError
            {
                RowNumber = rowNumber,
                Message = $"订单「{orderNo}」下不存在项次号 {sequence}，该关联项次已忽略",
            });
            return;
        }

        if (!target.Contains(sequence))
            target.Add(sequence);
    }

    /// <summary>
    /// 取本行「订单号」单元格原值，供纯项次号格式的 OrderItemIds 定位订单域。
    /// </summary>
    private static string? GetRowSalesOrderNo(EntityDef def, ImportRowData row)
    {
        var colDef = def.Columns.FirstOrDefault(c => c.Property == "SalesOrderNo");
        if (colDef == null)
            return null;

        return row.Values.TryGetValue(colDef.Header, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
    }

    /// <summary>
    /// 惰性加载牌号对照表（标准牌号 → 工厂牌号/密度）。
    /// 键忽略大小写：SQL Server 大小写不敏感，而 C# 内存字典默认 Ordinal 区分大小写。
    /// </summary>
    private async Task<Dictionary<string, StandardGradeMapping>> GetGradeMapAsync()
    {
        if (_gradeMap != null)
            return _gradeMap;

        var mappings = await _context.StandardGradeMappings.AsNoTracking().ToListAsync();
        var map = new Dictionary<string, StandardGradeMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.StandardGrade))
                continue;

            map.TryAdd(mapping.StandardGrade.Trim(), mapping);
        }

        _gradeMap = map;
        return map;
    }

    /// <summary>
    /// 订单项次「系统自动计算字段」回填：规格、工厂牌号、密度、理算重量、壁厚类型。
    /// <para>这 5 列在数据工具导出中位于列尾仅供人工核对，导入时一律按与页面保存同一口径重算覆盖。</para>
    /// <para>标准牌号未在牌号对照表中登记时**不阻断导入**：工厂牌号/密度/理算重量保持原值（新增行即空值/0），
    /// 并追加一条行级警告提示补登牌号对照表后重新导入。</para>
    /// </summary>
    private static void ApplyOrderItemDerivedFields(
        OrderItem orderItem,
        Dictionary<string, StandardGradeMapping> gradeMap,
        List<ImportRowError>? warnings,
        int rowNumber)
    {
        orderItem.WallThicknessType = WallThicknessTypeHelper.Compute(
            orderItem.WallThicknessNegative, orderItem.WallThicknessPositive);

        orderItem.Specification = OrderItemDerivationHelper.ComputeSpecification(
            orderItem.PipeManufacturingType, orderItem.OuterDiameter, orderItem.WallThickness);

        // 工厂牌号在实体上为必填：未登记牌号对照表时以标准牌号兜底，避免整行因缺必填值被 EF 拒绝
        // （「工厂牌号」已列为系统自动计算列，导入时不再接收 Excel 值，故必须在此保证非空）
        if (string.IsNullOrWhiteSpace(orderItem.PlantGrade))
            orderItem.PlantGrade = orderItem.StandardGrade ?? "";

        if (!gradeMap.TryGetValue(orderItem.StandardGrade ?? "", out var gradeMapping))
        {
            warnings?.Add(new ImportRowError
            {
                RowNumber = rowNumber,
                Message = $"标准牌号「{orderItem.StandardGrade}」未在牌号对照表中登记，"
                          + "工厂牌号/密度/理算重量未能自动推算（保持原值），请补登牌号对照表后重新导入该行",
            });
            return;
        }

        var meters = OrderItemDerivationHelper.ComputeMeters(
            orderItem.LengthStatus, orderItem.MaxLength, orderItem.Quantity, orderItem.Meters) ?? 0m;

        orderItem.PlantGrade = gradeMapping.PlantGrade;
        orderItem.Density = gradeMapping.Density;
        // 「圆棒」为实心料，不适用管材理算公式 → 理算重量恒 0
        orderItem.TheoreticalWeight = orderItem.PipeManufacturingType == PipeManufacturingType.RoundBar
            ? 0m
            : OrderItemDerivationHelper.ComputeTheoreticalWeight(
                gradeMapping.Density,
                orderItem.OuterDiameter,
                orderItem.WallThickness,
                orderItem.OuterDiameterNegative,
                orderItem.OuterDiameterPositive,
                orderItem.WallThicknessNegative,
                orderItem.WallThicknessPositive,
                meters);
    }

    /// <summary>判断导入行某属性值是否命中给定的英文 Key 或中文显示名（用于拒绝系统生成类型）。</summary>
    private static bool IsImportValue(EntityDef def, ImportRowData row, string property, params string[] matches)
    {
        var col = def.Columns.FirstOrDefault(c => c.Property == property);
        if (col == null || !row.Values.TryGetValue(col.Header, out var raw) || string.IsNullOrWhiteSpace(raw))
            return false;
        var val = raw.Trim();
        return matches.Any(m => string.Equals(m, val, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 整组替换类实体：导入清理块按业务范围整组清理重建（行 ID 会变更），
    /// 文件里带「库中已不存在的旧 ID」属于正常替换语义，按新增写入而非报「ID 不存在」。
    /// </summary>
    private static bool IsGroupReplacedEntity(Type entityType) =>
        entityType == typeof(ProcessGroup)
        || entityType == typeof(OrderItem)
        || entityType == typeof(ProductRequirement)
        || entityType == typeof(SubcontractReturnItem)
        || entityType == typeof(ProductionBatchInventory);

    private async Task<bool> ImportRowAsync(string entityKey, EntityDef def, ImportRowData row,
        Dictionary<string, Dictionary<string, int>> fkCache,
        Dictionary<string, List<long>> outboundCandidates, string? userName,
        Dictionary<string, object> existingCache,
        Dictionary<string, HashSet<string>> pendingCodes,
        HashSet<int> replacedIds,
        List<ImportRowError>? warnings = null,
        HashSet<string>? affectedProductionBatchNos = null,
        List<SourceWorkOrderChange>? sourceWorkOrderChanges = null,
        List<(int SubOrderId, int Sequence, string? SourceWorkOrderNo)>? newReturnItems = null,
        Dictionary<int, long>? priorPbiOutboundIds = null)
    {
        var entityType = def.Type;
        var dbSet = _context.GetType().GetMethod("Set", Type.EmptyTypes)!
            .MakeGenericMethod(entityType)
            .Invoke(_context, null)!;
        var propertyCache = BuildPropertyCache(def);

        // 查找已存在的记录（从预加载缓存中查找，支持单键和复合键）
        object? existingEntity = null;
        var rowKey = GetRowKey(def, row);
        if (rowKey != null)
        {
            existingCache.TryGetValue(rowKey, out existingEntity);
        }

        // 投料来源明细：出库记录四元组在库内可能重复 → 带 ID 覆盖/回导行优先沿用库内原 OutboundRecordId
        long? preferredOutboundId = existingEntity is ProductionBatchInventory existingPbi
            ? existingPbi.OutboundRecordId
            : null;

        // 带 ID 但库中不存在该记录 → 报错（防止静默变新增导致重复）
        // 例外：该 ID 属于本次"先删后插"清理块删除的旧记录 → 整组替换语义，按新增写入；
        //       整组替换实体的清理块每次导入都会重建行（ID 变更），再次上传旧导出文件时旧 ID 同样按新增写入
        if (existingEntity == null && rowKey != null && rowKey.StartsWith("__ID__:"))
        {
            if (!int.TryParse(rowKey[7..], out var existedId)
                || (!replacedIds.Contains(existedId) && !IsGroupReplacedEntity(entityType)))
                throw new BusinessException($"ID 为 {rowKey[7..]} 的记录在数据库中不存在，无法覆盖");
            if (priorPbiOutboundIds != null && priorPbiOutboundIds.TryGetValue(existedId, out var priorOutboundId))
                preferredOutboundId = priorOutboundId;
            rowKey = null;
        }

        var isOverwrite = existingEntity != null;

        // 系统生成类型禁止 Excel 手工导入（2026-12-05）：免检转出由仓库转出操作产生，
        // 免检转入由待确认转出门户确认产生；二者均需与配对记录联动，导入无法保证链接完整性。
        if (entityType == typeof(MES.Data.Entities.Warehouse.OutboundRecord)
            && IsImportValue(def, row, "OutboundType", nameof(MES.Core.Enums.OutboundType.ExemptTransferOut), "免检转出"))
            throw new BusinessException("免检转出由仓库转出操作产生，不支持数据导入");
        if (entityType == typeof(MES.Data.Entities.Warehouse.InventoryBatch)
            && IsImportValue(def, row, "InboundSource", InboundSourceKeys.ExemptTransferIn, "免检转入"))
            throw new BusinessException("免检转入由待确认转出门户确认产生，不支持数据导入");

        // 采购单：记下覆盖前的来源工单号（写入后比对，变更即登记供提交前级联库存批次）
        string? oldPurchaseSourceWorkOrderNo = null;
        if (existingEntity is PurchaseOrder existingPurchaseOrder)
            oldPurchaseSourceWorkOrderNo = existingPurchaseOrder.SourceWorkOrderNo;

        // 库存记录：记下覆盖前的生产批号（主批号 + 附加批号），供导入提交后重判批次完成状态
        if (affectedProductionBatchNos != null && existingEntity is MES.Data.Entities.Warehouse.InventoryBatch oldInventoryBatch)
        {
            foreach (var no in CollectInventoryBatchProductionBatchNos(
                         oldInventoryBatch.ProductionBatchNo, oldInventoryBatch.AdditionalBatchEntries))
                affectedProductionBatchNos.Add(no);
        }

        // 库存类实体覆盖前快照（系统列「当前剩余」重算基准：剩余 = 新入库量 − 已出库差额；须在列写入前捕获）
        int oldInvInitialQty = 0, oldInvRemainingQty = 0;
        decimal oldInvInitialWeight = 0m, oldInvRemainingWeight = 0m;
        decimal? oldInvMeters = null, oldInvRemainingMeters = null;
        if (existingEntity is MES.Data.Entities.Warehouse.InventoryBatch oldInvBatch)
        {
            oldInvInitialQty = oldInvBatch.InitialQuantity;
            oldInvRemainingQty = oldInvBatch.RemainingQuantity;
            oldInvInitialWeight = oldInvBatch.InitialWeight;
            oldInvRemainingWeight = oldInvBatch.RemainingWeight;
            oldInvMeters = oldInvBatch.Meters;
            oldInvRemainingMeters = oldInvBatch.RemainingMeters;
        }
        int oldEntrustedInitialQty = 0, oldEntrustedRemainingQty = 0;
        decimal oldEntrustedInitialWeight = 0m, oldEntrustedRemainingWeight = 0m;
        if (existingEntity is EntrustedInventoryBatch oldEntrustedBatch)
        {
            oldEntrustedInitialQty = oldEntrustedBatch.InitialQuantity;
            oldEntrustedRemainingQty = oldEntrustedBatch.RemainingQuantity;
            oldEntrustedInitialWeight = oldEntrustedBatch.InitialWeight;
            oldEntrustedRemainingWeight = oldEntrustedBatch.RemainingWeight;
        }

        try
        {
            object entity;
            if (existingEntity != null)
            {
                entity = existingEntity;
            }
            else
            {
                entity = Activator.CreateInstance(entityType)!;

                // 自动生成系统编码（实体作用域规则优先：PurchaseOrder.OrderNo → CGyyMMdd-001 等；
                // 属性名规则兜底：SupplierCode → SU0001 / CustomerCode → KH0001）
                foreach (var sysCol in def.Columns.Where(c => c.IsSystem && c.Property != null))
                {
                    var codeRuleKey = ResolveCodeRuleKey(entityKey, sysCol.Property!);
                    if (codeRuleKey == null) continue;
                    if (propertyCache.TryGetValue(sysCol.Property!, out var codeProp) && codeProp.CanWrite)
                    {
                        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, codeRuleKey);
                        var prefix = rule.BuildPrefix(DateTime.Now);
                        var seqDigits = rule.SeqDigits;

                        // 查询数据库中所有已有编码
                        var dbCodes = await ((IQueryable)dbSet).Cast<BaseEntity>()
                            .Select(e => EF.Property<string>(e, sysCol.Property!))
                            .ToListAsync();

                        // 合并批次内已分配的编码
                        var allCodes = dbCodes.Concat(pendingCodes[sysCol.Property!]).ToList();

                        // 计算下一个可用编码（仅匹配「前缀 + digits 位纯数字」，非数字/异位编码安全跳过）
                        var max = DocumentNumberHelper.ComputeMaxSequence(allCodes, prefix, seqDigits);
                        var newCode = DocumentNumberHelper.FormatSequence(prefix, max + 1, seqDigits);

                        pendingCodes[sysCol.Property!].Add(newCode);
                        codeProp.SetValue(entity, newCode);
                    }
                }
                // 更新缓存，避免同批次内重复行再次创建新实体
                if (rowKey != null)
                {
                    existingCache[rowKey] = entity;
                }
            }

            // 设置审计字段
            var now = DateTimeOffset.Now;
            if (entity is BaseEntity be)
            {
                if (existingEntity == null)
                {
                    be.CreatedTime = now;
                    be.CreatedBy = userName ?? "system";
                }
                be.UpdatedTime = now;
                be.UpdatedBy = userName ?? "system";
            }

            // 【先校验再应用】解析FK列（纯计算不写实体）：返回待写入属性值 + 未解析列；未解析立即报错，避免覆盖行污染已跟踪实体
            var fkWrites = ResolveForeignKeys(def, row, fkCache, outboundCandidates, propertyCache, out var unresolvedFk, preferredOutboundId);
            if (unresolvedFk.Count > 0)
            {
                var fkNames = string.Join("、", unresolvedFk);
                throw new BusinessException($"外键解析失败，在数据库中找不到对应的引用记录: {fkNames}");
            }

            // 【收集-再应用】非FK列：先全部转换，任何失败都不触碰实体（覆盖行避免污染已跟踪实体）
            var pendingSets = new List<(PropertyInfo Prop, object? Value)>();
            foreach (var colDef in def.Columns)
            {
                if (colDef.IsSystem || colDef.IsFkColumn) continue;

                if (!row.Values.TryGetValue(colDef.Header, out var cellValue))
                    continue;

                if (colDef.Property == null || !propertyCache.TryGetValue(colDef.Property, out var prop))
                    continue;

                object? value;
                if (string.IsNullOrWhiteSpace(cellValue))
                {
                    if (prop.PropertyType.IsGenericType &&
                        prop.PropertyType.GetGenericTypeDefinition() == typeof(Nullable<>))
                    {
                        value = null;
                    }
                    else if (prop.PropertyType == typeof(string))
                    {
                        // 非可空 string 字段空值时设为空字符串
                        value = "";
                    }
                    else
                    {
                        // 非可空非字符串字段空值不处理
                        continue;
                    }
                }
                else
                {
                    value = ConvertValue(cellValue, prop.PropertyType, colDef);

                    // 特殊处理：InventoryBatch 附加生产批号（宽松录入文本）
                    // → 严格格式校验 + 归一为持久化串 ,批号:支数,（录入写法可宽松，落库形态固定）
                    if (def.Type == typeof(MES.Data.Entities.Warehouse.InventoryBatch)
                        && colDef.Property == "AdditionalBatchEntries"
                        && value is string additionalRaw
                        && !string.IsNullOrWhiteSpace(additionalRaw))
                    {
                        var formatErrors = BatchEntryHelper.ValidateFormat(additionalRaw);
                        if (formatErrors.Count > 0)
                            throw new BusinessException(
                                $"第 {row.RowNumber} 行：「附加生产批号」{string.Join("；", formatErrors)}");

                        value = BatchEntryHelper.Format(BatchEntryHelper.Parse(additionalRaw));
                    }

                    // 特殊处理：OrderItemIds（工单/库存批次）→ 解析为内部「项次号逗号串」
                    // 兼容「1,2,5」纯项次号（订单域取本行订单号）与旧「订单号|项次号;…」两种格式
                    if (colDef.Property == "OrderItemIds")
                    {
                        value = await ResolveOrderItemIdsForImportAsync(
                            cellValue, GetRowSalesOrderNo(def, row), warnings, row.RowNumber);
                    }

                    // 特殊处理：工段类 Key 列表 → 英文 Key 串（员工 SectionName 为逗号分隔多选，其余单值；
                    // Excel 可能是中文/顿号连接，逐项回 Key 后再以英文逗号拼接，防置 NULL）
                    // ⚠️ 例外：StandardWorkDay（配置-工段定义）的 SectionName 存的是「中文显示名」而不是稳定 Key
                    // （英文 Key 在 SectionKey 列），若一并归一，上传会把用户维护的中文工段名改写成英文 Key
                    // （2026-09-26 事故：一次上传 28 行工段名变英文）→ 该实体跳过本转换
                    if (def.Type != typeof(MES.Data.Entities.Configuration.StandardWorkDay)
                        && (colDef.Property == "SectionName"
                        || colDef.Property == "EndSectionName"
                        || colDef.Property == "CurrentSectionName"
                        || colDef.Property == "NextSectionName") && value is string sectionNames)
                    {
                        value = NormalizeKeyList(sectionNames, ResolveSectionKey);
                    }

                    // 特殊处理：生产模式类 Key 列表 → 存储口径串（员工 GroupName 为逗号分隔多选，其余单值）
                    // ⚠️ 存储口径按实体区分（2026-12-28 事故：生产侧表混存英文 Key 与配置显示名，
                    // 导致批次列表「当前生产模式」筛选出现两个同名选项；迁移 20261228174625 / 20261229093000 已归一行数据）：
                    //   显示名口径（库内为配置表显示名，如 LG60/荒抛检）：ProcessGroup / ProductionRecord /
                    //     ProductionRecordCutLine / ProductionBatch / BatchWeighing / 计划侧生产模式组 / 质量类 /
                    //     SectionOutsource（ProcessName/EndProcessName）→
                    //     Excel 输入 Key 或中文均归一为配置显示名（无配置行回落 ProcessKeys 规范中文），防混存复发
                    //   Key 口径（设计上存英文 ProcessKey）：Employee（GroupName 多选）→ 仍归一为英文 Key
                    // ⚠️ 例外：ProcessDefinition.ProcessName 存的是「生产模式显示名」（Key 在 ProcessKey 列），
                    // 与 StandardWorkDay.SectionName 同类；若一并归一，上传会把生产模式定义里维护的显示名改写成别的值 → 该实体跳过本转换
                    if (def.Type != typeof(MES.Data.Entities.Configuration.ProcessDefinition)
                        && (colDef.Property == "ProcessName"
                        || colDef.Property == "EndProcessName"
                        || colDef.Property == "ProcessGroupName"
                        || colDef.Property == "CurrentGroupName"
                        || colDef.Property == "NextProcess"
                        || colDef.Property == "WeighProcessName"
                        || colDef.Property == "GroupName") && value is string processKeysList)
                    {
                        if (def.Type == typeof(MES.Data.Entities.Configuration.Employee))
                        {
                            value = NormalizeKeyList(processKeysList, ResolveProcessKey);
                        }
                        else
                        {
                            value = NormalizeKeyList(processKeysList, ResolveProcessDisplayName);
                        }
                    }

                    // 特殊处理：ProductStatus 存储改英文 Key（Excel 中文 → Key；配置表加值项优先，静态兜底）
                    if (colDef.Property == "ProductStatus" && value is string productStatus)
                    {
                        value = ResolveDictValueKey(DictValueDefaults.ProductStatus, productStatus)
                            ?? ProductStatuses.ToKey(productStatus) ?? productStatus;
                    }

                    // 特殊处理：NCR ResponsibilityCategory 存储改英文 Key（Excel 中文 → Key；配置表加值项优先，静态兜底）
                    if (colDef.Property == "ResponsibilityCategory" && value is string responsibilityCategory)
                    {
                        value = ResolveDictValueKey(DictValueDefaults.NcrResponsibilityKey, responsibilityCategory)
                            ?? NcrResponsibilityKeys.ToKey(responsibilityCategory) ?? responsibilityCategory;
                    }

                    // 特殊处理：NCR DisposalMethod 处置方式存储改英文 Key（Excel 中文 → Key；配置表加值项优先，静态兜底）
                    if (colDef.Property == "DisposalMethod" && value is string disposalMethod)
                    {
                        value = ResolveDictValueKey(DictValueDefaults.NcrDisposalKey, disposalMethod)
                            ?? NcrDisposalKeys.ToKey(disposalMethod) ?? disposalMethod;
                    }

                    // 特殊处理：员工报工职责 Key 列表 → 英文 Key 逗号串（Excel 中文/顿号连接 → Key；配置表优先，静态兜底）
                    if (colDef.Property == "ReportDuties" && value is string reportDuties)
                    {
                        value = NormalizeKeyList(reportDuties,
                            t => ResolveDictValueKey(DictValueDefaults.ReportDutyKey, t) ?? ReportDutyKeys.ToKey(t));
                    }

                    // 特殊处理：订单项次取量（米数/合同重量）入库前收敛 1 位小数
                    // （与 OrderService.SetOrderItemFields 写库口径一致，保证 单价×取量=总价 无精度差异）
                    if (def.Type == typeof(OrderItem)
                        && (colDef.Property == "Meters" || colDef.Property == "ContractWeight")
                        && value is decimal orderItemAmount)
                    {
                        value = Math.Round(orderItemAmount, 1, MidpointRounding.AwayFromZero);
                    }

                    // 特殊处理：字典/Key 字段（string 属性但存英文 Key/枚举名）Excel 中文 → 英文 Key；未识别的原样保留
                    if (value is string dictValue)
                    {
                        value = DataExchangeValueHelper.ToKey(colDef.Property, dictValue) ?? dictValue;
                    }
                }

                pendingSets.Add((prop, value));
            }

            // 全部转换通过后统一写入非FK列
            foreach (var (prop, value) in pendingSets)
                prop.SetValue(entity, value);

            // 应用FK列解析结果
            foreach (var (prop, value) in fkWrites)
                prop.SetValue(entity, value);

            // 采购单来源工单号变更登记（提交前级联非成品库库存批次）
            if (sourceWorkOrderChanges != null && entity is PurchaseOrder purchaseOrder && isOverwrite)
            {
                if (!string.Equals(oldPurchaseSourceWorkOrderNo ?? string.Empty,
                        purchaseOrder.SourceWorkOrderNo ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    sourceWorkOrderChanges.Add(new SourceWorkOrderChange(
                        purchaseOrder.OrderNo, null, oldPurchaseSourceWorkOrderNo, purchaseOrder.SourceWorkOrderNo));
                }
            }

            // 委外退货项：整组先删后插，登记新行的最终来源工单号（提交前比对旧值后级联）
            if (newReturnItems != null && entity is SubcontractReturnItem returnItem)
                newReturnItems.Add((returnItem.SubcontractOrderId, returnItem.Sequence, returnItem.SourceWorkOrderNo));

            // 库存记录附加生产批号语义校验（不得与主批号重复 / 已在 Excel 内重复 / 支数合计超本包总支数）：
            // 须在全部列写入后按最终值判定，并收集「新值」涉及的生产批号供提交后重判
            if (entity is MES.Data.Entities.Warehouse.InventoryBatch inventoryBatch)
            {
                // 仓库维度白名单：形态 / 质量等级 / 入库来源（2026-11-19，与入库页、写入服务同口径，防绕过 UI 直导）
                var importedWarehouseCode = await _context.Warehouses.AsNoTracking()
                    .Where(w => w.Id == inventoryBatch.WarehouseId)
                    .Select(w => w.Code)
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(importedWarehouseCode)
                    && !WarehouseMaterialDimensions.IsAllowedDimension(
                        importedWarehouseCode, inventoryBatch.MaterialForm, inventoryBatch.QualityStatus,
                        inventoryBatch.InboundSource))
                {
                    throw new BusinessException(
                        $"第 {row.RowNumber} 行：物料形态 / 质量等级 / 入库来源 不符合仓库（{importedWarehouseCode}）允许的维度");
                }

                var additionalEntries = BatchEntryHelper.Parse(inventoryBatch.AdditionalBatchEntries);
                if (additionalEntries.Count > 0)
                {
                    var entryErrors = BatchEntryHelper.Validate(
                        additionalEntries, inventoryBatch.ProductionBatchNo, inventoryBatch.InitialQuantity);
                    if (entryErrors.Count > 0)
                        throw new BusinessException(
                            $"第 {row.RowNumber} 行：「附加生产批号」{string.Join("；", entryErrors)}");
                }

                if (affectedProductionBatchNos != null)
                {
                    foreach (var no in CollectInventoryBatchProductionBatchNos(
                                 inventoryBatch.ProductionBatchNo, inventoryBatch.AdditionalBatchEntries))
                        affectedProductionBatchNos.Add(no);
                }
            }

            // 派生字段回填：订单项次「规格/工厂牌号/密度/理算重量/壁厚类型」五个系统自动计算字段，
            // 与 OrderService.SetOrderItemFields 共用同一份 helper，保证两条写入路径口径一致
            if (entity is OrderItem orderItem)
            {
                ApplyOrderItemDerivedFields(orderItem, await GetGradeMapAsync(), warnings, row.RowNumber);
            }

            // 派生字段回填：工单「壁厚类型」同为系统自动计算列（导入跳过），按与工单生成同一口径重算覆盖
            if (entity is MES.Data.Entities.WorkOrder.WorkOrder workOrder)
            {
                workOrder.WallThicknessType = WallThicknessTypeHelper.Compute(
                    workOrder.WallThicknessNegative, workOrder.WallThicknessPositive);
            }

            // 派生字段回填：来料炉号登记「关联工厂牌号 / PREN 腐蚀当量」为系统计算列（导出/模板已剔除），
            // 按与 FurnaceRegistrationService 同一口径重算覆盖
            if (entity is FurnaceRegistration furnaceRegistration)
            {
                var gradeKey = (furnaceRegistration.RegisteredGrade ?? string.Empty).Trim();
                var plantGradeMap = await GetGradeMapAsync();
                var plantGrade = plantGradeMap.TryGetValue(gradeKey, out var gradeMapping)
                    ? gradeMapping.PlantGrade
                    : null;
                furnaceRegistration.RelatedPlantGrade = string.IsNullOrWhiteSpace(plantGrade) ? null : plantGrade;
                furnaceRegistration.PREN = furnaceRegistration.Chromium.HasValue
                    ? furnaceRegistration.Chromium.Value
                      + 3.3m * (furnaceRegistration.Molybdenum ?? 0m)
                      + 16m * (furnaceRegistration.Nitrogen ?? 0m)
                    : null;
            }

            // 派生字段回填：检验记录「定尺 = 否」时定尺长度一律落空
            // （数据工具直写 DbContext，绕过了 QualityInspectionRecordService 写入侧的
            //  `FixedLength = IsFixedLength ? … : null` 归一，此处补齐同一口径；
            //   仅当导入文件含「定尺」列时才清空，避免旧模板缺该列时误清存量/新录入长度）
            if (entity is QualityInspectionRecord inspectionRecord
                && row.Values.ContainsKey(IsFixedLengthHeader)
                && !inspectionRecord.IsFixedLength)
            {
                inspectionRecord.FixedLength = null;
            }

            // 派生字段回填：工段委外「截止」区间字段（数据工具直写 DbContext，绕过
            // SectionOutsourceService 的区间解析，此处补齐同一口径）
            if (entity is SectionOutsource sectionOutsource)
            {
                await ApplySectionOutsourceRangeFieldsAsync(sectionOutsource, row.RowNumber);

                // 状态：新增按是否厂内派生（厂内=虚拟已完成 / 外协=待回收）；覆盖保留库内状态（系统流转不随导入改）
                if (!isOverwrite)
                    sectionOutsource.Status = sectionOutsource.IsInternal
                        ? MES.Core.Enums.SectionOutsourceStatus.Virtual
                        : MES.Core.Enums.SectionOutsourceStatus.PendingRecovery;

                // 总金额：厂内无价置空；外协「空则补」按单价 × 发出量计算（同 SectionOutsourceService）
                if (sectionOutsource.IsInternal)
                {
                    sectionOutsource.TotalAmount = null;
                }
                else
                {
                    sectionOutsource.TotalAmount ??= MaterialPricingDefaults.ComputeTotal(
                        sectionOutsource.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit,
                        sectionOutsource.UnitPrice, sectionOutsource.SendWeight,
                        sectionOutsource.SendQuantity, null);
                }
            }

            // 系统列回填（数据工具直写 DbContext，绕过各 Service 的派生/发号/默认值路径，此处补齐同一口径）
            if (entity is PurchaseOrder purchaseOrderForAmount)
            {
                // 总金额 = 单价 × 计价取量（PerKg→重量、PerPiece→支数、PerMeter→米数；无单价为 null）
                purchaseOrderForAmount.TotalAmount = MaterialPricingDefaults.ComputeTotal(
                    purchaseOrderForAmount.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit,
                    purchaseOrderForAmount.UnitPrice, purchaseOrderForAmount.Weight,
                    purchaseOrderForAmount.Quantity, null);
            }

            if (entity is SubcontractReturnItem returnItemForAmount)
            {
                returnItemForAmount.ProcessTotalAmount ??= MaterialPricingDefaults.ComputeTotal(
                    returnItemForAmount.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit,
                    returnItemForAmount.ProcessUnitPrice, returnItemForAmount.RequiredWeight,
                    returnItemForAmount.RequiredQuantity, null);
            }

            if (entity is ProductionRecord productionRecordForSource)
            {
                // 数据来源归一：空按手工登记、其余去空格转大写；完工来源空白且已完工（有完工日期）时兜底手工登记
                productionRecordForSource.DataSource = DataSourceKeys.Normalize(productionRecordForSource.DataSource);
                if (!string.IsNullOrWhiteSpace(productionRecordForSource.CompletedDataSource))
                    productionRecordForSource.CompletedDataSource = DataSourceKeys.Normalize(productionRecordForSource.CompletedDataSource);
                else if (productionRecordForSource.CompletedDate != null)
                    productionRecordForSource.CompletedDataSource = DataSourceKeys.Manual;
            }

            if (entity is Certificate certificateForProductName && string.IsNullOrWhiteSpace(certificateForProductName.ProductName))
            {
                certificateForProductName.ProductName = await ResolveCertificateProductNameAsync(certificateForProductName.ProductStandard);
            }

            if (entity is OutsourceVendorProfile vendorProfileForFullName && string.IsNullOrWhiteSpace(vendorProfileForFullName.VendorFullName))
            {
                vendorProfileForFullName.VendorFullName = BuildOutsourceVendorFullName(
                    vendorProfileForFullName.VendorName, vendorProfileForFullName.IsWorkshop);
            }

            if (entity is Ncr ncrForSnapshot
                && (string.IsNullOrWhiteSpace(ncrForSnapshot.WorkOrderNo)
                    || string.IsNullOrWhiteSpace(ncrForSnapshot.PlantGrade)
                    || string.IsNullOrWhiteSpace(ncrForSnapshot.Specification))
                && !string.IsNullOrWhiteSpace(ncrForSnapshot.ProductionBatchNo))
            {
                // 建单快照「空则补」：按生产批号取批次上的工单号/工厂牌号/规格
                var batchSnapshot = await _context.ProductionBatches.AsNoTracking()
                    .Where(b => b.ProductionBatchNo == ncrForSnapshot.ProductionBatchNo)
                    .Select(b => new { b.WorkOrderNo, b.PlantGrade, b.Specification })
                    .FirstOrDefaultAsync();
                if (batchSnapshot != null)
                {
                    if (string.IsNullOrWhiteSpace(ncrForSnapshot.WorkOrderNo))
                        ncrForSnapshot.WorkOrderNo = batchSnapshot.WorkOrderNo;
                    if (string.IsNullOrWhiteSpace(ncrForSnapshot.PlantGrade))
                        ncrForSnapshot.PlantGrade = batchSnapshot.PlantGrade;
                    if (string.IsNullOrWhiteSpace(ncrForSnapshot.Specification))
                        ncrForSnapshot.Specification = batchSnapshot.Specification;
                }
            }

            // 库存记录「当前剩余支数/重量/米数」：新增 = 入库量；覆盖 = 按旧「入库量 − 剩余量」的已出库差额重算
            // （同 InventoryBatchWriteService 更新口径，新入库量不足以覆盖已出库量时报错阻断）
            if (entity is MES.Data.Entities.Warehouse.InventoryBatch inventoryBatchForRemaining)
            {
                if (!isOverwrite)
                {
                    inventoryBatchForRemaining.RemainingQuantity = inventoryBatchForRemaining.InitialQuantity;
                    inventoryBatchForRemaining.RemainingWeight = inventoryBatchForRemaining.InitialWeight;
                    inventoryBatchForRemaining.RemainingMeters = inventoryBatchForRemaining.Meters;
                }
                else
                {
                    var outboundQty = oldInvInitialQty - oldInvRemainingQty;
                    var newRemainingQty = inventoryBatchForRemaining.InitialQuantity - outboundQty;
                    if (newRemainingQty < 0)
                        throw new BusinessException(
                            $"第 {row.RowNumber} 行：批次{inventoryBatchForRemaining.InventoryBatchNo}已出库{outboundQty}支，新入库量{inventoryBatchForRemaining.InitialQuantity}支不足覆盖（差额{Math.Abs(newRemainingQty)}支），请先更正出库后再更改入库");
                    inventoryBatchForRemaining.RemainingQuantity = newRemainingQty;

                    var outboundWeight = oldInvInitialWeight - oldInvRemainingWeight;
                    var newRemainingWeight = inventoryBatchForRemaining.InitialWeight - outboundWeight;
                    if (newRemainingWeight < 0)
                        throw new BusinessException(
                            $"第 {row.RowNumber} 行：批次{inventoryBatchForRemaining.InventoryBatchNo}已出库{outboundWeight:G29}kg，新入库量{inventoryBatchForRemaining.InitialWeight:G29}kg不足覆盖（差额{Math.Abs(newRemainingWeight):G29}kg），请先更正出库后再更改入库");
                    inventoryBatchForRemaining.RemainingWeight = newRemainingWeight;

                    if (inventoryBatchForRemaining.Meters.HasValue)
                    {
                        var outboundMeters = (oldInvMeters ?? 0m) - (oldInvRemainingMeters ?? 0m);
                        var newRemainingMeters = inventoryBatchForRemaining.Meters.Value - outboundMeters;
                        if (newRemainingMeters < 0)
                            throw new BusinessException(
                                $"第 {row.RowNumber} 行：批次{inventoryBatchForRemaining.InventoryBatchNo}已出库{outboundMeters:G29}m，新米数{inventoryBatchForRemaining.Meters.Value:G29}m不足覆盖（差额{Math.Abs(newRemainingMeters):G29}m），请先更正出库后再更改入库");
                        inventoryBatchForRemaining.RemainingMeters = newRemainingMeters;
                    }
                    else
                    {
                        inventoryBatchForRemaining.RemainingMeters = null;
                    }
                }
            }

            // 对外加工库台账「剩余支数/重量」：新增 = 入库量；覆盖 = 按旧「入库量 − 剩余量」的已领用/已出库差额重算
            // （同 EntrustedInventoryService 更新口径）
            if (entity is EntrustedInventoryBatch entrustedBatchForRemaining)
            {
                if (!isOverwrite)
                {
                    entrustedBatchForRemaining.RemainingQuantity = entrustedBatchForRemaining.InitialQuantity;
                    entrustedBatchForRemaining.RemainingWeight = entrustedBatchForRemaining.InitialWeight;
                }
                else
                {
                    var consumedQty = oldEntrustedInitialQty - oldEntrustedRemainingQty;
                    var consumedWeight = oldEntrustedInitialWeight - oldEntrustedRemainingWeight;
                    if (consumedQty < 0) consumedQty = 0;
                    if (consumedWeight < 0m) consumedWeight = 0m;
                    if (entrustedBatchForRemaining.InitialQuantity < consumedQty)
                        throw new BusinessException(
                            $"第 {row.RowNumber} 行：入库支数不能小于已出库支数（{consumedQty}）");
                    if (entrustedBatchForRemaining.InitialWeight < consumedWeight)
                        throw new BusinessException(
                            $"第 {row.RowNumber} 行：入库重量不能小于已出库重量（{consumedWeight:G29} kg）");
                    entrustedBatchForRemaining.RemainingQuantity = entrustedBatchForRemaining.InitialQuantity - consumedQty;
                    entrustedBatchForRemaining.RemainingWeight = entrustedBatchForRemaining.InitialWeight - consumedWeight;
                }
            }

            // 生产批次导入/覆盖：跟踪派生列（CurrentExecDate 等 9 列 + 状态）不参与导入，
            // 登记批号供提交后 BatchUpdateBatchTrackingAsync 统一重算
            if (entity is ProductionBatch productionBatchForTracking
                && affectedProductionBatchNos != null
                && !string.IsNullOrWhiteSpace(productionBatchForTracking.ProductionBatchNo))
            {
                affectedProductionBatchNos.Add(productionBatchForTracking.ProductionBatchNo);
            }

            // 添加新实体到DbContext
            if (existingEntity == null)
            {
                var addMethod = dbSet.GetType().GetMethod("Add");
                addMethod?.Invoke(dbSet, new[] { entity });
            }
            // 注意：不在此处SaveChanges，由ImportAsync批量保存
            return true;
        }
        catch
        {
            // 覆盖行失败：回滚该实体已跟踪的局部修改，避免被批量 SaveChanges 固化（导入事务整体回滚前先清理行级污染）
            if (isOverwrite && existingEntity != null)
            {
                try
                {
                    await _context.Entry(existingEntity).ReloadAsync();
                }
                catch
                {
                    // Reload 失败（如实体已被外部删除）时忽略，交由整体事务回滚兜底
                }
            }
            throw;
        }
    }

    /// <summary>
    /// 导入补全工段委外「截止」区间字段（截止生产模式 Id + 三个快照字段）。
    /// <para>数据工具直写 DbContext，绕过 <c>SectionOutsourceService</c> 的区间解析，故在此补齐同一口径：</para>
    /// <list type="bullet">
    /// <item>未提供「截止工段」（旧模板/手工单工段）→ 单工段语义，End* 一律 = 起始（与迁移回填、服务端建单一致）；</item>
    /// <item>提供「截止工段」→ 在该批次的生产模式中按「截止生产模式名称 + 该工段有执行序号」定位，回填 End*。</item>
    /// </list>
    /// </summary>
    private async Task ApplySectionOutsourceRangeFieldsAsync(SectionOutsource so, int rowNumber)
    {
        var endSectionKey = SectionKeys.ToKey(so.EndSectionName);
        if (string.IsNullOrWhiteSpace(endSectionKey))
        {
            so.EndProcessGroupId = so.ProcessGroupId;
            so.EndProcessName = so.ProcessName;
            so.EndSectionName = so.SectionName;
            so.EndSequenceNumber = so.SequenceNumber;
            return;
        }

        // so.EndProcessName 与 ProcessGroup.ProcessName 均按配置表显示名存储（兼容历史英文 Key 输入）
        // → 两侧按配置显示名归一再比较
        var endProcessDisplay = ResolveProcessDisplayName(so.EndProcessName ?? "");
        // 与 SectionOutsourceService 建单口径一致：截止位置未跨出起始生产模式（截止工段 = 起始工段、
        // 截止生产模式 = 起始生产模式或留空、截止执行序号 = 起始执行序号或留空）时按单工段语义取起始生产模式。
        // 同一批次可能存在多个同名生产模式（如两段 LG60 均含「去油」），仅凭「截止生产模式名称 + 截止工段」无法唯一定位。
        var startSectionKey = SectionKeys.ToKey(so.SectionName);
        var sameAsStart = string.Equals(endSectionKey, startSectionKey, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(endProcessDisplay)
                || string.Equals(endProcessDisplay, ResolveProcessDisplayName(so.ProcessName ?? ""), StringComparison.OrdinalIgnoreCase))
            && (so.EndSequenceNumber <= 0 || so.EndSequenceNumber == so.SequenceNumber);
        if (sameAsStart)
        {
            so.EndProcessGroupId = so.ProcessGroupId;
            so.EndProcessName = so.ProcessName!;
            so.EndSectionName = so.SectionName;
            so.EndSequenceNumber = so.SequenceNumber;
            return;
        }

        var processGroups = await _context.Set<ProcessGroup>()
            .Where(pg => pg.ProductionBatchId == so.ProductionBatchId)
            .ToListAsync();

        var candidates = processGroups
            .Where(pg => string.IsNullOrWhiteSpace(endProcessDisplay)
                || string.Equals(pg.ProcessName, so.EndProcessName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ResolveProcessDisplayName(pg.ProcessName ?? ""), endProcessDisplay, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var matched = candidates
            .Select(pg => (Pg: pg, Seq: pg.GetSectionSequence(endSectionKey)))
            .Where(x => x.Seq.HasValue)
            .ToList();

        var sectionText = SectionKeys.ToChinese(endSectionKey) ?? endSectionKey;
        if (matched.Count == 0)
            throw new BusinessException($"第 {rowNumber} 行：截止加工工段「{sectionText}」在该批次中不存在");
        if (matched.Count > 1)
            throw new BusinessException(
                $"第 {rowNumber} 行：截止加工工段「{sectionText}」在该批次中匹配到多个生产模式，请补充/修正「截止生产模式名称」");

        var (endPg, endSeq) = matched[0];
        so.EndProcessGroupId = endPg.Id;
        // 与库内既有口径一致：SectionOutsource.ProcessName/EndProcessName 存配置表显示名
        var endPgDisplay = ResolveProcessDisplayName(endPg.ProcessName ?? "");
        so.EndProcessName = string.IsNullOrEmpty(endPgDisplay) ? endProcessDisplay : endPgDisplay;
        so.EndSectionName = endSectionKey;
        so.EndSequenceNumber = endSeq!.Value;
    }

    /// <summary>
    /// 解析系统编码字段的编号规则键：实体作用域映射优先（"{实体Key}.{属性名}"，如 PurchaseOrder.OrderNo），
    /// 属性名映射兜底（如 SupplierCode / CustomerCode）。
    /// </summary>
    private static string? ResolveCodeRuleKey(string entityKey, string property)
        => DataExchangeRegistry.EntityScopedCodeRuleMap.TryGetValue($"{entityKey}.{property}", out var ruleKey)
            ? ruleKey
            : DataExchangeRegistry.CodeRuleKeyMap.TryGetValue(property, out var fallback) ? fallback : null;

    /// <summary>
    /// 质量证明书「产品名称」：按产品标准号匹配标准号档案取标准名称（与 CertificateService.ResolveProductNameAsync 同口径）：
    /// ① 精确匹配；② 去尾部「-年份」再试；③ 去所有空白后比较。
    /// </summary>
    private async Task<string?> ResolveCertificateProductNameAsync(string? productStandard)
    {
        if (string.IsNullOrWhiteSpace(productStandard)) return null;

        var ps = productStandard;
        var stdReg = await _context.StandardRegisters
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.StandardNo == ps);
        if (stdReg == null)
        {
            var withoutYear = System.Text.RegularExpressions.Regex.Replace(ps, @"-\d{4}$", "");
            if (withoutYear != ps)
                stdReg = await _context.StandardRegisters
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.StandardNo == withoutYear);
        }
        if (stdReg == null)
        {
            var noSpace = ps.Replace(" ", "").Replace("\t", "");
            stdReg = await _context.StandardRegisters
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.StandardNo!.Replace(" ", "").Replace("\t", "") == noSpace);
        }
        return stdReg?.StandardName;
    }

    /// <summary>
    /// 委外单位全称生成（与 OutsourceVendorProfileService.BuildFullName 同口径）：
    /// 本厂车间 → 「本厂-简称」；外协 → 简称以「无锡」开头补「有限公司」，否则「无锡+简称+有限公司」。
    /// </summary>
    private static string? BuildOutsourceVendorFullName(string? vendorName, bool isWorkshop)
    {
        if (string.IsNullOrWhiteSpace(vendorName)) return null;
        var name = vendorName.Trim();
        if (isWorkshop) return $"本厂-{name}";
        return name.StartsWith("无锡", StringComparison.Ordinal) ? $"{name}有限公司" : $"无锡{name}有限公司";
    }

    /// <summary>
    /// 解析FK列（含复合键），返回待写入的属性值列表 + 未解析列。
    /// 纯计算不直接写实体：导入时先校验未解析列（失败即抛）再统一应用；预览时仅取未解析列做校验，避免覆盖行污染已跟踪实体。
    /// </summary>
    private List<(PropertyInfo Prop, object? Value)> ResolveForeignKeys(EntityDef def, ImportRowData row,
        Dictionary<string, Dictionary<string, int>> fkCache,
        Dictionary<string, List<long>> outboundCandidates,
        Dictionary<string, PropertyInfo> propertyCache,
        out List<string> unresolved,
        long? preferredOutboundId = null)
    {
        var writes = new List<(PropertyInfo Prop, object? Value)>();
        unresolved = new List<string>();

        foreach (var colDef in def.Columns.Where(c => c.IsFkColumn))
        {
            if (!row.Values.TryGetValue(colDef.Header, out var cellValue) || string.IsNullOrWhiteSpace(cellValue))
            {
                // 出库日期是复合 FK：仓库投料行必须有值（否则无法定位出库记录），
                // 原批次拆分行本就无出库记录，留空即可
                if (colDef.FkRequiresJoin && colDef.FkEntityKey == "OutboundRecord"
                    && IsWarehouseInputRow(row))
                {
                    unresolved.Add(colDef.Header);
                }
                continue;
            }

            if (colDef.FkEntityKey == null) continue;

            // 特殊处理：OrderItem 复合键（订单号|项次号）
            if (colDef.FkRequiresJoin && colDef.FkEntityKey == "OrderItem")
            {
                var orderNo = row.Values.GetValueOrDefault("订单号", "");
                var seq = row.Values.GetValueOrDefault("项次号", "");
                var compositeKey = $"{orderNo}|{seq}";

                var resolved = false;
                if (fkCache.TryGetValue("OrderItem", out var oiCache) && oiCache.TryGetValue(compositeKey, out var oiId))
                {
                    AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, oiId);
                    resolved = true;
                }
                // FK列同时有属性名时，将源文本值也写入实体属性（用于覆盖导入匹配）
                if (colDef.Property != null && propertyCache.TryGetValue(colDef.Property, out var valProp))
                    writes.Add((valProp, ConvertValue(cellValue, valProp.PropertyType, colDef)));

                if (!resolved) unresolved.Add(colDef.Header);
                continue;
            }

            // 特殊处理：ProcessGroup 复合键
            // 实体有 SectionName 属性（ProductionRecord/SectionOutsource/ProcessInspection）→ 按"生产批号+生产模式名称+制造规格+工段名称"匹配
            if (colDef.FkRequiresJoin && colDef.FkEntityKey == "ProcessGroup")
            {
                var pgResolved = false;
                if (propertyCache.ContainsKey("SectionName"))
                {
                    var batchNo = row.Values.GetValueOrDefault("生产批号", "");
                    // ProcessGroup.ProcessName 库内为配置表显示名（兼容英文 Key 输入），与缓存键同口径归一
                    // 工段委外（2026-11-20 多工段）表头为「起始生产模式名称/起始工段」，其余实体仍为「生产模式名称/工段名称」
                    var processNameRaw = row.Values.GetValueOrDefault("生产模式名称")
                        ?? row.Values.GetValueOrDefault("起始生产模式名称") ?? "";
                    var processName = ResolveProcessDisplayName(processNameRaw);
                    var manufacturingSpec = row.Values.GetValueOrDefault("制造规格", "");
                    var sectionName = row.Values.GetValueOrDefault("工段名称")
                        ?? row.Values.GetValueOrDefault("起始工段") ?? "";
                    if (!string.IsNullOrWhiteSpace(batchNo) && !string.IsNullOrWhiteSpace(sectionName))
                    {
                        var compositeKey = $"{batchNo}|{processName}|{manufacturingSpec}|{sectionName}";
                        if (fkCache.TryGetValue("ProcessGroupIdBySection", out var idCache) &&
                            idCache.TryGetValue(compositeKey, out var pgId) &&
                            fkCache.TryGetValue("ProcessGroupSeqBySection", out var seqCache) &&
                            seqCache.TryGetValue(compositeKey, out var seqNum))
                        {
                            AddFkWrite(writes, propertyCache, "ProcessGroupId", pgId);
                            AddFkWrite(writes, propertyCache, "SequenceNumber", seqNum);
                            pgResolved = true;
                        }
                    }
                    // 回退：按 ProductionBatchNo|SequenceNumber（组内序号）简单键查找
                    // 当生产模式名称/制造规格在 Excel 与数据库不完全一致时，直接用生产批号+组内序号定位
                    if (!pgResolved && !string.IsNullOrWhiteSpace(batchNo) && !string.IsNullOrWhiteSpace(cellValue))
                    {
                        var simpleKey = $"{batchNo}|{cellValue}";
                        if (fkCache.TryGetValue("ProcessGroup", out var pgCache) && pgCache.TryGetValue(simpleKey, out var pgId))
                        {
                            AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, pgId);
                            if (int.TryParse(cellValue, out var seqNum))
                                AddFkWrite(writes, propertyCache, "SequenceNumber", seqNum);
                            pgResolved = true;
                        }
                    }
                }
                else
                {
                    // 无 SectionName 属性（轧拉坯称重/定尺明细等）：按「生产批号|组内序号」复合键查找
                    // 序号取值用当前列自身的表头，避免硬编码表头名
                    var batchNo = row.Values.GetValueOrDefault("生产批号", "");
                    var seq = row.Values.GetValueOrDefault(colDef.Header, "");
                    var compositeKey = $"{batchNo}|{seq}";
                    if (fkCache.TryGetValue("ProcessGroup", out var pgCache) && pgCache.TryGetValue(compositeKey, out var pgId))
                    {
                        AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, pgId);
                        if (int.TryParse(seq, out var seqNum))
                            AddFkWrite(writes, propertyCache, "SequenceNumber", seqNum);
                        pgResolved = true;
                    }
                }

                if (!pgResolved) unresolved.Add(colDef.Header);
                continue;
            }

            // 特殊处理：SectionOutsource 复合键
            // 2026-11-20 多工段：起止工段共同定位；旧模板只有「工段名称」时按单工段处理（截止 = 起始）
            // 2027-01-01 复合键消歧：补「组内序号/截止组内序号」（与 DB 唯一索引同口径，区分同批次同区间同单位的不同生产模式）；
            // 旧模板无这两列时回退 4 段键，但仅唯一命中可解析（多命中转行错误，不再静默错挂）
            if (colDef.FkRequiresJoin && colDef.FkEntityKey == "SectionOutsource")
            {
                var batchNo = row.Values.GetValueOrDefault("生产批号", "");
                var startRaw = row.Values.GetValueOrDefault("起始工段")
                    ?? row.Values.GetValueOrDefault("工段名称") ?? "";
                var startSection = SectionKeys.ToKey(startRaw);
                var endSection = SectionKeys.ToKey(row.Values.GetValueOrDefault("截止工段") ?? "");
                if (string.IsNullOrWhiteSpace(endSection))
                    endSection = startSection;
                var vendor = row.Values.GetValueOrDefault("委外单位", "");
                var startSeqRaw = row.Values.GetValueOrDefault("组内序号")?.Trim() ?? "";
                var endSeqRaw = row.Values.GetValueOrDefault("截止组内序号")?.Trim() ?? "";

                int? resolvedSoId = null;
                if (startSeqRaw.Length > 0 || endSeqRaw.Length > 0)
                {
                    if (int.TryParse(startSeqRaw, out var startSeqNum)) startSeqRaw = startSeqNum.ToString();
                    if (int.TryParse(endSeqRaw, out var endSeqNum)) endSeqRaw = endSeqNum.ToString();
                    if (startSeqRaw.Length == 0) startSeqRaw = endSeqRaw;
                    if (endSeqRaw.Length == 0) endSeqRaw = startSeqRaw;
                    var compositeKey = $"{batchNo}|{startSeqRaw}|{startSection}|{endSeqRaw}|{endSection}|{vendor}";
                    if (fkCache.TryGetValue("SectionOutsource", out var soCache)
                        && soCache.TryGetValue(compositeKey, out var soId))
                        resolvedSoId = soId;
                }
                else if (fkCache.TryGetValue("SectionOutsourceLegacy", out var soLegacyCache)
                    && soLegacyCache.TryGetValue($"{batchNo}|{startSection}|{endSection}|{vendor}", out var legacyId))
                {
                    resolvedSoId = legacyId;
                }

                if (resolvedSoId.HasValue)
                {
                    AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, resolvedSoId.Value);
                }
                else
                {
                    unresolved.Add(colDef.Header);
                }
                continue;
            }

            // 特殊处理：出库记录（ProductionBatchInventory）
            // 同一入库号可分批多次出库 → 单靠入库号无法定位，必须按
            // 「入库号 + 出库日期(yyyy-MM-dd) + 领料支数 + 领料重量」四元组反查 OutboundRecord.Id
            if (colDef.FkRequiresJoin && colDef.FkEntityKey == "OutboundRecord")
            {
                var inventoryBatchNo = row.Values.GetValueOrDefault("入库号", "");
                var qtyStr = row.Values.GetValueOrDefault("领料支数", "");
                var weightStr = row.Values.GetValueOrDefault("领料重量(kg)", "");

                var resolvedOutbound = false;
                if (DateTime.TryParse(cellValue, out var outboundDate)
                    && int.TryParse(qtyStr, out var outQty)
                    && decimal.TryParse(weightStr, out var outWeight))
                {
                    var outboundKey = BuildOutboundCandidateKey(inventoryBatchNo, outboundDate, outQty, outWeight);
                    if (outboundCandidates.TryGetValue(outboundKey, out var candidateIds))
                    {
                        // 四元组在库内可能重复（同一入库号同日同支数同重量多次出库）：
                        // 带 ID 覆盖/回导行沿用库内原 OutboundRecordId（须仍在候选集合内），否则仅唯一命中可解析
                        long? pickedId = candidateIds.Count == 1
                            ? candidateIds[0]
                            : (preferredOutboundId.HasValue && candidateIds.Contains(preferredOutboundId.Value)
                                ? preferredOutboundId.Value
                                : null);
                        if (pickedId.HasValue)
                        {
                            AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, pickedId.Value);
                            resolvedOutbound = true;
                        }
                    }
                }

                if (!resolvedOutbound) unresolved.Add(colDef.Header);
                continue;
            }

            // 常规FK解析
            var resolvedRegular = false;
            if (fkCache.TryGetValue(colDef.FkEntityKey, out var lookup) && lookup.TryGetValue(cellValue, out var fkId))
            {
                AddFkWrite(writes, propertyCache, colDef.FkTargetProperty, fkId);
                resolvedRegular = true;
                // FK列同时有属性名时，将源文本值也写入实体属性
                if (colDef.Property != null && propertyCache.TryGetValue(colDef.Property, out var valProp))
                    writes.Add((valProp, ConvertValue(cellValue, valProp.PropertyType, colDef)));
            }
            if (!resolvedRegular) unresolved.Add(colDef.Header);
        }

        return writes;
    }

    private static void AddFkWrite(List<(PropertyInfo Prop, object? Value)> writes,
        Dictionary<string, PropertyInfo> propertyCache, string? propName, object value)
    {
        if (propName != null && propertyCache.TryGetValue(propName, out var prop))
            writes.Add((prop, value));
    }

    /// <summary>
    /// 分批 IN 查询：将 int 主键集合按 1000 分片执行，避免 SQL Server 2100 参数上限（超大导入文件的特殊前置清理块）
    /// </summary>
    private async Task<List<T>> QueryByIdsChunkedAsync<T>(
        IQueryable<T> source, IReadOnlyCollection<int> ids, Expression<Func<T, int>> idSelector) where T : class
    {
        if (ids.Count == 0) return new List<T>();
        var containsMethod = typeof(List<int>).GetMethod(nameof(List<int>.Contains), new[] { typeof(int) })!;
        var results = new List<T>();
        foreach (var chunk in ids.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var predicate = Expression.Lambda<Func<T, bool>>(
                Expression.Call(Expression.Constant(chunkList, typeof(List<int>)), containsMethod, idSelector.Body),
                idSelector.Parameters[0]);
            results.AddRange(await source.Where(predicate).ToListAsync());
        }
        return results;
    }

    private object ConvertValue(string value, Type targetType, ColumnDef colDef)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>))
                return null!;
            if (targetType == typeof(string))
                return value;
            throw new BusinessException($"值不能为空 (期望类型: {targetType.Name})");
        }

        // 自定义值转换器
        if (colDef.ValueConverter != null)
            return colDef.ValueConverter(value);

        // 枚举类型
        if (colDef.IsEnum && colDef.EnumType != null)
        {
            var enumValue = EnumHelper.Parse(value, colDef.EnumType);
            // 实体属性为 string（字符串存储的枚举，如 LifecycleStatus/UsageType/Priority），返回枚举名称
            if (targetType == typeof(string))
                return enumValue.ToString()!;
            return enumValue;
        }

        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;

        if (underlyingType == typeof(string)) return value;
        if (underlyingType == typeof(int)) return int.Parse(value);
        if (underlyingType == typeof(decimal)) return decimal.Parse(value);
        if (underlyingType == typeof(double)) return double.Parse(value);
        if (underlyingType == typeof(DateTime)) return DateTime.Parse(value);
        // 日志实体「时间」列（CreatedTime 为 DateTimeOffset）：导出格式 yyyy-MM-dd HH:mm:ss → 原样回读
        if (underlyingType == typeof(DateTimeOffset)) return DateTimeOffset.Parse(value);
        if (underlyingType == typeof(bool))
        {
            if (value == "是" || value.ToLower() == "true" || value == "1") return true;
            if (value == "否" || value.ToLower() == "false" || value == "0") return false;
            return bool.Parse(value);
        }

        return value;
    }

    protected virtual async Task<(IDbContextTransaction transaction, DbTransaction? dbTransaction)> BeginImportTransactionAsync()
    {
        var t = await _context.Database.BeginTransactionAsync();
        DbTransaction? dbt;
        try
        {
            dbt = t.GetDbTransaction();
        }
        catch (InvalidOperationException)
        {
            dbt = null; // InMemory 等非关系型提供程序
        }
        return (t, dbt);
    }

    protected virtual async Task DisableAllConstraintsAsync(DbConnection connection, DbTransaction transaction)
    {
        var sql = @"
DECLARE @sql NVARCHAR(MAX) = ''
SELECT @sql = @sql + 'ALTER TABLE [' + OBJECT_SCHEMA_NAME(parent_object_id) + '].[' + OBJECT_NAME(parent_object_id) + '] NOCHECK CONSTRAINT [' + name + '];' + CHAR(13)
FROM sys.foreign_keys
EXEC sp_executesql @sql";

        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = transaction;
        await cmd.ExecuteNonQueryAsync();

        _logger.LogInformation("已禁用所有外键约束");
    }

    protected virtual async Task<List<string>> EnableAndCheckConstraintsAsync(DbConnection connection, DbTransaction transaction)
    {
        var errors = new List<string>();

        // 启用所有约束
        var enableSql = @"
DECLARE @sql NVARCHAR(MAX) = ''
SELECT @sql = @sql + 'ALTER TABLE [' + OBJECT_SCHEMA_NAME(parent_object_id) + '].[' + OBJECT_NAME(parent_object_id) + '] WITH CHECK CHECK CONSTRAINT [' + name + '];' + CHAR(13)
FROM sys.foreign_keys
EXEC sp_executesql @sql";

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = enableSql;
            cmd.Transaction = transaction;
            await cmd.ExecuteNonQueryAsync();
        }

        // 检查是否有违反约束的记录
        var checkSql = @"
SELECT
    OBJECT_SCHEMA_NAME(fk.parent_object_id) + '.' + OBJECT_NAME(fk.parent_object_id) AS TableName,
    fk.name AS ConstraintName
FROM sys.foreign_keys fk
WHERE fk.is_not_trusted = 1 OR fk.is_disabled = 1";

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = checkSql;
            cmd.Transaction = transaction;
            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                errors.Add($"表 {reader.GetString(0)}, 约束 {reader.GetString(1)}");
            }
        }

        if (errors.Count > 0)
        {
            _logger.LogWarning("外键约束验证失败，发现 {Count} 个问题约束", errors.Count);
        }
        else
        {
            _logger.LogInformation("所有外键约束验证通过");
        }

        return errors;
    }

    private static string GetRollbackReason(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException != null)
            inner = inner.InnerException;
        return inner.Message;
    }

    #endregion
}
