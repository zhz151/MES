using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Quality;

/// <summary>
/// 巡检单服务 — 质量检验的一种类型（过程巡检记录）。
/// 记录模式对齐自检反馈：从批次冗余工单号/牌号，从生产模式对齐执行序号；
/// 2026-12-11 重构：巡检内容描述 + 结果判定 + 现场处理 + 上报（不合格时可推不合格报告）。
/// </summary>
public class InspectionPatrolService : IInspectionPatrolService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IAttachmentStorage _storage;
    private readonly IProcessDefinitionService _processDefinitionService;
    private readonly ISectionNameDisplayService _sectionNameDisplayService;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IConfigParameterService? _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new(StringComparer.OrdinalIgnoreCase);

    public InspectionPatrolService(
        AppDbContext context,
        IMemoryCache cache,
        IAttachmentStorage storage,
        IProcessDefinitionService processDefinitionService,
        ISectionNameDisplayService sectionNameDisplayService,
        IOperatorNameValidator operatorNameValidator,
        IConfigParameterService? configService = null)
    {
        _context = context;
        _cache = cache;
        _storage = storage;
        _processDefinitionService = processDefinitionService;
        _sectionNameDisplayService = sectionNameDisplayService;
        _operatorNameValidator = operatorNameValidator;
        _configService = configService;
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

    /// <summary>每类照片张数上限（QualityThreshold.PhotoMaxPerType，默认 4）</summary>
    private async Task<int> GetPhotoMaxPerTypeAsync()
        => QualityPhotoLimits.ResolvePerType(await GetConfigAsync(
            QualityThresholdKeys.Category,
            QualityThresholdKeys.PhotoMaxPerTypeKey,
            QualityThresholdKeys.PhotoMaxPerTypeDefault));

    public int MaxAttachmentPerType => InspectionPatrolPhotoTypes.MaxPerType;

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    // ========== 查询 ==========

    public async Task<PagedResult<InspectionPatrolDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.InspectionPatrols
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatchNo.Contains(kw) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                r.Inspector.Contains(kw) ||
                r.ProcessName.Contains(kw) ||
                r.SectionName.Contains(kw) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.ProductionUnit != null && r.ProductionUnit.Contains(kw)) ||
                r.InspectionContent.Contains(kw) ||
                (r.OnSiteAction != null && r.OnSiteAction.Contains(kw)) ||
                (r.DataSource != null && r.DataSource.Contains(kw)));
        }

        if (query.ReportDateFrom.HasValue)
            queryable = queryable.Where(r => r.PatrolDate >= query.ReportDateFrom.Value);
        if (query.ReportDateTo.HasValue)
            queryable = queryable.Where(r => r.PatrolDate < query.ReportDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFilters(query.Filters);
        var totalCount = await queryable.CountAsync();
        queryable = queryable.ApplySort(query.SortBy ?? "patroldate", query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToSummaryDto())
            .ToListAsync();

        await FillSalesOrderNosAsync(items);

        return new PagedResult<InspectionPatrolDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<InspectionPatrolDto?> GetByIdAsync(int id)
    {
        var dto = await _context.InspectionPatrols
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(MapToSummaryDto())
            .FirstOrDefaultAsync();
        if (dto == null) return null;

        await FillSalesOrderNosAsync(new[] { dto });
        dto.Attachments = await GetAttachmentsAsync(id);
        dto.AttachmentCount = dto.Attachments.Count;
        return dto;
    }

    // ========== 增删改 ==========

    public async Task<InspectionPatrolDto> CreateAsync(CreateInspectionPatrolRequest request)
    {
        // 巡检人非空校验放这里而非 DTO 的 [Required]：扫码链由 ScanQualityService 先补巡检人再调用本方法，
        // 留在 DTO 上会在补值之前被 [ApiController] 模型校验拦下（2026-09-14 事故：扫码提交报「巡检人不能为空」）。
        if (string.IsNullOrWhiteSpace(request.Inspector))
            throw new BusinessException("巡检人不能为空");

        // 巡检人：只校验启用员工存在性（不做职责硬校验，允许档案外自由文本）
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Inspector, roleLabel: "巡检人");

        ValidateResultFields(request.InspectionContent, request.ResultJudgment, request.OnSiteAction);

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"生产批号不存在：{request.ProductionBatchNo}");

        var processGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var pgId = ResolveProcessGroupId(request.ProcessGroupId, request.ProcessName, request.ManufacturingSpec, processGroups);
        var seqNum = ResolveSequenceNumber(request.SequenceNumber, request.SectionName, pgId, processGroups);

        var entity = new InspectionPatrol
        {
            PatrolDate = request.PatrolDate,
            Inspector = request.Inspector,
            DataSource = string.IsNullOrWhiteSpace(request.DataSource) ? "MANUAL" : request.DataSource,
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            ProcessGroupId = pgId,
            ProcessName = request.ProcessName,
            ManufacturingSpec = request.ManufacturingSpec,
            SectionName = request.SectionName,
            SequenceNumber = seqNum,
            PlantGrade = batch.PlantGrade,
            ProductionUnit = request.ProductionUnit,
            InspectionContent = request.InspectionContent.Trim(),
            ResultJudgment = request.ResultJudgment,
            OnSiteAction = request.ResultJudgment == InspectionResultJudgment.Fail ? request.OnSiteAction?.Trim() : null,
            NeedReportToNcr = request.ResultJudgment == InspectionResultJudgment.Fail && request.NeedReportToNcr
        };

        _context.InspectionPatrols.Add(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("巡检单创建后读取失败");
    }

    public async Task<InspectionPatrolDto> UpdateAsync(int id, UpdateInspectionPatrolRequest request)
    {
        var entity = await _context.InspectionPatrols
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("巡检单不存在");

        ValidateResultFields(request.InspectionContent, request.ResultJudgment, request.OnSiteAction);

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"生产批号不存在：{request.ProductionBatchNo}");

        var processGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var processName = request.ProcessName ?? entity.ProcessName;
        var manufacturingSpec = request.ManufacturingSpec ?? entity.ManufacturingSpec;
        var sectionName = request.SectionName ?? entity.SectionName;

        var pgId = ResolveProcessGroupId(request.ProcessGroupId, processName, manufacturingSpec, processGroups);
        var seqNum = ResolveSequenceNumber(request.SequenceNumber ?? 0, sectionName, pgId, processGroups);

        // 巡检人：只校验启用员工存在性（不做职责硬校验）
        if (!string.IsNullOrWhiteSpace(request.Inspector))
            await _operatorNameValidator.EnsureValidOrThrowAsync(request.Inspector, roleLabel: "巡检人");

        entity.PatrolDate = request.PatrolDate;
        entity.Inspector = string.IsNullOrWhiteSpace(request.Inspector) ? entity.Inspector : request.Inspector;
        entity.ProductionBatchId = batch.Id;
        entity.ProductionBatchNo = batch.ProductionBatchNo;
        entity.WorkOrderNo = batch.WorkOrderNo;
        entity.ProcessGroupId = pgId;
        entity.ProcessName = processName;
        entity.ManufacturingSpec = manufacturingSpec;
        entity.SectionName = sectionName;
        entity.SequenceNumber = seqNum;
        entity.PlantGrade = batch.PlantGrade;
        entity.ProductionUnit = request.ProductionUnit;
        entity.InspectionContent = request.InspectionContent.Trim();
        entity.ResultJudgment = request.ResultJudgment;
        entity.OnSiteAction = request.ResultJudgment == InspectionResultJudgment.Fail ? request.OnSiteAction?.Trim() : null;
        entity.NeedReportToNcr = request.ResultJudgment == InspectionResultJudgment.Fail && request.NeedReportToNcr;

        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("巡检单更新后读取失败");
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.InspectionPatrols
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("巡检单不存在");

        // 先删磁盘文件（失败仅告警不阻断），再删主记录（附件行级联删除）
        foreach (var att in entity.Attachments)
            await _storage.DeleteAsync(att.StoredName);

        // 巡检单删除后由其「上报」生成的 Ncr 保留本体，仅断开来源引用
        // （DB 外键为 NO ACTION，避免与 NonconformingFeedback 的 SET NULL 构成多重级联路径）
        await ClearNcrSourceReferenceAsync(id);

        _context.InspectionPatrols.Remove(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();
    }

    /// <summary>
    /// 断开 Ncr 对巡检单的来源引用（仅删除巡检单时调用）。
    /// DB 外键为 NO ACTION（避免多重级联路径），故「删除巡检单保留 Ncr」须服务层把引用置空。
    /// </summary>
    private async Task ClearNcrSourceReferenceAsync(int patrolId)
    {
        var linkedNcrs = await _context.Ncrs
            .Where(n => n.InspectionPatrolId == patrolId)
            .ToListAsync();
        foreach (var ncr in linkedNcrs)
            ncr.InspectionPatrolId = null;
    }

    /// <summary>
    /// 按「批次 + 生产模式 + 工段」查询（扫码定位用），按 巡检日期/Id 倒序取新。
    /// </summary>
    public async Task<List<InspectionPatrolDto>> GetByKeyAsync(string batchNo, int processGroupId, string sectionName)
    {
        if (string.IsNullOrWhiteSpace(batchNo)) return new List<InspectionPatrolDto>();

        return await _context.InspectionPatrols
            .AsNoTracking()
            .Where(r => r.ProductionBatchNo == batchNo
                        && r.ProcessGroupId == processGroupId
                        && r.SectionName == sectionName)
            .OrderByDescending(r => r.PatrolDate)
            .ThenByDescending(r => r.Id)
            .Select(MapToSummaryDto())
            .ToListAsync();
    }

    // ========== 筛选/带出 ==========

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.InspectionPatrolFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.InspectionPatrols
                .AsNoTracking()
                .Select(r => new
                {
                    r.Inspector,
                    r.ProductionBatchNo,
                    r.WorkOrderNo,
                    r.ProcessName,
                    r.SectionName,
                    r.ManufacturingSpec,
                    r.PlantGrade,
                    r.ProductionUnit,
                    r.DataSource,
                    r.PatrolDate,
                    r.InspectionContent
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Inspector"] = Distinct(all.Select(x => x.Inspector)),
                ["ProductionBatchNo"] = Distinct(all.Select(x => x.ProductionBatchNo)),
                ["WorkOrderNo"] = Distinct(all.Select(x => x.WorkOrderNo)),
                ["ProcessName"] = Distinct(all.Select(x => x.ProcessName)),
                ["SectionName"] = Distinct(all.Select(x => x.SectionName)),
                ["ManufacturingSpec"] = Distinct(all.Select(x => x.ManufacturingSpec)),
                ["PlantGrade"] = Distinct(all.Select(x => x.PlantGrade)),
                ["ProductionUnit"] = Distinct(all.Select(x => x.ProductionUnit)),
                ["DataSource"] = Distinct(all.Select(x => x.DataSource)),
                ["InspectionContent"] = Distinct(all.Select(x => x.InspectionContent)),
                ["PatrolDate"] = all.Select(x => x.PatrolDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<InspectionPatrolLookupResultDto?> LookupBatchAsync(string batchNo)
    {
        if (string.IsNullOrWhiteSpace(batchNo)) return null;

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.ProductionBatchNo == batchNo)
            .Select(b => new
            {
                b.Id,
                b.ProductionBatchNo,
                b.WorkOrderNo,
                b.PlantGrade,
                b.CurrentOutsource,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentSectionCompleted,
                b.NextSectionName
            })
            .FirstOrDefaultAsync();
        if (batch == null) return null;

        var processGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .OrderBy(pg => pg.SequenceNumber)
            .ToListAsync();

        // 默认定位：在产当前工段 / 待产下一工段（与生产执行计划同口径），前端据此预选并标「在产/待产」
        var suggestion = BatchPositionHelper.Resolve(
            batch.CurrentGroupName,
            batch.CurrentSectionName,
            batch.CurrentSectionCompleted,
            batch.NextSectionName,
            processGroups);

        return new InspectionPatrolLookupResultDto
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            PlantGrade = batch.PlantGrade,
            CurrentOutsource = batch.CurrentOutsource,
            SuggestedProcessGroupId = suggestion.ProcessGroupId,
            SuggestedSectionKey = suggestion.SectionKey,
            SuggestedIsPending = suggestion.IsPending,
            ProcessGroups = processGroups.Select(pg => new InspectionPatrolProcessGroupOption
            {
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                Sections = pg.GetNonEmptySectionKeys().Select(s => s.SectionKey).ToList()
            }).ToList()
        };
    }

    public async Task<InspectionPatrolPositionOptionsDto> GetPositionOptionsAsync()
    {
        // 在产单位候选 = 区域车间字典（启用） ∪ 委外单位档案（启用），去重保序：车间在前、档案在后
        var workshopAreas = await _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey && d.IsEnabled)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.DisplayName)
            .Select(d => d.DisplayName)
            .ToListAsync();

        var vendors = await _context.OutsourceVendorProfiles
            .AsNoTracking()
            .Where(v => v.IsActive)
            .Select(v => v.VendorName)
            .ToListAsync();

        var productionUnits = new List<string>(workshopAreas.Count + vendors.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in workshopAreas.Concat(vendors.OrderBy(v => v, StringComparer.Ordinal)))
        {
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
                productionUnits.Add(name);
        }

        return new InspectionPatrolPositionOptionsDto
        {
            ProductionUnits = productionUnits
        };
    }

    // ========== 附件 ==========

    public async Task<List<InspectionPatrolAttachmentDto>> GetAttachmentsAsync(int patrolId)
    {
        return await _context.InspectionPatrolAttachments
            .AsNoTracking()
            .Where(a => a.PatrolId == patrolId)
            .OrderBy(a => a.PhotoType).ThenBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new InspectionPatrolAttachmentDto
            {
                Id = a.Id,
                PhotoType = a.PhotoType,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes,
                SortOrder = a.SortOrder,
                CreatedTime = a.CreatedTime
            })
            .ToListAsync();
    }

    public async Task<InspectionPatrolAttachmentDto> AddAttachmentAsync(
        int patrolId, string photoType, Stream content, string fileName, string contentType)
    {
        if (!InspectionPatrolPhotoTypes.IsValid(photoType))
            throw new BusinessException($"照片类型无效：{photoType}");

        var exists = await _context.InspectionPatrols.AnyAsync(r => r.Id == patrolId);
        if (!exists) throw new BusinessException("巡检单不存在");

        var count = await _context.InspectionPatrolAttachments
            .CountAsync(a => a.PatrolId == patrolId && a.PhotoType == photoType);
        var maxPerType = await GetPhotoMaxPerTypeAsync();
        if (count >= maxPerType)
            throw new BusinessException($"{InspectionPatrolPhotoTypes.ToChinese(photoType)}数量已达上限（{maxPerType} 张）");

        // 文件大小在上传流可寻址时先取（IFormFile 流可寻址），否则交给存储层写入后由返回名兜底为 0
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new InspectionPatrolAttachment
        {
            PatrolId = patrolId,
            PhotoType = photoType,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.InspectionPatrolAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new InspectionPatrolAttachmentDto
        {
            Id = entity.Id,
            PhotoType = entity.PhotoType,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(int patrolId, int attachmentId)
    {
        var att = await _context.InspectionPatrolAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.PatrolId == patrolId);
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

    public async Task DeleteAttachmentAsync(int patrolId, int attachmentId)
    {
        var att = await _context.InspectionPatrolAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.PatrolId == patrolId)
            ?? throw new BusinessException("附件不存在");

        _context.InspectionPatrolAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    // ========== 打印 ==========

    public async Task<byte[]> GetPrintPdfAsync(int patrolId)
    {
        var entity = await _context.InspectionPatrols
            .AsNoTracking()
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == patrolId)
            ?? throw new BusinessException("巡检单不存在");

        var patrolImages = new List<InspectionPatrolPrintHelper.PrintImage>();

        foreach (var att in entity.Attachments.OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
        {
            var bytes = await _storage.ReadAsync(att.StoredName);
            if (bytes is not { Length: > 0 }) continue;

            patrolImages.Add(new InspectionPatrolPrintHelper.PrintImage
            {
                FileName = att.FileName,
                Data = bytes
            });
        }

        // 生产模式/工段存英文 Key，打印层须转中文（配置表优先，兜底常量规范中文）
        var processNameMap = await _processDefinitionService.GetProcessNameMapAsync();
        var sectionNameMap = await _sectionNameDisplayService.GetSectionNameMapAsync();

        return InspectionPatrolPrintHelper.GeneratePdf(
            entity, patrolImages, processNameMap, sectionNameMap);
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的巡检单");

        var items = await _context.InspectionPatrols
            .AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .OrderBy(r => r.PatrolDate).ThenBy(r => r.Id)
            .Select(MapToSummaryDto())
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的巡检数据");

        await FillSalesOrderNosAsync(items);

        var processNameMap = await _processDefinitionService.GetProcessNameMapAsync();
        var sectionNameMap = await _sectionNameDisplayService.GetSectionNameMapAsync();
        var rows = items
            .Select(i => ToPrintDict(i, processNameMap, sectionNameMap))
            .ToList();

        // 护栏：前端请求打印列必须已在 ToPrintDict 注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影(ToPrintDict)中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("巡检单", rows, columns ?? []);
    }

    // ========== 私有辅助 ==========

    private void InvalidateFilterContexts() => _cache.Remove(CacheKeys.InspectionPatrolFilterContexts);

    private static List<string> Distinct(IEnumerable<string?> values)
        => values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct().OrderBy(v => v).ToList();

    /// <summary>巡检结果校验：内容必填；不合格时现场处理必填</summary>
    private static void ValidateResultFields(
        string? inspectionContent, InspectionResultJudgment judgment, string? onSiteAction)
    {
        if (string.IsNullOrWhiteSpace(inspectionContent))
            throw new BusinessException("巡检内容描述不能为空");

        if (judgment == InspectionResultJudgment.Fail && string.IsNullOrWhiteSpace(onSiteAction))
            throw new BusinessException("结果判定为不合格时，现场处理不能为空");
    }

    /// <summary>解析生产模式ID：优先用前端传入，否则按 生产模式名+制造规格 匹配</summary>
    private static int ResolveProcessGroupId(
        int? requested, string processName, string? manufacturingSpec, List<ProcessGroup> processGroups)
    {
        if (requested.HasValue && requested.Value > 0) return requested.Value;
        var matched = processGroups.FirstOrDefault(pg =>
            pg.ProcessName == processName && pg.ManufacturingSpec == manufacturingSpec);
        return matched?.Id ?? 0;
    }

    /// <summary>解析执行序号（工段步骤号）：定位生产模式后对齐，解析不到保留前端值兜底</summary>
    private static int ResolveSequenceNumber(
        int requested, string sectionName, int processGroupId, List<ProcessGroup> processGroups)
    {
        if (processGroupId <= 0) return requested;
        var pg = processGroups.FirstOrDefault(p => p.Id == processGroupId);
        var aligned = pg?.GetSectionSequence(sectionName);
        return aligned ?? requested;
    }

    /// <summary>
    /// 列表/详情回填订单号（实体只存生产批号字符串，无订单号列）。
    /// 供列表页把工单号挂「工单进度树」；未命中保持空，前端降级为纯文本。批量一次查询，避免逐行 N+1。
    /// </summary>
    private async Task FillSalesOrderNosAsync(IReadOnlyCollection<InspectionPatrolDto> items)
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
            .Select(b => new { b.ProductionBatchNo, b.SalesOrderNo })
            .ToListAsync();

        // ⚠️ SQL Server 大小写不敏感、C# 内存默认 Ordinal 区分大小写 → 必须显式 OrdinalIgnoreCase
        var map = rows
            .GroupBy(r => r.ProductionBatchNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SalesOrderNo, StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.ProductionBatchNo)) continue;
            if (map.TryGetValue(item.ProductionBatchNo, out var salesOrderNo))
                item.SalesOrderNo = salesOrderNo;
        }
    }

    /// <summary>打印投影（与前端列表 RenderCell 显示口径保持一致）</summary>
    private static Dictionary<string, object> ToPrintDict(
        InspectionPatrolDto dto,
        IReadOnlyDictionary<string, string>? processNameMap,
        IReadOnlyDictionary<string, string>? sectionNameMap) => new()
    {
        ["PatrolDate"] = dto.PatrolDate.ToString("yyyy-MM-dd"),
        ["Inspector"] = OperatorNameHelper.ToNamesOnly(dto.Inspector),
        ["ProductionBatchNo"] = dto.ProductionBatchNo,
        ["WorkOrderNo"] = dto.WorkOrderNo ?? "",
        ["ProcessName"] = ProcessDisplayText(dto.ProcessName, processNameMap),
        ["SectionName"] = SectionDisplayText(dto.SectionName, sectionNameMap),
        ["PlantGrade"] = dto.PlantGrade ?? "",
        ["ManufacturingSpec"] = dto.ManufacturingSpec ?? "",
        ["ProductionUnit"] = dto.ProductionUnit ?? "",
        ["InspectionContent"] = dto.InspectionContent ?? "",
        ["ResultJudgment"] = EnumHelper.GetDisplayName(dto.ResultJudgment),
        ["OnSiteAction"] = dto.OnSiteAction ?? "",
        ["NeedReportToNcr"] = dto.ResultJudgment == InspectionResultJudgment.Fail && dto.NeedReportToNcr ? "是" : "否",
        ["AttachmentCount"] = dto.AttachmentCount > 0 ? $"{dto.AttachmentCount} 张" : "-",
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

    /// <summary>工段 Key/中文 → 打印显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>列表/详情共用投影（不含明细与附件集合，仅计数，避免笛卡尔积）</summary>
    private static System.Linq.Expressions.Expression<Func<InspectionPatrol, InspectionPatrolDto>> MapToSummaryDto() => e => new InspectionPatrolDto
    {
        Id = e.Id,
        PatrolDate = e.PatrolDate,
        Inspector = e.Inspector,
        DataSource = e.DataSource,
        ProductionBatchId = e.ProductionBatchId,
        ProductionBatchNo = e.ProductionBatchNo,
        WorkOrderNo = e.WorkOrderNo,
        ProcessGroupId = e.ProcessGroupId,
        ProcessName = e.ProcessName,
        ManufacturingSpec = e.ManufacturingSpec,
        SectionName = e.SectionName,
        SequenceNumber = e.SequenceNumber,
        PlantGrade = e.PlantGrade,
        ProductionUnit = e.ProductionUnit,
        InspectionContent = e.InspectionContent,
        ResultJudgment = e.ResultJudgment,
        OnSiteAction = e.OnSiteAction,
        NeedReportToNcr = e.NeedReportToNcr,
        AttachmentCount = e.Attachments.Count,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime
    };
}
