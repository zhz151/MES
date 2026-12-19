using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Batch;

/// <summary>
/// 轧拉坯称重服务
/// <para>
/// 物理口径：表检（过程检验）完成后、下个生产模式开始变形前，对坯料人工点支数 + 整包称重。
/// 称重时用户选定「刚完成的生产模式」（快照 <c>WeighProcessName</c>/<c>WeighProcessSpec</c>），
/// 服务端推导其后第一个含变形工段的生产模式作为「下生产模式」，记录挂在下生产模式上
/// （<c>ProcessGroupId</c> 保持原义，生产记录页「加工重量自动填充」链路零改动）。
/// 同一批次同一下生产模式「同一天」只保留最新一条：同一天再次提交采用「删旧建新」覆盖旧记录
/// （旧记录及其照片附件一并删除），跨天允许多次（同一整批料在不同时点重复过磅，
/// 如酸洗前后重量不同，下游取值以最近一次为准；非分捆）。
/// </para>
/// </summary>
public class BatchWeighingService : IBatchWeighingService
{
    /// <summary>变形工段判定统一走 <see cref="ProductionRecordSectionRules"/>（Key / 中文名均可归一），避免与生产记录唯一性口径漂移</summary>
    private static bool IsDeformationSection(string? sectionName)
        => ProductionRecordSectionRules.GetUniqueness(sectionName) == ProductionSectionUniqueness.Deformation;

    private readonly AppDbContext _context;
    private readonly IAttachmentStorage _storage;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService _configService;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IProcessDefinitionService? _processDefService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly ILogger<BatchWeighingService> _logger;

    public BatchWeighingService(
        AppDbContext context,
        IAttachmentStorage storage,
        IProductionRecordService productionRecordService,
        IConfigParameterService configService,
        IOperatorNameValidator operatorNameValidator,
        ILogger<BatchWeighingService> logger,
        IProcessDefinitionService? processDefService = null)
    {
        _context = context;
        _storage = storage;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _operatorNameValidator = operatorNameValidator;
        _logger = logger;
        _processDefService = processDefService;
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

    // ========== 查询 ==========

    public async Task<PagedResult<BatchWeighingDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.BatchWeighings
            .AsNoTracking()
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .AsQueryable();

        // 关键字模糊搜索（覆盖全部字符串字段）
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            queryable = queryable.Where(w =>
                w.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (w.ProductionBatch.WorkOrderNo != null && w.ProductionBatch.WorkOrderNo.Contains(kw)) ||
                (w.ProductionBatch.SalesOrderNo != null && w.ProductionBatch.SalesOrderNo.Contains(kw)) ||
                (w.WeighProcessName != null && w.WeighProcessName.Contains(kw)) ||
                (w.WeighProcessSpec != null && w.WeighProcessSpec.Contains(kw)) ||
                w.ProcessName.Contains(kw) ||
                (w.ManufacturingSpec != null && w.ManufacturingSpec.Contains(kw)) ||
                (w.WeighMan != null && w.WeighMan.Contains(kw)) ||
                (w.TagNo != null && w.TagNo.Contains(kw)) ||
                (w.PlantGrade != null && w.PlantGrade.Contains(kw)) ||
                (w.Remark != null && w.Remark.Contains(kw)));
        }

        // 称重日期范围筛选
        if (query.WeighDateFrom.HasValue)
        {
            var from = query.WeighDateFrom.Value.Date;
            queryable = queryable.Where(w => w.WeighDate >= from);
        }
        if (query.WeighDateTo.HasValue)
        {
            var to = query.WeighDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(w => w.WeighDate < to);
        }

        // 导航属性字段筛选（实体无 ProductionBatchNo/WorkOrderNo/SalesOrderNo 属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(w => batchNoFilter.Values.Contains(w.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var workOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("WorkOrderNo", StringComparison.OrdinalIgnoreCase));
            if (workOrderNoFilter != null && workOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(w => w.ProductionBatch.WorkOrderNo != null
                    && workOrderNoFilter.Values.Contains(w.ProductionBatch.WorkOrderNo));
                query.Filters.Remove(workOrderNoFilter);
            }

            var salesOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SalesOrderNo", StringComparison.OrdinalIgnoreCase));
            if (salesOrderNoFilter != null && salesOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(w => w.ProductionBatch.SalesOrderNo != null
                    && salesOrderNoFilter.Values.Contains(w.ProductionBatch.SalesOrderNo));
                query.Filters.Remove(salesOrderNoFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("productionbatchno", false) => queryable.OrderBy(w => w.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(w => w.ProductionBatch.ProductionBatchNo),
            ("workorderno", false) => queryable.OrderBy(w => w.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(w => w.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(w => w.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(w => w.ProductionBatch.SalesOrderNo ?? ""),
            ("weighprocessname", false) => queryable.OrderBy(w => w.WeighProcessName ?? ""),
            ("weighprocessname", true) => queryable.OrderByDescending(w => w.WeighProcessName ?? ""),
            ("weighprocessspec", false) => queryable.OrderBy(w => w.WeighProcessSpec ?? ""),
            ("weighprocessspec", true) => queryable.OrderByDescending(w => w.WeighProcessSpec ?? ""),
            ("processname", false) => queryable.OrderBy(w => w.ProcessName),
            ("processname", true) => queryable.OrderByDescending(w => w.ProcessName),
            ("manufacturingspec", false) => queryable.OrderBy(w => w.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(w => w.ManufacturingSpec ?? ""),
            ("sequencenumber", false) => queryable.OrderBy(w => w.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(w => w.SequenceNumber),
            ("quantity", false) => queryable.OrderBy(w => w.Quantity),
            ("quantity", true) => queryable.OrderByDescending(w => w.Quantity),
            ("weight", false) => queryable.OrderBy(w => w.Weight),
            ("weight", true) => queryable.OrderByDescending(w => w.Weight),
            ("unitweight", false) => queryable.OrderBy(w => w.Quantity > 0 ? w.Weight / w.Quantity : 0m),
            ("unitweight", true) => queryable.OrderByDescending(w => w.Quantity > 0 ? w.Weight / w.Quantity : 0m),
            ("weighdate", false) => queryable.OrderBy(w => w.WeighDate),
            ("weighdate", true) => queryable.OrderByDescending(w => w.WeighDate),
            ("weighman", false) => queryable.OrderBy(w => w.WeighMan ?? ""),
            ("weighman", true) => queryable.OrderByDescending(w => w.WeighMan ?? ""),
            ("tagno", false) => queryable.OrderBy(w => w.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(w => w.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(w => w.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(w => w.PlantGrade ?? ""),
            ("remark", false) => queryable.OrderBy(w => w.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(w => w.Remark ?? ""),
            ("datasource", false) => queryable.OrderBy(w => w.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(w => w.DataSource ?? ""),
            ("updatedtime", false) => queryable.OrderBy(w => w.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(w => w.UpdatedTime),
            _ => query.IsDescending
                ? queryable.OrderByDescending(w => w.CreatedTime)
                : queryable.OrderBy(w => w.CreatedTime)
        };

        var entities = await queryable.Skip(query.Skip).Take(query.PageSize).ToListAsync();
        var counts = await GetAttachmentCountsAsync(entities.Select(e => e.Id).ToList());

        return new PagedResult<BatchWeighingDto>
        {
            Items = entities.Select(e => MapToDto(e, counts.GetValueOrDefault(e.Id))).ToList(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<BatchWeighingDto?> GetByBatchProcessGroupAsync(int productionBatchId, int processGroupId)
    {
        // 同一批次同一生产模式可跨天多次称重，取最近一次（与委外自动填充口径一致）
        var entity = await _context.BatchWeighings
            .AsNoTracking()
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .Where(w => w.ProductionBatchId == productionBatchId
                && w.ProcessGroupId == processGroupId)
            .OrderByDescending(w => w.WeighDate)
            .ThenByDescending(w => w.Id)
            .FirstOrDefaultAsync();

        if (entity == null) return null;

        var attachmentCount = await _context.BatchWeighingAttachments
            .AsNoTracking()
            .CountAsync(a => a.BatchWeighingId == entity.Id);

        return MapToDto(entity, attachmentCount);
    }

    public async Task<BatchWeighingBatchInfoDto> GetBatchInfoAsync(string productionBatchNo)
    {
        var batchNo = productionBatchNo?.Trim();
        if (string.IsNullOrWhiteSpace(batchNo))
            throw new BusinessException("生产批号不能为空");

        var batch = await _context.ProductionBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo)
            ?? throw new BusinessException($"批次不存在: {batchNo}");

        var processGroups = await _context.ProcessGroups.AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .OrderBy(pg => pg.SequenceNumber)
            .ToListAsync();

        // 只取「今天」已有的称重，用于把今日已称的模式置灰；跨天允许多次，故不能按模式整体判已称
        var today = DateTime.Today;
        var tomorrow = today.AddDays(1);
        var weighedGroupIds = await _context.BatchWeighings.AsNoTracking()
            .Where(w => w.ProductionBatchId == batch.Id && w.WeighDate >= today && w.WeighDate < tomorrow)
            .Select(w => w.ProcessGroupId)
            .ToListAsync();
        var weighedSet = weighedGroupIds.ToHashSet();

        return new BatchWeighingBatchInfoDto
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            SalesOrderNo = batch.SalesOrderNo,
            PlantGrade = batch.PlantGrade,
            TagNo = batch.TagNo,
            Specification = batch.Specification,
            ProcessGroups = BuildProcessGroupOptions(processGroups, weighedSet)
        };
    }

    public async Task<List<BatchWeighingDto>> GetByBatchNoAsync(string productionBatchNo)
    {
        var batchNo = productionBatchNo?.Trim();
        if (string.IsNullOrWhiteSpace(batchNo))
            throw new BusinessException("生产批号不能为空");

        var entities = await _context.BatchWeighings
            .AsNoTracking()
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .Where(w => w.ProductionBatch.ProductionBatchNo == batchNo)
            .OrderBy(w => w.SequenceNumber)
            .ThenBy(w => w.WeighDate)
            .ToListAsync();

        var counts = await GetAttachmentCountsAsync(entities.Select(e => e.Id).ToList());
        return entities.Select(e => MapToDto(e, counts.GetValueOrDefault(e.Id))).ToList();
    }

    /// <summary>
    /// 为批次内每个生产模式给出「下生产模式」：其**后**第一个含变形工段的生产模式。
    /// <para>
    /// 严格「其后」不含自身：所选模式是刚完成的状态，称重发生在下一个变形模式开始前。
    /// 若含自身，多道变形（如「60冷轧」→「30冷轧」）时第二道会命中第一道自身，
    /// 被唯一索引判成「已称重」而无法录入。
    /// </para>
    /// </summary>
    private static List<BatchWeighingProcessGroupOptionDto> BuildProcessGroupOptions(
        List<ProcessGroup> orderedGroups,
        HashSet<int> weighedGroupIds)
    {
        var hasDeformation = orderedGroups
            .Select(pg => pg.GetNonEmptySections().Any(s => IsDeformationSection(s.SectionName)))
            .ToList();

        var options = new List<BatchWeighingProcessGroupOptionDto>(orderedGroups.Count);
        for (var i = 0; i < orderedGroups.Count; i++)
        {
            ProcessGroup? next = null;
            for (var j = i + 1; j < orderedGroups.Count; j++)
            {
                if (!hasDeformation[j]) continue;
                next = orderedGroups[j];
                break;
            }

            var pg = orderedGroups[i];
            options.Add(new BatchWeighingProcessGroupOptionDto
            {
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                SequenceNumber = pg.SequenceNumber,
                NextProcessGroupId = next?.Id,
                NextProcessName = next?.ProcessName,
                NextManufacturingSpec = next?.ManufacturingSpec,
                // weighedGroupIds 只含「今天」的记录：同日已称才置灰，跨天可继续录入
                HasWeighing = next != null && weighedGroupIds.Contains(next.Id)
            });
        }

        return options;
    }

    // ========== 写入 ==========

    public async Task<BatchWeighingDto> CreateAsync(CreateBatchWeighingRequest request)
    {
        var created = await CreateManyAsync(new CreateBatchWeighingsRequest
        {
            Items = new List<CreateBatchWeighingRequest> { request }
        });
        return created[0];
    }

    public async Task<List<BatchWeighingDto>> CreateManyAsync(CreateBatchWeighingsRequest request)
    {
        var items = request?.Items ?? new List<CreateBatchWeighingRequest>();
        if (items.Count == 0)
            throw new BusinessException("没有可提交的称重记录");

        var batchCache = new Dictionary<string, ProductionBatch>(StringComparer.OrdinalIgnoreCase);
        var groupsCache = new Dictionary<int, List<ProcessGroup>>();
        // 本次提交内同键（同批次 + 同下生产模式 + 同一天）出现多次：后者覆盖前者
        var seenIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        var errors = new List<string>();
        var entities = new List<BatchWeighing>();
        // 称重上限 = 批次领料重量 × 上限比率（与委外发出重量同口径；留余量吸收磅差）
        var inputWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "InputWeightMaxRatio", 1.05m);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var rowNo = i + 1;
            var batchNo = item.ProductionBatchNo?.Trim();

            if (string.IsNullOrWhiteSpace(batchNo))
            {
                errors.Add($"第{rowNo}行：生产批号不能为空");
                continue;
            }

            if (!batchCache.TryGetValue(batchNo, out var batch))
            {
                batch = await _context.ProductionBatches.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);
                if (batch == null)
                {
                    errors.Add($"第{rowNo}行：批次不存在「{batchNo}」");
                    continue;
                }
                batchCache[batchNo] = batch;
            }

            if (!groupsCache.TryGetValue(batch.Id, out var groups))
            {
                groups = await _context.ProcessGroups.AsNoTracking()
                    .Where(pg => pg.ProductionBatchId == batch.Id)
                    .OrderBy(pg => pg.SequenceNumber)
                    .ToListAsync();
                groupsCache[batch.Id] = groups;
            }

            var selected = groups.FirstOrDefault(g => g.Id == item.WeighProcessGroupId);
            if (selected == null)
            {
                errors.Add($"第{rowNo}行：所选生产模式不属于批次「{batchNo}」");
                continue;
            }

            var next = FindNextDeformationGroup(groups, selected);
            if (next == null)
            {
                errors.Add($"第{rowNo}行：生产模式「{selected.ProcessName}」之后没有含变形工段的生产模式，无需称重");
                continue;
            }

            // 称重人：只校验启用员工存在性（不做职责硬校验，允许档案外自由文本）
            if (!string.IsNullOrWhiteSpace(item.WeighMan))
            {
                try
                {
                    await _operatorNameValidator.EnsureValidOrThrowAsync(item.WeighMan, $"第{rowNo}行");
                }
                catch (BusinessException ex)
                {
                    errors.Add(ex.Message);
                    continue;
                }
            }

            if (item.Quantity <= 0)
            {
                errors.Add($"第{rowNo}行：坯料支数必须大于 0");
                continue;
            }
            if (item.Weight <= 0)
            {
                errors.Add($"第{rowNo}行：坯料重量必须大于 0");
                continue;
            }
            if (batch.InputWeight.HasValue)
            {
                var maxWeight = batch.InputWeight.Value * inputWeightMaxRatio;
                if (item.Weight > maxWeight)
                {
                    errors.Add($"第{rowNo}行：坯料重量({item.Weight})不能超过批次领料重量({batch.InputWeight})的 {inputWeightMaxRatio:P0} 上限({maxWeight:0.#})");
                    continue;
                }
            }

            var weighDate = item.WeighDate == default ? DateTime.Today : item.WeighDate.Date;

            var entity = new BatchWeighing
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = next.Id,
                ProductionBatchNo = batch.ProductionBatchNo,
                WeighProcessName = selected.ProcessName,
                WeighProcessSpec = selected.ManufacturingSpec,
                ProcessName = next.ProcessName,
                ManufacturingSpec = next.ManufacturingSpec,
                SequenceNumber = next.SequenceNumber,
                Quantity = item.Quantity,
                Weight = item.Weight,
                WeighDate = weighDate,
                WeighMan = item.WeighMan?.Trim(),
                TagNo = string.IsNullOrWhiteSpace(item.TagNo) ? batch.TagNo : item.TagNo.Trim(),
                PlantGrade = string.IsNullOrWhiteSpace(item.PlantGrade) ? batch.PlantGrade : item.PlantGrade.Trim(),
                Remark = item.Remark?.Trim(),
                DataSource = DataSourceKeys.Normalize(item.DataSource)
            };

            // 本次提交内同键（同批次 + 同下生产模式 + 同一天）：后者覆盖前者
            var key = $"{batch.Id}|{next.Id}|{weighDate:yyyyMMdd}";
            if (seenIndexes.TryGetValue(key, out var existingIndex))
                entities[existingIndex] = entity;
            else
            {
                seenIndexes[key] = entities.Count;
                entities.Add(entity);
            }
        }

        if (errors.Count > 0)
            throw new BusinessException(string.Join("；", errors));

        // 同日同键的旧记录 →「删旧建新」覆盖（连同照片附件一并删除）
        var batchIds = entities.Select(e => e.ProductionBatchId).Distinct().ToList();
        var minDate = entities.Min(e => e.WeighDate);
        var maxDate = entities.Max(e => e.WeighDate);
        var existingRows = await _context.BatchWeighings
            .Include(w => w.Attachments)
            .Where(w => batchIds.Contains(w.ProductionBatchId)
                && w.WeighDate >= minDate && w.WeighDate < maxDate.AddDays(1))
            .ToListAsync();
        var replaceKeys = entities
            .Select(e => (e.ProductionBatchId, e.ProcessGroupId, e.WeighDate.Date))
            .ToHashSet();
        var toDelete = existingRows
            .Where(w => replaceKeys.Contains((w.ProductionBatchId, w.ProcessGroupId, w.WeighDate.Date)))
            .ToList();
        var storedNames = toDelete
            .SelectMany(w => w.Attachments.Select(a => a.StoredName))
            .ToList();

        // 先删旧再插新（避免唯一索引 UK_BatchWeighing_Batch_Group_Date 冲突）；关系库用事务包裹
        if (_context.Database.IsRelational())
        {
            await using var tx = await _context.Database.BeginTransactionAsync();
            if (toDelete.Count > 0)
            {
                _context.BatchWeighings.RemoveRange(toDelete);
                await _context.SaveChangesAsync();
            }
            _context.BatchWeighings.AddRange(entities);
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }
        else
        {
            if (toDelete.Count > 0)
            {
                _context.BatchWeighings.RemoveRange(toDelete);
                await _context.SaveChangesAsync();
            }
            _context.BatchWeighings.AddRange(entities);
            await _context.SaveChangesAsync();
        }

        // 旧记录的照片文件在入库成功后清理
        foreach (var storedName in storedNames)
            await _storage.DeleteAsync(storedName);

        // 称重是「实时理论成品支」的来源之一 → 刷新涉及批次的跟踪字段
        await _productionRecordService.BatchUpdateBatchTrackingAsync(batchIds);

        _logger.LogInformation("轧拉坯称重已批量创建 {Count} 条，覆盖旧记录 {Replaced} 条", entities.Count, toDelete.Count);

        var createdIds = entities.Select(e => e.Id).ToList();
        var saved = await _context.BatchWeighings
            .AsNoTracking()
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .Where(w => createdIds.Contains(w.Id))
            .ToListAsync();

        return saved
            .OrderBy(w => createdIds.IndexOf(w.Id))
            .Select(w => MapToDto(w, 0))
            .ToList();
    }

    /// <summary>
    /// 从 selected 之后（不含自身）找到第一个含变形工段的生产模式；找不到返回 null（无需称重）。
    /// </summary>
    private static ProcessGroup? FindNextDeformationGroup(List<ProcessGroup> orderedGroups, ProcessGroup selected)
    {
        foreach (var pg in orderedGroups)
        {
            if (pg.SequenceNumber <= selected.SequenceNumber) continue;
            if (pg.GetNonEmptySections().Any(s => IsDeformationSection(s.SectionName)))
                return pg;
        }
        return null;
    }

    public async Task<BatchWeighingDto> UpdateAsync(int id, UpdateBatchWeighingRequest request)
    {
        var entity = await _context.BatchWeighings
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .FirstOrDefaultAsync(w => w.Id == id)
            ?? throw new BusinessException("轧拉坯称重记录不存在");

        if (request.Quantity <= 0)
            throw new BusinessException("坯料支数必须大于 0");
        if (request.Weight <= 0)
            throw new BusinessException("坯料重量必须大于 0");
        if (entity.ProductionBatch?.InputWeight is decimal inputWeight)
        {
            var inputWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "InputWeightMaxRatio", 1.05m);
            var maxWeight = inputWeight * inputWeightMaxRatio;
            if (request.Weight > maxWeight)
                throw new BusinessException(
                    $"坯料重量({request.Weight})不能超过批次领料重量({inputWeight})的 {inputWeightMaxRatio:P0} 上限({maxWeight:0.#})");
        }

        // 编辑可改称重日期：改后仍须满足「同批次 + 同下生产模式 + 同一天」唯一（排除自身）
        var weighDate = request.WeighDate.HasValue ? request.WeighDate.Value.Date : entity.WeighDate.Date;
        var nextDay = weighDate.AddDays(1);
        var sameDayExists = await _context.BatchWeighings.AsNoTracking()
            .AnyAsync(w => w.Id != id
                && w.ProductionBatchId == entity.ProductionBatchId
                && w.ProcessGroupId == entity.ProcessGroupId
                && w.WeighDate >= weighDate && w.WeighDate < nextDay);
        if (sameDayExists)
            throw new BusinessException(
                $"该批次在进入生产模式「{entity.ProcessName}」前、{weighDate:yyyy-MM-dd} 已有称重记录，同一天不能重复");

        // 称重人：只校验启用员工存在性（不做职责硬校验）
        if (!string.IsNullOrWhiteSpace(request.WeighMan))
            await _operatorNameValidator.EnsureValidOrThrowAsync(request.WeighMan);

        entity.Quantity = request.Quantity;
        entity.Weight = request.Weight;
        entity.WeighDate = weighDate;
        if (request.WeighMan != null)
            entity.WeighMan = request.WeighMan.Trim();
        if (request.Remark != null)
            entity.Remark = request.Remark.Trim();
        // 编辑视为手工操作：来源留空按手工处理
        entity.DataSource = DataSourceKeys.Normalize(request.DataSource);

        await _context.SaveChangesAsync();

        // 称重数值变更影响「实时理论成品支」→ 刷新批次跟踪字段
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        var attachmentCount = await _context.BatchWeighingAttachments
            .AsNoTracking()
            .CountAsync(a => a.BatchWeighingId == entity.Id);

        return MapToDto(entity, attachmentCount);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.BatchWeighings
            .Include(w => w.Attachments)
            .FirstOrDefaultAsync(w => w.Id == id)
            ?? throw new BusinessException("轧拉坯称重记录不存在");

        var storedNames = entity.Attachments.Select(a => a.StoredName).ToList();
        var batchId = entity.ProductionBatchId;

        _context.BatchWeighings.Remove(entity);
        await _context.SaveChangesAsync();

        // 删除称重影响「实时理论成品支」→ 刷新批次跟踪字段
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batchId);

        foreach (var storedName in storedNames)
            await _storage.DeleteAsync(storedName);

        _logger.LogInformation("轧拉坯称重已删除：Id={Id}", id);
    }

    // ========== 照片附件 ==========

    public async Task<List<BatchWeighingAttachmentDto>> GetAttachmentsAsync(int id)
    {
        return await _context.BatchWeighingAttachments
            .AsNoTracking()
            .Where(a => a.BatchWeighingId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new BatchWeighingAttachmentDto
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

    public async Task<BatchWeighingAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType)
    {
        var exists = await _context.BatchWeighings.AnyAsync(w => w.Id == id);
        if (!exists) throw new BusinessException($"轧拉坯称重记录不存在(Id={id})");

        var count = await _context.BatchWeighingAttachments.CountAsync(a => a.BatchWeighingId == id);
        if (count >= ProductionRecordPhotoLimits.PerRecord)
            throw new BusinessException($"照片数量已达上限（{ProductionRecordPhotoLimits.PerRecord} 张）");

        // IFormFile 流可寻址，直接取长度；不可寻址时由后端兜底为 0（仅展示用途）
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new BatchWeighingAttachment
        {
            BatchWeighingId = id,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.BatchWeighingAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new BatchWeighingAttachmentDto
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
        var att = await _context.BatchWeighingAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.BatchWeighingId == id);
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
        var att = await _context.BatchWeighingAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.BatchWeighingId == id)
            ?? throw new BusinessException("照片不存在");

        _context.BatchWeighingAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的称重记录");

        var entities = await _context.BatchWeighings
            .AsNoTracking()
            .Include(w => w.ProductionBatch)
            .Include(w => w.ProcessGroup)
            .Where(w => ids.Contains(w.Id))
            .OrderBy(w => w.WeighDate).ThenBy(w => w.Id)
            .ToListAsync();

        if (entities.Count == 0)
            throw new BusinessException("未找到选中的称重数据");

        var attachmentCounts = await GetAttachmentCountsAsync(entities.Select(e => e.Id).ToList());
        var processNameMap = _processDefService != null
            ? await _processDefService.GetProcessNameMapAsync()
            : null;
        var rows = entities
            .Select(e => ToPrintDict(MapToDto(e, attachmentCounts.GetValueOrDefault(e.Id)), processNameMap))
            .ToList();

        // 护栏：前端请求打印列必须已在 ToPrintDict 注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影(ToPrintDict)中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("轧拉坯称重列表", rows, columns ?? []);
    }

    /// <summary>打印投影（与前端列表 RenderCell 显示口径保持一致）</summary>
    private static Dictionary<string, object> ToPrintDict(BatchWeighingDto dto, IReadOnlyDictionary<string, string>? processNameMap) => new()
    {
        ["WeighDate"] = dto.WeighDate.ToString("yyyy-MM-dd"),
        ["WeighMan"] = dto.WeighMan ?? "",
        ["ProductionBatchNo"] = dto.ProductionBatchNo,
        ["TagNo"] = dto.TagNo ?? "",
        ["WorkOrderNo"] = dto.WorkOrderNo ?? "",
        ["SalesOrderNo"] = dto.SalesOrderNo ?? "",
        ["WeighProcessName"] = ProcessDisplayText(dto.WeighProcessName, processNameMap),
        ["PlantGrade"] = dto.PlantGrade ?? "",
        ["WeighProcessSpec"] = FormatSpecification(dto.WeighProcessSpec),
        ["Quantity"] = dto.Quantity,
        ["Weight"] = WeightRoundingHelper.Round(dto.Weight).ToString("G29"),
        ["UnitWeight"] = dto.UnitWeight.HasValue ? WeightRoundingHelper.Round(dto.UnitWeight.Value).ToString("G29") : "",
        ["Remark"] = dto.Remark ?? "",
        ["AttachmentCount"] = dto.AttachmentCount > 0 ? dto.AttachmentCount.ToString() : "",
        ["ProcessName"] = ProcessDisplayText(dto.ProcessName, processNameMap),
        ["ManufacturingSpec"] = FormatSpecification(dto.ManufacturingSpec),
        ["DeformationSections"] = string.Join("、", dto.DeformationSections),
        ["SequenceNumber"] = dto.SequenceNumber,
        ["DataSource"] = string.IsNullOrWhiteSpace(dto.DataSource) ? "手动" : StringEnumDisplayHelper.GetDataSourceText(dto.DataSource),
        ["UpdatedTime"] = dto.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
    };

    /// <summary>生产模式 Key/中文 → 打印显示中文（配置表优先，ProcessKeys 兜底）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>规格去零显示（与前端 DisplayHelper.FormatSpecification 一致）</summary>
    private static string FormatSpecification(string? specification)
    {
        if (string.IsNullOrEmpty(specification)) return "";
        var parts = specification.Split('*');
        if (parts.Length != 2) return specification;
        var od = decimal.TryParse(parts[0], out var odValue) ? odValue.ToString("G29") : parts[0];
        var wt = decimal.TryParse(parts[1], out var wtValue) ? wtValue.ToString("G29") : parts[1];
        return $"{od}*{wt}";
    }

    // ========== 映射 ==========

    /// <summary>批量取照片张数（按称重记录 Id 分组），供列表「附加照片」列展示。</summary>
    private async Task<Dictionary<int, int>> GetAttachmentCountsAsync(List<int> ids)
    {
        if (ids.Count == 0) return new Dictionary<int, int>();

        return await _context.BatchWeighingAttachments
            .AsNoTracking()
            .Where(a => ids.Contains(a.BatchWeighingId))
            .GroupBy(a => a.BatchWeighingId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count);
    }

    private static BatchWeighingDto MapToDto(BatchWeighing entity, int attachmentCount)
    {
        var batch = entity.ProductionBatch;
        var pg = entity.ProcessGroup;

        return new BatchWeighingDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProductionBatchNo = batch?.ProductionBatchNo ?? string.Empty,
            WorkOrderNo = batch?.WorkOrderNo,
            SalesOrderNo = batch?.SalesOrderNo,
            WeighProcessName = entity.WeighProcessName,
            WeighProcessSpec = entity.WeighProcessSpec,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SequenceNumber = entity.SequenceNumber,
            DeformationSections = pg == null
                ? new List<string>()
                : pg.GetNonEmptySections()
                    .Where(s => IsDeformationSection(s.SectionName))
                    .Select(s => s.SectionName)
                    .ToList(),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            WeighDate = entity.WeighDate,
            WeighMan = entity.WeighMan,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            Remark = entity.Remark,
            AttachmentCount = attachmentCount,
            DataSource = entity.DataSource,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }
}
