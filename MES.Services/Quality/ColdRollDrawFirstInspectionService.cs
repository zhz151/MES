using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Quality;

/// <summary>
/// 轧拉首检服务 — 冷轧/冷拔刚开始操作时，操作人对生产结果自行做的首检记录（含首检照片）。
/// 仿自检（NonconformingFeedback），但字段口径不同且<b>不联动不合格报告（NCR）</b>。
/// 工段固定只有「冷轧 / 冷拔」两项；「符合要求=否」时强制填写现场处理。
/// </summary>
public class ColdRollDrawFirstInspectionService : IColdRollDrawFirstInspectionService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IAttachmentStorage _storage;
    private readonly IProcessDefinitionService _processDefinitionService;
    private readonly ISectionNameDisplayService _sectionNameDisplayService;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IConfigParameterService? _configService;
    private readonly IBatchPlanService? _batchPlanService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new(StringComparer.OrdinalIgnoreCase);

    public ColdRollDrawFirstInspectionService(
        AppDbContext context,
        IMemoryCache cache,
        IAttachmentStorage storage,
        IProcessDefinitionService processDefinitionService,
        ISectionNameDisplayService sectionNameDisplayService,
        IOperatorNameValidator operatorNameValidator,
        IConfigParameterService? configService = null,
        IBatchPlanService? batchPlanService = null)
    {
        _context = context;
        _cache = cache;
        _storage = storage;
        _processDefinitionService = processDefinitionService;
        _sectionNameDisplayService = sectionNameDisplayService;
        _operatorNameValidator = operatorNameValidator;
        _configService = configService;
        _batchPlanService = batchPlanService;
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

    public async Task<PagedResult<ColdRollDrawFirstInspectionDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.ColdRollDrawFirstInspections
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatchNo.Contains(kw) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                r.Operator.Contains(kw) ||
                (r.EquipmentNo != null && r.EquipmentNo.Contains(kw)) ||
                r.ProcessName.Contains(kw) ||
                (r.SectionName != null && r.SectionName.Contains(kw)) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.OuterDiameterRange != null && r.OuterDiameterRange.Contains(kw)) ||
                (r.WallThicknessRange != null && r.WallThicknessRange.Contains(kw)) ||
                (r.LengthRange != null && r.LengthRange.Contains(kw)) ||
                (r.AdditionalProblemDescription != null && r.AdditionalProblemDescription.Contains(kw)) ||
                (r.OnSiteAction != null && r.OnSiteAction.Contains(kw)) ||
                (r.DataSource != null && r.DataSource.Contains(kw)));
        }

        // 复用通用日期区间参数（ReportDateFrom/To 映射到首检时间）
        if (query.ReportDateFrom.HasValue)
            queryable = queryable.Where(r => r.InspectionTime >= query.ReportDateFrom.Value);
        if (query.ReportDateTo.HasValue)
            queryable = queryable.Where(r => r.InspectionTime < query.ReportDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFilters(query.Filters);
        var totalCount = await queryable.CountAsync();
        queryable = ApplySorting(queryable, query.SortBy ?? "inspectiontime", query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToDto()).ToListAsync();

        await FillSalesOrderNosAsync(items);

        return new PagedResult<ColdRollDrawFirstInspectionDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<ColdRollDrawFirstInspectionDto?> GetByIdAsync(int id)
    {
        var dto = await _context.ColdRollDrawFirstInspections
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

    public async Task<ColdRollDrawFirstInspectionDto> CreateAsync(CreateColdRollDrawFirstInspectionRequest request)
    {
        // 操作人非空校验放这里而非 DTO 的 [Required]：扫码链由 ScanQualityService 先补值再调用本方法。
        if (string.IsNullOrWhiteSpace(request.Operator))
            throw new BusinessException("操作人不能为空");
        // 操作人实名：必须命中启用员工表（与反馈人/巡检人同口径）
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Operator, roleLabel: "操作人");

        ValidateResultFields(request.AppearanceResult, request.InnerHoleResult,
            request.InspectionQuantity, request.MeetsRequirement, request.OnSiteAction);

        if (string.IsNullOrWhiteSpace(request.ProcessName))
            throw new BusinessException("生产模式名称不能为空");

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

        var entity = new ColdRollDrawFirstInspection
        {
            InspectionTime = request.InspectionTime,
            Operator = request.Operator.Trim(),
            EquipmentNo = NormalizeText(request.EquipmentNo),
            DataSource = string.IsNullOrWhiteSpace(request.DataSource) ? DataSourceKeys.Manual : request.DataSource.Trim(),
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            ProcessGroupId = pgId,
            ProcessName = request.ProcessName.Trim(),
            ManufacturingSpec = NormalizeText(request.ManufacturingSpec),
            SectionName = sectionName,
            SequenceNumber = seqNum,
            PlantGrade = batch.PlantGrade,
            InspectionQuantity = request.InspectionQuantity,
            AppearanceResult = request.AppearanceResult,
            InnerHoleResult = request.InnerHoleResult,
            OuterDiameterRange = NormalizeText(request.OuterDiameterRange),
            WallThicknessRange = NormalizeText(request.WallThicknessRange),
            LengthRange = NormalizeText(request.LengthRange),
            AdditionalProblemDescription = NormalizeText(request.AdditionalProblemDescription),
            MeetsRequirement = request.MeetsRequirement,
            // 现场处理：符合要求=否时强制填写；=是时清空
            OnSiteAction = request.MeetsRequirement ? null : NormalizeText(request.OnSiteAction)
        };

        _context.ColdRollDrawFirstInspections.Add(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("轧拉首检记录创建后读取失败");
    }

    public async Task<ColdRollDrawFirstInspectionDto> UpdateAsync(int id, UpdateColdRollDrawFirstInspectionRequest request)
    {
        var entity = await _context.ColdRollDrawFirstInspections.FindAsync(id)
            ?? throw new BusinessException("轧拉首检记录不存在");

        // 操作人留空保留原值；填写则做实名校验
        var operatorName = string.IsNullOrWhiteSpace(request.Operator) ? entity.Operator : request.Operator.Trim();
        if (!string.Equals(operatorName, entity.Operator, StringComparison.Ordinal))
            await _operatorNameValidator.EnsureValidOrThrowAsync(operatorName, roleLabel: "操作人");

        ValidateResultFields(request.AppearanceResult, request.InnerHoleResult,
            request.InspectionQuantity, request.MeetsRequirement, request.OnSiteAction);

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"生产批号不存在：{request.ProductionBatchNo}");

        var processGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var processName = string.IsNullOrWhiteSpace(request.ProcessName) ? entity.ProcessName : request.ProcessName.Trim();
        var manufacturingSpec = request.ManufacturingSpec ?? entity.ManufacturingSpec;

        var sectionName = NormalizeSection(request.SectionName);

        var pgId = ResolveProcessGroupId(request.ProcessGroupId, processName, manufacturingSpec, processGroups);
        var seqNum = ResolveSequenceNumber(request.SequenceNumber, sectionName, pgId, processGroups);

        entity.InspectionTime = request.InspectionTime;
        entity.Operator = operatorName;
        entity.EquipmentNo = NormalizeText(request.EquipmentNo);
        entity.ProductionBatchId = batch.Id;
        entity.ProductionBatchNo = batch.ProductionBatchNo;
        entity.WorkOrderNo = batch.WorkOrderNo;
        entity.ProcessGroupId = pgId;
        entity.ProcessName = processName;
        entity.ManufacturingSpec = manufacturingSpec;
        entity.SectionName = sectionName;
        entity.SequenceNumber = seqNum;
        entity.PlantGrade = batch.PlantGrade;
        entity.InspectionQuantity = request.InspectionQuantity;
        entity.AppearanceResult = request.AppearanceResult;
        entity.InnerHoleResult = request.InnerHoleResult;
        entity.OuterDiameterRange = NormalizeText(request.OuterDiameterRange);
        entity.WallThicknessRange = NormalizeText(request.WallThicknessRange);
        entity.LengthRange = NormalizeText(request.LengthRange);
        entity.AdditionalProblemDescription = NormalizeText(request.AdditionalProblemDescription);
        entity.MeetsRequirement = request.MeetsRequirement;
        entity.OnSiteAction = request.MeetsRequirement ? null : NormalizeText(request.OnSiteAction);

        await _context.SaveChangesAsync();
        InvalidateFilterContexts();

        return await GetByIdAsync(entity.Id) ?? throw new BusinessException("轧拉首检记录更新后读取失败");
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.ColdRollDrawFirstInspections
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("轧拉首检记录不存在");

        // 先删磁盘文件（失败仅告警不阻断），再删主记录（附件行级联删除）
        foreach (var att in entity.Attachments)
            await _storage.DeleteAsync(att.StoredName);

        _context.ColdRollDrawFirstInspections.Remove(entity);
        await _context.SaveChangesAsync();
        InvalidateFilterContexts();
    }

    // ========== 筛选/带出 ==========

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.ColdRollDrawFirstInspectionFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.ColdRollDrawFirstInspections
                .AsNoTracking()
                .Select(r => new
                {
                    r.Operator,
                    r.EquipmentNo,
                    r.ProductionBatchNo,
                    r.WorkOrderNo,
                    r.ProcessName,
                    r.SectionName,
                    r.ManufacturingSpec,
                    r.PlantGrade,
                    r.DataSource,
                    r.InspectionTime,
                    r.OuterDiameterRange,
                    r.WallThicknessRange,
                    r.LengthRange,
                    r.AdditionalProblemDescription
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Operator"] = Distinct(all.Select(x => x.Operator)),
                ["EquipmentNo"] = Distinct(all.Select(x => x.EquipmentNo)),
                ["ProductionBatchNo"] = Distinct(all.Select(x => x.ProductionBatchNo)),
                ["WorkOrderNo"] = Distinct(all.Select(x => x.WorkOrderNo)),
                ["ProcessName"] = Distinct(all.Select(x => x.ProcessName)),
                ["SectionName"] = Distinct(all.Select(x => x.SectionName)),
                ["ManufacturingSpec"] = Distinct(all.Select(x => x.ManufacturingSpec)),
                ["PlantGrade"] = Distinct(all.Select(x => x.PlantGrade)),
                ["DataSource"] = Distinct(all.Select(x => x.DataSource)),
                ["OuterDiameterRange"] = Distinct(all.Select(x => x.OuterDiameterRange)),
                ["WallThicknessRange"] = Distinct(all.Select(x => x.WallThicknessRange)),
                ["LengthRange"] = Distinct(all.Select(x => x.LengthRange)),
                ["AdditionalProblemDescription"] = Distinct(all.Select(x => x.AdditionalProblemDescription)),
                ["InspectionTime"] = all.Select(x => x.InspectionTime.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<ColdRollDrawFirstInspectionLookupResultDto?> LookupBatchAsync(string batchNo)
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

        var position = BatchPositionHelper.Resolve(
            batch.CurrentGroupName,
            batch.CurrentSectionName,
            batch.CurrentSectionCompleted,
            batch.NextSectionName,
            processGroups);

        return new ColdRollDrawFirstInspectionLookupResultDto
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            WorkOrderNo = batch.WorkOrderNo,
            PlantGrade = batch.PlantGrade,
            SuggestedProcessGroupId = position.ProcessGroupId,
            SuggestedSectionKey = position.SectionKey,
            SuggestedIsPending = position.IsPending,
            ProcessGroups = processGroups.Select(pg => new ColdRollDrawFirstInspectionProcessGroupOption
            {
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                Sections = pg.GetNonEmptySectionKeys().Select(s => s.SectionKey).ToList()
            }).ToList()
        };
    }

    // ========== 设备轧拉看板 ==========

    public async Task<List<ColdRollDrawEquipmentBoardDto>> GetEquipmentBoardAsync(DateTime? now = null)
    {
        var current = now ?? DateTime.Now;
        // 活跃窗口小时数取配置（EquipmentThreshold/ScanActiveWindowHours，默认 12；依班次可调 8/12/14…）
        var windowHours = EquipmentThresholdKeys.ResolveScanActiveWindowHours(
            await GetConfigAsync(
                EquipmentThresholdKeys.Category,
                EquipmentThresholdKeys.ScanActiveWindowHoursKey,
                EquipmentThresholdKeys.ScanActiveWindowHoursDefault));
        var since = current.AddHours(-windowHours);
        var sinceOffset = new DateTimeOffset(since);
        var nowOffset = new DateTimeOffset(current);

        // ① 设备台账：关联工段 CSV 含 冷轧 / 冷拔 的设备（显示名 = 设备简写优先，空则回退设备全称）
        var equipments = await _context.Equipment.AsNoTracking()
            .Where(e => e.RelatedSection != null && e.RelatedSection != "")
            .Select(e => new { e.Location, e.EquipmentShortName, e.EquipmentName, e.RelatedSection })
            .ToListAsync();

        var devices = equipments
            .Where(e => CsvContainsKey(e.RelatedSection, SectionKeys.ColdRolling)
                     || CsvContainsKey(e.RelatedSection, SectionKeys.ColdDraw))
            .Select(e => new
            {
                Location = (e.Location ?? string.Empty).Trim(),
                EquipmentName = (string.IsNullOrWhiteSpace(e.EquipmentShortName) ? e.EquipmentName : e.EquipmentShortName!).Trim()
            })
            .Where(e => e.EquipmentName != "")
            .ToList();

        if (devices.Count == 0) return new List<ColdRollDrawEquipmentBoardDto>();

        // ② 窗口内扫码（SCAN）轧拉首检记录（手工登记不取）
        var inspectionRows = await _context.ColdRollDrawFirstInspections.AsNoTracking()
            .Where(r => r.EquipmentNo != null && r.EquipmentNo != ""
                     && r.InspectionTime >= since && r.InspectionTime <= current)
            .Select(r => new
            {
                r.Id,
                r.EquipmentNo,
                r.InspectionTime,
                r.DataSource,
                r.ProductionBatchNo,
                r.WorkOrderNo,
                r.SectionName,
                r.ManufacturingSpec,
                r.Operator,
                r.MeetsRequirement
            })
            .ToListAsync();

        var inspectionsByEquipment = inspectionRows
            .Where(r => DataSourceKeys.Normalize(r.DataSource) == DataSourceKeys.Scan)
            .GroupBy(r => r.EquipmentNo!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.InspectionTime).ThenByDescending(r => r.Id).ToList(),
                StringComparer.OrdinalIgnoreCase);

        // ③ 窗口内扫码（SCAN）冷轧/冷拔生产报工记录（时间取提交时刻 CreatedTime：ExecDate 仅日期）
        var reportRows = await _context.ProductionRecords.AsNoTracking()
            .Where(r => r.EquipmentName != null && r.EquipmentName != ""
                     && r.CreatedTime >= sinceOffset && r.CreatedTime <= nowOffset
                     && (r.SectionName == SectionKeys.ColdRolling || r.SectionName == SectionKeys.ColdDraw))
            .Select(r => new
            {
                r.Id,
                r.EquipmentName,
                r.CreatedTime,
                r.DataSource,
                r.ProductionBatchNo,
                r.SectionName,
                r.ManufacturingSpec,
                r.Operator
            })
            .ToListAsync();

        var reportsByEquipment = reportRows
            .Where(r => DataSourceKeys.Normalize(r.DataSource) == DataSourceKeys.Scan)
            .GroupBy(r => r.EquipmentName!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(r => r.CreatedTime).ThenByDescending(r => r.Id).ToList(),
                StringComparer.OrdinalIgnoreCase);

        // ④ 紧急等级：按生产批号关联产检执行计划（缺省服务或无计划记录 → null，前端显示 "-"）
        var levelMap = _batchPlanService != null
            ? await _batchPlanService.GetPlanFlowLevelMapAsync()
            : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // ⑤ 按「区域车间 → 设备名称」固定顺序组装
        return devices
            .OrderBy(d => d.Location, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.EquipmentName, StringComparer.OrdinalIgnoreCase)
            .Select(d =>
            {
                inspectionsByEquipment.TryGetValue(d.EquipmentName, out var deviceInspections);
                reportsByEquipment.TryGetValue(d.EquipmentName, out var deviceReports);

                var latestInspection = deviceInspections?.FirstOrDefault();
                var latestReport = deviceReports?.FirstOrDefault();
                var inspectionTime = latestInspection?.InspectionTime;
                var reportTime = latestReport?.CreatedTime.LocalDateTime;

                // 窗口内两时间均无 → 设备空置
                if (inspectionTime == null && reportTime == null)
                {
                    return new ColdRollDrawEquipmentBoardDto
                    {
                        Location = d.Location,
                        EquipmentName = d.EquipmentName,
                        HasRecord = false
                    };
                }

                // 取「扫码首检时」与「扫码报工时」两者最大值判断活跃：较新的一条决定「在产批次」
                var reportIsNewer = reportTime != null && (inspectionTime == null || reportTime > inspectionTime);
                var activeBatchNo = (reportIsNewer
                    ? latestReport!.ProductionBatchNo
                    : latestInspection!.ProductionBatchNo)?.Trim();
                if (string.IsNullOrEmpty(activeBatchNo))
                    activeBatchNo = (latestInspection?.ProductionBatchNo ?? latestReport?.ProductionBatchNo)?.Trim();

                // 该批次在本设备的扫码首检 / 扫码报工（无匹配则该侧为空）
                var batchInspection = string.IsNullOrEmpty(activeBatchNo)
                    ? latestInspection
                    : deviceInspections?.FirstOrDefault(r =>
                        string.Equals((r.ProductionBatchNo ?? string.Empty).Trim(), activeBatchNo, StringComparison.OrdinalIgnoreCase));
                var batchReport = string.IsNullOrEmpty(activeBatchNo)
                    ? latestReport
                    : deviceReports?.FirstOrDefault(r =>
                        string.Equals((r.ProductionBatchNo ?? string.Empty).Trim(), activeBatchNo, StringComparison.OrdinalIgnoreCase));

                int? level = null;
                if (!string.IsNullOrEmpty(activeBatchNo) && levelMap.TryGetValue(activeBatchNo, out var lvl))
                    level = lvl;

                // 在产工段/规格/操作人：取较新一条，空值回退另一条
                string? sectionName = reportIsNewer
                    ? (latestReport!.SectionName ?? latestInspection?.SectionName)
                    : (latestInspection!.SectionName ?? latestReport?.SectionName);
                string? spec = reportIsNewer
                    ? (latestReport!.ManufacturingSpec ?? latestInspection?.ManufacturingSpec)
                    : (latestInspection!.ManufacturingSpec ?? latestReport?.ManufacturingSpec);
                string? operatorName = reportIsNewer
                    ? (latestReport!.Operator ?? latestInspection?.Operator)
                    : (latestInspection!.Operator ?? latestReport?.Operator);

                return new ColdRollDrawEquipmentBoardDto
                {
                    Location = d.Location,
                    EquipmentName = d.EquipmentName,
                    HasRecord = true,
                    ProductionBatchNo = string.IsNullOrEmpty(activeBatchNo) ? null : activeBatchNo,
                    WorkOrderNo = batchInspection?.WorkOrderNo,
                    PlanFlowLevel = level,
                    SectionName = sectionName,
                    ManufacturingSpec = spec,
                    Operator = operatorName,
                    MeetsRequirement = batchInspection != null ? batchInspection.MeetsRequirement : null,
                    ScanInspectionTime = batchInspection?.InspectionTime,
                    ScanReportTime = batchReport?.CreatedTime.LocalDateTime
                };
            })
            .ToList();
    }

    /// <summary>逗号分隔串是否包含指定 Key（忽略大小写 + 首尾空格，与前端 EquipmentCandidateHelper.CsvContains 同口径）</summary>
    private static bool CsvContainsKey(string? csv, string key)
    {
        if (string.IsNullOrWhiteSpace(csv) || string.IsNullOrWhiteSpace(key)) return false;
        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                  .Any(v => string.Equals(v, key, StringComparison.OrdinalIgnoreCase));
    }

    // ========== 附件 ==========

    public async Task<List<ColdRollDrawFirstInspectionAttachmentDto>> GetAttachmentsAsync(int firstInspectionId)
    {
        return await _context.ColdRollDrawFirstInspectionAttachments
            .AsNoTracking()
            .Where(a => a.FirstInspectionId == firstInspectionId)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new ColdRollDrawFirstInspectionAttachmentDto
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

    public async Task<ColdRollDrawFirstInspectionAttachmentDto> AddAttachmentAsync(
        int firstInspectionId, Stream content, string fileName, string contentType)
    {
        var exists = await _context.ColdRollDrawFirstInspections.AnyAsync(r => r.Id == firstInspectionId);
        if (!exists) throw new BusinessException("轧拉首检记录不存在");

        var count = await _context.ColdRollDrawFirstInspectionAttachments.CountAsync(a => a.FirstInspectionId == firstInspectionId);
        var maxCount = await GetPhotoMaxPerRecordAsync();
        if (count >= maxCount)
            throw new BusinessException($"附件数量已达上限（{maxCount} 张）");

        // 文件大小在上传流可寻址时先取（IFormFile 流可寻址），否则交给存储层写入后由返回名兜底为 0
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new ColdRollDrawFirstInspectionAttachment
        {
            FirstInspectionId = firstInspectionId,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.ColdRollDrawFirstInspectionAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new ColdRollDrawFirstInspectionAttachmentDto
        {
            Id = entity.Id,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(int firstInspectionId, int attachmentId)
    {
        var att = await _context.ColdRollDrawFirstInspectionAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FirstInspectionId == firstInspectionId);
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

    public async Task DeleteAttachmentAsync(int firstInspectionId, int attachmentId)
    {
        var att = await _context.ColdRollDrawFirstInspectionAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.FirstInspectionId == firstInspectionId)
            ?? throw new BusinessException("附件不存在");

        _context.ColdRollDrawFirstInspectionAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    // ========== 打印 ==========

    public async Task<byte[]> GetPrintPdfAsync(int firstInspectionId)
    {
        var entity = await _context.ColdRollDrawFirstInspections
            .AsNoTracking()
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == firstInspectionId)
            ?? throw new BusinessException("轧拉首检记录不存在");

        var images = new List<ColdRollDrawFirstInspectionPrintHelper.PrintImage>();
        foreach (var att in entity.Attachments.OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
        {
            var bytes = await _storage.ReadAsync(att.StoredName);
            if (bytes is { Length: > 0 })
                images.Add(new ColdRollDrawFirstInspectionPrintHelper.PrintImage
                {
                    FileName = att.FileName,
                    Data = bytes
                });
        }

        // 生产模式/工段存英文 Key，打印层须转中文（配置表优先，兜底常量规范中文）
        var processNameMap = await _processDefinitionService.GetProcessNameMapAsync();
        var sectionNameMap = await _sectionNameDisplayService.GetSectionNameMapAsync();

        return ColdRollDrawFirstInspectionPrintHelper.GeneratePdf(entity, images, processNameMap, sectionNameMap);
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的轧拉首检记录");

        var items = await _context.ColdRollDrawFirstInspections
            .AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .OrderBy(r => r.InspectionTime).ThenBy(r => r.Id)
            .Select(MapToDto())
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的轧拉首检数据");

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

        return TablePrintHelper.GeneratePdf("轧拉首检", rows, columns ?? []);
    }

    // ========== 私有辅助 ==========

    private void InvalidateFilterContexts() => _cache.Remove(CacheKeys.ColdRollDrawFirstInspectionFilterContexts);

    private static List<string> Distinct(IEnumerable<string?> values)
        => values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct().OrderBy(v => v).ToList();

    private static string? NormalizeText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>首检结果字段校验：检项-外表/内孔必选、首检支数&gt;0、符合要求=否时现场处理必填</summary>
    private static void ValidateResultFields(
        FirstInspectionItemResult? appearanceResult,
        FirstInspectionItemResult? innerHoleResult,
        int inspectionQuantity,
        bool meetsRequirement,
        string? onSiteAction)
    {
        if (inspectionQuantity <= 0)
            throw new BusinessException("首检支数必须大于 0");
        if (!appearanceResult.HasValue)
            throw new BusinessException("请选择检项-外表");
        if (!innerHoleResult.HasValue)
            throw new BusinessException("请选择检项-内孔");
        if (!meetsRequirement && string.IsNullOrWhiteSpace(onSiteAction))
            throw new BusinessException("符合要求为否时，现场处理不能为空");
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

    /// <summary>归一化工段：固定只有冷轧 / 冷拔两项；空白默认冷轧，非法值抛错</summary>
    private static string NormalizeSection(string? sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName))
            return SectionKeys.ColdRolling;
        var trimmed = sectionName.Trim();
        if (trimmed.Equals(SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase))
            return SectionKeys.ColdRolling;
        if (trimmed.Equals(SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase))
            return SectionKeys.ColdDraw;
        throw new BusinessException("工段只能是冷轧或冷拔");
    }

    /// <summary>
    /// 解析执行序号（工段步骤号）：定位生产模式后对齐，解析不到保留前端值兜底。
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
    /// 供列表页把工单号挂「工单进度树」；未命中保持空。批量一次查询，避免逐行 N+1。
    /// </summary>
    private async Task FillSalesOrderNosAsync(IReadOnlyCollection<ColdRollDrawFirstInspectionDto> items)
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
        ColdRollDrawFirstInspectionDto dto,
        IReadOnlyDictionary<string, string>? processNameMap,
        IReadOnlyDictionary<string, string>? sectionNameMap) => new()
    {
        ["InspectionTime"] = dto.InspectionTime.ToString("yyyy-MM-dd HH:mm"),
        ["Operator"] = OperatorNameHelper.ToNamesOnly(dto.Operator),
        ["EquipmentNo"] = dto.EquipmentNo ?? "",
        ["ProductionBatchNo"] = dto.ProductionBatchNo,
        ["WorkOrderNo"] = dto.WorkOrderNo ?? "",
        ["ProcessName"] = ProcessDisplayText(dto.ProcessName, processNameMap),
        ["SectionName"] = SectionDisplayText(dto.SectionName, sectionNameMap),
        ["PlantGrade"] = dto.PlantGrade ?? "",
        ["ManufacturingSpec"] = dto.ManufacturingSpec ?? "",
        ["InspectionQuantity"] = dto.InspectionQuantity.ToString(),
        ["AppearanceResult"] = dto.AppearanceResult.HasValue ? EnumHelper.GetDisplayName(dto.AppearanceResult.Value) : "-",
        ["InnerHoleResult"] = dto.InnerHoleResult.HasValue ? EnumHelper.GetDisplayName(dto.InnerHoleResult.Value) : "-",
        ["OuterDiameterRange"] = dto.OuterDiameterRange ?? "",
        ["WallThicknessRange"] = dto.WallThicknessRange ?? "",
        ["LengthRange"] = dto.LengthRange ?? "",
        ["AdditionalProblemDescription"] = dto.AdditionalProblemDescription ?? "",
        ["MeetsRequirement"] = dto.MeetsRequirement ? "是" : "否",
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

    private static IQueryable<ColdRollDrawFirstInspection> ApplySorting(
        IQueryable<ColdRollDrawFirstInspection> queryable, string sortBy, bool isDescending)
        => queryable.ApplySort(sortBy, isDescending);

    private static System.Linq.Expressions.Expression<Func<ColdRollDrawFirstInspection, ColdRollDrawFirstInspectionDto>> MapToDto() => e => new ColdRollDrawFirstInspectionDto
    {
        Id = e.Id,
        InspectionTime = e.InspectionTime,
        Operator = e.Operator,
        EquipmentNo = e.EquipmentNo,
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
        InspectionQuantity = e.InspectionQuantity,
        AppearanceResult = e.AppearanceResult,
        InnerHoleResult = e.InnerHoleResult,
        OuterDiameterRange = e.OuterDiameterRange,
        WallThicknessRange = e.WallThicknessRange,
        LengthRange = e.LengthRange,
        AdditionalProblemDescription = e.AdditionalProblemDescription,
        MeetsRequirement = e.MeetsRequirement,
        OnSiteAction = e.OnSiteAction,
        AttachmentCount = e.Attachments.Count,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime
    };
}
