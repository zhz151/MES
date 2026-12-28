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
/// 自检反馈单服务 — 只登记问题（含问题照片），处置由质量负责人在不合格报告中决定。
/// 记录模式对齐生产记录：从批次冗余工单号/牌号，从生产模式对齐执行序号，产类自动计算。
/// 2026-12-10 起只做「生产工段自报」，不再登记来料/不合格支数、重量与检验项目。
/// </summary>
public class NonconformingFeedbackService : INonconformingFeedbackService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IAttachmentStorage _storage;
    private readonly IProcessDefinitionService _processDefinitionService;
    private readonly ISectionNameDisplayService _sectionNameDisplayService;
    private readonly IConfigParameterService? _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new(StringComparer.OrdinalIgnoreCase);

    public NonconformingFeedbackService(
        AppDbContext context,
        IMemoryCache cache,
        IAttachmentStorage storage,
        IProcessDefinitionService processDefinitionService,
        ISectionNameDisplayService sectionNameDisplayService,
        IConfigParameterService? configService = null)
    {
        _context = context;
        _cache = cache;
        _storage = storage;
        _processDefinitionService = processDefinitionService;
        _sectionNameDisplayService = sectionNameDisplayService;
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

    /// <summary>附件张数上限（按记录计数，QualityThreshold.PhotoMaxPerRecord，默认 4，单一出口见 QualityPhotoLimits）</summary>
    private async Task<int> GetPhotoMaxPerRecordAsync()
        => QualityPhotoLimits.ResolvePerRecord(await GetConfigAsync(
            QualityThresholdKeys.Category,
            QualityThresholdKeys.PhotoMaxPerRecordKey,
            QualityThresholdKeys.PhotoMaxPerRecordDefault));

    public int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    // ========== 查询 ==========

    public async Task<PagedResult<NonconformingFeedbackDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.NonconformingFeedbacks
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatchNo.Contains(kw) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                r.Reporter.Contains(kw) ||
                r.ProcessName.Contains(kw) ||
                (r.SectionName != null && r.SectionName.Contains(kw)) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.ProblemDescription != null && r.ProblemDescription.Contains(kw)) ||
                (r.OnSiteAction != null && r.OnSiteAction.Contains(kw)) ||
                (r.DataSource != null && r.DataSource.Contains(kw)));
        }

        if (query.ReportDateFrom.HasValue)
            queryable = queryable.Where(r => r.ReportDate >= query.ReportDateFrom.Value);
        if (query.ReportDateTo.HasValue)
            queryable = queryable.Where(r => r.ReportDate < query.ReportDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFiltersWithProcessMode(query.Filters, "ProcessName");
        var totalCount = await queryable.CountAsync();
        queryable = ApplySorting(queryable, query.SortBy ?? "reportdate", query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToDto()).ToListAsync();

        await FillSalesOrderNosAsync(items);

        return new PagedResult<NonconformingFeedbackDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<NonconformingFeedbackDto?> GetByIdAsync(int id)
    {
        var dto = await _context.NonconformingFeedbacks
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(MapToDto())
            .FirstOrDefaultAsync();
        if (dto == null) return null;

        await FillSalesOrderNosAsync(new[] { dto });
        dto.Attachments = await GetAttachmentsAsync(id);
        dto.AttachmentCount = dto.Attachments.Count;
        return dto;
    }

    // ========== 增删改 ==========

    public async Task<NonconformingFeedbackDto> CreateAsync(CreateNonconformingFeedbackRequest request)
    {
        // 反馈人非空校验放这里而非 DTO 的 [Required]：扫码链由 ScanQualityService 先补值（客户端所选优先）再调用本方法，
        // 留在 DTO 上会在补值之前被 [ApiController] 模型校验拦下（2026-09-14 事故：扫码提交报「反馈人不能为空」）。
        if (string.IsNullOrWhiteSpace(request.Reporter))
            throw new BusinessException("反馈人不能为空");
        if (string.IsNullOrWhiteSpace(request.ProblemDescription))
            throw new BusinessException("问题描述不能为空");

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"生产批号不存在：{request.ProductionBatchNo}");

        var processGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var sectionName = NormalizeSection(request.SectionName);

        var pgId = ResolveProcessGroupId(request.ProcessGroupId, request.ProcessName, request.ManufacturingSpec, processGroups);
        var seqNum = ResolveSequenceNumber(request.SequenceNumber, sectionName, pgId, processGroups);

        var entity = new NonconformingFeedback
        {
            ReportDate = request.ReportDate,
            Reporter = request.Reporter,
            DataSource = string.IsNullOrWhiteSpace(request.DataSource) ? "MANUAL" : request.DataSource,
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            ProcessGroupId = pgId,
            ProcessName = request.ProcessName,
            ManufacturingSpec = request.ManufacturingSpec,
            SectionName = sectionName,
            SequenceNumber = seqNum,
            PlantGrade = batch.PlantGrade,
            ProblemDescription = request.ProblemDescription?.Trim(),
            OnSiteAction = string.IsNullOrWhiteSpace(request.OnSiteAction) ? null : request.OnSiteAction.Trim()
        };

        _context.NonconformingFeedbacks.Add(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("自检反馈单创建后读取失败");
    }

    public async Task<NonconformingFeedbackDto> UpdateAsync(int id, UpdateNonconformingFeedbackRequest request)
    {
        var entity = await _context.NonconformingFeedbacks.FindAsync(id)
            ?? throw new BusinessException("自检反馈单不存在");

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

        // 自检反馈只做生产工段自报：只校验工段
        var sectionName = NormalizeSection(request.SectionName);
        if (string.IsNullOrWhiteSpace(request.ProblemDescription))
            throw new BusinessException("问题描述不能为空");

        var pgId = ResolveProcessGroupId(request.ProcessGroupId, processName, manufacturingSpec, processGroups);
        var seqNum = ResolveSequenceNumber(request.SequenceNumber, sectionName, pgId, processGroups);

        // 反馈人必填（挡空值）：null = 不修改，传空白拒绝；按最终生效值（新传入值 ?? 库值）判定
        if (request.Reporter != null && string.IsNullOrWhiteSpace(request.Reporter))
            throw new BusinessException("反馈人不能为空");
        var effectiveReporter = string.IsNullOrWhiteSpace(request.Reporter) ? entity.Reporter : request.Reporter;
        if (string.IsNullOrWhiteSpace(effectiveReporter))
            throw new BusinessException("反馈人不能为空");

        entity.ReportDate = request.ReportDate;
        entity.Reporter = effectiveReporter;
        entity.ProductionBatchId = batch.Id;
        entity.ProductionBatchNo = batch.ProductionBatchNo;
        entity.WorkOrderNo = batch.WorkOrderNo;
        entity.ProcessGroupId = pgId;
        entity.ProcessName = processName;
        entity.ManufacturingSpec = manufacturingSpec;
        entity.SectionName = sectionName;
        entity.SequenceNumber = seqNum;
        entity.PlantGrade = batch.PlantGrade;
        entity.ProblemDescription = request.ProblemDescription?.Trim();
        entity.OnSiteAction = string.IsNullOrWhiteSpace(request.OnSiteAction) ? null : request.OnSiteAction.Trim();

        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("自检反馈单更新后读取失败");
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.NonconformingFeedbacks
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("自检反馈单不存在");

        // 先删磁盘文件（失败仅告警不阻断），再删主记录（附件行级联删除）
        foreach (var att in entity.Attachments)
            await _storage.DeleteAsync(att.StoredName);

        _context.NonconformingFeedbacks.Remove(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();
    }

    // ========== 筛选/带出 ==========

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.NonconformingFeedbackFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.NonconformingFeedbacks
                .AsNoTracking()
                .Select(r => new
                {
                    r.Reporter,
                    r.ProductionBatchNo,
                    r.WorkOrderNo,
                    r.ProcessName,
                    r.SectionName,
                    r.ManufacturingSpec,
                    r.PlantGrade,
                    r.DataSource,
                    r.ReportDate,
                    r.ProblemDescription
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Reporter"] = Distinct(all.Select(x => x.Reporter)),
                ["ProductionBatchNo"] = Distinct(all.Select(x => x.ProductionBatchNo)),
                ["WorkOrderNo"] = Distinct(all.Select(x => x.WorkOrderNo)),
                ["ProcessName"] = Distinct(all.Select(x => x.ProcessName).Select(ProcessKeys.GetDisplayName)),
                ["SectionName"] = Distinct(all.Select(x => x.SectionName)),
                ["ManufacturingSpec"] = Distinct(all.Select(x => x.ManufacturingSpec)),
                ["PlantGrade"] = Distinct(all.Select(x => x.PlantGrade)),
                ["DataSource"] = Distinct(all.Select(x => x.DataSource)),
                ["ProblemDescription"] = Distinct(all.Select(x => x.ProblemDescription)),
                ["ReportDate"] = all.Select(x => x.ReportDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<NonconformingFeedbackLookupResultDto?> LookupBatchAsync(string batchNo)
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

        // 定位建议（与巡检/生产执行计划同口径）：当前工段未完工→在产，已完工/未开工→待产下一工段
        var position = BatchPositionHelper.Resolve(
            batch.CurrentGroupName,
            batch.CurrentSectionName,
            batch.CurrentSectionCompleted,
            batch.NextSectionName,
            processGroups);

        return new NonconformingFeedbackLookupResultDto
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            PlantGrade = batch.PlantGrade,
            SuggestedProcessGroupId = position.ProcessGroupId,
            SuggestedSectionKey = position.SectionKey,
            SuggestedIsPending = position.IsPending,
            // 该批次是否存在「附加成检」生产模式 —— 成品检验档据此推导成检类型显示
            // （有附加成检：附加成检生产模式=成检，其余生产模式无成检类型；无附加成检：全部=成检）
            HasAdditionalFinalInspection = processGroups.Any(pg => ProcessKeys.IsMode(pg.ProcessName, ProcessKeys.AdditionalFinalInspection)),
            ProcessGroups = processGroups.Select(pg => new NonconformingFeedbackProcessGroupOption
            {
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                Sections = pg.GetNonEmptySectionKeys().Select(s => s.SectionKey).ToList()
            }).ToList()
        };
    }

    // ========== 附件 ==========

    public async Task<List<NonconformingFeedbackAttachmentDto>> GetAttachmentsAsync(int feedbackId)
    {
        return await _context.NonconformingFeedbackAttachments
            .AsNoTracking()
            .Where(a => a.FeedbackId == feedbackId)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new NonconformingFeedbackAttachmentDto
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

    public async Task<NonconformingFeedbackAttachmentDto> AddAttachmentAsync(
        int feedbackId, Stream content, string fileName, string contentType)
    {
        var exists = await _context.NonconformingFeedbacks.AnyAsync(r => r.Id == feedbackId);
        if (!exists) throw new BusinessException("自检反馈单不存在");

        var count = await _context.NonconformingFeedbackAttachments.CountAsync(a => a.FeedbackId == feedbackId);
        var maxCount = await GetPhotoMaxPerRecordAsync();
        if (count >= maxCount)
            throw new BusinessException($"附件数量已达上限（{maxCount} 张）");

        // 文件大小在上传流可寻址时先取（IFormFile 流可寻址），否则交给存储层写入后由返回名兜底为 0
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new NonconformingFeedbackAttachment
        {
            FeedbackId = feedbackId,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.NonconformingFeedbackAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new NonconformingFeedbackAttachmentDto
        {
            Id = entity.Id,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(int feedbackId, int attachmentId)
    {
        var att = await _context.NonconformingFeedbackAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FeedbackId == feedbackId);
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

    public async Task DeleteAttachmentAsync(int feedbackId, int attachmentId)
    {
        var att = await _context.NonconformingFeedbackAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FeedbackId == feedbackId)
            ?? throw new BusinessException("附件不存在");

        _context.NonconformingFeedbackAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    // ========== 打印 ==========

    public async Task<byte[]> GetPrintPdfAsync(int feedbackId)
    {
        var entity = await _context.NonconformingFeedbacks
            .AsNoTracking()
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == feedbackId)
            ?? throw new BusinessException("自检反馈单不存在");

        var images = new List<NonconformingFeedbackPrintHelper.PrintImage>();
        foreach (var att in entity.Attachments.OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
        {
            var bytes = await _storage.ReadAsync(att.StoredName);
            if (bytes is { Length: > 0 })
                images.Add(new NonconformingFeedbackPrintHelper.PrintImage
                {
                    FileName = att.FileName,
                    Data = bytes
                });
        }

        // 生产模式可能存英文 Key 或配置显示名（历史与配置混存）、工段存英文 Key，打印层统一转中文（配置表优先，兜底常量规范中文）
        var processNameMap = await _processDefinitionService.GetProcessNameMapAsync();
        var sectionNameMap = await _sectionNameDisplayService.GetSectionNameMapAsync();

        return NonconformingFeedbackPrintHelper.GeneratePdf(entity, images, processNameMap, sectionNameMap);
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的自检反馈单");

        var items = await _context.NonconformingFeedbacks
            .AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .OrderBy(r => r.ReportDate).ThenBy(r => r.Id)
            .Select(MapToDto())
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的自检反馈数据");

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

        return TablePrintHelper.GeneratePdf("自检反馈单", rows, columns ?? []);
    }

    // ========== 私有辅助 ==========

    private void InvalidateFilterContexts() => _cache.Remove(CacheKeys.NonconformingFeedbackFilterContexts);

    private static List<string> Distinct(IEnumerable<string?> values)
        => values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct().OrderBy(v => v).ToList();

    /// <summary>解析生产模式ID：优先用前端传入，否则按 生产模式名+制造规格 匹配</summary>
    private static int ResolveProcessGroupId(
        int? requested, string processName, string? manufacturingSpec, List<ProcessGroup> processGroups)
    {
        if (requested.HasValue && requested.Value > 0) return requested.Value;
        var matched = processGroups.FirstOrDefault(pg =>
            ProcessKeys.IsSameMode(pg.ProcessName, processName) && pg.ManufacturingSpec == manufacturingSpec);
        return matched?.Id ?? 0;
    }

    /// <summary>
    /// 归一化工段：自检反馈只做生产工段自报，工段必填。
    /// </summary>
    private static string NormalizeSection(string? sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName))
            throw new BusinessException("请选择工段");
        return sectionName.Trim();
    }

    /// <summary>
    /// 解析执行序号（工段步骤号）：定位生产模式后对齐，解析不到保留前端值兜底。
    /// 成品检验档无工段 → 无执行序号，返回 null。
    /// </summary>
    private static int? ResolveSequenceNumber(
        int? requested, string? sectionName, int processGroupId, List<ProcessGroup> processGroups)
    {
        if (string.IsNullOrWhiteSpace(sectionName)) return null;
        if (processGroupId <= 0) return requested;
        var pg = processGroups.FirstOrDefault(p => p.Id == processGroupId);
        var aligned = pg?.GetSectionSequence(sectionName);
        return aligned ?? requested;
    }

    /// <summary>
    /// 列表/详情回填订单号（实体只存生产批号字符串，无订单号列）。
    /// 供列表页把工单号挂「工单进度树」；未命中保持空，前端降级为纯文本。批量一次查询，避免逐行 N+1。
    /// </summary>
    private async Task FillSalesOrderNosAsync(IReadOnlyCollection<NonconformingFeedbackDto> items)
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
        NonconformingFeedbackDto dto,
        IReadOnlyDictionary<string, string>? processNameMap,
        IReadOnlyDictionary<string, string>? sectionNameMap) => new()
    {
        ["ReportDate"] = dto.ReportDate.ToString("yyyy-MM-dd"),
        ["Reporter"] = OperatorNameHelper.ToNamesOnly(dto.Reporter),
        ["ProductionBatchNo"] = dto.ProductionBatchNo,
        ["WorkOrderNo"] = dto.WorkOrderNo ?? "",
        ["ProcessName"] = ProcessDisplayText(dto.ProcessName, processNameMap),
        ["SectionName"] = SectionDisplayText(dto.SectionName, sectionNameMap),
        ["PlantGrade"] = dto.PlantGrade ?? "",
        ["ManufacturingSpec"] = dto.ManufacturingSpec ?? "",
        ["ProblemDescription"] = dto.ProblemDescription ?? "",
        ["OnSiteAction"] = dto.OnSiteAction ?? "",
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

    private static IQueryable<NonconformingFeedback> ApplySorting(
        IQueryable<NonconformingFeedback> queryable, string sortBy, bool isDescending)
        => queryable.ApplySort(sortBy, isDescending);

    private static System.Linq.Expressions.Expression<Func<NonconformingFeedback, NonconformingFeedbackDto>> MapToDto() => e => new NonconformingFeedbackDto
    {
        Id = e.Id,
        ReportDate = e.ReportDate,
        Reporter = e.Reporter,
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
        ProblemDescription = e.ProblemDescription,
        OnSiteAction = e.OnSiteAction,
        AttachmentCount = e.Attachments.Count,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime
    };
}
