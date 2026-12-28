using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;

namespace MES.Services.Quality;

/// <summary>
/// 成品包装记录服务（2026-11-15，一条记录 = 一包）。
///
/// <para>定尺族（Fixed / MultiFixed）：支数与米数由定尺明细子表驱动，
/// 服务端校验「子表支数合计 == 整包支数」并按子表长度重算米数。</para>
/// <para>附加批次：只存用户选中的同工单其它批次（不含主批号），按 OrdinalIgnoreCase 去重后「；」拼接。</para>
/// <para>照片附件：按质量阈值配置（QualityThreshold.PhotoMaxPerRecord，默认 4 张）。</para>
/// </summary>
public class FinishedPackagingService : IFinishedPackagingService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IAttachmentStorage _storage;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService? _configService;
    private readonly INumberingRuleConfigService? _numberingRuleService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly IOperationLogService? _operationLogService;
    private readonly ILogger<FinishedPackagingService>? _logger;

    public FinishedPackagingService(
        AppDbContext context,
        IMemoryCache cache,
        IAttachmentStorage storage,
        IProductionRecordService productionRecordService,
        IConfigParameterService? configService = null,
        INumberingRuleConfigService? numberingRuleService = null,
        IOperationLogService? operationLogService = null,
        ILogger<FinishedPackagingService>? logger = null)
    {
        _context = context;
        _cache = cache;
        _storage = storage;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _numberingRuleService = numberingRuleService;
        _operationLogService = operationLogService;
        _logger = logger;
    }

    private async Task LogOperationAsync(int entityId, string operationType, string detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try { await _operationLogService.AddLogAsync("FinishedPackaging", entityId, operationType, detail, entityNo); }
        catch (Exception ex) { _logger?.LogWarning(ex, "写操作日志失败（FinishedPackaging, {OperationType}, {EntityId}）", operationType, entityId); }
    }

    /// <summary>读取配置参数（实例内按类别缓存；未注入配置服务时回退默认值，便于既有单测）</summary>
    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (_configService == null) return defaultValue;
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category)
                  ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    /// <summary>质量照片张数上限（按记录计数，QualityThreshold.PhotoMaxPerRecord，默认 4）</summary>
    private async Task<int> GetPhotoMaxPerRecordAsync()
        => QualityPhotoLimits.ResolvePerRecord(await GetConfigAsync(
            QualityThresholdKeys.Category,
            QualityThresholdKeys.PhotoMaxPerRecordKey,
            QualityThresholdKeys.PhotoMaxPerRecordDefault));

    /// <summary>操作人必填（挡空值）</summary>
    private static void EnsureOperatorRequired(string? operatorText, string? rowLabel = null)
    {
        if (string.IsNullOrWhiteSpace(operatorText))
            throw new BusinessException(string.IsNullOrEmpty(rowLabel) ? "操作人不能为空" : $"{rowLabel}：操作人不能为空");
    }

    public async Task<FinishedPackagingDto?> GetByIdAsync(int id)
    {
        var entity = await _context.FinishedPackagingRecords
            .AsNoTracking()
            .Include(r => r.CutLines)
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) return null;

        var dto = MapToDto(entity);
        await FillBatchLinksAsync(new[] { dto });
        return dto;
    }

    public async Task<PagedResult<FinishedPackagingDto>> GetAllAsync(QueryParams query)
    {
        var queryable = ApplyListQueryFilters(_context.FinishedPackagingRecords.AsNoTracking().AsQueryable(), query);
        var totalCount = await queryable.CountAsync();
        queryable = ApplyListSort(queryable, query.SortBy, query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToDto())
            .ToListAsync();

        await FillBatchLinksAsync(items);

        return new PagedResult<FinishedPackagingDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 列表/详情回填「生产批次 Id + 订单号」（实体只存生产批号字符串，无外键）。
    /// 供列表页把生产批号挂「批次执行进度」、归属工单挂「工单进度树」；
    /// 未命中（批次可能已清理）保持 0/空，前端降级为纯文本。批量一次查询，避免逐行 N+1。
    /// </summary>
    private async Task FillBatchLinksAsync(IReadOnlyCollection<FinishedPackagingDto> items)
    {
        if (items.Count == 0) return;

        var batchNos = items
            .Select(i => i.ProductionBatchNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (batchNos.Count == 0) return;

        var rows = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.ProductionBatchNo != null && batchNos.Contains(b.ProductionBatchNo))
            .Select(b => new { b.Id, b.ProductionBatchNo, b.SalesOrderNo })
            .ToListAsync();

        // ⚠️ SQL Server 大小写不敏感、C# 内存默认 Ordinal 区分大小写 → 必须显式 OrdinalIgnoreCase
        var map = rows
            .GroupBy(r => r.ProductionBatchNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.ProductionBatchNo)) continue;
            if (!map.TryGetValue(item.ProductionBatchNo, out var snap)) continue;

            item.ProductionBatchId = snap.Id;
            item.SalesOrderNo = snap.SalesOrderNo;
        }
    }

    /// <summary>
    /// 列表查询过滤（关键字 / 日期 / 自定义筛选）。
    /// <para>全部展示字段均为实体列，直接按实体列过滤（2026-11-24 起移除派生列）。</para>
    /// </summary>
    private IQueryable<FinishedPackagingRecord> ApplyListQueryFilters(IQueryable<FinishedPackagingRecord> queryable, QueryParams query)
    {
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.PackagingNo.Contains(kw) ||
                r.ProductionBatchNo.Contains(kw) ||
                (r.AdditionalBatchNos != null && r.AdditionalBatchNos.Contains(kw)) ||
                (r.Operator != null && r.Operator.Contains(kw)) ||
                (r.HeatNo != null && r.HeatNo.Contains(kw)) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                (r.LengthStatus != null && r.LengthStatus.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.Specification != null && r.Specification.Contains(kw)) ||
                (r.ActualSpecification != null && r.ActualSpecification.Contains(kw)) ||
                (r.ManufacturingStatus != null && r.ManufacturingStatus.Contains(kw)) ||
                (r.ManufacturingStatusAppendix != null && r.ManufacturingStatusAppendix.Contains(kw)) ||
                (r.PackageRemark != null && r.PackageRemark.Contains(kw)));
        }

        if (query.PackagingDateFrom.HasValue)
            queryable = queryable.Where(r => r.PackagingDate >= query.PackagingDateFrom.Value);
        if (query.PackagingDateTo.HasValue)
            queryable = queryable.Where(r => r.PackagingDate < query.PackagingDateTo.Value.AddDays(1));

        var filters = query.Filters ?? new List<FilterDescriptor>();

        // 「附加批次」多选存储（「；」拼接，见 MergeBatchNos），筛选项按「；」拆成单批号；
        // 通用 ApplyFilters 的 in 是整串精确相等匹配不到组合值 → 手工翻译为按分量包含后摘除
        var additionalFilter = filters.FirstOrDefault(f =>
            string.Equals(f.Field, nameof(FinishedPackagingRecord.AdditionalBatchNos), StringComparison.OrdinalIgnoreCase));
        if (additionalFilter != null)
        {
            queryable = queryable.ApplyMultiValueInFilter(nameof(FinishedPackagingRecord.AdditionalBatchNos), additionalFilter.Values, "；");
            filters.Remove(additionalFilter);
        }

        return queryable.ApplyFilters(filters);
    }

    /// <summary>列表排序：全部为实体列，沿用通用 <see cref="QueryableExtensions.ApplySort{T}"/>。</summary>
    private IQueryable<FinishedPackagingRecord> ApplyListSort(IQueryable<FinishedPackagingRecord> queryable, string? sortBy, bool isDescending)
        => queryable.ApplySort(string.IsNullOrWhiteSpace(sortBy) ? "packagingdate" : sortBy, isDescending);

    public async Task<FinishedPackagingDto> CreateAsync(CreateFinishedPackagingRequest request)
    {
        EnsureOperatorRequired(request.Operator);

        var snapshots = await LoadSnapshotsAsync(new[] { request.ProductionBatchNo });
        var snapshot = RequireSnapshot(snapshots, request.ProductionBatchNo);

        // 炉号校验（单行）：force=true 跳过，返回问题清单由前端二次确认
        await EnsureHeatNosValidAsync(
            new List<HeatNoCheckRow> { new(1, request.HeatNo, request.ProductionBatchNo, request.PlantGrade) },
            snapshots, request.ForceSubmit, withRowNo: false);

        var workOrderLengths = await LoadWorkOrderLengthsAsync(new[] { snapshot.WorkOrderNo });
        var entity = BuildEntity(request, snapshot, workOrderLengths);
        entity.PackagingNo = await GeneratePackagingNoAsync(request.PackagingDate);

        _context.FinishedPackagingRecords.Add(entity);
        await _context.SaveChangesAsync();
        InvalidateCaches();
        await RefreshBatchTrackingAsync(SplitBatchNos(entity.ProductionBatchNo, entity.AdditionalBatchNos));
        return MapToDto(entity);
    }

    public async Task<List<FinishedPackagingDto>> BatchCreateAsync(List<CreateFinishedPackagingRequest> requests)
    {
        if (requests.Count == 0) return new List<FinishedPackagingDto>();

        for (var i = 0; i < requests.Count; i++)
            EnsureOperatorRequired(requests[i].Operator, $"第{i + 1}行");

        var snapshots = await LoadSnapshotsAsync(requests.Select(r => r.ProductionBatchNo));

        // 炉号校验：逐行汇总（强制提交的行跳过）
        var checkRows = requests
            .Select((r, i) => (Row: new HeatNoCheckRow(i + 1, r.HeatNo, r.ProductionBatchNo, r.PlantGrade), r.ForceSubmit))
            .Where(x => !x.ForceSubmit)
            .Select(x => x.Row)
            .ToList();
        await EnsureHeatNosValidAsync(checkRows, snapshots, force: false, withRowNo: true);

        var workOrderLengths = await LoadWorkOrderLengthsAsync(snapshots.Values.Select(s => s.WorkOrderNo));
        var entities = requests.Select((r, i) =>
        {
            try { return BuildEntity(r, RequireSnapshot(snapshots, r.ProductionBatchNo), workOrderLengths); }
            catch (BusinessException ex) { throw new BusinessException($"第{i + 1}行：{ex.Message}"); }
        }).ToList();

        // 同一批次内可能有多条、日期不同 → 按日期前缀分别续号，避免同号冲突
        var nextByPrefix = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < entities.Count; i++)
        {
            entities[i].PackagingNo = await AllocatePackagingNoAsync(requests[i].PackagingDate, nextByPrefix);
        }

        _context.FinishedPackagingRecords.AddRange(entities);
        await _context.SaveChangesAsync();
        InvalidateCaches();
        await RefreshBatchTrackingAsync(entities.SelectMany(e => SplitBatchNos(e.ProductionBatchNo, e.AdditionalBatchNos)));
        return entities.Select(MapToDto).ToList();
    }

    public async Task<FinishedPackagingDto> UpdateAsync(int id, UpdateFinishedPackagingRequest request)
    {
        var entity = await _context.FinishedPackagingRecords
            .Include(r => r.CutLines)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("成品包装记录不存在");

        // 主生产批号不允许改：一律以库内既有批号为准（批次派生字段全部按此批次重新覆写）
        // 附加批次可变 → 覆盖前保留旧值，刷新批次跟踪时新旧附加批次都要重算
        var oldAdditionalBatchNos = entity.AdditionalBatchNos;
        var oldPackagingDate = entity.PackagingDate;
        var oldShift = entity.Shift;
        var oldOperator = entity.Operator;
        var oldPackagingDestination = entity.PackagingDestination;
        var oldQuantity = entity.Quantity;
        var oldWeight = entity.Weight;
        var oldPackageRemark = entity.PackageRemark;
        var oldHeatNo = entity.HeatNo;
        var oldPlantGrade = entity.PlantGrade;
        var oldSpecification = entity.Specification;
        var oldActualSpecification = entity.ActualSpecification;
        var oldManufacturingStatus = entity.ManufacturingStatus;
        var oldMinLength = entity.MinLength;
        var oldMaxLength = entity.MaxLength;
        var oldMeters = entity.Meters;
        var oldCutLineCount = entity.CutLines.Count;
        // 操作人必填（挡空值）：null = 不修改，传空白拒绝；按最终生效值（新传入值 ?? 库值）判定
        if (request.Operator != null && string.IsNullOrWhiteSpace(request.Operator))
            throw new BusinessException("操作人不能为空");
        var effectiveOperator = string.IsNullOrWhiteSpace(request.Operator) ? entity.Operator : request.Operator;
        if (string.IsNullOrWhiteSpace(effectiveOperator))
            throw new BusinessException("操作人不能为空");
        var snapshots = await LoadSnapshotsAsync(new[] { entity.ProductionBatchNo });
        var snapshot = RequireSnapshot(snapshots, entity.ProductionBatchNo);

        await EnsureHeatNosValidAsync(
            new List<HeatNoCheckRow> { new(1, request.HeatNo, entity.ProductionBatchNo, request.PlantGrade) },
            snapshots, request.ForceSubmit, withRowNo: false);

        // 复用新建的全部校验与装配逻辑（子表整体替换）
        var workOrderLengths = await LoadWorkOrderLengthsAsync(new[] { snapshot.WorkOrderNo });
        var rebuilt = BuildEntity(request, snapshot, workOrderLengths);

        // 「一包一库」：已有入库记录的包装不允许改去向，否则库存与去向矛盾
        if (rebuilt.PackagingDestination != entity.PackagingDestination
            && await _context.InventoryBatches.AnyAsync(b => b.PackagingNo == entity.PackagingNo))
        {
            throw new BusinessException("该包装编号已有入库记录，不允许修改入库向");
        }

        entity.PackagingDate = rebuilt.PackagingDate;
        entity.Shift = rebuilt.Shift;
        // request.Operator 为 null 时表示不修改，保留库内原值（rebuilt.Operator 此时为 null）
        entity.Operator = request.Operator != null ? rebuilt.Operator : entity.Operator;
        entity.ProductionBatchNo = rebuilt.ProductionBatchNo;
        entity.AdditionalBatchNos = rebuilt.AdditionalBatchNos;
        entity.PackagingDestination = rebuilt.PackagingDestination;
        entity.Quantity = rebuilt.Quantity;
        entity.Weight = rebuilt.Weight;
        entity.PackageRemark = rebuilt.PackageRemark;

        entity.HeatNo = rebuilt.HeatNo;
        entity.WorkOrderNo = rebuilt.WorkOrderNo;
        entity.LengthStatus = rebuilt.LengthStatus;
        entity.MinLength = rebuilt.MinLength;
        entity.MaxLength = rebuilt.MaxLength;
        entity.PlantGrade = rebuilt.PlantGrade;
        entity.Specification = rebuilt.Specification;
        entity.ActualSpecification = rebuilt.ActualSpecification;
        entity.ManufacturingStatus = rebuilt.ManufacturingStatus;
        entity.ManufacturingStatusAppendix = rebuilt.ManufacturingStatusAppendix;
        entity.Meters = rebuilt.Meters;
        entity.TheoreticalWeight = rebuilt.TheoreticalWeight;
        // 编辑视为手工操作：来源留空按手工处理
        entity.DataSource = rebuilt.DataSource;

        _context.FinishedPackagingCutLines.RemoveRange(entity.CutLines);
        entity.CutLines = rebuilt.CutLines;

        await _context.SaveChangesAsync();

        var changes = new List<string>();
        if (entity.PackagingDate != oldPackagingDate) changes.Add($"包装日期：{oldPackagingDate:yyyy-MM-dd} → {entity.PackagingDate:yyyy-MM-dd}");
        if (entity.Shift != oldShift) changes.Add($"班次：{EnumText(oldShift)} → {EnumText(entity.Shift)}");
        if (entity.Operator != oldOperator) changes.Add($"包装人：{oldOperator ?? "-"} → {entity.Operator ?? "-"}");
        if (entity.PackagingDestination != oldPackagingDestination) changes.Add($"包装去向：{EnumHelper.GetDisplayName(oldPackagingDestination)} → {EnumHelper.GetDisplayName(entity.PackagingDestination)}");
        if (entity.Quantity != oldQuantity) changes.Add($"支数：{oldQuantity?.ToString() ?? "-"} → {entity.Quantity?.ToString() ?? "-"}");
        if (entity.Weight != oldWeight) changes.Add($"重量：{oldWeight:0.#} → {entity.Weight:0.#}");
        if (entity.PackageRemark != oldPackageRemark) changes.Add($"包装备注：{oldPackageRemark ?? "-"} → {entity.PackageRemark ?? "-"}");
        if (!string.Equals(entity.AdditionalBatchNos, oldAdditionalBatchNos, StringComparison.OrdinalIgnoreCase))
            changes.Add($"附加批次：{oldAdditionalBatchNos ?? "-"} → {entity.AdditionalBatchNos ?? "-"}");
        if (entity.HeatNo != oldHeatNo) changes.Add($"炉号：{oldHeatNo ?? "-"} → {entity.HeatNo ?? "-"}");
        if (entity.PlantGrade != oldPlantGrade) changes.Add($"牌号：{oldPlantGrade ?? "-"} → {entity.PlantGrade ?? "-"}");
        if (entity.Specification != oldSpecification) changes.Add($"规格：{oldSpecification ?? "-"} → {entity.Specification ?? "-"}");
        if (entity.ActualSpecification != oldActualSpecification) changes.Add($"实际规格：{oldActualSpecification ?? "-"} → {entity.ActualSpecification ?? "-"}");
        if (entity.ManufacturingStatus != oldManufacturingStatus) changes.Add($"制造状态：{oldManufacturingStatus ?? "-"} → {entity.ManufacturingStatus ?? "-"}");
        if (entity.MinLength != oldMinLength) changes.Add($"最小长度：{oldMinLength?.ToString("G29") ?? "-"} → {entity.MinLength?.ToString("G29") ?? "-"}");
        if (entity.MaxLength != oldMaxLength) changes.Add($"最大长度：{oldMaxLength?.ToString("G29") ?? "-"} → {entity.MaxLength?.ToString("G29") ?? "-"}");
        if (entity.Meters != oldMeters) changes.Add($"米数：{oldMeters?.ToString("G29") ?? "-"} → {entity.Meters?.ToString("G29") ?? "-"}");
        if (entity.CutLines.Count != oldCutLineCount) changes.Add($"定尺明细条数：{oldCutLineCount} → {entity.CutLines.Count}");
        if (changes.Count > 0)
            await LogOperationAsync(entity.Id, "变更", $"包装编号={entity.PackagingNo}；生产批号={entity.ProductionBatchNo}；" + string.Join("；", changes), entity.PackagingNo);

        InvalidateCaches();
        await RefreshBatchTrackingAsync(
            SplitBatchNos(entity.ProductionBatchNo, oldAdditionalBatchNos)
                .Concat(SplitBatchNos(entity.ProductionBatchNo, entity.AdditionalBatchNos)));
        return MapToDto(entity);
    }

    private static string EnumText<T>(T? value) where T : struct, Enum
        => value.HasValue ? EnumHelper.GetDisplayName(value.Value) : "-";

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.FinishedPackagingRecords.FindAsync(id)
            ?? throw new BusinessException("成品包装记录不存在");
        var affectedBatchNos = SplitBatchNos(entity.ProductionBatchNo, entity.AdditionalBatchNos).ToList();
        _context.FinishedPackagingRecords.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(entity.Id, "删除",
            $"包装编号={entity.PackagingNo}；生产批号={entity.ProductionBatchNo}；包装日期={entity.PackagingDate:yyyy-MM-dd}；包装人={entity.Operator ?? "-"}；包装去向={EnumHelper.GetDisplayName(entity.PackagingDestination)}；支数={entity.Quantity?.ToString() ?? "-"}；重量={entity.Weight:0.#}",
            entity.PackagingNo);

        InvalidateCaches();
        await RefreshBatchTrackingAsync(affectedBatchNos);
    }

    // ========== 批次跟踪联动（2026-11-15） ==========
    // 成品包装是批次「包装入库」工段的数据源：写入/修改/删除后必须刷新受影响批次的跟踪字段
    //（当前工段、截止执行日、剩余工量、批次状态）。

    private static IEnumerable<string> SplitBatchNos(string? batchNo, string? additionalBatchNos)
    {
        if (!string.IsNullOrWhiteSpace(batchNo)) yield return batchNo.Trim();
        if (string.IsNullOrWhiteSpace(additionalBatchNos)) yield break;
        foreach (var n in additionalBatchNos.Split(
                     new[] { '；', ';' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!string.IsNullOrWhiteSpace(n)) yield return n;
        }
    }

    private async Task RefreshBatchTrackingAsync(IEnumerable<string> batchNos)
    {
        var distinct = batchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (distinct.Count == 0) return;

        var batchIds = await _context.ProductionBatches
            .Where(b => b.ProductionBatchNo != null && distinct.Contains(b.ProductionBatchNo))
            .Select(b => b.Id)
            .ToListAsync();
        if (batchIds.Count == 0) return;

        await _productionRecordService.BatchUpdateBatchTrackingAsync(batchIds);
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.FinishedPackagingFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.FinishedPackagingRecords
                .AsNoTracking()
                .Select(r => new
                {
                    r.PackagingNo,
                    r.Operator,
                    r.ProductionBatchNo,
                    r.AdditionalBatchNos,
                    r.PackagingDestination,
                    r.HeatNo,
                    r.WorkOrderNo,
                    r.LengthStatus,
                    r.PlantGrade,
                    r.Specification,
                    r.ActualSpecification,
                    r.ManufacturingStatus,
                    r.ManufacturingStatusAppendix,
                    r.Shift,
                    r.PackagingDate,
                    r.PackageRemark
                })
                .ToListAsync();

            static List<string> Squash(IEnumerable<string?> values) => values
                .SelectMany(v => (v ?? "").Split('；', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(v => v != "")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(v => v)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["PackagingNo"] = Squash(all.Select(x => x.PackagingNo)),
                ["Operator"] = Squash(all.Select(x => x.Operator)),
                ["ProductionBatchNo"] = Squash(all.Select(x => x.ProductionBatchNo)),
                ["AdditionalBatchNos"] = Squash(all.Select(x => x.AdditionalBatchNos)),
                ["PackagingDestination"] = all.Select(x => x.PackagingDestination.ToString())
                    .Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["HeatNo"] = Squash(all.Select(x => x.HeatNo)),
                ["WorkOrderNo"] = Squash(all.Select(x => x.WorkOrderNo)),
                ["PlantGrade"] = Squash(all.Select(x => x.PlantGrade)),
                ["Specification"] = Squash(all.Select(x => x.Specification)),
                ["ActualSpecification"] = Squash(all.Select(x => x.ActualSpecification)),
                ["ManufacturingStatus"] = Squash(all.Select(x => x.ManufacturingStatus)),
                ["ManufacturingStatusAppendix"] = Squash(all.Select(x => x.ManufacturingStatusAppendix)),
                ["LengthStatus"] = Squash(all.Select(x => x.LengthStatus)),
                ["Shift"] = all.Select(x => x.Shift?.ToString() ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["PackagingDate"] = all.Select(x => x.PackagingDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList(),
                ["PackageRemark"] = Squash(all.Select(x => x.PackageRemark))
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<FinishedPackagingBatchFillDto?> GetBatchFillAsync(string productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo)) return null;

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.ProductionBatchNo == productionBatchNo)
            .Select(b => new
            {
                b.ProductionBatchNo,
                b.ManufacturingItem,
                b.SourceHeatNo,
                b.WorkOrderNo,
                b.ProcessingOrderNo,
                b.SalesOrderNo,
                b.Specification,
                b.PlantGrade,
                b.ManufacturingStatus,
                b.ManufacturingStatusAppendix,
                b.LengthStatus,
                b.MinLength,
                b.MaxLength
            })
            .FirstOrDefaultAsync();

        if (batch == null) return null;

        var items = string.IsNullOrWhiteSpace(batch.SalesOrderNo)
            ? new List<OrderItemRow>()
            : await _context.OrderItems
                .AsNoTracking()
                .Where(i => i.OrderNumber == batch.SalesOrderNo)
                .OrderBy(i => i.Sequence)
                .Select(i => new OrderItemRow
                {
                    Sequence = i.Sequence,
                    LengthStatus = i.LengthStatus,
                    MaxLength = i.MaxLength,
                    Density = i.Density,
                    OuterDiameter = i.OuterDiameter,
                    WallThickness = i.WallThickness
                })
                .ToListAsync();

        var sample = items.FirstOrDefault();

        var manufacturingItem = batch.ManufacturingItem.ToString();
        var destination = ResolveDestination(PackagingDestination.FinishedGoods, manufacturingItem, batch.WorkOrderNo, batch.ProcessingOrderNo);
        var isStockDestination = destination == PackagingDestination.FinishedStock;
        var isEntrusted = destination == PackagingDestination.EntrustedFinished;

        var dto = new FinishedPackagingBatchFillDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            PackagingDestination = destination,
            HeatNo = batch.SourceHeatNo,
            // 备料成品 / 对外加工均不属于某个工单：工单号不带出
            WorkOrderNo = (isStockDestination || isEntrusted) ? null : batch.WorkOrderNo,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            ManufacturingStatus = batch.ManufacturingStatus,
            ManufacturingStatusAppendix = batch.ManufacturingStatusAppendix,
            LengthStatus = batch.LengthStatus,
            MinLength = batch.MinLength,
            MaxLength = batch.MaxLength,
            Density = sample?.Density,
            OuterDiameter = sample?.OuterDiameter,
            WallThickness = sample?.WallThickness
        };

        // 对外库按整包入库，不跟踪定尺明细 → 不提供长度候选
        if (!isEntrusted && batch.LengthStatus.IsFixedFamily())
        {
            // 有归属工单：候选 = 该工单的定尺长度集合（FixedLengthWorkOrders，即工单对应项次长度），
            // 不回退订单级项次长度；「非工单」批次无工单集合可依，沿用订单项次中的定尺族长度（2026-12-07）
            IEnumerable<decimal> lengths;
            if (IsRealWorkOrderNo(batch.WorkOrderNo))
            {
                lengths = await _context.FixedLengthWorkOrders
                    .AsNoTracking()
                    .Where(f => f.WorkOrderNo == batch.WorkOrderNo)
                    .Select(f => f.Length)
                    .ToListAsync();
            }
            else
            {
                lengths = items
                    .Where(i => i.LengthStatus.IsFixedFamily() && i.MaxLength is > 0)
                    .Select(i => i.MaxLength!.Value);
            }

            dto.LengthOptions = lengths
                .Distinct()
                .OrderBy(x => x)
                .Select(x => new FinishedPackagingLengthOptionDto { Length = x })
                .ToList();
        }

        return dto;
    }

    public async Task<List<FinishedPackagingBatchOptionDto>> GetBatchOptionsAsync(string workOrderNo, string? excludeBatchNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return new List<FinishedPackagingBatchOptionDto>();

        var wo = workOrderNo.Trim();
        var exclude = string.IsNullOrWhiteSpace(excludeBatchNo) ? null : excludeBatchNo.Trim();

        // 只列已流转到成检及之后的批次：成检 / 已完成（含强制完成，批次层即 Status=Completed）。
        // 未产 / 在产 / 暂停 尚不可能进入成品包装环节，故不显示。
        return await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.WorkOrderNo == wo
                     && (exclude == null || b.ProductionBatchNo != exclude)
                     && (b.Status == BatchStatus.InFinalInspection || b.Status == BatchStatus.Completed))
            .OrderBy(b => b.Status == BatchStatus.InFinalInspection ? 0 : 1)
            .ThenBy(b => b.ProductionBatchNo)
            .Select(b => new FinishedPackagingBatchOptionDto
            {
                ProductionBatchNo = b.ProductionBatchNo,
                Status = b.Status
            })
            .ToListAsync();
    }

    public async Task<List<FinishedPackagingCutLineSummaryDto>> GetAllCutLinesAsync()
    {
        return await _context.FinishedPackagingCutLines
            .AsNoTracking()
            .OrderByDescending(c => c.FinishedPackagingRecord!.PackagingDate)
            .ThenBy(c => c.FinishedPackagingRecordId)
            .ThenBy(c => c.SequenceNumber)
            .Select(c => new FinishedPackagingCutLineSummaryDto
            {
                RecordId = c.FinishedPackagingRecordId,
                ProductionBatchNo = c.FinishedPackagingRecord!.ProductionBatchNo,
                PackagingDate = c.FinishedPackagingRecord.PackagingDate,
                SequenceNumber = c.SequenceNumber,
                PackagingNo = c.FinishedPackagingRecord.PackagingNo,
                Length = c.Length,
                Quantity = c.Quantity,
                Weight = c.Weight
            })
            .ToListAsync();
    }

    // ========== 照片附件（上限取质量阈值配置，默认 4 张） ==========

    public int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    public async Task<List<FinishedPackagingAttachmentDto>> GetAttachmentsAsync(int id)
    {
        return await _context.FinishedPackagingAttachments
            .AsNoTracking()
            .Where(a => a.FinishedPackagingRecordId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new FinishedPackagingAttachmentDto
            {
                Id = a.Id,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes,
                SortOrder = a.SortOrder,
                CreatedTime = a.CreatedTime
            })
            .ToListAsync();
    }

    public async Task<FinishedPackagingAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType)
    {
        var exists = await _context.FinishedPackagingRecords.AnyAsync(r => r.Id == id);
        if (!exists) throw new BusinessException($"成品包装记录不存在(Id={id})");

        var count = await _context.FinishedPackagingAttachments.CountAsync(a => a.FinishedPackagingRecordId == id);
        var maxCount = await GetPhotoMaxPerRecordAsync();
        if (count >= maxCount)
            throw new BusinessException($"照片数量已达上限（{maxCount} 张）");

        // IFormFile 流可寻址，直接取长度；不可寻址时由后端兜底为 0（仅展示用途）
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new FinishedPackagingAttachment
        {
            FinishedPackagingRecordId = id,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.FinishedPackagingAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        InvalidateCaches();

        return new FinishedPackagingAttachmentDto
        {
            Id = entity.Id,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId)
    {
        var att = await _context.FinishedPackagingAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FinishedPackagingRecordId == id);
        if (att == null) return null;

        var bytes = await _storage.ReadAsync(att.StoredName);
        if (bytes == null) return null;

        return new AttachmentContent
        {
            Content = bytes,
            ContentType = att.ContentType,
            FileName = att.FileName
        };
    }

    public async Task DeleteAttachmentAsync(int id, int attachmentId)
    {
        var att = await _context.FinishedPackagingAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FinishedPackagingRecordId == id)
            ?? throw new BusinessException("照片不存在");

        _context.FinishedPackagingAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
        InvalidateCaches();
    }

    // ========== 内部 ==========

    private sealed class OrderItemRow
    {
        public int Sequence { get; set; }
        public LengthStatus LengthStatus { get; set; }
        public decimal? MaxLength { get; set; }
        public decimal Density { get; set; }
        public decimal OuterDiameter { get; set; }
        public decimal WallThickness { get; set; }
    }

    /// <summary>
    /// 校验 + 装配实体（新建与更新共用；更新时子表整体替换）。
    /// <para>⚠️ 成品库去向：工厂牌号 / 名义规格 / 制造状态 / 制态附录 一律由 <paramref name="snapshot"/>
    /// （主生产批次）强制覆写，只有炉号与实际规格保留请求值 —— 前端只读不构成数据保证。</para>
    /// <para>⚠️ 备料库去向：上述四项允许手改（留空回落批次快照），长度状态仍冻结为批次值。</para>
    /// </summary>
    private static FinishedPackagingRecord BuildEntity(CreateFinishedPackagingRequest request, BatchSnapshot snapshot,
        IReadOnlyDictionary<string, HashSet<decimal>> workOrderLengths)
    {
        if (string.IsNullOrWhiteSpace(request.ProductionBatchNo))
            throw new BusinessException("生产批号不能为空");

        var isFixedFamily = snapshot.LengthStatus.IsFixedFamily();
        var destination = ResolveDestination(request.PackagingDestination, snapshot.ManufacturingItem, snapshot.WorkOrderNo, snapshot.ProcessingOrderNo);
        var isStockDestination = destination == PackagingDestination.FinishedStock;
        var isEntrusted = destination == PackagingDestination.EntrustedFinished;

        var entity = new FinishedPackagingRecord
        {
            PackagingDate = request.PackagingDate,
            Shift = request.Shift,
            Operator = Trim(request.Operator),
            ProductionBatchNo = snapshot.ProductionBatchNo,
            PackagingDestination = destination,
            Quantity = request.Quantity,
            Weight = request.Weight,
            Meters = request.Meters,
            TheoreticalWeight = request.TheoreticalWeight,
            PackageRemark = Trim(request.PackageRemark),

            // ===== 落库组 =====
            HeatNo = Trim(request.HeatNo),
            // 归属工单：完全由「入库向 + 生产批次」派生（2026-11-24 起禁止借料）——
            // 备料库 / 对外库恒为空；成品库恒为生产批次工单，不采信请求值
            WorkOrderNo = (isStockDestination || isEntrusted) ? null : snapshot.WorkOrderNo,
            // 长度状态冻结：定尺族判定与子表校验依据，不随批次后续变化
            LengthStatus = snapshot.LengthStatus,

            // ===== 落库快照（2026-11-24）=====
            // 成品库：工厂牌号 / 名义规格 / 制造状态 / 制态附录 一律按生产批次覆写（只读）；
            // 备料库：允许手工修改，留空回落批次快照
            PlantGrade = isStockDestination
                ? Trim(request.PlantGrade) ?? snapshot.PlantGrade
                : snapshot.PlantGrade,
            Specification = isStockDestination
                ? Trim(request.Specification) ?? snapshot.Specification
                : snapshot.Specification,
            ManufacturingStatus = isStockDestination
                ? Trim(request.ManufacturingStatus) ?? snapshot.ManufacturingStatus
                : snapshot.ManufacturingStatus,
            ManufacturingStatusAppendix = isStockDestination
                ? Trim(request.ManufacturingStatusAppendix) ?? snapshot.ManufacturingStatusAppendix
                : snapshot.ManufacturingStatusAppendix,
            // 实际规格：生产批次无该字段、无快照源，两种去向均按录入值落库
            ActualSpecification = Trim(request.ActualSpecification),
            // 最小/最大长度冻结：来自主生产批次（范围尺入库校验依据），不采信请求值（2026-12-27）
            MinLength = snapshot.MinLength,
            MaxLength = snapshot.MaxLength,

            // 数据来源：扫码端写 SCAN，手工页写 MANUAL；未传按手工处理
            DataSource = MES.Core.Constants.DataSourceKeys.Normalize(request.DataSource)
        };

        // 附加批次：只留其它批次（剔除主批号）+ OrdinalIgnoreCase 去重；对外库按整包、不带附加批次
        entity.AdditionalBatchNos = isEntrusted
            ? null
            : MergeBatchNos(entity.ProductionBatchNo, request.AdditionalBatchNos);

        // 对外库：整包（支数/重量）入库，不跟踪定尺明细
        if (isEntrusted)
        {
            if (request.CutLines.Count > 0)
                throw new BusinessException("对外库入库按整包处理，不支持定尺明细");
            return entity;
        }

        if (!isFixedFamily)
        {
            if (request.CutLines.Count > 0)
                throw new BusinessException("非定尺不允许填写定尺明细");
            return entity;
        }

        // ===== 定尺族：子表驱动支数与米数 =====
        if (request.CutLines.Count == 0)
            throw new BusinessException("定尺族必须填写定尺明细");

        // 有归属工单（成品库去向）时，长度必须命中该工单的定尺长度集合；
        // 备料库 / 对外库不绑定工单，不做该校验（2026-12-07）
        HashSet<decimal>? workOrderLengthSet = null;
        if (!isStockDestination && !isEntrusted && IsRealWorkOrderNo(snapshot.WorkOrderNo))
        {
            workOrderLengthSet = workOrderLengths.TryGetValue(snapshot.WorkOrderNo!, out var set)
                ? set
                : new HashSet<decimal>();
            if (workOrderLengthSet.Count == 0)
                throw new BusinessException($"工单({snapshot.WorkOrderNo})无定尺长度明细，不允许填写定尺长度");
        }

        var seq = 0;
        foreach (var line in request.CutLines)
        {
            seq++;
            if (line.Length <= 0)
                throw new BusinessException($"第{seq}行定尺明细：长度必须大于 0");
            if (line.Quantity <= 0)
                throw new BusinessException($"第{seq}行定尺明细：支数必须大于 0");
            if (workOrderLengthSet != null && !workOrderLengthSet.Contains(line.Length))
                throw new BusinessException(
                    $"第{seq}行定尺明细：长度({line.Length.ToString("G29")}mm)不符合工单({snapshot.WorkOrderNo})的定尺长度");

            entity.CutLines.Add(new FinishedPackagingCutLine
            {
                SequenceNumber = seq,
                Length = line.Length,
                Quantity = line.Quantity
            });
        }

        var sumQuantity = entity.CutLines.Sum(c => c.Quantity);
        if (entity.Quantity.HasValue && entity.Quantity.Value != sumQuantity)
            throw new BusinessException($"定尺明细支数合计({sumQuantity})与整包支数({entity.Quantity.Value})不一致");

        // 支数与米数由子表驱动（只读），服务端统一覆写
        entity.Quantity = sumQuantity;
        entity.Meters = Math.Round(
            entity.CutLines.Sum(c => c.Length * c.Quantity) / 1000m,
            3,
            MidpointRounding.AwayFromZero);

        // 理算重量同样由服务端按公式重算（定尺族只读）；算不出时保留请求值
        entity.TheoreticalWeight = CalcTheoreticalWeight(snapshot, entity.Meters) ?? entity.TheoreticalWeight;

        ApplyCutLineWeights(entity);

        return entity;
    }

    /// <summary>
    /// 解析入库向（2026-11-19；2026-11-24 起禁止借料；2026-11-30 增对外库）：
    /// <para>对外加工批次（<paramref name="processingOrderNo"/> 非空）强制入对外库；
    /// 制造物品为「备料」的批次、以及主生产批次无正式工单的批次（多余料），一律入备料库；
    /// 其余尊重用户选择，但成品库要求主生产批次有正式工单。</para>
    /// </summary>
    private static PackagingDestination ResolveDestination(
        PackagingDestination requested, string? manufacturingItem, string? batchWorkOrderNo, string? processingOrderNo)
    {
        // 对外加工批次强制入对外库（优先于其它判定）
        if (!string.IsNullOrWhiteSpace(processingOrderNo))
            return PackagingDestination.EntrustedFinished;

        // 非对外批次：不接受「对外库」去向，回落默认推导
        if (requested == PackagingDestination.EntrustedFinished)
            requested = PackagingDestination.FinishedGoods;

        if (string.Equals(manufacturingItem, nameof(OrderMatch.Stock), StringComparison.OrdinalIgnoreCase))
            return PackagingDestination.FinishedStock;

        if (requested == PackagingDestination.FinishedGoods && IsNoWorkOrder(batchWorkOrderNo))
            return PackagingDestination.FinishedStock;

        return requested;
    }

    /// <summary>主生产批次无正式工单（空值或哨兵「非工单」）。</summary>
    private static bool IsNoWorkOrder(string? workOrderNo)
        => string.IsNullOrWhiteSpace(workOrderNo)
           || string.Equals(workOrderNo.Trim(), WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 定尺明细重量分摊：各行重量 = 本行米数 ÷ 整包总米数 × 整包重量，保留 1 位小数（远离零），
    /// 最后一行补足差额，保证合计等于整包重量。
    /// </summary>
    private static void ApplyCutLineWeights(FinishedPackagingRecord entity)
    {
        var lines = entity.CutLines.OrderBy(c => c.SequenceNumber).ToList();
        var totalMeters = lines.Sum(c => c.Length * c.Quantity / 1000m);
        var packageWeight = entity.Weight;

        if (packageWeight <= 0 || totalMeters <= 0)
        {
            foreach (var line in lines) line.Weight = 0m;
            return;
        }

        decimal allocated = 0m;
        for (var i = 0; i < lines.Count; i++)
        {
            if (i == lines.Count - 1)
            {
                lines[i].Weight = WeightRoundingHelper.Round(packageWeight - allocated);
            }
            else
            {
                var weight = WeightRoundingHelper.Round(
                    lines[i].Length * lines[i].Quantity / 1000m / totalMeters * packageWeight);
                allocated += weight;
                lines[i].Weight = weight;
            }
        }
    }

    // ========== 批次派生快照 / 炉号校验 / 打印 ==========

    /// <summary>主生产批次派生快照（填充组唯一数据源）。</summary>
    private sealed record BatchSnapshot(
        string ProductionBatchNo,
        string? ManufacturingItem,
        string? WorkOrderNo,
        string? ProcessingOrderNo,
        string? SalesOrderNo,
        string? PlantGrade,
        string? Specification,
        string? ManufacturingStatus,
        string? ManufacturingStatusAppendix,
        string? LengthStatus,
        decimal? MinLength,
        decimal? MaxLength,
        decimal? Density,
        decimal? OuterDiameter,
        decimal? WallThickness);

    /// <summary>炉号校验行（RowNo 用作提示行号；主批号缺失时按行内工厂牌号兜底）。</summary>
    private sealed record HeatNoCheckRow(int RowNo, string? HeatNo, string? ProductionBatchNo, string? PlantGrade);

    /// <summary>
    /// 批量装载批次派生快照（批次 + 代表工单 + 订单项次各一次查询），键为生产批号（OrdinalIgnoreCase）。
    /// </summary>
    private async Task<Dictionary<string, BatchSnapshot>> LoadSnapshotsAsync(IEnumerable<string?> batchNos)
    {
        var result = new Dictionary<string, BatchSnapshot>(StringComparer.OrdinalIgnoreCase);

        var nos = batchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (nos.Count == 0) return result;

        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => nos.Contains(b.ProductionBatchNo))
            .Select(b => new
            {
                b.ProductionBatchNo,
                b.ManufacturingItem,
                b.WorkOrderNo,
                b.ProcessingOrderNo,
                b.SalesOrderNo,
                b.PlantGrade,
                b.Specification,
                b.ManufacturingStatus,
                b.ManufacturingStatusAppendix,
                b.LengthStatus,
                b.MinLength,
                b.MaxLength
            })
            .ToListAsync();

        var orderNos = batches.Select(b => b.SalesOrderNo)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var orderItems = orderNos.Count == 0
            ? new List<OrderItemSnap>()
            : (await _context.OrderItems
                .AsNoTracking()
                .Where(i => i.OrderNumber != null && orderNos.Contains(i.OrderNumber))
                .OrderBy(i => i.Sequence)
                .Select(i => new OrderItemSnap
                {
                    OrderNumber = i.OrderNumber!,
                    Density = i.Density,
                    OuterDiameter = i.OuterDiameter,
                    WallThickness = i.WallThickness
                })
                .ToListAsync());

        var itemMap = orderItems
            .GroupBy(i => i.OrderNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var b in batches)
        {
            itemMap.TryGetValue(b.SalesOrderNo ?? string.Empty, out var it);

            result[b.ProductionBatchNo] = new BatchSnapshot(
                b.ProductionBatchNo,
                b.ManufacturingItem.ToString(),
                b.WorkOrderNo,
                b.ProcessingOrderNo,
                b.SalesOrderNo,
                b.PlantGrade,
                b.Specification,
                b.ManufacturingStatus,
                b.ManufacturingStatusAppendix,
                b.LengthStatus,
                b.MinLength,
                b.MaxLength,
                it?.Density,
                it?.OuterDiameter,
                it?.WallThickness);
        }

        return result;
    }

    private sealed class OrderItemSnap
    {
        public string OrderNumber { get; set; } = string.Empty;
        public decimal? Density { get; set; }
        public decimal? OuterDiameter { get; set; }
        public decimal? WallThickness { get; set; }
    }

    private static BatchSnapshot RequireSnapshot(Dictionary<string, BatchSnapshot> snapshots, string? batchNo)
        => snapshots.TryGetValue((batchNo ?? string.Empty).Trim(), out var snapshot)
            ? snapshot
            : throw new BusinessException($"生产批号 {batchNo} 不存在");

    /// <summary>理算重量 = 米数 × 单重；单重 = π/1000 × 壁厚 × (外径 − 壁厚) × 密度（与前端公式一致）。</summary>
    private static decimal? CalcTheoreticalWeight(BatchSnapshot snapshot, decimal? meters)
    {
        if (meters is null
            || snapshot.Density is null
            || snapshot.OuterDiameter is null
            || snapshot.WallThickness is null)
            return null;

        var unitWeight = MathConstants.Pi / 1000m
                         * snapshot.WallThickness.Value
                         * (snapshot.OuterDiameter.Value - snapshot.WallThickness.Value)
                         * snapshot.Density.Value;

        return WeightRoundingHelper.Round(unitWeight * meters.Value);
    }

    public async Task<List<FinishedPackagingHeatNoIssueDto>> ValidateHeatNosAsync(FinishedPackagingHeatNoCheckRequest request)
    {
        var rows = (request.Rows ?? new List<FinishedPackagingHeatNoCheckItem>())
            .Select(r => new HeatNoCheckRow(r.RowNo, r.HeatNo, r.ProductionBatchNo, r.PlantGrade))
            .ToList();
        if (rows.Count == 0) return new List<FinishedPackagingHeatNoIssueDto>();

        var snapshots = await LoadSnapshotsAsync(rows.Select(r => r.ProductionBatchNo));
        return await ValidateHeatNosCoreAsync(rows, snapshots);
    }

    /// <summary>保存路径的炉号守卫：非强制提交时校验，任一行不通过即抛业务异常（逐行汇总）。</summary>
    private async Task EnsureHeatNosValidAsync(
        List<HeatNoCheckRow> rows,
        Dictionary<string, BatchSnapshot> snapshots,
        bool force,
        bool withRowNo)
    {
        if (force || rows.Count == 0) return;

        var issues = await ValidateHeatNosCoreAsync(rows, snapshots);

        if (issues.Count == 0) return;

        var parts = issues.Select(i => withRowNo ? $"第{i.RowNo}行：{i.Issue}" : i.Issue);
        throw new BusinessException(string.Join("；", parts));
    }

    /// <summary>
    /// 炉号校验核心：炉号必填 → 必须存在于「炉号登记」→ 登记的关联工厂牌号必须与本记录工厂牌号一致。
    /// 工厂牌号优先取主生产批次快照，批次缺失时退回行内传值。
    /// </summary>
    private async Task<List<FinishedPackagingHeatNoIssueDto>> ValidateHeatNosCoreAsync(
        List<HeatNoCheckRow> rows,
        Dictionary<string, BatchSnapshot> snapshots)
    {
        var issues = new List<FinishedPackagingHeatNoIssueDto>();
        if (rows.Count == 0) return issues;

        var heatNos = rows
            .Select(r => Trim(r.HeatNo))
            .Where(h => h != null)
            .Select(h => h!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var furnaces = heatNos.Count == 0
            ? new List<FurnaceSnap>()
            : await _context.FurnaceRegistrations
                .AsNoTracking()
                .Where(f => heatNos.Contains(f.FurnaceNumber))
                .Select(f => new FurnaceSnap { FurnaceNumber = f.FurnaceNumber, RelatedPlantGrade = f.RelatedPlantGrade })
                .ToListAsync();

        var furnaceMap = furnaces
            .GroupBy(f => f.FurnaceNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var batchNo = (row.ProductionBatchNo ?? string.Empty).Trim();
            var plantGrade = snapshots.TryGetValue(batchNo, out var snapshot)
                ? snapshot.PlantGrade
                : Trim(row.PlantGrade);

            var heatNo = Trim(row.HeatNo);

            if (heatNo == null)
            {
                issues.Add(new FinishedPackagingHeatNoIssueDto
                {
                    RowNo = row.RowNo,
                    HeatNo = null,
                    PlantGrade = plantGrade,
                    Issue = "炉号不能为空"
                });
                continue;
            }

            if (!furnaceMap.TryGetValue(heatNo, out var furnace))
            {
                issues.Add(new FinishedPackagingHeatNoIssueDto
                {
                    RowNo = row.RowNo,
                    HeatNo = heatNo,
                    PlantGrade = plantGrade,
                    Issue = $"炉号「{heatNo}」在「炉号登记」中不存在"
                });
                continue;
            }

            if (string.IsNullOrWhiteSpace(plantGrade))
            {
                issues.Add(new FinishedPackagingHeatNoIssueDto
                {
                    RowNo = row.RowNo,
                    HeatNo = heatNo,
                    PlantGrade = plantGrade,
                    Issue = "本记录工厂牌号为空，无法校验炉号"
                });
                continue;
            }

            if (!string.Equals(Trim(furnace.RelatedPlantGrade), Trim(plantGrade), StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new FinishedPackagingHeatNoIssueDto
                {
                    RowNo = row.RowNo,
                    HeatNo = heatNo,
                    PlantGrade = plantGrade,
                    Issue = $"炉号「{heatNo}」的关联工厂牌号（{furnace.RelatedPlantGrade ?? "空"}）与本记录工厂牌号（{plantGrade}）不一致"
                });
            }
        }

        return issues;
    }

    private sealed class FurnaceSnap
    {
        public string FurnaceNumber { get; set; } = string.Empty;
        public string? RelatedPlantGrade { get; set; }
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        if (ids == null || ids.Length == 0)
            throw new BusinessException("请先选择要打印的成品包装记录");

        var entities = await _context.FinishedPackagingRecords
            .AsNoTracking()
            .Include(r => r.CutLines)
            .Where(r => ids.Contains(r.Id))
            .ToListAsync();

        if (entities.Count == 0)
            throw new BusinessException("未找到可打印的成品包装记录");

        var dtos = entities
            .OrderBy(r => r.PackagingDate)
            .ThenBy(r => r.PackagingNo)
            .Select(MapToDto)
            .ToList();

        return FinishedPackagingPrintHelper.GenerateBatchPdf(dtos, columns);
    }

    /// <summary>
    /// 附加批次：只保留用户选中的其它批次（不含主批号），按 OrdinalIgnoreCase 去重后「；」拼接；无则 null。
    /// </summary>
    private static string? MergeBatchNos(string primary, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var list = new List<string>();
        foreach (var part in raw.Split(new[] { '；', ';', '，', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, primary, StringComparison.OrdinalIgnoreCase)) continue;
            if (!list.Contains(part, StringComparer.OrdinalIgnoreCase))
                list.Add(part);
        }
        return list.Count == 0 ? null : string.Join("；", list);
    }

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// 包装编号：按「系统-单据编号规则」中成品包装编号规则生成（默认 P + 包装日期 yyMMdd + "-" + 3 位当日流水号，如 P261115-001）。
    /// 序号按「同日期前缀」递增，取当日已有最大序号 +1。
    /// </summary>
    private async Task<string> GeneratePackagingNoAsync(DateTime packagingDate)
        => await AllocatePackagingNoAsync(packagingDate, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

    private async Task<string> AllocatePackagingNoAsync(DateTime packagingDate, Dictionary<string, int> nextByPrefix)
    {
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.Packaging);
        var prefix = rule.BuildPrefix(packagingDate);
        var seqDigits = rule.SeqDigits;

        if (!nextByPrefix.TryGetValue(prefix, out var next))
        {
            var existing = await _context.FinishedPackagingRecords
                .AsNoTracking()
                .Where(r => r.PackagingNo.StartsWith(prefix))
                .Select(r => r.PackagingNo)
                .ToListAsync();

            // 内存取最大值（按前缀长度截取后 Parse，避免字符串排序在 4 位号时失效）
            var max = existing
                .Select(x => x.Length > prefix.Length && int.TryParse(x.Substring(prefix.Length), out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();
            next = max + 1;
        }

        nextByPrefix[prefix] = next + 1;
        return DocumentNumberHelper.FormatSequence(prefix, next, seqDigits);
    }

    /// <summary>解析工单 OrderItemIds（逗号分隔的项次序号）</summary>
    /// <summary>是否有真实归属工单（空 / 「非工单」均视为无工单，不做工单定尺校验）。</summary>
    private static bool IsRealWorkOrderNo(string? workOrderNo)
        => !string.IsNullOrWhiteSpace(workOrderNo)
           && !string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase);

    /// <summary>批量装载工单的定尺长度集合（键为工单号，OrdinalIgnoreCase）。</summary>
    private async Task<Dictionary<string, HashSet<decimal>>> LoadWorkOrderLengthsAsync(IEnumerable<string?> workOrderNos)
    {
        var result = new Dictionary<string, HashSet<decimal>>(StringComparer.OrdinalIgnoreCase);
        var nos = workOrderNos
            .Where(IsRealWorkOrderNo)
            .Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (nos.Count == 0) return result;

        var rows = await _context.FixedLengthWorkOrders
            .AsNoTracking()
            .Where(f => nos.Contains(f.WorkOrderNo))
            .Select(f => new { f.WorkOrderNo, f.Length })
            .ToListAsync();

        foreach (var r in rows)
        {
            if (!result.TryGetValue(r.WorkOrderNo, out var set))
                result[r.WorkOrderNo] = set = new HashSet<decimal>();
            set.Add(r.Length);
        }
        return result;
    }


    private void InvalidateCaches()
        => _cache.Remove(CacheKeys.FinishedPackagingFilterContexts);

    private static FinishedPackagingDto MapToDto(FinishedPackagingRecord e) => new()
    {
        Id = e.Id,
        PackagingDate = e.PackagingDate,
        PackagingNo = e.PackagingNo,
        Shift = e.Shift,
        Operator = e.Operator,
        ProductionBatchNo = e.ProductionBatchNo,
        AdditionalBatchNos = e.AdditionalBatchNos,
        PackagingDestination = e.PackagingDestination,
        Quantity = e.Quantity,
        Weight = e.Weight,
        PackageRemark = e.PackageRemark,
        HeatNo = e.HeatNo,
        WorkOrderNo = e.WorkOrderNo,
        LengthStatus = e.LengthStatus,
        MinLength = e.MinLength,
        MaxLength = e.MaxLength,
        PlantGrade = e.PlantGrade,
        Specification = e.Specification,
        ActualSpecification = e.ActualSpecification,
        ManufacturingStatus = e.ManufacturingStatus,
        ManufacturingStatusAppendix = e.ManufacturingStatusAppendix,
        Meters = e.Meters,
        TheoreticalWeight = e.TheoreticalWeight,
        DataSource = e.DataSource,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
        CutLineCount = e.CutLines.Count,
        AttachmentCount = e.Attachments.Count,
        CutLines = e.CutLines
            .OrderBy(c => c.SequenceNumber)
            .Select(c => new FinishedPackagingCutLineDto
            {
                Id = c.Id,
                SequenceNumber = c.SequenceNumber,
                PackagingNo = e.PackagingNo,
                Length = c.Length,
                Quantity = c.Quantity,
                Weight = c.Weight
            })
            .ToList()
    };

    private System.Linq.Expressions.Expression<Func<FinishedPackagingRecord, FinishedPackagingDto>> MapToDto() => e => new FinishedPackagingDto
    {
        Id = e.Id,
        PackagingDate = e.PackagingDate,
        PackagingNo = e.PackagingNo,
        Shift = e.Shift,
        Operator = e.Operator,
        ProductionBatchNo = e.ProductionBatchNo,
        AdditionalBatchNos = e.AdditionalBatchNos,
        PackagingDestination = e.PackagingDestination,
        Quantity = e.Quantity,
        Weight = e.Weight,
        PackageRemark = e.PackageRemark,
        HeatNo = e.HeatNo,
        WorkOrderNo = e.WorkOrderNo,
        LengthStatus = e.LengthStatus,
        MinLength = e.MinLength,
        MaxLength = e.MaxLength,
        PlantGrade = e.PlantGrade,
        Specification = e.Specification,
        ActualSpecification = e.ActualSpecification,
        ManufacturingStatus = e.ManufacturingStatus,
        ManufacturingStatusAppendix = e.ManufacturingStatusAppendix,
        Meters = e.Meters,
        TheoreticalWeight = e.TheoreticalWeight,
        DataSource = e.DataSource,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
        CutLineCount = e.CutLines.Count,
        AttachmentCount = e.Attachments.Count
    };
}
