using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Batch;

public class SectionOutsourceService : ISectionOutsourceService
{
    private readonly AppDbContext _context;
    private readonly ILogger<SectionOutsourceService> _logger;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IOperationLogService? _operationLogService;

    public SectionOutsourceService(AppDbContext context, ILogger<SectionOutsourceService> logger,
        IProductionRecordService productionRecordService, IConfigParameterService configService, IMemoryCache cache,
        ISectionNameDisplayService sectionNameDisplay, IProcessDefinitionService processDefService,
        IOperatorNameValidator operatorNameValidator, IOperationLogService? operationLogService = null)
    {
        _context = context;
        _logger = logger;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _cache = cache;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefService = processDefService;
        _operatorNameValidator = operatorNameValidator;
        _operationLogService = operationLogService;
    }

    /// <summary>写操作日志（失败不影响业务，仅记警告）</summary>
    private async Task LogOperationAsync(string module, int entityId, string operationType, string? detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try
        {
            await _operationLogService.AddLogAsync(module, entityId, operationType, detail, entityNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作日志失败（{Module}, {OperationType}, {EntityId}）", module, operationType, entityId);
        }
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    // ========== 多工段区间（2026-11-20）==========

    /// <summary>工段区间解析结果（起止均带全局工位号，可跨生产模式）</summary>
    private sealed record SectionRangeInfo(
        int StartProcessGroupId,
        string StartSectionKey,
        int StartSequenceNumber,
        int StartGlobalSequence,
        int EndProcessGroupId,
        string EndProcessName,
        string EndSectionKey,
        int EndSequenceNumber,
        int EndGlobalSequence,
        IReadOnlyList<(int ProcessGroupId, string SectionKey)> Sections);

    /// <summary>是否多工段（起止不在同一全局工位）</summary>
    private static bool IsMultiSection(SectionOutsource s)
        => IsMultiSection(s.ProcessGroupId, s.EndProcessGroupId, s.SectionName, s.EndSectionName);

    /// <summary>是否多工段（按字段判断，供投影查询复用）</summary>
    private static bool IsMultiSection(int processGroupId, int endProcessGroupId, string? sectionName, string? endSectionName)
        => processGroupId != endProcessGroupId
            || !string.Equals(SectionKeys.ToKey(sectionName), SectionKeys.ToKey(endSectionName), StringComparison.OrdinalIgnoreCase);

    /// <summary>区间显示文本：单工段为工段名，多工段为「起始 → 截止」</summary>
    private static string SectionRangeText(SectionRangeInfo range, IReadOnlyDictionary<string, string>? map)
        => range.StartGlobalSequence == range.EndGlobalSequence
            ? SectionDisplayText(range.StartSectionKey, map)
            : $"{SectionDisplayText(range.StartSectionKey, map)} → {SectionDisplayText(range.EndSectionKey, map)}";

    /// <summary>实体区间显示文本：单工段为工段名，多工段为「起始 → 截止」（打印用）</summary>
    private static string SectionRangeTextOf(SectionOutsource s, IReadOnlyDictionary<string, string>? map)
        => IsMultiSection(s)
            ? $"{SectionDisplayText(s.SectionName, map)} → {SectionDisplayText(s.EndSectionName, map)}"
            : SectionDisplayText(s.EndSectionName, map);

    /// <summary>
    /// 按批次内「全局工位号」解析起止工段区间（允许跨生产模式）。
    /// 校验：起止生产模式须属于该批次、起止工段须分别存在于所属生产模式、截止不早于起始。
    /// 校验失败写入 errors 并返回 null。
    /// </summary>
    private static SectionRangeInfo? BuildSectionRange(
        IReadOnlyList<ProcessGroup> batchProcessGroups,
        int startProcessGroupId,
        string startSection,
        int endProcessGroupId,
        string endSection,
        ICollection<string> errors,
        string rowPrefix,
        IReadOnlyDictionary<string, string>? sectionNameMap,
        IReadOnlyDictionary<string, string>? processNameMap)
    {
        var startPg = batchProcessGroups.FirstOrDefault(p => p.Id == startProcessGroupId);
        if (startPg == null)
        {
            errors.Add($"{rowPrefix}起始生产模式不存在于该批次");
            return null;
        }
        var endPg = batchProcessGroups.FirstOrDefault(p => p.Id == endProcessGroupId);
        if (endPg == null)
        {
            errors.Add($"{rowPrefix}截止生产模式不存在于该批次");
            return null;
        }

        var globalMap = batchProcessGroups.BuildGlobalSectionSequenceMap();
        var startGlobal = globalMap.GetGlobalSectionSequence(startPg.Id, startSection);
        if (startGlobal == null)
        {
            errors.Add($"{rowPrefix}工段「{SectionDisplayText(startSection, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(startPg.ProcessName, processNameMap)}」中，无法提交");
            return null;
        }
        var endGlobal = globalMap.GetGlobalSectionSequence(endPg.Id, endSection);
        if (endGlobal == null)
        {
            errors.Add($"{rowPrefix}截止工段「{SectionDisplayText(endSection, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(endPg.ProcessName, processNameMap)}」中，无法提交");
            return null;
        }
        if (endGlobal.Value < startGlobal.Value)
        {
            errors.Add($"{rowPrefix}截止工段「{SectionDisplayText(endSection, sectionNameMap)}」不能早于起始工段「{SectionDisplayText(startSection, sectionNameMap)}」");
            return null;
        }

        var startKey = SectionKeys.ToKey(startSection) ?? InspectionItemDefs.ToSectionKey(startSection);
        var endKey = SectionKeys.ToKey(endSection) ?? InspectionItemDefs.ToSectionKey(endSection);
        var sections = globalMap
            .Where(kv => kv.Value >= startGlobal.Value && kv.Value <= endGlobal.Value)
            .OrderBy(kv => kv.Value)
            .Select(kv => (kv.Key.ProcessGroupId, kv.Key.SectionKey))
            .ToList();

        return new SectionRangeInfo(
            startPg.Id,
            startKey!,
            startPg.GetSectionSequence(startSection) ?? 0,
            startGlobal.Value,
            endPg.Id,
            endPg.ProcessName,
            endKey!,
            endPg.GetSectionSequence(endSection) ?? 0,
            endGlobal.Value,
            sections);
    }

    /// <summary>
    /// 区间重叠校验：同批次内与既有委外区间相交即冲突；但起止完全相同的区间允许分包给多家单位（2026-11-06 规则）。
    /// </summary>
    private static void ValidateRangeOverlap(
        IEnumerable<(int StartPgId, string StartSection, int EndPgId, string EndSection, string Vendor, string Label)> others,
        Dictionary<(int ProcessGroupId, string SectionKey), int> globalMap,
        SectionRangeInfo range,
        ICollection<string> errors,
        string rowPrefix,
        IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        foreach (var o in others)
        {
            var os = globalMap.GetGlobalSectionSequence(o.StartPgId, o.StartSection);
            var oe = globalMap.GetGlobalSectionSequence(o.EndPgId, o.EndSection);
            if (os == null || oe == null) continue;

            var sameStart = o.StartPgId == range.StartProcessGroupId
                && string.Equals(SectionKeys.ToKey(o.StartSection), range.StartSectionKey, StringComparison.OrdinalIgnoreCase);
            var sameEnd = o.EndPgId == range.EndProcessGroupId
                && string.Equals(SectionKeys.ToKey(o.EndSection), range.EndSectionKey, StringComparison.OrdinalIgnoreCase);
            if (sameStart && sameEnd) continue;   // 相同区间允许多家单位分包

            if (os <= range.EndGlobalSequence && oe >= range.StartGlobalSequence)
                errors.Add($"{rowPrefix}区间（{SectionDisplayText(range.StartSectionKey, sectionNameMap)} → {SectionDisplayText(range.EndSectionKey, sectionNameMap)}）与既有委外区间（{SectionDisplayText(o.StartSection, sectionNameMap)} → {SectionDisplayText(o.EndSection, sectionNameMap)}，单位「{o.Vendor}」，{o.Label}）重叠，不能重复发出");
        }
    }

    /// <summary>完成判定阈值：单工段 OutsourceRecoveryRatio(0.97)，多工段 MultiSectionRecoveryRatio(0.90)</summary>
    private async Task<decimal> GetRecoveryThresholdAsync(SectionOutsource outsource)
        => IsMultiSection(outsource)
            ? await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m)
            : await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.97m);

    // ========== 工段委外 ==========

    public async Task<List<SectionOutsourceDto>> GetByIdsAsync(string ids)
    {
        var idList = ids.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var parsed) ? parsed : (int?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();
        if (idList.Length == 0) return new List<SectionOutsourceDto>();
        return await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .Where(s => idList.Contains(s.Id))
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                EndProcessGroupId = s.EndProcessGroupId,
                EndProcessName = s.EndProcessName,
                EndSectionName = s.EndSectionName,
                EndSequenceNumber = s.EndSequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                OperatorName = s.OperatorName,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                TotalRecoveredQuantity = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity),
                TotalRecoveredWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight),
                TotalUnprocessedQuantity = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity),
                TotalUnprocessedWeight = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight),
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .OrderByDescending(r => r.RecoveryDate)
                    .Select(r => r.Remark)
                    .FirstOrDefault(),
                ProductStatus = s.ProductStatus
            })
            .ToListAsync();
    }

    public async Task<PagedResult<SectionOutsourceDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .AsQueryable();

        // 关键字搜索
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.OutsourceVendor.Contains(kw) ||
                s.ProcessName.Contains(kw) ||
                s.SectionName.Contains(kw) ||
                s.EndProcessName.Contains(kw) ||
                s.EndSectionName.Contains(kw) ||
                s.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (s.ProductionBatch.WorkOrderNo != null && s.ProductionBatch.WorkOrderNo.Contains(kw)) ||
                (s.ProductionBatch.SalesOrderNo != null && s.ProductionBatch.SalesOrderNo.Contains(kw)) ||
                (s.TagNo != null && s.TagNo.Contains(kw)) ||
                (s.ManufacturingSpec != null && s.ManufacturingSpec.Contains(kw)) ||
                (s.PlantGrade != null && s.PlantGrade.Contains(kw)) ||
                (s.OperatorName != null && s.OperatorName.Contains(kw)) ||
                (s.OutsourceSpec != null && s.OutsourceSpec.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)) ||
                s.OutsourceRecoveries.Any(r => r.Remark != null && r.Remark.Contains(kw)));
        }

        // 发出日期范围筛选
        if (query.SendOutDateFrom.HasValue)
        {
            var from = query.SendOutDateFrom.Value.Date;
            queryable = queryable.Where(s => s.SendOutDate >= from);
        }
        if (query.SendOutDateTo.HasValue)
        {
            var to = query.SendOutDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.SendOutDate < to);
        }

        // 实际回收日期范围筛选（需关联回收记录）
        if (query.ActualRecoveryDateFrom.HasValue)
        {
            var from = query.ActualRecoveryDateFrom.Value.Date;
            queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => r.RecoveryDate >= from));
        }
        if (query.ActualRecoveryDateTo.HasValue)
        {
            var to = query.ActualRecoveryDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => r.RecoveryDate < to));
        }

        // 处理批次导航属性筛选（SectionOutsource 实体无 ProductionBatchNo/WorkOrderNo/SalesOrderNo 属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && batchNoFilter.Values.Contains(s.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var workOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("WorkOrderNo", StringComparison.OrdinalIgnoreCase));
            if (workOrderNoFilter != null && workOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.WorkOrderNo != null
                    && workOrderNoFilter.Values.Contains(s.ProductionBatch.WorkOrderNo));
                query.Filters.Remove(workOrderNoFilter);
            }

            var salesOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SalesOrderNo", StringComparison.OrdinalIgnoreCase));
            if (salesOrderNoFilter != null && salesOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.SalesOrderNo != null
                    && salesOrderNoFilter.Values.Contains(s.ProductionBatch.SalesOrderNo));
                query.Filters.Remove(salesOrderNoFilter);
            }

        }

        // 处理 ActualRecoveryDate 计算字段筛选（从 OutsourceRecoveries 聚合，非实体属性）
        if (query.Filters != null)
        {
            var actualRecoveryFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ActualRecoveryDate", StringComparison.OrdinalIgnoreCase));
            if (actualRecoveryFilter != null && actualRecoveryFilter.Values?.Count > 0)
            {
                var parsedDates = actualRecoveryFilter.Values
                    .Select(v => DateTime.TryParse(v, out var d) ? (DateTime?)d.Date : null)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .ToHashSet();
                if (parsedDates.Count > 0)
                {
                    queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => parsedDates.Contains(r.RecoveryDate.Date)));
                }
                query.Filters.Remove(actualRecoveryFilter);
            }
        }

        // 标准牌号（只读派生列）筛选：与列表展示同口径（工单号优先 → 工厂牌号查对照表 国数/美数/欧数 → 兜底工厂牌号）
        if (query.Filters != null)
        {
            var standardGradeFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("StandardGrade", StringComparison.OrdinalIgnoreCase));
            if (standardGradeFilter != null)
            {
                var sgValues = (standardGradeFilter.Values ?? new List<string>())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .ToList();
                if (sgValues.Count > 0)
                {
                    queryable = queryable.Where(s => sgValues.Contains(
                        (_context.WorkOrders
                            .Where(w => s.ProductionBatch.WorkOrderNo != null && w.WorkOrderNo == s.ProductionBatch.WorkOrderNo && w.StandardGrade != null && w.StandardGrade != "")
                            .Select(w => w.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? s.PlantGrade)!));
                }
                query.Filters.Remove(standardGradeFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        // 排序
        if (string.Equals(query.SortBy, "standardgrade", StringComparison.OrdinalIgnoreCase))
        {
            Expression<Func<SectionOutsource, string?>> standardGradeSelector = s =>
                _context.WorkOrders
                    .Where(w => s.ProductionBatch.WorkOrderNo != null && w.WorkOrderNo == s.ProductionBatch.WorkOrderNo && w.StandardGrade != null && w.StandardGrade != "")
                    .Select(w => w.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade == s.PlantGrade && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? s.PlantGrade;
            queryable = query.IsDescending
                ? queryable.OrderByDescending(standardGradeSelector)
                : queryable.OrderBy(standardGradeSelector);
        }
        else
        {
            queryable = ApplyOutsourceSort(queryable, query.SortBy, query.IsDescending);
        }

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                EndProcessGroupId = s.EndProcessGroupId,
                EndProcessName = s.EndProcessName,
                EndSectionName = s.EndSectionName,
                EndSequenceNumber = s.EndSequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                OperatorName = s.OperatorName,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                TotalRecoveredQuantity = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity),
                TotalRecoveredWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight),
                TotalUnprocessedQuantity = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity),
                TotalUnprocessedWeight = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight),
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .OrderByDescending(r => r.RecoveryDate)
                    .Select(r => r.Remark)
                    .FirstOrDefault(),
                ProductStatus = s.ProductStatus
            })
            .ToListAsync();

        // 标准牌号（只读计算字段）：分页后内存解析，与筛选/排序同口径
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var sgWorkOrders = await StandardGradeResolver.LoadWorkOrderGradesAsync(_context, items.Select(i => i.WorkOrderNo));
        foreach (var item in items)
            item.StandardGrade = StandardGradeResolver.Resolve(item.WorkOrderNo, item.PlantGrade, sgWorkOrders, sgLookup);

        return new PagedResult<SectionOutsourceDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 委外列表排序白名单（GetPagedAsync 专用）。
    /// 抽为私有静态方法，便于用反射 + <c>ToQueryString()</c> 做 SQL 可翻译性回归（导航集合聚合列易踩不可翻译坑）。
    /// </summary>
    private static IOrderedQueryable<SectionOutsource> ApplyOutsourceSort(
        IQueryable<SectionOutsource> queryable, string? sortBy, bool isDescending)
    {
        return (sortBy?.ToLower(), isDescending) switch
        {
            ("productionbatchno", false) => queryable.OrderBy(s => s.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(s => s.ProductionBatch.ProductionBatchNo),
            ("workorderno", false) => queryable.OrderBy(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("processname", false) => queryable.OrderBy(s => s.ProcessName),
            ("processname", true) => queryable.OrderByDescending(s => s.ProcessName),
            ("sectionname", false) => queryable.OrderBy(s => s.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(s => s.SectionName),
            ("endsectionname", false) => queryable.OrderBy(s => s.EndSectionName),
            ("endsectionname", true) => queryable.OrderByDescending(s => s.EndSectionName),
            ("endprocessname", false) => queryable.OrderBy(s => s.EndProcessName),
            ("endprocessname", true) => queryable.OrderByDescending(s => s.EndProcessName),
            ("endsequencenumber", false) => queryable.OrderBy(s => s.EndSequenceNumber),
            ("endsequencenumber", true) => queryable.OrderByDescending(s => s.EndSequenceNumber),
            ("outsourcevendor", false) => queryable.OrderBy(s => s.OutsourceVendor),
            ("outsourcevendor", true) => queryable.OrderByDescending(s => s.OutsourceVendor),
            ("sendoutdate", false) => queryable.OrderBy(s => s.SendOutDate),
            ("sendoutdate", true) => queryable.OrderByDescending(s => s.SendOutDate),
            ("operatorname", false) => queryable.OrderBy(s => s.OperatorName ?? ""),
            ("operatorname", true) => queryable.OrderByDescending(s => s.OperatorName ?? ""),
            ("sendquantity", false) => queryable.OrderBy(s => s.SendQuantity ?? 0),
            ("sendquantity", true) => queryable.OrderByDescending(s => s.SendQuantity ?? 0),
            ("sendweight", false) => queryable.OrderBy(s => s.SendWeight ?? 0),
            ("sendweight", true) => queryable.OrderByDescending(s => s.SendWeight ?? 0),
            ("pricingunit", false) => queryable.OrderBy(s => s.PricingUnit),
            ("pricingunit", true) => queryable.OrderByDescending(s => s.PricingUnit),
            ("unitprice", false) => queryable.OrderBy(s => s.UnitPrice ?? 0),
            ("unitprice", true) => queryable.OrderByDescending(s => s.UnitPrice ?? 0),
            ("totalamount", false) => queryable.OrderBy(s => s.TotalAmount ?? 0),
            ("totalamount", true) => queryable.OrderByDescending(s => s.TotalAmount ?? 0),
            ("status", false) => queryable.OrderBy(s => s.Status),
            ("status", true) => queryable.OrderByDescending(s => s.Status),
            ("expectedreturndate", false) => queryable.OrderBy(s => s.ExpectedReturnDate ?? DateTime.MaxValue),
            ("expectedreturndate", true) => queryable.OrderByDescending(s => s.ExpectedReturnDate),
            ("manufacturingspec", false) => queryable.OrderBy(s => s.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(s => s.ManufacturingSpec ?? ""),
            ("sequencenumber", false) => queryable.OrderBy(s => s.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(s => s.SequenceNumber),
            ("tagno", false) => queryable.OrderBy(s => s.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(s => s.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(s => s.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(s => s.PlantGrade ?? ""),
            ("outsourcespec", false) => queryable.OrderBy(s => s.OutsourceSpec ?? ""),
            ("outsourcespec", true) => queryable.OrderByDescending(s => s.OutsourceSpec ?? ""),
            ("isurgent", false) => queryable.OrderBy(s => s.IsUrgent),
            ("isurgent", true) => queryable.OrderByDescending(s => s.IsUrgent),
            ("isinternal", false) => queryable.OrderBy(s => s.IsInternal),
            ("isinternal", true) => queryable.OrderByDescending(s => s.IsInternal),
            ("remark", false) => queryable.OrderBy(s => s.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(s => s.Remark ?? ""),
            ("productstatus", false) => queryable.OrderBy(s => s.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(s => s.ProductStatus ?? ""),
            ("datasource", false) => queryable.OrderBy(s => s.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(s => s.DataSource ?? ""),
            ("updatedtime", false) => queryable.OrderBy(s => s.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(s => s.UpdatedTime),
            // 回收聚合列（导航集合子查询）：升序时无回收记录的排最后，降序时 SQL NULL 自然排最后
            ("actualrecoverydate", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate) ?? DateTime.MaxValue),
            ("actualrecoverydate", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate)),
            ("totalrecoveredquantity", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0),
            ("totalrecoveredquantity", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0),
            ("totalrecoveredweight", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0m),
            ("totalrecoveredweight", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0m),
            ("totalunprocessedquantity", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0),
            ("totalunprocessedquantity", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0),
            ("totalunprocessedweight", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0m),
            ("totalunprocessedweight", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0m),
            _ => isDescending
                ? queryable.OrderByDescending(s => s.CreatedTime)
                : queryable.OrderBy(s => s.CreatedTime)
        };
    }

    public async Task<SectionOutsourceDto> CreateAsync(CreateSectionOutsourceRequest request)
    {
        var batch = await _context.ProductionBatches
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"批次不存在: {request.ProductionBatchNo}");

        // 委外单位必须命中档案（厂内=本厂车间档案 IsWorkshop），由档案驱动 IsInternal 与是否计价
        if (string.IsNullOrWhiteSpace(request.OutsourceVendor))
            throw new BusinessException("委外单位不能为空");
        var profiles = await LoadVendorProfilesAsync();
        // 报错文案取配置表显示名：6 个自定义工段（冷拔/切头尾/喷印/色标/倒角/其它变形）不在 SectionKeys 内，
        // 仅靠 SectionKeys.ToChinese 会漏出英文 Key
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        // 发出重量必填（回收结清判据的基数；厂内同样必填，否则阈值退化为 0）
        if (request.SendWeight is null || request.SendWeight <= 0)
            throw new BusinessException("发出重量必填且必须大于 0");

        // 委外规格必填 + 发出重量不超过批次领料重量 × 上限比率（与批量入口 BatchCreateAsync 口径一致）
        if (string.IsNullOrWhiteSpace(request.OutsourceSpec))
            throw new BusinessException("委外规格不能为空");

        // 发出人：必填 + 必须命中启用员工（不做职责硬校验）
        if (string.IsNullOrWhiteSpace(request.OperatorName))
            throw new BusinessException("发出人不能为空");
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.OperatorName, roleLabel: "发出人");
        if (batch.InputWeight.HasValue)
        {
            var inputWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "InputWeightMaxRatio", 1.05m);
            var maxWeight = batch.InputWeight.Value * inputWeightMaxRatio;
            if (request.SendWeight > maxWeight)
                throw new BusinessException(
                    $"发出重量({request.SendWeight})不能超过批次领料重量({batch.InputWeight})的 {inputWeightMaxRatio:P0} 上限({maxWeight:0.#})");
        }

        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        // ===== 起始加工位置（优先 ProcessGroupId，否则按生产模式名称 + 制造规格反查）=====
        var processGroupId = request.ProcessGroupId;
        var sequenceNumber = request.SequenceNumber;
        ProcessGroup? startPg = null;
        if (processGroupId == null || processGroupId == 0)
        {
            startPg = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == batch.Id
                    && pg.ProcessName == request.ProcessName
                    && pg.ManufacturingSpec == request.ManufacturingSpec)
                .FirstOrDefaultAsync();
            processGroupId = startPg?.Id ?? 0;
            if (startPg != null)
                sequenceNumber = startPg.GetSectionSequence(request.SectionName) ?? 0;
        }
        else
        {
            startPg = await _context.ProcessGroups.FindAsync(processGroupId.Value);
            if (startPg != null)
                sequenceNumber = startPg.GetSectionSequence(request.SectionName) ?? 0;
        }

        if (startPg == null || sequenceNumber == 0)
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(request.ProcessName, processNameMap)}」中，无法提交");

        // ===== 截止加工位置（留空 = 单工段，起止相同；多工段可跨生产模式）=====
        var batchProcessGroups = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var endSectionInput = string.IsNullOrWhiteSpace(request.EndSectionName) ? request.SectionName : request.EndSectionName;
        int endPgId;
        if (request.EndProcessGroupId is > 0)
        {
            endPgId = request.EndProcessGroupId.Value;
        }
        else if (!string.IsNullOrWhiteSpace(request.EndSectionName) || !string.IsNullOrWhiteSpace(request.EndProcessName))
        {
            if (string.IsNullOrWhiteSpace(request.EndProcessName))
            {
                // 只指定截止工段：默认同在起始生产模式内
                endPgId = processGroupId.Value;
            }
            else
            {
                var byName = batchProcessGroups.Where(pg => pg.ProcessName == request.EndProcessName).ToList();
                if (byName.Count != 1)
                    throw new BusinessException($"截止加工生产模式「{ProcessDisplayText(request.EndProcessName, processNameMap)}」在批次中{(byName.Count == 0 ? "不存在" : "有多条，请指定生产模式")}");
                endPgId = byName[0].Id;
            }
        }
        else
        {
            endPgId = processGroupId.Value;
        }

        var rangeErrors = new List<string>();
        var range = BuildSectionRange(batchProcessGroups, processGroupId.Value, request.SectionName,
            endPgId, endSectionInput, rangeErrors, "", sectionNameMap, processNameMap);
        if (rangeErrors.Count > 0)
            throw new BusinessException(string.Join("；", rangeErrors));
        var isMulti = range!.StartGlobalSequence != range.EndGlobalSequence
            || !string.Equals(range.StartSectionKey, range.EndSectionKey, StringComparison.OrdinalIgnoreCase);

        // ===== 委外单位档案校验（多工段：区间内每个工段均须有档案；厂内只能单工段）=====
        var isInternal = false;
        if (!isMulti)
        {
            var profile = ResolveProfile(profiles, request.OutsourceVendor, range.StartSectionKey);
            if (profile == null)
                throw new BusinessException($"委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(range.StartSectionKey, sectionNameMap)}」无档案，请先在委外单位管理建档");
            if (!profile.IsActive)
                throw new BusinessException($"委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(range.StartSectionKey, sectionNameMap)}」档案已停用，无法使用");
            isInternal = profile.IsWorkshop;
        }
        else
        {
            var missing = new List<string>();
            var inactive = new List<string>();
            var workshop = new List<string>();
            foreach (var (_, sectionKey) in range.Sections)
            {
                var p = ResolveProfile(profiles, request.OutsourceVendor, sectionKey);
                var cn = SectionDisplayText(sectionKey, sectionNameMap);
                if (p == null) missing.Add(cn);
                else if (!p.IsActive) inactive.Add(cn);
                else if (p.IsWorkshop) workshop.Add(cn);
            }
            if (missing.Count > 0)
                throw new BusinessException($"委外单位「{request.OutsourceVendor}」在区间工段（{string.Join("、", missing)}）无档案，请先在委外单位管理建档");
            if (inactive.Count > 0)
                throw new BusinessException($"委外单位「{request.OutsourceVendor}」在区间工段（{string.Join("、", inactive)}）档案已停用，无法使用");
            if (workshop.Count > 0)
                throw new BusinessException("厂内（虚拟发外）只能单工段，多工段请使用外协单位");
        }

        // 计价默认：厂内无价；厂外缺省元/Kg（单价须人工填写），总价手填优先否则按单价自动
        var pricingUnit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
        decimal? unitPrice = null;
        decimal? totalAmount = null;
        if (!isInternal)
        {
            unitPrice = request.UnitPrice;
            totalAmount = request.TotalAmount ?? MaterialPricingDefaults.ComputeTotal(pricingUnit, unitPrice, request.SendWeight, request.SendQuantity, null);
        }

        // 外协委外与本厂生产记录互斥（厂内虚拟发外只作位置标记，允许并存）：
        // 区间内任一工段已有本厂生产记录 → 禁止登记外协委外
        if (!isInternal)
        {
            var inspectionSection = FindInspectionSection(range.Sections, sectionNameMap);
            if (inspectionSection != null)
                throw new BusinessException($"工段「{inspectionSection}」属于检验项（3检验/4检验备用），不能作为外协委外发出；请在检验模块登记");

            var conflictSection = await FindLocalRecordConflictAsync(
                batch.Id, range.StartProcessGroupId, range.StartSectionKey,
                range.EndProcessGroupId, range.EndSectionKey, batchProcessGroups, sectionNameMap);
            if (conflictSection != null)
                throw new BusinessException($"工段「{conflictSection}」在该批次该生产模式已有本厂生产记录，不能登记外协委外；如确需外协，请先删除生产记录");
        }

        // 重复/重叠校验：同起止区间 + 同委外单位 = 重复；相同区间不同单位允许（分包）；不同区间相交 → 拦截
        var vendorName = request.OutsourceVendor.Trim();
        var existingOutsources = await _context.SectionOutsources
            .Where(s => s.ProductionBatchId == batch.Id)
            .ToListAsync();
        var dupOutsource = existingOutsources.Any(s =>
            s.ProcessGroupId == range.StartProcessGroupId
            && string.Equals(SectionKeys.ToKey(s.SectionName), range.StartSectionKey, StringComparison.OrdinalIgnoreCase)
            && s.EndProcessGroupId == range.EndProcessGroupId
            && string.Equals(SectionKeys.ToKey(s.EndSectionName), range.EndSectionKey, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.OutsourceVendor, vendorName, StringComparison.OrdinalIgnoreCase));
        if (dupOutsource)
            throw new BusinessException($"区间「{SectionRangeText(range, sectionNameMap)}」在该批次已向委外单位「{vendorName}」提交过委外，不能重复创建");

        var globalMap = batchProcessGroups.BuildGlobalSectionSequenceMap();
        var overlapErrors = new List<string>();
        ValidateRangeOverlap(
            existingOutsources.Select(s => (s.ProcessGroupId, s.SectionName, s.EndProcessGroupId, s.EndSectionName, s.OutsourceVendor, $"Id={s.Id}")),
            globalMap, range, overlapErrors, "", sectionNameMap);
        if (overlapErrors.Count > 0)
            throw new BusinessException(string.Join("；", overlapErrors));

        var entity = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = range.StartProcessGroupId,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessName = startPg.ProcessName,
            // 制造规格按「产出规格」口径：单工段=起始生产模式规格，多工段=截止生产模式规格，由前端带出且允许人工修改
            ManufacturingSpec = request.ManufacturingSpec,
            SectionName = range.StartSectionKey,
            SequenceNumber = range.StartSequenceNumber,
            EndProcessGroupId = range.EndProcessGroupId,
            EndProcessName = range.EndProcessName,
            EndSectionName = range.EndSectionKey,
            EndSequenceNumber = range.EndSequenceNumber,
            OutsourceVendor = request.OutsourceVendor.Trim(),
            SendOutDate = request.SendOutDate,
            OperatorName = string.IsNullOrWhiteSpace(request.OperatorName) ? null : request.OperatorName.Trim(),
            SendQuantity = request.SendQuantity ?? 0,
            SendWeight = request.SendWeight ?? 0,
            IsInternal = isInternal,
            PricingUnit = isInternal ? null : pricingUnit,
            UnitPrice = unitPrice,
            TotalAmount = totalAmount,
            Status = isInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery,
            TagNo = request.TagNo ?? batch.TagNo,
            PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
            OutsourceSpec = request.OutsourceSpec,
            ExpectedReturnDate = request.ExpectedReturnDate,
            IsUrgent = request.IsUrgent,
            Remark = request.Remark,
            DataSource = request.DataSource ?? "MANUAL"
        };

        // 计算产类
        var processGroups = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();
        entity.ProductStatus = ProductStatusHelper.Calculate(
            entity.ProcessName, entity.ManufacturingSpec, batch.ManufacturingItem, processGroups, batch.Specification);

        _context.SectionOutsources.Add(entity);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带发出人字段，创建不记录，仅记录变更/删除

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);

        _logger.LogInformation("创建工段委外 {SectionName}/{ProcessName} → 批次 {ProductionBatchNo}",
            request.SectionName, request.ProcessName, request.ProductionBatchNo);

        return ToDto(entity, batch.ProductionBatchNo);
    }

    public async Task<List<SectionOutsourceDto>> BatchCreateAsync(List<CreateSectionOutsourceRequest> requests)
    {
        if (requests.Count == 0)
            return new List<SectionOutsourceDto>();

        // 生产模式显示名映射（配置表 ProcessDefinitions，校验文案用）
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        // 预加载所有涉及的批次
        var batchNos = requests.Select(r => r.ProductionBatchNo).Distinct().ToList();
        var batchLookup = await _context.ProductionBatches
            .Where(b => batchNos.Contains(b.ProductionBatchNo))
            .ToDictionaryAsync(b => b.ProductionBatchNo);
        foreach (var bn in batchNos)
        {
            if (!batchLookup.ContainsKey(bn))
                throw new BusinessException($"批次不存在: {bn}");
        }

        // 预加载所有涉及批次的生产模式
        var allBatchIds = batchLookup.Values.Select(b => b.Id).ToList();
        var processGroups = await _context.ProcessGroups
            .Where(pg => allBatchIds.Contains(pg.ProductionBatchId))
            .ToListAsync();
        var pgByBatch = processGroups.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预加载委外单位档案（全量小表）：厂内判定与计价由档案驱动
        var vendorProfiles = await LoadVendorProfilesAsync();
        // 报错文案取配置表显示名（含不在 SectionKeys 内的自定义工段）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();

        // 预查询：各批次已有的本厂生产记录（外协委外互斥校验用；厂内虚拟发外不受限）
        var localProductionRecords = await _context.ProductionRecords
            .Where(r => allBatchIds.Contains(r.ProductionBatchId))
            .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.SectionName })
            .ToListAsync();

        // ========== 第一轮校验：基础字段 + 起止区间解析 + 委外单位档案 ==========
        var requestErrors = new List<string>();
        var rowRanges = new SectionRangeInfo?[requests.Count];
        // 发出重量上限 = 批次领料重量 × 上限比率（磅差留余量，与轧拉坯称重同口径）
        var inputWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "InputWeightMaxRatio", 1.05m);
        // 发出人存在性校验用（只校验启用员工存在性，不做职责硬校验；预先加载一次避免逐行查库）
        var activeEmployees = await _operatorNameValidator.LoadActiveAsync();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var prefix = $"第{i + 1}行：";
            var batch = batchLookup[request.ProductionBatchNo];
            var rowPgs = pgByBatch.GetValueOrDefault(batch.Id, new List<ProcessGroup>());

            // 1) 制造规格不能为空
            if (string.IsNullOrWhiteSpace(request.ManufacturingSpec))
                requestErrors.Add($"{prefix}制造规格不能为空");

            // 2) 委外规格不能为空
            if (string.IsNullOrWhiteSpace(request.OutsourceSpec))
                requestErrors.Add($"{prefix}委外规格不能为空");

            // 2.1) 发出人必填且必须命中启用员工表（只校验存在性，不做职责硬校验）
            if (string.IsNullOrWhiteSpace(request.OperatorName))
            {
                requestErrors.Add($"{prefix}发出人不能为空");
            }
            else
            {
                var unmatched = OperatorNameHelper.FindUnmatched(activeEmployees, request.OperatorName);
                if (unmatched.Count > 0)
                    requestErrors.Add($"{prefix}发出人「{string.Join("、", unmatched)}」不在启用员工表中，请选择有效发出人");
            }

            // 3) 委外单位不能为空
            if (string.IsNullOrWhiteSpace(request.OutsourceVendor))
                requestErrors.Add($"{prefix}委外单位不能为空");

            // 4) 发出重量必填且大于 0；不能超过批次领料重量 × 上限比率（磅差留余量）
            if (!request.SendWeight.HasValue || request.SendWeight <= 0)
                requestErrors.Add($"{prefix}发出重量必填且必须大于 0");
            else if (batch.InputWeight.HasValue
                     && request.SendWeight > batch.InputWeight.Value * inputWeightMaxRatio)
            {
                var maxWeight = batch.InputWeight.Value * inputWeightMaxRatio;
                requestErrors.Add($"{prefix}发出重量({request.SendWeight})不能超过批次领料重量({batch.InputWeight})的 {inputWeightMaxRatio:P0} 上限({maxWeight:0.#})");
            }

            // 5) 起始生产模式解析（优先 ProcessGroupId，否则按生产模式名称 + 制造规格反查）
            ProcessGroup? startPg = null;
            if (request.ProcessGroupId is > 0)
                startPg = rowPgs.FirstOrDefault(pg => pg.Id == request.ProcessGroupId.Value);
            if (startPg == null && !string.IsNullOrWhiteSpace(request.ProcessName))
                startPg = rowPgs.FirstOrDefault(pg => pg.ProcessName == request.ProcessName
                    && pg.ManufacturingSpec == request.ManufacturingSpec);
            if (startPg == null)
            {
                requestErrors.Add($"{prefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(request.ProcessName, processNameMap)}」中，无法提交");
                continue;
            }
            if (startPg.GetSectionSequence(request.SectionName).GetValueOrDefault() == 0)
            {
                requestErrors.Add($"{prefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(startPg.ProcessName, processNameMap)}」中，无法提交");
                continue;
            }

            // 6) 截止加工位置解析（留空 = 单工段，起止相同；多工段可跨生产模式）
            var endSectionInput = string.IsNullOrWhiteSpace(request.EndSectionName) ? request.SectionName : request.EndSectionName;
            int endPgId;
            if (request.EndProcessGroupId is > 0)
            {
                endPgId = request.EndProcessGroupId.Value;
            }
            else if (!string.IsNullOrWhiteSpace(request.EndSectionName) || !string.IsNullOrWhiteSpace(request.EndProcessName))
            {
                if (string.IsNullOrWhiteSpace(request.EndProcessName))
                {
                    // 只指定截止工段：默认同在起始生产模式内
                    endPgId = startPg.Id;
                }
                else
                {
                    var byName = rowPgs.Where(pg => pg.ProcessName == request.EndProcessName).ToList();
                    if (byName.Count != 1)
                    {
                        requestErrors.Add($"{prefix}截止加工生产模式「{ProcessDisplayText(request.EndProcessName, processNameMap)}」在批次中{(byName.Count == 0 ? "不存在" : "有多条，请指定生产模式")}");
                        continue;
                    }
                    endPgId = byName[0].Id;
                }
            }
            else
            {
                endPgId = startPg.Id;
            }

            var range = BuildSectionRange(rowPgs, startPg.Id, request.SectionName, endPgId, endSectionInput,
                requestErrors, prefix, sectionNameMap, processNameMap);
            if (range == null)
                continue;

            // 7) 委外单位档案校验（多工段：区间内每个工段均须有档案；厂内只能单工段）
            var isMultiRow = range.StartProcessGroupId != range.EndProcessGroupId
                || !string.Equals(range.StartSectionKey, range.EndSectionKey, StringComparison.OrdinalIgnoreCase);
            if (isMultiRow && !string.IsNullOrWhiteSpace(request.OutsourceVendor))
            {
                var missing = new List<string>();
                var inactive = new List<string>();
                var workshop = new List<string>();
                foreach (var (_, sectionKey) in range.Sections)
                {
                    var p = ResolveProfile(vendorProfiles, request.OutsourceVendor, sectionKey);
                    var cn = SectionDisplayText(sectionKey, sectionNameMap);
                    if (p == null) missing.Add(cn);
                    else if (!p.IsActive) inactive.Add(cn);
                    else if (p.IsWorkshop) workshop.Add(cn);
                }
                if (missing.Count > 0)
                    requestErrors.Add($"{prefix}委外单位「{request.OutsourceVendor}」在区间工段（{string.Join("、", missing)}）无档案，请先在委外单位管理建档");
                if (inactive.Count > 0)
                    requestErrors.Add($"{prefix}委外单位「{request.OutsourceVendor}」在区间工段（{string.Join("、", inactive)}）档案已停用，无法使用");
                if (workshop.Count > 0)
                    requestErrors.Add($"{prefix}厂内（虚拟发外）只能单工段，多工段请使用外协单位");
            }
            else if (!string.IsNullOrWhiteSpace(request.OutsourceVendor))
            {
                var p = ResolveProfile(vendorProfiles, request.OutsourceVendor, range.StartSectionKey);
                if (p == null)
                    requestErrors.Add($"{prefix}委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(range.StartSectionKey, sectionNameMap)}」无档案，请先在委外单位管理建档");
                else if (!p.IsActive)
                    requestErrors.Add($"{prefix}委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(range.StartSectionKey, sectionNameMap)}」档案已停用，无法使用");
            }

            rowRanges[i] = range;
        }
        if (requestErrors.Any())
            throw new BusinessException(string.Join("；", requestErrors));

        // 预查询：各批次已有的工段委外记录（用于重复/区间重叠校验）
        var allExistingOutsources = await _context.SectionOutsources
            .Where(s => allBatchIds.Contains(s.ProductionBatchId))
            .ToListAsync();
        var existingOutsourceByBatch = allExistingOutsources
            .GroupBy(s => s.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5) 重复/重叠校验：唯一索引 UK_SectionOutsource_Range_Vendor —— 同批次 + 同起止区间 + 同委外单位 → 重复
        // 相同区间可分包给多家单位（2026-11-06 规则）；不同区间相交 → 拦截
        var pendingKeys = new HashSet<(int BatchId, int StartPgId, string StartSection, int EndPgId, string EndSection, string Vendor)>();
        var globalMaps = pgByBatch.ToDictionary(kv => kv.Key, kv => kv.Value.BuildGlobalSectionSequenceMap());
        var acceptedRanges = new Dictionary<int, List<(SectionRangeInfo Range, string Vendor, string Label)>>();
        // 本厂生产记录键（工段 Key 归一）：外协委外互斥判定用（厂内虚拟发外不受限）
        var localRecordKeys = localProductionRecords
            .Select(r => (r.ProductionBatchId, r.ProcessGroupId, Key: SectionKeys.ToKey(r.SectionName) ?? r.SectionName))
            .ToHashSet();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var prefix = $"第{i + 1}行：";
            var range = rowRanges[i]!;
            var batchId = batchLookup[request.ProductionBatchNo].Id;
            var vendorName = request.OutsourceVendor.Trim();

            // 重复：同起止区间 + 同委外单位（内存比较按 OrdinalIgnoreCase，与 SQL Server CI 排序规则口径一致）
            var existing = existingOutsourceByBatch.GetValueOrDefault(batchId, new List<SectionOutsource>());
            var dupInDb = existing.Any(s =>
                s.ProcessGroupId == range.StartProcessGroupId
                && string.Equals(SectionKeys.ToKey(s.SectionName), range.StartSectionKey, StringComparison.OrdinalIgnoreCase)
                && s.EndProcessGroupId == range.EndProcessGroupId
                && string.Equals(SectionKeys.ToKey(s.EndSectionName), range.EndSectionKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.OutsourceVendor, vendorName, StringComparison.OrdinalIgnoreCase));

            // 查本次提交中已处理的行（单位归一为 ToUpperInvariant 后比对）
            var key = (batchId, range.StartProcessGroupId, range.StartSectionKey, range.EndProcessGroupId, range.EndSectionKey, vendorName.ToUpperInvariant());
            var dupInPending = pendingKeys.Contains(key);

            if (dupInDb || dupInPending)
                requestErrors.Add($"{prefix}区间「{SectionRangeText(range, sectionNameMap)}」在该批次已向委外单位「{vendorName}」提交过委外，不能重复创建");
            else
                pendingKeys.Add(key);

            // 外协委外与本厂生产记录互斥（厂内虚拟发外只作位置标记，允许并存）：
            // 区间内任一工段已有本厂生产记录 → 禁止登记外协委外
            var isMultiRowForConflict = range.StartProcessGroupId != range.EndProcessGroupId
                || !string.Equals(range.StartSectionKey, range.EndSectionKey, StringComparison.OrdinalIgnoreCase);
            var rowProfileForConflict = ResolveProfile(vendorProfiles, vendorName, range.StartSectionKey);
            var rowInternalForConflict = !isMultiRowForConflict && rowProfileForConflict?.IsWorkshop == true;
            if (!rowInternalForConflict)
            {
                var inspectionSection = FindInspectionSection(range.Sections, sectionNameMap);
                if (inspectionSection != null)
                    requestErrors.Add($"{prefix}工段「{inspectionSection}」属于检验项（3检验/4检验备用），不能作为外协委外发出；请在检验模块登记");
                foreach (var (conflictPgId, conflictKey) in range.Sections)
                {
                    if (localRecordKeys.Contains((batchId, conflictPgId, conflictKey)))
                        requestErrors.Add($"{prefix}工段「{SectionDisplayText(conflictKey, sectionNameMap)}」在该批次该生产模式已有本厂生产记录，不能登记外协委外；如确需外协，请先删除生产记录");
                }
            }

            // 区间重叠：与数据库既有记录 + 本批已接受行
            if (globalMaps.TryGetValue(batchId, out var globalMap))
            {
                var accepted = acceptedRanges.GetValueOrDefault(batchId, new List<(SectionRangeInfo Range, string Vendor, string Label)>());
                var others = existing
                    .Select(s => (s.ProcessGroupId, s.SectionName, s.EndProcessGroupId, s.EndSectionName, s.OutsourceVendor, $"Id={s.Id}"))
                    .Concat(accepted.Select(a => (a.Range.StartProcessGroupId, a.Range.StartSectionKey, a.Range.EndProcessGroupId, a.Range.EndSectionKey, a.Vendor, a.Label)));
                ValidateRangeOverlap(others, globalMap, range, requestErrors, prefix, sectionNameMap);

                if (!acceptedRanges.TryGetValue(batchId, out var list))
                {
                    list = new List<(SectionRangeInfo Range, string Vendor, string Label)>();
                    acceptedRanges[batchId] = list;
                }
                list.Add((range, vendorName, $"第{i + 1}行"));
            }
        }
        if (requestErrors.Any())
            throw new BusinessException(string.Join("；", requestErrors));

        var entities = new List<SectionOutsource>();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var range = rowRanges[i]!;
            var batch = batchLookup[request.ProductionBatchNo];
            var batchProcessGroups = pgByBatch.GetValueOrDefault(batch.Id, new List<ProcessGroup>());
            var startPg = batchProcessGroups.First(pg => pg.Id == range.StartProcessGroupId);
            var isMultiRow = range.StartProcessGroupId != range.EndProcessGroupId
                || !string.Equals(range.StartSectionKey, range.EndSectionKey, StringComparison.OrdinalIgnoreCase);

            // 制造规格按「产出规格」口径：单工段=起始生产模式规格，多工段=截止生产模式规格，由前端带出且允许人工修改
            var manufacturingSpec = request.ManufacturingSpec;

            // 计算产类
            var productStatus = ProductStatusHelper.Calculate(
                startPg.ProcessName,
                manufacturingSpec,
                batch.ManufacturingItem,
                batchProcessGroups,
                batch.Specification);

            // 计价默认（校验循环已保证档外/停用不会进入此处）：厂内无价；厂外缺省元/Kg（单价须人工填写），总价手填优先否则按单价自动
            // 厂内仅单工段形态（多工段在档案校验阶段已强制外协）
            var rowProfile = ResolveProfile(vendorProfiles, request.OutsourceVendor, range.StartSectionKey);
            var isInternal = !isMultiRow && rowProfile?.IsWorkshop == true;
            var unit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
            decimal? unitPrice = null;
            decimal? totalAmount = null;
            if (!isInternal)
            {
                unitPrice = request.UnitPrice;
                totalAmount = request.TotalAmount ?? MaterialPricingDefaults.ComputeTotal(unit, unitPrice, request.SendWeight, request.SendQuantity, null);
            }

            entities.Add(new SectionOutsource
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = range.StartProcessGroupId,
                ProductionBatchNo = batch.ProductionBatchNo,
                ProcessName = startPg.ProcessName,
                ManufacturingSpec = manufacturingSpec,
                SectionName = range.StartSectionKey,
                SequenceNumber = range.StartSequenceNumber,
                EndProcessGroupId = range.EndProcessGroupId,
                EndProcessName = range.EndProcessName,
                EndSectionName = range.EndSectionKey,
                EndSequenceNumber = range.EndSequenceNumber,
                OutsourceVendor = request.OutsourceVendor.Trim(),
                SendOutDate = request.SendOutDate,
                OperatorName = string.IsNullOrWhiteSpace(request.OperatorName) ? null : request.OperatorName.Trim(),
                SendQuantity = request.SendQuantity ?? 0,
                SendWeight = request.SendWeight ?? 0,
                IsInternal = isInternal,
                PricingUnit = isInternal ? null : unit,
                UnitPrice = unitPrice,
                TotalAmount = totalAmount,
                Status = isInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery,
                TagNo = request.TagNo ?? batch.TagNo,
                PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
                OutsourceSpec = request.OutsourceSpec,
                ExpectedReturnDate = request.ExpectedReturnDate,
                IsUrgent = request.IsUrgent,
                Remark = request.Remark,
                DataSource = request.DataSource ?? "MANUAL",
                ProductStatus = productStatus
            });
        }

        _context.SectionOutsources.AddRange(entities);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带发出人字段，创建不记录，仅记录变更/删除

        // 批量刷新跟踪字段
        var distinctBatchIds = entities.Select(e => e.ProductionBatchId).Distinct().ToList();
        await _productionRecordService.BatchUpdateBatchTrackingAsync(distinctBatchIds);

        _logger.LogInformation("批量创建工段委外 {Count} 条，涉及 {BatchCount} 个批次",
            entities.Count, distinctBatchIds.Count);

        return entities.Select(e => ToDto(e, batchLookup.Values.First(b => b.Id == e.ProductionBatchId).ProductionBatchNo)).ToList();
    }

    public async Task<SectionOutsourceDto> UpdateAsync(int id, UpdateSectionOutsourceRequest request)
    {
        var entity = await _context.SectionOutsources
            .Include(s => s.ProductionBatch)
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new BusinessException($"工段委外记录不存在 (Id={id})");

        // 操作日志：覆写前捕获旧值
        var oldSendOutDate = entity.SendOutDate;
        var oldSendQuantity = entity.SendQuantity;
        var oldSendWeight = entity.SendWeight;
        var oldExpectedReturnDate = entity.ExpectedReturnDate;
        var oldIsUrgent = entity.IsUrgent;
        var oldRemark = entity.Remark;
        var oldOperatorName = entity.OperatorName;
        var oldOutsourceVendor = entity.OutsourceVendor;
        var oldProcessGroupId = entity.ProcessGroupId;
        var oldSectionName = entity.SectionName;
        var oldEndProcessGroupId = entity.EndProcessGroupId;
        var oldEndSectionName = entity.EndSectionName;
        var oldManufacturingSpec = entity.ManufacturingSpec;
        var oldOutsourceSpec = entity.OutsourceSpec;
        var oldPricingUnit = entity.PricingUnit;
        var oldUnitPrice = entity.UnitPrice;
        var oldTotalAmount = entity.TotalAmount;

        // 发出重量下调不得低于已回收量（正常 + 非正常）：回收允许超出 105%（表面带油/磅差）
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        if (request.SendWeight.HasValue)
        {
            var recoveredWeight = await _context.OutsourceRecoveries
                .Where(r => r.SectionOutsourceId == entity.Id)
                .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));
            if (request.SendWeight.Value * overRatio < recoveredWeight)
                throw new BusinessException($"发出重量({request.SendWeight})不能小于已回收重量({recoveredWeight})：按 {overRatio:P0} 超额上限，发出重量至少应为 {recoveredWeight / overRatio:0.#}");
        }

        // 发出日期可改：不得晚于该记录最早的回收日期（回收日期不得早于发出日期）
        if (request.SendOutDate.HasValue)
        {
            var earliestRecovery = await _context.OutsourceRecoveries
                .Where(r => r.SectionOutsourceId == entity.Id)
                .MinAsync(r => (DateTime?)r.RecoveryDate);
            if (earliestRecovery.HasValue && request.SendOutDate.Value.Date > earliestRecovery.Value.Date)
                throw new BusinessException($"发出日期不能晚于最早的回收日期（{earliestRecovery.Value:yyyy-MM-dd}）");
            entity.SendOutDate = request.SendOutDate.Value;
        }

        entity.SendQuantity = request.SendQuantity ?? entity.SendQuantity;
        entity.SendWeight = request.SendWeight ?? entity.SendWeight;
        entity.ExpectedReturnDate = request.ExpectedReturnDate ?? entity.ExpectedReturnDate;
        if (request.IsUrgent.HasValue) entity.IsUrgent = request.IsUrgent.Value;
        if (request.Remark != null) entity.Remark = request.Remark;

        // 发出人：只校验启用员工存在性（不做职责硬校验）；null = 不修改
        if (!string.IsNullOrWhiteSpace(request.OperatorName))
        {
            await _operatorNameValidator.EnsureValidOrThrowAsync(request.OperatorName);
            entity.OperatorName = request.OperatorName.Trim();
        }

        // ===== 截止加工位置调整（多工段区间）：null = 保持原值；空串 = 回退单工段（截止 = 起始）=====
        if (request.EndProcessGroupId is > 0 || request.EndSectionName != null || request.EndProcessName != null)
        {
            var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
            var processNameMap = await _processDefService.GetProcessNameMapAsync();
            var batchProcessGroups = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                .ToListAsync();

            var newEndSection = request.EndSectionName == null
                ? entity.EndSectionName
                : (string.IsNullOrWhiteSpace(request.EndSectionName) ? entity.SectionName : request.EndSectionName);
            int newEndPgId;
            if (request.EndProcessGroupId is > 0)
            {
                newEndPgId = request.EndProcessGroupId.Value;
            }
            else if (request.EndSectionName != null && string.IsNullOrWhiteSpace(request.EndSectionName))
            {
                // 清空截止工段 = 回退单工段
                newEndPgId = entity.ProcessGroupId;
            }
            else if (!string.IsNullOrWhiteSpace(request.EndProcessName))
            {
                var byName = batchProcessGroups.Where(pg => pg.ProcessName == request.EndProcessName).ToList();
                if (byName.Count != 1)
                    throw new BusinessException($"截止加工生产模式「{ProcessDisplayText(request.EndProcessName, processNameMap)}」在批次中{(byName.Count == 0 ? "不存在" : "有多条，请指定生产模式")}");
                newEndPgId = byName[0].Id;
            }
            else
            {
                newEndPgId = request.EndSectionName != null ? entity.ProcessGroupId : entity.EndProcessGroupId;
            }

            var rangeErrors = new List<string>();
            var range = BuildSectionRange(batchProcessGroups, entity.ProcessGroupId, entity.SectionName,
                newEndPgId, newEndSection, rangeErrors, "", sectionNameMap, processNameMap);
            if (rangeErrors.Count > 0)
                throw new BusinessException(string.Join("；", rangeErrors));

            var isMultiNew = range!.StartGlobalSequence != range.EndGlobalSequence
                || !string.Equals(range.StartSectionKey, range.EndSectionKey, StringComparison.OrdinalIgnoreCase);
            if (isMultiNew && entity.IsInternal)
                throw new BusinessException("该记录为厂内（虚拟发外），厂内只能单工段，不能改为多工段区间");

            // 档案校验：多工段每个工段均须有档案且非厂内
            if (isMultiNew)
            {
                var profiles = await LoadVendorProfilesAsync();
                var missing = new List<string>();
                var inactive = new List<string>();
                var workshop = new List<string>();
                foreach (var (_, sectionKey) in range.Sections)
                {
                    var p = ResolveProfile(profiles, entity.OutsourceVendor, sectionKey);
                    var cn = SectionDisplayText(sectionKey, sectionNameMap);
                    if (p == null) missing.Add(cn);
                    else if (!p.IsActive) inactive.Add(cn);
                    else if (p.IsWorkshop) workshop.Add(cn);
                }
                if (missing.Count > 0)
                    throw new BusinessException($"委外单位「{entity.OutsourceVendor}」在区间工段（{string.Join("、", missing)}）无档案，请先在委外单位管理建档");
                if (inactive.Count > 0)
                    throw new BusinessException($"委外单位「{entity.OutsourceVendor}」在区间工段（{string.Join("、", inactive)}）档案已停用，无法使用");
                if (workshop.Count > 0)
                    throw new BusinessException("厂内（虚拟发外）只能单工段，多工段请使用外协单位");
            }

            // 重复/重叠校验（排除自身）
            var existing = await _context.SectionOutsources
                .Where(s => s.ProductionBatchId == entity.ProductionBatchId && s.Id != entity.Id)
                .ToListAsync();
            var globalMap = batchProcessGroups.BuildGlobalSectionSequenceMap();
            var overlapErrors = new List<string>();
            ValidateRangeOverlap(
                existing.Select(s => (s.ProcessGroupId, s.SectionName, s.EndProcessGroupId, s.EndSectionName, s.OutsourceVendor, $"Id={s.Id}")),
                globalMap, range, overlapErrors, "", sectionNameMap);
            if (overlapErrors.Count > 0)
                throw new BusinessException(string.Join("；", overlapErrors));

            var dupSame = existing.Any(s =>
                s.ProcessGroupId == range.StartProcessGroupId
                && string.Equals(SectionKeys.ToKey(s.SectionName), range.StartSectionKey, StringComparison.OrdinalIgnoreCase)
                && s.EndProcessGroupId == range.EndProcessGroupId
                && string.Equals(SectionKeys.ToKey(s.EndSectionName), range.EndSectionKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.OutsourceVendor, entity.OutsourceVendor, StringComparison.OrdinalIgnoreCase));
            if (dupSame)
                throw new BusinessException($"区间「{SectionRangeText(range, sectionNameMap)}」在该批次已向委外单位「{entity.OutsourceVendor}」提交过委外，不能重复");

            entity.EndProcessGroupId = range.EndProcessGroupId;
            entity.EndProcessName = range.EndProcessName;
            entity.EndSectionName = range.EndSectionKey;
            entity.EndSequenceNumber = range.EndSequenceNumber;

            // 制造规格 = 产出规格（与新建页 SyncManufacturingSpec 同口径）：单工段取起始生产模式规格，多工段取截止生产模式规格
            var specPgId = isMultiNew ? range.EndProcessGroupId : range.StartProcessGroupId;
            var specPg = batchProcessGroups.FirstOrDefault(pg => pg.Id == specPgId);
            if (specPg != null)
                entity.ManufacturingSpec = specPg.ManufacturingSpec;
        }

        // 厂内判定由委外单位档案驱动（本厂车间 IsWorkshop=厂内）；委外单位被改时须命中档案
        if (request.OutsourceVendor != null)
        {
            var newVendor = request.OutsourceVendor.Trim();
            if (string.IsNullOrWhiteSpace(newVendor))
                throw new BusinessException("委外单位不能为空");
            if (!string.Equals(entity.OutsourceVendor, newVendor, StringComparison.OrdinalIgnoreCase))
            {
                var profiles = await LoadVendorProfilesAsync();
                var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
                var multiNow = IsMultiSection(entity);
                bool newInternal;
                if (multiNow)
                {
                    // 多工段：区间内每个工段均须有该单位档案，且不得是厂内车间
                    var missing = new List<string>();
                    var inactive = new List<string>();
                    var workshop = new List<string>();
                    var batchPgs = await _context.ProcessGroups
                        .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                        .ToListAsync();
                    var globalMap = batchPgs.BuildGlobalSectionSequenceMap();
                    var sRange = globalMap.GetGlobalSectionSequence(entity.ProcessGroupId, entity.SectionName);
                    var eRange = globalMap.GetGlobalSectionSequence(entity.EndProcessGroupId, entity.EndSectionName);
                    var rangeKeys = (sRange.HasValue && eRange.HasValue)
                        ? globalMap.Where(kv => kv.Value >= sRange.Value && kv.Value <= eRange.Value)
                            .OrderBy(kv => kv.Value).Select(kv => kv.Key.SectionKey).ToList()
                        : new List<string> { entity.SectionName, entity.EndSectionName };
                    foreach (var key in rangeKeys.Distinct())
                    {
                        var p = ResolveProfile(profiles, newVendor, key);
                        var cn = SectionDisplayText(key, sectionNameMap);
                        if (p == null) missing.Add(cn);
                        else if (!p.IsActive) inactive.Add(cn);
                        else if (p.IsWorkshop) workshop.Add(cn);
                    }
                    if (missing.Count > 0)
                        throw new BusinessException($"委外单位「{newVendor}」在区间工段（{string.Join("、", missing)}）无档案，请先在委外单位管理建档");
                    if (inactive.Count > 0)
                        throw new BusinessException($"委外单位「{newVendor}」在区间工段（{string.Join("、", inactive)}）档案已停用，无法使用");
                    if (workshop.Count > 0)
                        throw new BusinessException("厂内（虚拟发外）只能单工段，多工段请使用外协单位");
                    newInternal = false;
                }
                else
                {
                    var profile = ResolveProfile(profiles, newVendor, entity.SectionName);
                    if (profile == null)
                        throw new BusinessException($"委外单位「{newVendor}」在工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」无档案，请先在委外单位管理建档");
                    if (!profile.IsActive)
                        throw new BusinessException($"委外单位「{newVendor}」在工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」档案已停用，无法使用");
                    newInternal = profile.IsWorkshop;
                }

                // 委外单位是唯一键（同批次+同起止区间+同委外单位）的一部分：改单位后不得与既有记录撞键
                // 工段列在库内可能存 Key 或中文，SectionKeys.ToKey 不能进 IQueryable → 取出后内存归一比较
                var sameRangeRows = await _context.SectionOutsources
                    .Where(s => s.Id != entity.Id
                        && s.ProductionBatchId == entity.ProductionBatchId
                        && s.ProcessGroupId == entity.ProcessGroupId
                        && s.EndProcessGroupId == entity.EndProcessGroupId
                        && s.OutsourceVendor == newVendor)
                    .Select(s => new { s.SectionName, s.EndSectionName })
                    .ToListAsync();
                var dupVendor = sameRangeRows.Any(s =>
                    string.Equals(SectionKeys.ToKey(s.SectionName), SectionKeys.ToKey(entity.SectionName), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(SectionKeys.ToKey(s.EndSectionName), SectionKeys.ToKey(entity.EndSectionName), StringComparison.OrdinalIgnoreCase));
                if (dupVendor)
                {
                    var rangeLabel = multiNow
                        ? $"{SectionDisplayText(entity.SectionName, sectionNameMap)} → {SectionDisplayText(entity.EndSectionName, sectionNameMap)}"
                        : SectionDisplayText(entity.SectionName, sectionNameMap);
                    throw new BusinessException($"区间「{rangeLabel}」在该批次已向委外单位「{newVendor}」提交过委外，不能重复");
                }
                if (newInternal != entity.IsInternal)
                {
                    if (newInternal)
                    {
                        // 厂内（虚拟发外）可挂任意工段；仅要求尚无回收记录
                        var hasRecovery = await _context.OutsourceRecoveries.AnyAsync(r => r.SectionOutsourceId == entity.Id);
                        if (hasRecovery)
                            throw new BusinessException("该委外已有回收记录，不能改为厂内（虚拟发外）");
                        entity.Status = SectionOutsourceStatus.Virtual;
                    }
                    else
                    {
                        entity.Status = SectionOutsourceStatus.PendingRecovery;
                    }
                }
                entity.OutsourceVendor = newVendor;
                entity.IsInternal = newInternal;
            }
        }

        // 外协委外与本厂生产记录互斥（厂内虚拟发外只作位置标记，允许并存）：
        // 最终形态为外协时，区间内任一工段已有本厂生产记录 → 禁止保存
        if (!entity.IsInternal)
        {
            var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
            var conflictBatchPgs = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                .ToListAsync();
            var coveredSections = ResolveCoveredSections(
                conflictBatchPgs, entity.ProcessGroupId, entity.SectionName,
                entity.EndProcessGroupId, entity.EndSectionName);
            var inspectionSection = FindInspectionSection(coveredSections, sectionNameMap);
            if (inspectionSection != null)
                throw new BusinessException($"工段「{inspectionSection}」属于检验项（3检验/4检验备用），不能保留为外协委外；请在检验模块登记");

            var conflictSection = await FindLocalRecordConflictAsync(
                entity.ProductionBatchId, entity.ProcessGroupId, entity.SectionName,
                entity.EndProcessGroupId, entity.EndSectionName, conflictBatchPgs, sectionNameMap);
            if (conflictSection != null)
                throw new BusinessException($"工段「{conflictSection}」在该批次该生产模式已有本厂生产记录，不能保留外协委外登记；如确需外协，请先删除生产记录");
        }

        // 计价联动：厂内（本厂车间）无价清空；厂外保持手填单价并按取量自动算总价（手填优先）
        if (entity.IsInternal)
        {
            entity.PricingUnit = null;
            entity.UnitPrice = null;
            entity.TotalAmount = null;
        }
        else
        {
            if (request.PricingUnit.HasValue) entity.PricingUnit = request.PricingUnit.Value;
            else entity.PricingUnit ??= MaterialPricingDefaults.DefaultPricingUnit;
            if (request.UnitPrice.HasValue) entity.UnitPrice = request.UnitPrice.Value;
            var unit = entity.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
            entity.TotalAmount = request.TotalAmount
                ?? MaterialPricingDefaults.ComputeTotal(unit, entity.UnitPrice, entity.SendWeight, entity.SendQuantity, null);
        }

        // 重算产品状态（产类）：与生产记录行为一致，更新时基于批次最新信息刷新
        if (entity.ProductionBatch != null)
        {
            var processGroups = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                .ToListAsync();

            // 语义A：更新时重对齐序号 = 工段步骤号（生产模式编辑后纠正漂移；工段不在生产模式时保留原值）
            var osPg = processGroups.FirstOrDefault(pg => pg.Id == entity.ProcessGroupId);
            if (osPg != null)
            {
                var osSeq = osPg.GetSectionSequence(entity.SectionName);
                if (osSeq.HasValue)
                    entity.SequenceNumber = osSeq.Value;
            }

            var osEndPg = processGroups.FirstOrDefault(pg => pg.Id == entity.EndProcessGroupId);
            if (osEndPg != null)
            {
                var osEndSeq = osEndPg.GetSectionSequence(entity.EndSectionName);
                if (osEndSeq.HasValue)
                    entity.EndSequenceNumber = osEndSeq.Value;
            }

            entity.ProductStatus = ProductStatusHelper.Calculate(
                entity.ProcessName, entity.ManufacturingSpec, entity.ProductionBatch.ManufacturingItem, processGroups, entity.ProductionBatch.Specification);
        }

        await _context.SaveChangesAsync();

        {
            var changes = new List<string>();
            if (oldSendOutDate != entity.SendOutDate)
                changes.Add($"发出日期: {oldSendOutDate:yyyy-MM-dd} → {entity.SendOutDate:yyyy-MM-dd}");
            if (oldSendQuantity != entity.SendQuantity)
                changes.Add($"发出数量: {oldSendQuantity} → {entity.SendQuantity}");
            if (oldSendWeight != entity.SendWeight)
                changes.Add($"发出重量: {oldSendWeight:0.#} → {entity.SendWeight:0.#}");
            if (oldExpectedReturnDate != entity.ExpectedReturnDate)
                changes.Add($"预计返回日期: {oldExpectedReturnDate:yyyy-MM-dd} → {entity.ExpectedReturnDate:yyyy-MM-dd}");
            if (oldIsUrgent != entity.IsUrgent)
                changes.Add($"是否加急: {oldIsUrgent} → {entity.IsUrgent}");
            if (oldRemark != entity.Remark)
                changes.Add($"备注: {oldRemark} → {entity.Remark}");
            if (oldOperatorName != entity.OperatorName)
                changes.Add($"发出人: {oldOperatorName} → {entity.OperatorName}");
            if (!string.Equals(oldOutsourceVendor, entity.OutsourceVendor, StringComparison.OrdinalIgnoreCase))
                changes.Add($"委外单位: {oldOutsourceVendor} → {entity.OutsourceVendor}");
            if (oldProcessGroupId != entity.ProcessGroupId
                || oldEndProcessGroupId != entity.EndProcessGroupId
                || !string.Equals(SectionKeys.ToKey(oldSectionName), SectionKeys.ToKey(entity.SectionName), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(SectionKeys.ToKey(oldEndSectionName), SectionKeys.ToKey(entity.EndSectionName), StringComparison.OrdinalIgnoreCase))
            {
                changes.Add($"工段区间: {SectionDisplayText(oldSectionName, null)} → {SectionDisplayText(oldEndSectionName, null)} ⇒ {SectionDisplayText(entity.SectionName, null)} → {SectionDisplayText(entity.EndSectionName, null)}");
            }
            if (!string.Equals(oldManufacturingSpec, entity.ManufacturingSpec, StringComparison.Ordinal))
                changes.Add($"制造规格: {oldManufacturingSpec} → {entity.ManufacturingSpec}");
            if (!string.Equals(oldOutsourceSpec, entity.OutsourceSpec, StringComparison.Ordinal))
                changes.Add($"委外规格: {oldOutsourceSpec} → {entity.OutsourceSpec}");
            if (oldPricingUnit != entity.PricingUnit)
                changes.Add($"计价单位: {oldPricingUnit} → {entity.PricingUnit}");
            if (oldUnitPrice != entity.UnitPrice)
                changes.Add($"单价: {oldUnitPrice} → {entity.UnitPrice}");
            if (oldTotalAmount != entity.TotalAmount)
                changes.Add($"总金额: {oldTotalAmount} → {entity.TotalAmount}");

            if (changes.Count > 0)
            {
                await LogOperationAsync("SectionOutsource", entity.Id, "变更",
                    $"生产批号={entity.ProductionBatchNo}；" + string.Join("；", changes),
                    entity.ProductionBatchNo);
            }
        }

        // 发出重量/单位变更后重算回收状态，再刷新批次跟踪字段（先状态、后跟踪，顺序不可颠倒）
        await UpdateOutsourceStatusByWeightAsync(entity);
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        _logger.LogInformation("更新工段委外 (Id={Id})", id);

        return ToDto(entity, entity.ProductionBatch?.ProductionBatchNo ?? "");
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.SectionOutsources
            .Include(s => s.OutsourceRecoveries)
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new BusinessException("工段委外记录不存在");

        if (entity.OutsourceRecoveries.Count > 0)
            throw new BusinessException("该委外已有回收记录，无法删除");

        var batchId = entity.ProductionBatchId;
        _context.SectionOutsources.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync("SectionOutsource", id, "删除",
            $"生产批号={entity.ProductionBatchNo}；工段={SectionRangeTextOf(entity, null)}；生产模式={entity.ProcessName}；委外单位={entity.OutsourceVendor}；发出数量={entity.SendQuantity}；发出重量={entity.SendWeight:0.#}；发出日期={entity.SendOutDate:yyyy-MM-dd}；发出人={entity.OperatorName}",
            entity.ProductionBatchNo);

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batchId);

        _logger.LogInformation("删除工段委外 (Id={Id})", id);
    }

    // ========== 委外回收 ==========

    public async Task<PagedResult<OutsourceRecoveryDto>> GetRecoveriesPagedAsync(QueryParams query)
    {
        var queryable = _context.OutsourceRecoveries
            .AsNoTracking()
            .Include(r => r.SectionOutsource)
                .ThenInclude(s => s.ProductionBatch)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.SectionOutsource.OutsourceVendor.Contains(kw) ||
                r.SectionOutsource.ProcessName.Contains(kw) ||
                r.SectionOutsource.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (r.OperatorName != null && r.OperatorName.Contains(kw)) ||
                (r.Remark != null && r.Remark.Contains(kw)) ||
                (r.SectionOutsource.SectionName != null && r.SectionOutsource.SectionName.Contains(kw)) ||
                (r.SectionOutsource.EndProcessName != null && r.SectionOutsource.EndProcessName.Contains(kw)) ||
                (r.SectionOutsource.EndSectionName != null && r.SectionOutsource.EndSectionName.Contains(kw)) ||
                (r.SectionOutsource.OutsourceSpec != null && r.SectionOutsource.OutsourceSpec.Contains(kw)) ||
                (r.SectionOutsource.ManufacturingSpec != null && r.SectionOutsource.ManufacturingSpec.Contains(kw)) ||
                (r.SectionOutsource.TagNo != null && r.SectionOutsource.TagNo.Contains(kw)) ||
                (r.SectionOutsource.PlantGrade != null && r.SectionOutsource.PlantGrade.Contains(kw)));
        }

        // 回收日期范围筛选
        if (query.RecoveryDateFrom.HasValue)
        {
            var from = query.RecoveryDateFrom.Value.Date;
            queryable = queryable.Where(r => r.RecoveryDate >= from);
        }
        if (query.RecoveryDateTo.HasValue)
        {
            var to = query.RecoveryDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(r => r.RecoveryDate < to);
        }

        // 处理导航属性筛选（OutsourceRecovery 实体无这些属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo != null
                    && batchNoFilter.Values.Contains(r.SectionOutsource.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var vendorFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("OutsourceVendor", StringComparison.OrdinalIgnoreCase));
            if (vendorFilter != null && vendorFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.OutsourceVendor != null
                    && vendorFilter.Values.Contains(r.SectionOutsource.OutsourceVendor));
                query.Filters.Remove(vendorFilter);
            }

            // 回收列表「生产模式/工段」列一律取截止加工位置（与回收归行口径一致）
            var processFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProcessName", StringComparison.OrdinalIgnoreCase));
            if (processFilter != null && processFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => processFilter.Values.Contains(r.SectionOutsource.EndProcessName));
                query.Filters.Remove(processFilter);
            }

            var sectionFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SectionName", StringComparison.OrdinalIgnoreCase));
            if (sectionFilter != null && sectionFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.EndSectionName != null
                    && sectionFilter.Values.Contains(r.SectionOutsource.EndSectionName));
                query.Filters.Remove(sectionFilter);
            }

            var mfgSpecFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ManufacturingSpec", StringComparison.OrdinalIgnoreCase));
            if (mfgSpecFilter != null && mfgSpecFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.ManufacturingSpec != null
                    && mfgSpecFilter.Values.Contains(r.SectionOutsource.ManufacturingSpec));
                query.Filters.Remove(mfgSpecFilter);
            }

            var outsourceSpecFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("OutsourceSpec", StringComparison.OrdinalIgnoreCase));
            if (outsourceSpecFilter != null && outsourceSpecFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.OutsourceSpec != null
                    && outsourceSpecFilter.Values.Contains(r.SectionOutsource.OutsourceSpec));
                query.Filters.Remove(outsourceSpecFilter);
            }

            var tagNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("TagNo", StringComparison.OrdinalIgnoreCase));
            if (tagNoFilter != null && tagNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.TagNo != null
                    && tagNoFilter.Values.Contains(r.SectionOutsource.TagNo));
                query.Filters.Remove(tagNoFilter);
            }

            var plantGradeFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("PlantGrade", StringComparison.OrdinalIgnoreCase));
            if (plantGradeFilter != null && plantGradeFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.PlantGrade != null
                    && plantGradeFilter.Values.Contains(r.SectionOutsource.PlantGrade));
                query.Filters.Remove(plantGradeFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("recoverydate", false) => queryable.OrderBy(r => r.RecoveryDate),
            ("recoverydate", true) => queryable.OrderByDescending(r => r.RecoveryDate),
            ("recoveryquantity", false) => queryable.OrderBy(r => r.RecoveryQuantity ?? 0),
            ("recoveryquantity", true) => queryable.OrderByDescending(r => r.RecoveryQuantity ?? 0),
            ("recoveryweight", false) => queryable.OrderBy(r => r.RecoveryWeight ?? 0),
            ("recoveryweight", true) => queryable.OrderByDescending(r => r.RecoveryWeight ?? 0),
            ("unprocessedquantity", false) => queryable.OrderBy(r => r.UnprocessedQuantity ?? 0),
            ("unprocessedquantity", true) => queryable.OrderByDescending(r => r.UnprocessedQuantity ?? 0),
            ("unprocessedweight", false) => queryable.OrderBy(r => r.UnprocessedWeight ?? 0),
            ("unprocessedweight", true) => queryable.OrderByDescending(r => r.UnprocessedWeight ?? 0),
            ("operatorname", false) => queryable.OrderBy(r => r.OperatorName ?? ""),
            ("operatorname", true) => queryable.OrderByDescending(r => r.OperatorName ?? ""),
            ("remark", false) => queryable.OrderBy(r => r.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(r => r.Remark ?? ""),
            ("productionbatchno", false) => queryable.OrderBy(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo),
            ("outsourcevendor", false) => queryable.OrderBy(r => r.SectionOutsource.OutsourceVendor),
            ("outsourcevendor", true) => queryable.OrderByDescending(r => r.SectionOutsource.OutsourceVendor),
            // 「生产模式/工段」排序取截止加工位置（与列表展示口径一致）
            ("processname", false) => queryable.OrderBy(r => r.SectionOutsource.EndProcessName),
            ("processname", true) => queryable.OrderByDescending(r => r.SectionOutsource.EndProcessName),
            ("sectionname", false) => queryable.OrderBy(r => r.SectionOutsource.EndSectionName),
            ("sectionname", true) => queryable.OrderByDescending(r => r.SectionOutsource.EndSectionName),
            ("endprocessname", false) => queryable.OrderBy(r => r.SectionOutsource.EndProcessName),
            ("endprocessname", true) => queryable.OrderByDescending(r => r.SectionOutsource.EndProcessName),
            ("endsectionname", false) => queryable.OrderBy(r => r.SectionOutsource.EndSectionName),
            ("endsectionname", true) => queryable.OrderByDescending(r => r.SectionOutsource.EndSectionName),
            ("endsequencenumber", false) => queryable.OrderBy(r => r.SectionOutsource.EndSequenceNumber),
            ("endsequencenumber", true) => queryable.OrderByDescending(r => r.SectionOutsource.EndSequenceNumber),
            ("manufacturingspec", false) => queryable.OrderBy(r => r.SectionOutsource.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(r => r.SectionOutsource.ManufacturingSpec ?? ""),
            ("outsourcespec", false) => queryable.OrderBy(r => r.SectionOutsource.OutsourceSpec ?? ""),
            ("outsourcespec", true) => queryable.OrderByDescending(r => r.SectionOutsource.OutsourceSpec ?? ""),
            ("tagno", false) => queryable.OrderBy(r => r.SectionOutsource.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(r => r.SectionOutsource.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(r => r.SectionOutsource.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(r => r.SectionOutsource.PlantGrade ?? ""),
            ("sendquantity", false) => queryable.OrderBy(r => r.SectionOutsource.SendQuantity ?? 0),
            ("sendquantity", true) => queryable.OrderByDescending(r => r.SectionOutsource.SendQuantity ?? 0),
            ("sendweight", false) => queryable.OrderBy(r => r.SectionOutsource.SendWeight ?? 0),
            ("sendweight", true) => queryable.OrderByDescending(r => r.SectionOutsource.SendWeight ?? 0),
            ("datasource", false) => queryable.OrderBy(r => r.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(r => r.DataSource ?? ""),
            _ => query.IsDescending
                ? queryable.OrderByDescending(r => r.CreatedTime)
                : queryable.OrderBy(r => r.CreatedTime)
        };

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(r => new OutsourceRecoveryDto
            {
                Id = r.Id,
                SectionOutsourceId = r.SectionOutsourceId,
                RecoveryDate = r.RecoveryDate,
                RecoveryQuantity = r.RecoveryQuantity,
                RecoveryWeight = r.RecoveryWeight,
                UnprocessedQuantity = r.UnprocessedQuantity,
                UnprocessedWeight = r.UnprocessedWeight,
                OperatorName = r.OperatorName,
                Remark = r.Remark,
                DataSource = r.DataSource,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime,
                ProductionBatchId = r.SectionOutsource.ProductionBatchId,
                ProductionBatchNo = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
                OutsourceVendor = r.SectionOutsource.OutsourceVendor,
                ProcessName = r.SectionOutsource.EndProcessName,
                SectionName = r.SectionOutsource.EndSectionName,
                StartProcessName = r.SectionOutsource.ProcessName,
                StartSectionName = r.SectionOutsource.SectionName,
                ManufacturingSpec = r.SectionOutsource.ManufacturingSpec,
                OutsourceSpec = r.SectionOutsource.OutsourceSpec,
                SendQuantity = r.SectionOutsource.SendQuantity,
                SendWeight = r.SectionOutsource.SendWeight,
                TagNo = r.SectionOutsource.TagNo,
                PlantGrade = r.SectionOutsource.PlantGrade
            })
            .ToListAsync();

        return new PagedResult<OutsourceRecoveryDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<OutsourceRecoveryDto> CreateRecoveryAsync(CreateOutsourceRecoveryRequest request)
    {
        var outsource = await _context.SectionOutsources.FindAsync(request.SectionOutsourceId)
            ?? throw new BusinessException("工段委外记录不存在");

        // 已回收重量（不含本次）—— 正常 + 非正常
        var existingWeight = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == request.SectionOutsourceId)
            .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));

        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        ValidateRecovery(outsource, request.RecoveryDate, request.RecoveryWeight, request.UnprocessedWeight,
            existingWeight, overRatio, "", recoveryErrors);
        if (recoveryErrors.Count > 0)
            throw new BusinessException(string.Join("；", recoveryErrors));

        // 回收人：必填 + 必须命中启用员工（不做职责硬校验）
        if (string.IsNullOrWhiteSpace(request.OperatorName))
            throw new BusinessException("回收人不能为空");
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.OperatorName, roleLabel: "回收人");

        var entity = new OutsourceRecovery
        {
            SectionOutsourceId = request.SectionOutsourceId,
            RecoveryDate = request.RecoveryDate,
            RecoveryQuantity = request.RecoveryQuantity,
            RecoveryWeight = request.RecoveryWeight,
            UnprocessedQuantity = request.UnprocessedQuantity,
            UnprocessedWeight = request.UnprocessedWeight,
            OperatorName = request.OperatorName,
            Remark = request.Remark,
            DataSource = request.DataSource ?? "MANUAL"
        };

        _context.OutsourceRecoveries.Add(entity);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带回收人字段，创建不记录，仅记录变更/删除

        // 按重量阈值（SubcontractThreshold/OutsourceRecoveryRatio，默认 97%）更新委外状态
        await UpdateOutsourceStatusByWeightAsync(outsource);

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);

        _logger.LogInformation("创建委外回收 (SectionOutsourceId={Id})", request.SectionOutsourceId);

        return new OutsourceRecoveryDto
        {
            Id = entity.Id,
            SectionOutsourceId = entity.SectionOutsourceId,
            RecoveryDate = entity.RecoveryDate,
            RecoveryQuantity = entity.RecoveryQuantity,
            RecoveryWeight = entity.RecoveryWeight,
            UnprocessedQuantity = entity.UnprocessedQuantity,
            UnprocessedWeight = entity.UnprocessedWeight,
            OperatorName = entity.OperatorName,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            ProductionBatchId = outsource.ProductionBatchId,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<List<OutsourceRecoveryDto>> BatchCreateRecoveriesAsync(List<CreateOutsourceRecoveryRequest> requests)
    {
        if (requests.Count == 0)
            return new List<OutsourceRecoveryDto>();

        // 预加载所有涉及的委外记录
        var outsourceIds = requests.Select(r => r.SectionOutsourceId).Distinct().ToList();
        var outsourceLookup = await _context.SectionOutsources
            .Where(s => outsourceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id);

        foreach (var id in outsourceIds)
        {
            if (!outsourceLookup.ContainsKey(id))
                throw new BusinessException($"工段委外记录不存在: {id}");
        }

        // 预查询：已存在的委外回收记录（用于重复校验 + 回收总重量计算）
        var existingRecoveries = await _context.OutsourceRecoveries
            .Where(r => outsourceIds.Contains(r.SectionOutsourceId))
            .ToListAsync();
        // 已回收重量口径 = 正常回收 + 非正常回收（与状态机 1519/1564 行一致，杜绝两处口径漂移）
        var existingWeightByOutsource = existingRecoveries
            .GroupBy(r => r.SectionOutsourceId)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m)));

        // 批量校验
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        // 回收人存在性校验用（只校验启用员工存在性，不做职责硬校验；预先加载一次避免逐行查库）
        var activeEmployees = await _operatorNameValidator.LoadActiveAsync();
        // 跟踪本次提交中已累积的回收重量（用于同批次多行累计校验）
        var pendingWeightByOutsource = new Dictionary<int, decimal>();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var outsource = outsourceLookup[request.SectionOutsourceId];

            var rowPrefix = $"第{i + 1}行：";
            var existingWeight = existingWeightByOutsource.GetValueOrDefault(request.SectionOutsourceId, 0m);
            var pendingWeight = pendingWeightByOutsource.GetValueOrDefault(request.SectionOutsourceId, 0m);

            // 1) 日期/重量/负数/早于发出日期/累计超发 —— 与单条创建、更新三路径共用同一规则
            ValidateRecovery(outsource, request.RecoveryDate, request.RecoveryWeight, request.UnprocessedWeight,
                existingWeight + pendingWeight, overRatio, rowPrefix, recoveryErrors);

            // 2) 重复校验：同委外记录 + 同回收日期 → 重复
            var dup = existingRecoveries.Any(r =>
                r.SectionOutsourceId == request.SectionOutsourceId &&
                r.RecoveryDate.Date == request.RecoveryDate.Date);
            if (dup)
                recoveryErrors.Add($"{rowPrefix}该委外记录在 {request.RecoveryDate:yyyy-MM-dd} 已存在回收记录，不能重复创建");

            // 2.1) 回收人必填且必须命中启用员工表（只校验存在性，不做职责硬校验）
            if (string.IsNullOrWhiteSpace(request.OperatorName))
            {
                recoveryErrors.Add($"{rowPrefix}回收人不能为空");
            }
            else
            {
                var unmatched = OperatorNameHelper.FindUnmatched(activeEmployees, request.OperatorName);
                if (unmatched.Count > 0)
                    recoveryErrors.Add($"{rowPrefix}回收人「{string.Join("、", unmatched)}」不在启用员工表中，请选择有效回收人");
            }

            // 3) 累积本次提交内的重量（正常 + 非正常），供同一委外记录的多行累计校验
            if (request.RecoveryWeight is > 0)
                pendingWeightByOutsource[request.SectionOutsourceId] =
                    pendingWeight + request.RecoveryWeight.Value + (request.UnprocessedWeight ?? 0m);
        }
        if (recoveryErrors.Any())
            throw new BusinessException(string.Join("；", recoveryErrors));

        var entities = new List<OutsourceRecovery>();
        foreach (var request in requests)
        {
            entities.Add(new OutsourceRecovery
            {
                SectionOutsourceId = request.SectionOutsourceId,
                RecoveryDate = request.RecoveryDate,
                RecoveryQuantity = request.RecoveryQuantity,
                RecoveryWeight = request.RecoveryWeight,
                UnprocessedQuantity = request.UnprocessedQuantity,
                UnprocessedWeight = request.UnprocessedWeight,
                OperatorName = request.OperatorName,
                Remark = request.Remark,
                DataSource = request.DataSource ?? "MANUAL"
            });
        }

        _context.OutsourceRecoveries.AddRange(entities);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带回收人字段，创建不记录，仅记录变更/删除

        // 批量更新委外状态（单次查询 + 单次 SaveChangesAsync）
        var modifiedOutsourceIds = requests.Select(r => r.SectionOutsourceId).Distinct().ToList();
        var affectedOutsources = modifiedOutsourceIds.Select(oid => outsourceLookup[oid]).ToList();
        var batchIds = new HashSet<int>(affectedOutsources.Select(o => o.ProductionBatchId));

        await BatchUpdateOutsourceStatusByWeightAsync(affectedOutsources);

        // 批量刷新跟踪字段
        await _productionRecordService.BatchUpdateBatchTrackingAsync(batchIds);

        _logger.LogInformation("批量创建委外回收 {Count} 条，涉及 {BatchCount} 个批次",
            entities.Count, batchIds.Count);

        return entities.Select(e => new OutsourceRecoveryDto
        {
            Id = e.Id,
            SectionOutsourceId = e.SectionOutsourceId,
            RecoveryDate = e.RecoveryDate,
            RecoveryQuantity = e.RecoveryQuantity,
            RecoveryWeight = e.RecoveryWeight,
            UnprocessedQuantity = e.UnprocessedQuantity,
            UnprocessedWeight = e.UnprocessedWeight,
            OperatorName = e.OperatorName,
            Remark = e.Remark,
            DataSource = e.DataSource,
            ProductionBatchId = outsourceLookup[e.SectionOutsourceId].ProductionBatchId,
            CreatedTime = e.CreatedTime
        }).ToList();
    }

    public async Task<OutsourceRecoveryDto> UpdateRecoveryAsync(int id, UpdateOutsourceRecoveryRequest request)
    {
        var entity = await _context.OutsourceRecoveries.FindAsync(id)
            ?? throw new BusinessException($"委外回收记录不存在 (Id={id})");
        var outsource = await _context.SectionOutsources.FindAsync(entity.SectionOutsourceId)
            ?? throw new BusinessException($"工段委外记录不存在 (Id={entity.SectionOutsourceId})");

        // 合并后的最终值（request 中 null 表示「不修改」）
        var recoveryDate = request.RecoveryDate ?? entity.RecoveryDate;
        var recoveryWeight = request.RecoveryWeight ?? entity.RecoveryWeight;
        var unprocessedWeight = request.UnprocessedWeight ?? entity.UnprocessedWeight;

        // 其它回收记录的已回收重量（排除本行，避免把自身旧值重复计入）
        var otherWeight = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == entity.SectionOutsourceId && r.Id != id)
            .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));

        // 与单条创建、批量创建共用同一套校验规则
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        ValidateRecovery(outsource, recoveryDate, recoveryWeight, unprocessedWeight,
            otherWeight, overRatio, "", recoveryErrors);
        if (recoveryErrors.Count > 0)
            throw new BusinessException(string.Join("；", recoveryErrors));

        // 同委外记录 + 同回收日期去重（排除本行）
        var dup = await _context.OutsourceRecoveries.AnyAsync(r =>
            r.SectionOutsourceId == entity.SectionOutsourceId &&
            r.Id != id &&
            r.RecoveryDate.Date == recoveryDate.Date);
        if (dup)
            throw new BusinessException($"该委外记录在 {recoveryDate:yyyy-MM-dd} 已存在回收记录，不能重复");

        // 回收人：只校验启用员工存在性（不做职责硬校验）
        if (!string.IsNullOrWhiteSpace(request.OperatorName))
            await _operatorNameValidator.EnsureValidOrThrowAsync(request.OperatorName);

        // 操作日志：覆写前捕获旧值
        var oldRecoveryDate = entity.RecoveryDate;
        var oldRecoveryQuantity = entity.RecoveryQuantity;
        var oldRecoveryWeight = entity.RecoveryWeight;
        var oldUnprocessedQuantity = entity.UnprocessedQuantity;
        var oldUnprocessedWeight = entity.UnprocessedWeight;
        var oldOperatorName = entity.OperatorName;
        var oldRemark = entity.Remark;

        entity.RecoveryDate = recoveryDate;
        entity.RecoveryQuantity = request.RecoveryQuantity ?? entity.RecoveryQuantity;
        entity.RecoveryWeight = recoveryWeight;
        entity.UnprocessedQuantity = request.UnprocessedQuantity ?? entity.UnprocessedQuantity;
        entity.UnprocessedWeight = unprocessedWeight;
        if (request.OperatorName != null) entity.OperatorName = request.OperatorName;
        if (request.Remark != null) entity.Remark = request.Remark;

        await _context.SaveChangesAsync();

        {
            var changes = new List<string>();
            if (oldRecoveryDate != entity.RecoveryDate)
                changes.Add($"回收日期: {oldRecoveryDate:yyyy-MM-dd} → {entity.RecoveryDate:yyyy-MM-dd}");
            if (oldRecoveryQuantity != entity.RecoveryQuantity)
                changes.Add($"回收数量: {oldRecoveryQuantity} → {entity.RecoveryQuantity}");
            if (oldRecoveryWeight != entity.RecoveryWeight)
                changes.Add($"回收重量: {oldRecoveryWeight:0.#} → {entity.RecoveryWeight:0.#}");
            if (oldUnprocessedQuantity != entity.UnprocessedQuantity)
                changes.Add($"非正常数量: {oldUnprocessedQuantity} → {entity.UnprocessedQuantity}");
            if (oldUnprocessedWeight != entity.UnprocessedWeight)
                changes.Add($"非正常重量: {oldUnprocessedWeight:0.#} → {entity.UnprocessedWeight:0.#}");
            if (oldOperatorName != entity.OperatorName)
                changes.Add($"回收人: {oldOperatorName} → {entity.OperatorName}");
            if (oldRemark != entity.Remark)
                changes.Add($"备注: {oldRemark} → {entity.Remark}");

            if (changes.Count > 0)
            {
                await LogOperationAsync("OutsourceRecovery", entity.Id, "变更",
                    $"生产批号={outsource.ProductionBatchNo}；" + string.Join("；", changes),
                    outsource.ProductionBatchNo);
            }
        }

        // 重新计算委外状态
        await UpdateOutsourceStatusByWeightAsync(outsource);
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);

        return new OutsourceRecoveryDto
        {
            Id = entity.Id,
            SectionOutsourceId = entity.SectionOutsourceId,
            RecoveryDate = entity.RecoveryDate,
            RecoveryQuantity = entity.RecoveryQuantity,
            RecoveryWeight = entity.RecoveryWeight,
            UnprocessedQuantity = entity.UnprocessedQuantity,
            UnprocessedWeight = entity.UnprocessedWeight,
            OperatorName = entity.OperatorName,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            ProductionBatchId = outsource.ProductionBatchId,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task DeleteRecoveryAsync(int id)
    {
        var entity = await _context.OutsourceRecoveries.FindAsync(id)
            ?? throw new BusinessException("委外回收记录不存在");

        var outsourceId = entity.SectionOutsourceId;
        _context.OutsourceRecoveries.Remove(entity);
        await _context.SaveChangesAsync();

        // 重新计算委外状态
        var outsource = await _context.SectionOutsources.FindAsync(outsourceId);
        if (outsource != null)
        {
            await LogOperationAsync("OutsourceRecovery", id, "删除",
                $"生产批号={outsource.ProductionBatchNo}；工段={SectionRangeTextOf(outsource, null)}；委外单位={outsource.OutsourceVendor}；回收日期={entity.RecoveryDate:yyyy-MM-dd}；回收数量={entity.RecoveryQuantity}；回收重量={entity.RecoveryWeight:0.#}；非正常数量={entity.UnprocessedQuantity}；非正常重量={entity.UnprocessedWeight:0.#}；回收人={entity.OperatorName}",
                outsource.ProductionBatchNo);

            await UpdateOutsourceStatusByWeightAsync(outsource);
            await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);
        }

        _logger.LogInformation("删除委外回收 (Id={Id})", id);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的委外数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var sgWorkOrders = await StandardGradeResolver.LoadWorkOrderGradesAsync(_context, items.Select(s => s.ProductionBatch.WorkOrderNo));
        var sgByItemId = items.ToDictionary(
            s => s.Id,
            s => StandardGradeResolver.Resolve(s.ProductionBatch.WorkOrderNo, s.PlantGrade, sgWorkOrders, sgLookup) ?? "");
        var data = items.Select(s => new Dictionary<string, object>
        {
            ["ProductionBatchNo"] = s.ProductionBatch.ProductionBatchNo,
            ["WorkOrderNo"] = s.ProductionBatch.WorkOrderNo ?? "",
            ["SalesOrderNo"] = s.ProductionBatch.SalesOrderNo ?? "",
            ["ProcessName"] = ProcessDisplayText(s.EndProcessName, processNameMap),
            ["EndProcessName"] = IsMultiSection(s) ? ProcessDisplayText(s.EndProcessName, processNameMap) : "",
            ["ManufacturingSpec"] = s.ManufacturingSpec ?? "",
            ["SectionName"] = SectionRangeTextOf(s, sectionNameMap),
            ["EndSectionName"] = IsMultiSection(s) ? SectionDisplayText(s.EndSectionName, sectionNameMap) : "",
            ["SequenceNumber"] = s.SequenceNumber,
            ["OutsourceVendor"] = s.OutsourceVendor,
            ["OperatorName"] = s.OperatorName ?? "",
            ["IsInternal"] = s.IsInternal ? "是" : "否",
            ["SendOutDate"] = s.SendOutDate.ToString("yyyy-MM-dd"),
            ["SendQuantity"] = (object)(s.SendQuantity ?? (object?)DBNull.Value)!,
            ["SendWeight"] = (object)(s.SendWeight ?? (object?)DBNull.Value)!,
            ["PricingUnit"] = s.PricingUnit.HasValue ? EnumHelper.GetDisplayName(s.PricingUnit.Value) : "",
            ["UnitPrice"] = (object)(s.UnitPrice ?? (object?)DBNull.Value)!,
            ["TotalAmount"] = (object)(s.TotalAmount ?? (object?)DBNull.Value)!,
            ["Status"] = EnumHelper.GetDisplayName(s.Status),
            ["TagNo"] = s.TagNo ?? "",
            ["StandardGrade"] = sgByItemId[s.Id],
            ["PlantGrade"] = s.PlantGrade ?? "",
            ["OutsourceSpec"] = s.OutsourceSpec ?? "",
            ["ExpectedReturnDate"] = s.ExpectedReturnDate?.ToString("yyyy-MM-dd") ?? "",
            ["IsUrgent"] = s.IsUrgent ? "是" : "否",
            ["Remark"] = s.Remark ?? "",
            ["ProductStatus"] = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, s.ProductStatus) ?? "在制",
            ["TotalRecoveredQuantity"] = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0,
            ["TotalRecoveredWeight"] = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0,
            ["TotalUnprocessedQuantity"] = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0,
            ["TotalUnprocessedWeight"] = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0,
            ["ActualRecoveryDate"] = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate)?.ToString("yyyy-MM-dd") ?? "",
            ["RecoveryRemark"] = s.OutsourceRecoveries
                .OrderByDescending(r => r.RecoveryDate)
                .Select(r => r.Remark)
                .FirstOrDefault() ?? "",
            ["DataSource"] = s.DataSource ?? "",
            ["UpdatedTime"] = s.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("工段委外", data, columns);
    }

    public async Task<byte[]> PrintRecoveryBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await _context.OutsourceRecoveries
            .AsNoTracking()
            .Include(r => r.SectionOutsource)
                .ThenInclude(s => s.ProductionBatch)
            .Where(r => ids.Contains(r.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的回收数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var data = items.Select(r => new Dictionary<string, object>
        {
            ["RecoveryDate"] = r.RecoveryDate.ToString("yyyy-MM-dd"),
            ["ProductionBatchNo"] = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
            ["OutsourceVendor"] = r.SectionOutsource.OutsourceVendor,
            ["ProcessName"] = ProcessDisplayText(r.SectionOutsource.EndProcessName, processNameMap),
            ["SectionName"] = SectionRangeTextOf(r.SectionOutsource, sectionNameMap),
            ["ManufacturingSpec"] = r.SectionOutsource.ManufacturingSpec ?? "",
            ["OutsourceSpec"] = r.SectionOutsource.OutsourceSpec ?? "",
            ["SendQuantity"] = r.SectionOutsource.SendQuantity ?? 0,
            ["SendWeight"] = r.SectionOutsource.SendWeight ?? 0,
            ["TagNo"] = r.SectionOutsource.TagNo ?? "",
            ["PlantGrade"] = r.SectionOutsource.PlantGrade ?? "",
            ["RecoveryQuantity"] = r.RecoveryQuantity ?? 0,
            ["RecoveryWeight"] = r.RecoveryWeight ?? 0,
            ["UnprocessedQuantity"] = r.UnprocessedQuantity ?? 0,
            ["UnprocessedWeight"] = r.UnprocessedWeight ?? 0,
            ["OperatorName"] = r.OperatorName ?? "",
            ["Remark"] = r.Remark ?? "",
            ["DataSource"] = r.DataSource ?? "",
            ["UpdatedTime"] = r.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("委外回收", data, columns);
    }

    /// <summary>工段 Key/中文 → 打印显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>生产模式 Key/中文 → 打印显示中文（配置表优先，ProcessKeys 兜底）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    // IMemoryCache 由构造函数注入，用于 GetFilterContexts 缓存

    public async Task<Dictionary<string, List<string>>> GetOutsourceRecoveryFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SectionOutsourceRecoveryFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var results = await _context.OutsourceRecoveries
                .AsNoTracking()
                .Include(r => r.SectionOutsource)
                    .ThenInclude(s => s.ProductionBatch)
                .Select(r => new
                {
                    r.RecoveryDate,
                    r.UpdatedTime,
                    ProductionBatchNo = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
                    r.SectionOutsource.OutsourceVendor,
                    r.SectionOutsource.EndProcessName,
                    r.SectionOutsource.EndSectionName,
                    ManufacturingSpec = r.SectionOutsource.ManufacturingSpec,
                    OutsourceSpec = r.SectionOutsource.OutsourceSpec,
                    r.SectionOutsource.TagNo,
                    r.SectionOutsource.PlantGrade,
                    r.OperatorName,
                    r.Remark,
                    r.DataSource
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceVendor"] = results.Select(x => x.OutsourceVendor).Distinct().OrderBy(x => x).ToList(),
                // 回收列表「生产模式/工段」列一律取截止加工位置 → 筛选上下文同口径
                ["ProcessName"] = results.Select(x => x.EndProcessName).Distinct().OrderBy(x => x).ToList(),
                ["SectionName"] = results.Select(x => x.EndSectionName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Where(x => x.ManufacturingSpec != null).Select(x => x.ManufacturingSpec!).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceSpec"] = results.Where(x => x.OutsourceSpec != null).Select(x => x.OutsourceSpec!).Distinct().OrderBy(x => x).ToList()!,
                ["TagNo"] = results.Where(x => x.TagNo != null).Select(x => x.TagNo!).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Where(x => x.PlantGrade != null).Select(x => x.PlantGrade!).Distinct().OrderBy(x => x).ToList()!,
                ["OperatorName"] = results.Where(x => x.OperatorName != null).Select(x => x.OperatorName!).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList()!,
                ["RecoveryDate"] = results.Select(x => x.RecoveryDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = results.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["DataSource"] = results.Where(x => x.DataSource != null).Select(x => x.DataSource!).Distinct().OrderBy(x => x).ToList()!,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// 获取工段委外发出筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SectionOutsourceFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var query = _context.SectionOutsources
                .AsNoTracking()
                .Include(s => s.ProductionBatch)
                .Include(s => s.OutsourceRecoveries);

            // 注意：枚举列（Status）不在此处返回，
            // 由前端 EnumOptions fallback 直接提供带中文 Display 的选项，避免映射丢失。
            var results = await query.Select(s => new
            {
                s.ProductionBatch.ProductionBatchNo,
                s.ProductionBatch.WorkOrderNo,
                s.ProductionBatch.SalesOrderNo,
                s.ProcessName,
                s.ManufacturingSpec,
                s.SectionName,
                s.EndProcessName,
                s.EndSectionName,
                s.OutsourceVendor,
                s.TagNo,
                s.PlantGrade,
                s.OutsourceSpec,
                s.ProductStatus,
                s.Remark,
                s.SendOutDate,
                s.OperatorName,
                s.ExpectedReturnDate,
                s.DataSource,
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .Where(r => r.Remark != null)
                    .Select(r => r.Remark)
                    .FirstOrDefault()
            }).ToListAsync();

            var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
            var sgWorkOrders = await StandardGradeResolver.LoadWorkOrderGradesAsync(_context, results.Select(x => x.WorkOrderNo));
            var standardGrades = results
                .Select(x => StandardGradeResolver.Resolve(x.WorkOrderNo, x.PlantGrade, sgWorkOrders, sgLookup))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SalesOrderNo"] = results.Select(x => x.SalesOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProcessName"] = results.Select(x => x.ProcessName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Select(x => x.ManufacturingSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SectionName"] = results.Select(x => x.SectionName).Distinct().OrderBy(x => x).ToList(),
                ["EndProcessName"] = results.Select(x => x.EndProcessName).Distinct().OrderBy(x => x).ToList(),
                ["EndSectionName"] = results.Select(x => x.EndSectionName).Distinct().OrderBy(x => x).ToList(),
                ["OutsourceVendor"] = results.Select(x => x.OutsourceVendor).Distinct().OrderBy(x => x).ToList(),
                ["TagNo"] = results.Select(x => x.TagNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["StandardGrade"] = standardGrades,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceSpec"] = results.Select(x => x.OutsourceSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProductStatus"] = results.Where(x => x.ProductStatus != null).Select(x => x.ProductStatus!).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Select(x => x.Remark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SendOutDate"] = results.Select(x => x.SendOutDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["OperatorName"] = results.Select(x => x.OperatorName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DataSource"] = results.Select(x => x.DataSource).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ExpectedReturnDate"] = results.Where(x => x.ExpectedReturnDate.HasValue)
                    .Select(x => x.ExpectedReturnDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ActualRecoveryDate"] = results.Where(x => x.ActualRecoveryDate.HasValue)
                    .Select(x => x.ActualRecoveryDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["RecoveryRemark"] = results
                    .Select(x => x.RecoveryRemark)
                    .Where(x => x != null)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList()!,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 辅助方法 ==========

    private static SectionOutsourceDto ToDto(SectionOutsource entity, string batchNo)
    {
        return new SectionOutsourceDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProductionBatchNo = batchNo,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            EndProcessGroupId = entity.EndProcessGroupId,
            EndProcessName = entity.EndProcessName,
            EndSectionName = entity.EndSectionName,
            EndSequenceNumber = entity.EndSequenceNumber,
            OutsourceVendor = entity.OutsourceVendor,
            SendOutDate = entity.SendOutDate,
            OperatorName = entity.OperatorName,
            SendQuantity = entity.SendQuantity,
            SendWeight = entity.SendWeight,
            PricingUnit = entity.PricingUnit,
            UnitPrice = entity.UnitPrice,
            TotalAmount = entity.TotalAmount,
            IsInternal = entity.IsInternal,
            Status = entity.Status,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            OutsourceSpec = entity.OutsourceSpec,
            ExpectedReturnDate = entity.ExpectedReturnDate,
            IsUrgent = entity.IsUrgent,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            ProductStatus = entity.ProductStatus,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>
    /// 批量按重量判定状态：单次查询全部合计 + 单次 SaveChangesAsync
    /// </summary>
    private async Task BatchUpdateOutsourceStatusByWeightAsync(List<SectionOutsource> outsources)
    {
        if (outsources.Count == 0) return;

        var ids = outsources.Select(o => o.Id).ToList();
        var totalsDict = await _context.OutsourceRecoveries
            .Where(r => ids.Contains(r.SectionOutsourceId))
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                TotalWeight = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .ToDictionaryAsync(g => g.SectionOutsourceId, g => g.TotalWeight);

        // 两档阈值：单工段 OutsourceRecoveryRatio(0.97)、多工段 MultiSectionRecoveryRatio(0.90)
        var singleRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.97m);
        var multiRatio = await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m);
        var anyChange = false;
        foreach (var outsource in outsources)
        {
            // 厂内委外同样跑状态机：有回收未达阈值 →「部分回收」，无回收保持「厂内委外」，达阈值 →「已回收」
            var ratio = IsMultiSection(outsource) ? multiRatio : singleRatio;
            var totalRecoveredWeight = totalsDict.GetValueOrDefault(outsource.Id, 0m);
            var sendWeight = outsource.SendWeight ?? 0m;
            var threshold = sendWeight * ratio;

            // 发出重量必须 > 0 才可判定完成（否则阈值退化为 0 → 恒真）
            var isCompleted = sendWeight > 0 && totalRecoveredWeight >= threshold;

            if (isCompleted && outsource.Status != SectionOutsourceStatus.Recovered)
            {
                outsource.Status = SectionOutsourceStatus.Recovered;
                anyChange = true;
                _logger.LogInformation("工段委外 (Id={Id}) 批量回收完成，状态→已回收", outsource.Id);
            }
            else if (!isCompleted)
            {
                // 有回收但未达阈值 → 部分回收；无回收 → 厂内委外(Virtual) / 待回收
                var expectedStatus = totalRecoveredWeight > 0
                    ? SectionOutsourceStatus.PartialRecovery
                    : (outsource.IsInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery);
                if (outsource.Status != expectedStatus)
                {
                    outsource.Status = expectedStatus;
                    anyChange = true;
                }
            }
        }

        if (anyChange)
            await _context.SaveChangesAsync();
    }

    /// <summary>
    /// 回收记录业务校验（单条创建 / 批量创建 / 更新三路径共用，杜绝口径漂移）。
    /// existingWeight 由调用方提供「不含本次」的已回收重量合计（正常 + 非正常）；
    /// 批量路径用它累计本次提交内同一委外记录的多行，避免逐行查库。
    /// overRatio = 累计回收相对发出重量的超额上限（SubcontractOverRatio，默认 105%）：
    /// 表面带油与磅差会让回收重量略高于发出重量，故上限按发出重量放大，而非严格等于发出重量。
    /// </summary>
    private static void ValidateRecovery(
        SectionOutsource outsource,
        DateTime recoveryDate,
        decimal? recoveryWeight,
        decimal? unprocessedWeight,
        decimal existingWeight,
        decimal overRatio,
        string rowPrefix,
        ICollection<string> errors)
    {
        if (recoveryDate == default)
            errors.Add($"{rowPrefix}回收日期不能为空");

        // 结清判据（OutsourceRecoveryRatio 默认 97%）依赖回收重量；厂内虚拟发外允许登记回收，仅作进度证据
        if (!recoveryWeight.HasValue || recoveryWeight.Value <= 0)
            errors.Add($"{rowPrefix}回收重量必填且必须大于 0");

        if (unprocessedWeight.HasValue && unprocessedWeight.Value < 0)
            errors.Add($"{rowPrefix}非正常回收重量不能为负数");

        // 回收日期不能早于发出日期
        if (recoveryDate != default && recoveryDate.Date < outsource.SendOutDate.Date)
            errors.Add($"{rowPrefix}回收日期({recoveryDate:yyyy-MM-dd})不能早于发出日期({outsource.SendOutDate:yyyy-MM-dd})");

        // 累计回收总重量（正常 + 非正常，含本次）不能大于发出重量 × 超额上限（默认 105%）
        if (recoveryWeight.HasValue && outsource.SendWeight.HasValue && outsource.SendWeight.Value > 0)
        {
            var totalWeight = existingWeight + recoveryWeight.Value + (unprocessedWeight ?? 0m);
            var maxWeight = outsource.SendWeight.Value * overRatio;
            if (totalWeight > maxWeight)
                errors.Add($"{rowPrefix}回收总重量({totalWeight})不能大于发出重量({outsource.SendWeight})的 {overRatio:P0} 上限({maxWeight:0.#})");
        }
    }

    /// <summary>
    /// 按重量判定：正常回收重量 + 非正常回收重量 >= 发出重量 × OutsourceRecoveryRatio（默认 0.97）时标记为"已回收"
    /// </summary>
    private async Task UpdateOutsourceStatusByWeightAsync(SectionOutsource outsource)
    {
        var totals = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == outsource.Id)
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                TotalWeight = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .FirstOrDefaultAsync();

        var ratio = await GetRecoveryThresholdAsync(outsource);
        var totalRecoveredWeight = totals?.TotalWeight ?? 0m;
        var sendWeight = outsource.SendWeight ?? 0m;
        var threshold = sendWeight * ratio;

        // 发出重量必须 > 0 才可判定完成（否则阈值退化为 0 → 恒真）
        var isCompleted = sendWeight > 0 && totalRecoveredWeight >= threshold;

        if (isCompleted && outsource.Status != SectionOutsourceStatus.Recovered)
        {
            outsource.Status = SectionOutsourceStatus.Recovered;
            _context.SectionOutsources.Update(outsource);
            await _context.SaveChangesAsync();
            _logger.LogInformation("工段委外 (Id={Id}) 回收完成，状态→已回收", outsource.Id);
        }
        else if (!isCompleted)
        {
            // 有回收但未达阈值 → 部分回收（含厂内委外）；无回收 → 厂内委外(Virtual) / 待回收
            var expectedStatus = totalRecoveredWeight > 0
                ? SectionOutsourceStatus.PartialRecovery
                : (outsource.IsInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery);
            if (outsource.Status != expectedStatus)
            {
                outsource.Status = expectedStatus;
                _context.SectionOutsources.Update(outsource);
                await _context.SaveChangesAsync();
            }
        }
    }

    // ========== 委外单位档案解析（厂内判定 = 档案 IsWorkshop）==========

    /// <summary>全量加载委外单位档案（小表，供解析厂内/计价）</summary>
    private async Task<List<OutsourceVendorProfile>> LoadVendorProfilesAsync()
        => await _context.OutsourceVendorProfiles
            .AsNoTracking()
            .ToListAsync();

    /// <summary>
    /// 解析委外起止工段在该批次内覆盖的全部工位（按全局工位号展开，可跨生产模式）；
    /// 起止无法解析时退化为起始工段单点。
    /// </summary>
    private static List<(int ProcessGroupId, string SectionKey)> ResolveCoveredSections(
        List<ProcessGroup> batchProcessGroups,
        int startProcessGroupId,
        string startSection,
        int endProcessGroupId,
        string endSection)
    {
        var seqMap = batchProcessGroups.BuildGlobalSectionSequenceMap();
        var covered = seqMap.EnumerateSectionRange(
            startProcessGroupId, startSection,
            endProcessGroupId > 0 ? endProcessGroupId : startProcessGroupId,
            string.IsNullOrWhiteSpace(endSection) ? startSection : endSection);
        if (covered.Count == 0)
        {
            covered = new List<(int ProcessGroupId, string SectionKey)>
            {
                (startProcessGroupId, SectionKeys.ToKey(startSection) ?? startSection)
            };
        }
        return covered;
    }

    /// <summary>
    /// 委外区间内是否含「检验项」工段（3检验 / 4检验备用）：返回首个命中工段的显示名，否则 null。
    /// 外协单位不得对检验项发外（检验须在检验模块登记）；厂内虚拟发外不适用。
    /// </summary>
    private static string? FindInspectionSection(
        IEnumerable<(int ProcessGroupId, string SectionKey)> sections,
        IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        foreach (var (_, sectionKey) in sections)
        {
            if (SectionCategoryHelper.IsInspectionSection(sectionKey, null))
                return SectionDisplayText(sectionKey, sectionNameMap);
        }
        return null;
    }

    /// <summary>
    /// 外协委外与本厂生产记录互斥查询：返回区间内首个已有本厂生产记录的工段显示名，无冲突返回 null。
    /// 仅对外协调用（厂内虚拟发外只作位置标记，调用方须先判 IsInternal）。
    /// </summary>
    private async Task<string?> FindLocalRecordConflictAsync(
        int batchId,
        int startProcessGroupId,
        string startSection,
        int endProcessGroupId,
        string endSection,
        List<ProcessGroup> batchProcessGroups,
        IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        var covered = ResolveCoveredSections(
            batchProcessGroups, startProcessGroupId, startSection, endProcessGroupId, endSection);

        var pgIds = covered.Select(p => p.ProcessGroupId).Distinct().ToList();
        var localRecords = await _context.ProductionRecords
            .Where(r => r.ProductionBatchId == batchId && pgIds.Contains(r.ProcessGroupId))
            .Select(r => new { r.ProcessGroupId, r.SectionName })
            .ToListAsync();
        var localSet = localRecords
            .Select(r => (r.ProcessGroupId, Key: SectionKeys.ToKey(r.SectionName) ?? r.SectionName))
            .ToHashSet();
        foreach (var (pgId, sectionKey) in covered)
        {
            if (localSet.Contains((pgId, sectionKey)))
                return SectionDisplayText(sectionKey, sectionNameMap);
        }
        return null;
    }

    /// <summary>
    /// 按 (单位名 × 工段) 解析档案（大小写不敏感）：先精确匹配具体工段，未命中再回退该单位的「全工段」档案；
    /// 均未命中返回 null。精确优先——同一单位同时有具体工段档案与全工段档案时按具体工段判定。
    /// </summary>
    private static OutsourceVendorProfile? ResolveProfile(
        List<OutsourceVendorProfile> profiles, string vendorName, string sectionName)
    {
        var name = vendorName.Trim();
        var exact = profiles.FirstOrDefault(p =>
            string.Equals(p.VendorName, name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.SectionName, sectionName, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        return profiles.FirstOrDefault(p =>
            string.Equals(p.VendorName, name, StringComparison.OrdinalIgnoreCase)
            && OutsourceVendorSections.IsAll(p.SectionName));
    }

    // ========== 按批次查询待回收记录 ==========

    public async Task<List<SectionOutsourceDto>> GetPendingByBatchAsync(string batchNo, string? sectionName)
    {
        var hasSection = !string.IsNullOrWhiteSpace(sectionName);
        return await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            // 回收计量一律按「截止加工工段」：多工段区间在截止工段回收；
            // 2026-12-11 委外收发工位不绑定工段 → sectionName 为空时返回全部待回收
            .Where(s => s.ProductionBatch.ProductionBatchNo == batchNo
                && s.Status != SectionOutsourceStatus.Recovered
                && (!hasSection || s.EndSectionName == sectionName))
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                EndProcessGroupId = s.EndProcessGroupId,
                EndProcessName = s.EndProcessName,
                EndSectionName = s.EndSectionName,
                EndSequenceNumber = s.EndSequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                OperatorName = s.OperatorName,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                ProductStatus = s.ProductStatus,
            })
            .ToListAsync();
    }

    public async Task<List<PartialRecoveryAlertDto>> GetPartialRecoveryAlertsAsync()
    {
        return await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => s.Status == SectionOutsourceStatus.PartialRecovery)
            .Select(s => new PartialRecoveryAlertDto
            {
                ProductionBatchId = s.ProductionBatchId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo
            })
            .Distinct()
            .OrderBy(x => x.ProductionBatchNo)
            .ToListAsync();
    }

    public async Task<List<AbnormalRecoveryAlertDto>> GetAbnormalRecoveryAlertsAsync()
    {
        // 阈值与状态机同口径：单工段 OutsourceRecoveryRatio(0.97)、多工段 MultiSectionRecoveryRatio(0.90)
        var singleRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.97m);
        var multiRatio = await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m);

        // 候选 = 状态已回收；按正常回收（RecoveryWeight，不含非正常 UnprocessedWeight）合计与阈值比对（阈值按工段类型 InMemory 判定）
        var rows = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => s.Status == SectionOutsourceStatus.Recovered)
            .Select(s => new
            {
                s.ProductionBatchId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                s.SendWeight,
                s.ProcessGroupId,
                s.EndProcessGroupId,
                s.SectionName,
                s.EndSectionName,
                NormalWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight ?? 0m)
            })
            .ToListAsync();

        return rows
            .Where(s => s.SendWeight.HasValue && s.SendWeight.Value > 0
                && s.NormalWeight < s.SendWeight.Value * (IsMultiSection(s.ProcessGroupId, s.EndProcessGroupId, s.SectionName, s.EndSectionName) ? multiRatio : singleRatio))
            .Select(s => new AbnormalRecoveryAlertDto
            {
                ProductionBatchId = s.ProductionBatchId,
                ProductionBatchNo = s.ProductionBatchNo ?? string.Empty
            })
            .DistinctBy(x => x.ProductionBatchId)
            .OrderBy(x => x.ProductionBatchNo)
            .ToList();
    }

    // ========== 月度委外数据汇总 + 厂内单位 ==========

    /// <summary>
    /// 月度委外数据汇总（不含厂内单位）：发/回/退按 (委外单位 × 工段) 按月聚合本年 1月~12月；
    /// 每行另加「现在产」= 当前未回收（回收+退回未达发出×OutsourceRecoveryRatio，默认 0.97）的非厂内发出记录发出重量，与发出年度无关的实时存量。
    /// 工段归行按生产记录「月度生产量数据」表全工段样式（ProductionSummaryHelper.ResolveAllSectionTabName）；
    /// 行 =（委外单位 × 工段）组合 + 合计行，整行全 0（12 月发/回/退全 0 且现在产 0）隐藏；
    /// 排序 = 单位总重量（发+回+退）降序分组，组内按工段规范序（同单位相邻，供前端合并单元格）。
    /// </summary>
    public async Task<List<SectionOutsourceMonthlyRowDto>> GetMonthlyOutsourceAsync()
    {
        var year = DateTime.Today.Year;
        var start = new DateTime(year, 1, 1);
        var end = start.AddYears(1);

        // ===== 1. 加载 [本年1月1日, 次年1月1日) 窗口内发出（非厂内） =====
        var outsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => !s.IsInternal && s.SendOutDate >= start && s.SendOutDate < end)
            // 归行：单工段按工段、多工段按「起始 → 截止」区间单独成行（2026-11-20 用户拍板）
            .Select(s => new
            {
                s.OutsourceVendor,
                s.ProcessGroupId, s.ProcessName, s.SectionName,
                s.EndProcessGroupId, s.EndProcessName, s.EndSectionName,
                s.SendOutDate, s.SendWeight
            })
            .ToListAsync();

        // ===== 2. 加载窗口内回收（经导航拿单位/工段/生产模式，排除厂内） =====
        var recoveries = await _context.OutsourceRecoveries
            .AsNoTracking()
            .Where(o => !o.SectionOutsource.IsInternal && o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.SectionOutsource.OutsourceVendor,
                o.SectionOutsource.ProcessGroupId,
                o.SectionOutsource.ProcessName,
                o.SectionOutsource.SectionName,
                o.SectionOutsource.EndProcessGroupId,
                o.SectionOutsource.EndProcessName,
                o.SectionOutsource.EndSectionName,
                o.RecoveryDate,
                o.RecoveryWeight,
                o.UnprocessedWeight
            })
            .ToListAsync();

        // ===== 3. 按 (委外单位, 工段Tab) 归行聚合，月份索引 = date.Month - 1 =====
        var rows = new Dictionary<string, SectionOutsourceMonthlyRowDto>(StringComparer.OrdinalIgnoreCase);
        var monthValues = () => Enumerable.Range(0, 12).Select(_ => new SectionOutsourceMonthValueDto()).ToList();

        // 归行 Tab：单工段 = 按工段（同生产记录月度表样式）；多工段 = 「起始工段 → 截止工段」区间文本单独成行。
        // 排序键：单工段取该工段规范序，多工段取「起始工段」规范序。
        (string? Tab, int SortIndex) ResolveTab(
            int startPgId, string? startProcessName, string? startSection,
            int endPgId, string? endProcessName, string? endSection)
        {
            var startKey = SectionKeys.ToKey(startSection);
            var endKey = SectionKeys.ToKey(endSection);
            var isMulti = startPgId != endPgId
                || !string.Equals(startKey, endKey, StringComparison.OrdinalIgnoreCase);
            if (isMulti)
            {
                // 多工段标签携带起止生产模式 Key（前端翻译为「工段(生产模式) → 工段(生产模式)」）
                var text = ProductionSummaryHelper.BuildRangeTabName(
                    startProcessName, startSection, endProcessName, endSection);
                var startTab = ProductionSummaryHelper.ResolveAllSectionTabName(startProcessName, startSection);
                return (text, ProductionSummaryHelper.SectionTabIndex(startTab ?? text));
            }
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(endProcessName, endSection);
            return (tab, tab == null ? int.MaxValue : ProductionSummaryHelper.SectionTabIndex(tab));
        }

        void Accumulate(string vendor, string tab, int sortIndex, DateTime date, decimal send, decimal recover, decimal unprocessed)
        {
            var key = vendor + "|" + tab;
            if (!rows.TryGetValue(key, out var row))
            {
                row = new SectionOutsourceMonthlyRowDto
                {
                    OutsourceVendor = vendor,
                    SectionName = tab,
                    SortIndex = sortIndex,
                    Months = monthValues()
                };
                rows[key] = row;
            }
            var m = row.Months[date.Month - 1];
            m.Send += send;
            m.Recover += recover;
            m.Unprocessed += unprocessed;
        }

        void AccumulateNowInProduction(string vendor, string tab, int sortIndex, decimal weight)
        {
            var key = vendor + "|" + tab;
            if (!rows.TryGetValue(key, out var row))
            {
                row = new SectionOutsourceMonthlyRowDto
                {
                    OutsourceVendor = vendor,
                    SectionName = tab,
                    SortIndex = sortIndex,
                    Months = monthValues()
                };
                rows[key] = row;
            }
            row.NowInProduction += weight;
        }

        foreach (var o in outsources)
        {
            var (tab, idx) = ResolveTab(o.ProcessGroupId, o.ProcessName, o.SectionName,
                                        o.EndProcessGroupId, o.EndProcessName, o.EndSectionName);
            if (tab == null) continue;   // 无对应工段行丢弃（同生产记录月度表）
            Accumulate(o.OutsourceVendor, tab, idx, o.SendOutDate, o.SendWeight ?? 0m, 0m, 0m);
        }

        foreach (var o in recoveries)
        {
            var (tab, idx) = ResolveTab(o.ProcessGroupId, o.ProcessName, o.SectionName,
                                        o.EndProcessGroupId, o.EndProcessName, o.EndSectionName);
            if (tab == null) continue;
            Accumulate(o.OutsourceVendor, tab, idx, o.RecoveryDate, 0m, o.RecoveryWeight ?? 0m, o.UnprocessedWeight ?? 0m);
        }

        // ===== 3.5 「现在产」= 当前未回收的非厂内发出记录发出重量（回收+退回未达发出×OutsourceRecoveryRatio），与发出年度无关 =====
        var nowOutsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => !s.IsInternal && s.SendWeight.HasValue && s.SendWeight.Value > 0)
            .Select(s => new
            {
                s.Id, s.OutsourceVendor, s.SendWeight,
                s.ProcessGroupId, s.ProcessName, s.EndProcessGroupId,
                s.SectionName, s.EndSectionName,
                s.EndProcessName
            })
            .ToListAsync();
        var nowRecoveryTotals = (await _context.OutsourceRecoveries
            .AsNoTracking()
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                Total = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .ToListAsync())
            .ToDictionary(x => x.SectionOutsourceId, x => x.Total);
        var singleRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.97m);
        var multiRatio = await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m);
        foreach (var o in nowOutsources)
        {
            // 完成阈值分档：多工段 90%，单工段 97%
            var isMulti = o.ProcessGroupId != o.EndProcessGroupId
                || !string.Equals(SectionKeys.ToKey(o.SectionName), SectionKeys.ToKey(o.EndSectionName), StringComparison.OrdinalIgnoreCase);
            var ratio = isMulti ? multiRatio : singleRatio;
            var recovered = nowRecoveryTotals.GetValueOrDefault(o.Id, 0m);
            if (o.SendWeight.HasValue && recovered >= o.SendWeight.Value * ratio) continue;   // 已回收完不计入
            var (tab, idx) = ResolveTab(o.ProcessGroupId, o.ProcessName, o.SectionName,
                                        o.EndProcessGroupId, o.EndProcessName, o.EndSectionName);
            if (tab == null) continue;
            AccumulateNowInProduction(o.OutsourceVendor, tab, idx, o.SendWeight ?? 0m);
        }

        // ===== 4. 合计列 + 整行全 0 隐藏 =====
        var result = new List<SectionOutsourceMonthlyRowDto>();
        foreach (var row in rows.Values)
        {
            row.TotalSend = row.Months.Sum(m => m.Send);
            row.TotalRecover = row.Months.Sum(m => m.Recover);
            row.TotalUnprocessed = row.Months.Sum(m => m.Unprocessed);
            if (row.TotalSend <= 0 && row.TotalRecover <= 0 && row.TotalUnprocessed <= 0 && row.NowInProduction <= 0) continue;
            result.Add(row);
        }

        // ===== 5. 排序：单位总重量降序分组，组内工段规范序（同单位相邻） =====
        result = result
            .GroupBy(r => r.OutsourceVendor, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(r => r.TotalSend + r.TotalRecover + r.TotalUnprocessed))
            .SelectMany(g => g.OrderBy(r => r.SortIndex).ThenBy(r => r.SectionName, StringComparer.Ordinal))
            .ToList();

        // ===== 6. 末尾「合计」行（各月发/回/退合计 + 三 Total 合计） =====
        var totalRow = new SectionOutsourceMonthlyRowDto
        {
            OutsourceVendor = "合计",
            SectionName = "合计",
            Months = Enumerable.Range(0, 12).Select(i => new SectionOutsourceMonthValueDto
            {
                Send = result.Sum(r => r.Months[i].Send),
                Recover = result.Sum(r => r.Months[i].Recover),
                Unprocessed = result.Sum(r => r.Months[i].Unprocessed)
            }).ToList()
        };
        totalRow.TotalSend = result.Sum(r => r.TotalSend);
        totalRow.TotalRecover = result.Sum(r => r.TotalRecover);
        totalRow.TotalUnprocessed = result.Sum(r => r.TotalUnprocessed);
        totalRow.NowInProduction = result.Sum(r => r.NowInProduction);
        result.Add(totalRow);

        return result;
    }

    /// <summary>
    /// 获取厂内单位集合（IsInternal=true 的委外单位，用于「实时委外在产」/「月度委外数据」过滤厂内行）
    /// </summary>
    public async Task<List<string>> GetInternalVendorsAsync()
    {
        return await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => s.IsInternal)
            .Select(s => s.OutsourceVendor)
            .Distinct()
            .OrderBy(v => v)
            .ToListAsync();
    }
}
