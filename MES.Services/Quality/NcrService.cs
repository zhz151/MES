using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Quality;

/// <summary>
/// NCR 不合格品报告服务实现
/// </summary>
public class NcrService : INcrService
{
    private readonly AppDbContext _context;
    private readonly ILogger<NcrService> _logger;
    private readonly IConfigParameterService _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly IAttachmentStorage _storage;
    private readonly IOperationLogService? _operationLogService;

    public NcrService(AppDbContext context, ILogger<NcrService> logger,
        IConfigParameterService configService,
        IMemoryCache cache,
        IAttachmentStorage storage,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _logger = logger;
        _configService = configService;
        _cache = cache;
        _storage = storage;
        _operationLogService = operationLogService;
    }

    private async Task LogOperationAsync(int entityId, string operationType, string detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try { await _operationLogService.AddLogAsync("Ncr", entityId, operationType, detail, entityNo); }
        catch (Exception ex) { _logger.LogWarning(ex, "写操作日志失败（Ncr, {OperationType}, {EntityId}）", operationType, entityId); }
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

    public async Task<NcrDto?> GetByIdAsync(int id)
    {
        var dto = await _context.Ncrs
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(ToDto())
            .FirstOrDefaultAsync();

        if (dto != null)
            await FillBatchInfoAsync(new[] { dto });

        return dto;
    }

    /// <summary>
    /// 按生产批号批量构造「批号 → 生产批次快照」映射（大小写不敏感，未命中批号的键不在字典中）。
    /// NCR 表仅存 ProductionBatchNo 字符串（无外键），用于回填批次 Id，
    /// 并在快照为空（历史/导入数据）时回退带出工单号/厂内牌号/规格；
    /// 未命中（历史数据批次可能已清理）由调用方保持 0/空，前端据此降级为纯文本不渲染链接。
    /// </summary>
    private async Task<Dictionary<string, BatchSnapshot>> GetBatchSnapshotMapAsync(IEnumerable<string?> batchNos)
    {
        var keys = batchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (keys.Count == 0) return new Dictionary<string, BatchSnapshot>(StringComparer.OrdinalIgnoreCase);

        var rows = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => keys.Contains(b.ProductionBatchNo))
            .Select(b => new BatchSnapshot
            {
                Id = b.Id,
                ProductionBatchNo = b.ProductionBatchNo,
                WorkOrderNo = b.WorkOrderNo,
                SalesOrderNo = b.SalesOrderNo,
                PlantGrade = b.PlantGrade,
                Specification = b.Specification
            })
            .ToListAsync();

        // ⚠️ SQL Server 大小写不敏感、C# 内存默认 Ordinal 区分大小写 → 必须显式 OrdinalIgnoreCase
        return rows
            .GroupBy(r => r.ProductionBatchNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 回填 NCR 的批次 Id；工单号/牌号/规格<b>仅在快照为空时</b>按批号实时回退
    /// （历史/导入数据无快照），已有快照保持存档值、不随后续批次修改而变。
    /// </summary>
    private async Task FillBatchInfoAsync(IEnumerable<NcrDto> items)
    {
        var list = items.ToList();
        var map = await GetBatchSnapshotMapAsync(list.Select(i => i.ProductionBatchNo));
        foreach (var item in list)
        {
            if (string.IsNullOrWhiteSpace(item.ProductionBatchNo)) continue;
            if (!map.TryGetValue(item.ProductionBatchNo, out var snap)) continue;

            item.ProductionBatchId = snap.Id;
            if (string.IsNullOrWhiteSpace(item.WorkOrderNo)) item.WorkOrderNo = snap.WorkOrderNo;
            item.SalesOrderNo = snap.SalesOrderNo;
            if (string.IsNullOrWhiteSpace(item.PlantGrade)) item.PlantGrade = snap.PlantGrade;
            if (string.IsNullOrWhiteSpace(item.Specification)) item.Specification = snap.Specification;
        }

        await FillStandardGradeAsync(list);
    }

    /// <summary>
    /// 填充只读计算字段「标准牌号」（不落库）：
    /// 有工单号 → 取工单 StandardGrade；工单不存在或为空 → 按最终「工厂牌号」查对照表（国数→美数→欧数）→ 兜底工厂牌号。
    /// 须在 <see cref="FillBatchInfoAsync"/> 的批次快照回退之后执行，确保用的是最终工单号/工厂牌号。
    /// </summary>
    private async Task FillStandardGradeAsync(List<NcrDto> items)
    {
        if (items.Count == 0) return;
        var lookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var woGrades = await StandardGradeResolver.LoadWorkOrderGradesAsync(_context, items.Select(i => i.WorkOrderNo));
        foreach (var item in items)
            item.StandardGrade = StandardGradeResolver.Resolve(item.WorkOrderNo, item.PlantGrade, woGrades, lookup);
    }

    /// <summary>
    /// 回填 NCR 待处理批次卡片的生产批次 Id 与订单号（未命中保持 0/空）。
    /// 自检反馈/巡检来源实体无订单号，据此按生产批号快照补带出。
    /// </summary>
    private async Task FillProductionBatchIdsAsync(List<NcrPendingCheckDto> items)
    {
        var map = await GetBatchSnapshotMapAsync(items.Select(i => i.ProductionBatchNo));
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.ProductionBatchNo)) continue;
            if (!map.TryGetValue(item.ProductionBatchNo, out var snap)) continue;
            item.ProductionBatchId = snap.Id;
            if (string.IsNullOrWhiteSpace(item.SalesOrderNo)) item.SalesOrderNo = snap.SalesOrderNo;
        }
    }

    /// <summary>
    /// 回填 NCR 的来源关联照片张数（列表「照片」列据此决定是否渲染查看入口）。
    /// 三通道按优先级取一：自检反馈单 → 巡检单 → 检验记录（与 <see cref="GetSourcePhotosAsync"/> 一致）。
    /// 批量查询一次，避免逐行 N+1。
    /// </summary>
    private async Task FillSourcePhotoCountsAsync(List<NcrDto> items)
    {
        if (items.Count == 0) return;

        var feedbackIds = items
            .Where(i => i.NonconformingFeedbackId is > 0)
            .Select(i => i.NonconformingFeedbackId!.Value).Distinct().ToList();
        var patrolIds = items
            .Where(i => i.InspectionPatrolId is > 0)
            .Select(i => i.InspectionPatrolId!.Value).Distinct().ToList();

        var recordIdByItem = new Dictionary<int, int>();
        foreach (var item in items)
        {
            var recordId = ParseInspectionRecordIdFromGroupKey(item.SourceGroupKey);
            if (recordId > 0) recordIdByItem[item.Id] = recordId;
        }
        var recordIds = recordIdByItem.Values.Distinct().ToList();

        var feedbackCounts = feedbackIds.Count == 0
            ? new Dictionary<int, int>()
            : await _context.NonconformingFeedbackAttachments.AsNoTracking()
                .Where(a => feedbackIds.Contains(a.FeedbackId))
                .GroupBy(a => a.FeedbackId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

        var patrolCounts = patrolIds.Count == 0
            ? new Dictionary<int, int>()
            : await _context.InspectionPatrolAttachments.AsNoTracking()
                .Where(a => patrolIds.Contains(a.PatrolId))
                .GroupBy(a => a.PatrolId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

        var recordCounts = recordIds.Count == 0
            ? new Dictionary<int, int>()
            : await _context.QualityInspectionRecordAttachments.AsNoTracking()
                .Where(a => recordIds.Contains(a.QualityInspectionRecordId))
                .GroupBy(a => a.QualityInspectionRecordId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);

        foreach (var item in items)
        {
            if (item.NonconformingFeedbackId is > 0
                && feedbackCounts.TryGetValue(item.NonconformingFeedbackId.Value, out var fbCount))
            {
                item.SourcePhotoCount = fbCount;
                continue;
            }
            if (item.InspectionPatrolId is > 0
                && patrolCounts.TryGetValue(item.InspectionPatrolId.Value, out var patrolCount))
            {
                item.SourcePhotoCount = patrolCount;
                continue;
            }
            if (recordIdByItem.TryGetValue(item.Id, out var recordId)
                && recordCounts.TryGetValue(recordId, out var recCount))
            {
                item.SourcePhotoCount = recCount;
            }
        }
    }

    /// <summary>从 6 段组定位键解析检验记录 Id（仅过程检/成品检来源；否则返回 0）</summary>
    private static int ParseInspectionRecordIdFromGroupKey(string? groupKey)
    {
        if (string.IsNullOrWhiteSpace(groupKey)) return 0;
        var parts = groupKey.Split('|');
        if (parts.Length < 6) return 0;
        if (parts[0] != nameof(NcrPendingSourceType.ProcessInspection)
            && parts[0] != nameof(NcrPendingSourceType.FinalInspection)) return 0;
        return int.TryParse(parts[5], out var id) ? id : 0;
    }

    /// <summary>生产批次快照（NCR 打印/列表按批号实时带出的字段）</summary>
    private sealed class BatchSnapshot
    {
        public int Id { get; set; }
        public string ProductionBatchNo { get; set; } = null!;
        public string? WorkOrderNo { get; set; }
        public string? SalesOrderNo { get; set; }
        public string? PlantGrade { get; set; }
        public string? Specification { get; set; }
    }

    public async Task<PagedResult<NcrDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.Ncrs
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatchNo.Contains(kw) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.Specification != null && r.Specification.Contains(kw)) ||
                (r.SectionName != null && r.SectionName.Contains(kw)) ||
                (r.Reporter != null && r.Reporter.Contains(kw)) ||
                (r.ProblemDescription != null && r.ProblemDescription.Contains(kw)) ||
                (r.OnSiteAction != null && r.OnSiteAction.Contains(kw)) ||
                (r.DisposalRemark != null && r.DisposalRemark.Contains(kw)) ||
                (r.RootCauseAnalysis != null && r.RootCauseAnalysis.Contains(kw)) ||
                (r.AnalysisConfirmer != null && r.AnalysisConfirmer.Contains(kw)) ||
                (r.ResponsibleDept != null && r.ResponsibleDept.Contains(kw)) ||
                (r.ResponsiblePerson != null && r.ResponsiblePerson.Contains(kw)) ||
                (r.PersonDisposition != null && r.PersonDisposition.Contains(kw)) ||
                (r.DisposalConfirmer != null && r.DisposalConfirmer.Contains(kw)) ||
                (r.PersonConfirmer != null && r.PersonConfirmer.Contains(kw)) ||
                (r.CorrectiveAction != null && r.CorrectiveAction.Contains(kw)) ||
                (r.ActionPlanner != null && r.ActionPlanner.Contains(kw)) ||
                (r.ActionVerifier != null && r.ActionVerifier.Contains(kw)));
        }

        if (query.ReportDateFrom.HasValue)
            queryable = queryable.Where(r => r.ReportDate >= query.ReportDateFrom.Value);
        if (query.ReportDateTo.HasValue)
            queryable = queryable.Where(r => r.ReportDate < query.ReportDateTo.Value.AddDays(1));

        // 「标准牌号」为只读计算字段（实体无此列），筛选/排序按实体快照列（WorkOrderNo/PlantGrade）走 SQL 同口径解析：
        // 有工单号取工单 StandardGrade → 否则按 PlantGrade 查对照表（国数→美数→欧数）→ 兜底 PlantGrade。
        // ⚠️ 筛选/排序基于库内快照列；展示值在 FillBatchInfoAsync 里按最终（含批次快照回退）值解析。
        if (query.Filters != null && query.Filters.Count > 0)
        {
            var standardGradeFilter = query.Filters.FirstOrDefault(f => string.Equals(f.Field, "StandardGrade", StringComparison.OrdinalIgnoreCase));
            if (standardGradeFilter != null)
            {
                var sgValues = (standardGradeFilter.Values ?? new List<string>())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .ToList();
                if (sgValues.Count > 0)
                {
                    queryable = queryable.Where(r => sgValues.Contains(
                        (_context.WorkOrders
                            .Where(w => r.WorkOrderNo != null && r.WorkOrderNo != "" && w.WorkOrderNo == r.WorkOrderNo && w.StandardGrade != null && w.StandardGrade != "")
                            .Select(w => w.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? r.PlantGrade)!));
                }
                query.Filters.Remove(standardGradeFilter);
            }
        }

        // 「处置方式」为多选存储（英文 Key 逗号拼接，见 NcrDisposalKeys.NormalizeMulti），
        // 通用 ApplyFilters 的 in 是整串精确相等匹配不到组合值 → 手工翻译为按项包含后摘除
        if (query.Filters != null && query.Filters.Count > 0)
        {
            var disposalFilter = query.Filters.FirstOrDefault(f => string.Equals(f.Field, "DisposalMethod", StringComparison.OrdinalIgnoreCase));
            if (disposalFilter != null)
            {
                queryable = queryable.ApplyMultiValueInFilter(nameof(Ncr.DisposalMethod), disposalFilter.Values, ",");
                query.Filters.Remove(disposalFilter);
            }
        }

        // 工单号/牌号/规格已落库为快照列，直接走通用反射筛选
        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        if (string.Equals(query.SortBy, "standardgrade", StringComparison.OrdinalIgnoreCase))
        {
            System.Linq.Expressions.Expression<Func<Ncr, string?>> standardGradeSelector = r =>
                _context.WorkOrders
                    .Where(w => r.WorkOrderNo != null && r.WorkOrderNo != "" && w.WorkOrderNo == r.WorkOrderNo && w.StandardGrade != null && w.StandardGrade != "")
                    .Select(w => w.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => r.PlantGrade != null && m.PlantGrade.Trim() == r.PlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? r.PlantGrade;
            queryable = query.IsDescending
                ? queryable.OrderByDescending(standardGradeSelector)
                : queryable.OrderBy(standardGradeSelector);
        }
        else
        {
            queryable = queryable.ApplySort(query.SortBy ?? "reportdate", query.IsDescending);
        }

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(ToDto())
            .ToListAsync();

        await FillBatchInfoAsync(items);
        await FillSourcePhotoCountsAsync(items);

        return new PagedResult<NcrDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<NcrDto> CreateAsync(CreateNcrRequest request)
    {
        if (request.Status.HasValue && request.Status != NcrStatus.Ignored)
            throw new BusinessException("登记状态仅支持「忽略」");

        var sourceType = request.SourceType ?? ResolveSourceType(
            request.NonconformingFeedbackId, request.InspectionPatrolId, request.SourceGroupKey);
        var batchSnap = await GetBatchSnapshotAsync(request.ProductionBatchNo);

        // 次品重量：过程检验/成品检验来源按「检验记录单支重」理论计算（次品支数 × 检验重量 ÷ 检验支数）；
        // 自检反馈/巡检无检验数量与重量，不自动计算（留空）。
        var defectWeight = request.DefectiveWeight;
        if (defectWeight == null
            && sourceType is nameof(NcrPendingSourceType.ProcessInspection) or nameof(NcrPendingSourceType.FinalInspection))
        {
            defectWeight = await ComputeDefectWeightAsync(
                ParseInspectionRecordId(request.SourceGroupKey), request.DefectiveQuantity);
        }

        var entity = new Ncr
        {
            // G1
            SourceType = sourceType,
            ReportDate = request.ReportDate,
            SectionName = request.SectionName,
            Reporter = request.Reporter,
            ProductionBatchNo = request.ProductionBatchNo,
            // 工单号/牌号/规格：建单时固化快照，存档不随后续批次修改而变
            WorkOrderNo = batchSnap?.WorkOrderNo,
            PlantGrade = batchSnap?.PlantGrade,
            Specification = batchSnap?.Specification,
            DefectiveQuantity = request.DefectiveQuantity,
            DefectiveWeight = defectWeight,
            ProblemDescription = request.ProblemDescription,
            OnSiteAction = request.OnSiteAction,
            SourceGroupKey = request.SourceGroupKey,
            NonconformingFeedbackId = request.NonconformingFeedbackId,
            InspectionPatrolId = request.InspectionPatrolId,

            // G2
            DisposalMethod = NcrDisposalKeys.NormalizeMulti(request.DisposalMethod),
            DisposalRemark = request.DisposalRemark,
            DisposalCompleteDate = request.DisposalCompleteDate,
            DisposalConfirmer = request.DisposalConfirmer,

            // G3
            RootCauseAnalysis = request.RootCauseAnalysis,
            Severity = request.Severity,
            AnalysisConfirmer = request.AnalysisConfirmer,
            AnalysisConfirmDate = request.AnalysisConfirmDate,

            // G4
            ResponsibilityCategory = request.ResponsibilityCategory,
            ResponsibleDept = request.ResponsibleDept,
            ResponsiblePerson = request.ResponsiblePerson,
            PersonDisposition = request.PersonDisposition,
            PersonConfirmer = request.PersonConfirmer,
            PersonCompleteDate = request.PersonCompleteDate,

            // G5
            CorrectiveAction = request.CorrectiveAction,
            ActionPlanner = request.ActionPlanner,
            ActionPlanDate = request.ActionPlanDate,
            ActionVerifier = request.ActionVerifier,
            ActionVerifyDate = request.ActionVerifyDate,
            VerifyResult = request.VerifyResult,

            // 状态（登记即处理中；「忽略」动作登记即忽略）
            Status = request.Status == NcrStatus.Ignored ? NcrStatus.Ignored : NcrStatus.Processing
        };

        // 自动关闭：G2 处置完结日期 + G3 分析日期有值 + 验证通过/不适用（忽略单不参与）
        if (entity.Status != NcrStatus.Ignored
            && IsClosable(entity.DisposalCompleteDate, entity.AnalysisConfirmDate,
                entity.VerifyResult))
        {
            entity.Status = NcrStatus.Closed;
        }

        _context.Ncrs.Add(entity);
        await _context.SaveChangesAsync();

        var dto = MapToDto(entity);
        await FillBatchInfoAsync(new[] { dto });
        return dto;
    }

    public async Task<NcrDto> UpdateAsync(int id, UpdateNcrRequest request)
    {
        var entity = await _context.Ncrs.FindAsync(id)
            ?? throw new BusinessException("不合格品报告不存在");

        var oldReportDate = entity.ReportDate;
        var oldDefectiveQuantity = entity.DefectiveQuantity;
        var oldDefectiveWeight = entity.DefectiveWeight;
        var oldDisposalMethod = entity.DisposalMethod;
        var oldDisposalConfirmer = entity.DisposalConfirmer;
        var oldDisposalCompleteDate = entity.DisposalCompleteDate;
        var oldSeverity = entity.Severity;
        var oldResponsibilityCategory = entity.ResponsibilityCategory;
        var oldResponsibleDept = entity.ResponsibleDept;
        var oldResponsiblePerson = entity.ResponsiblePerson;
        var oldCorrectiveAction = entity.CorrectiveAction;
        var oldActionVerifier = entity.ActionVerifier;
        var oldVerifyResult = entity.VerifyResult;
        var oldStatus = entity.Status;

        // G1（来源类型为只读字段，由建单来源决定，编辑时不可改）
        entity.ReportDate = request.ReportDate;
        entity.SectionName = request.SectionName ?? entity.SectionName;
        entity.Reporter = request.Reporter ?? entity.Reporter;
        // 工单号/牌号/规格：已固化快照，编辑不改（请求中的同名字段仅为前端表单占位，服务端忽略）
        // 次品支数/重量允许为空：直接赋值（前端总是回传当前值，null 即表示清空），
        // 不能用 ?? 保留旧值，否则编辑页删空后无法保存为空
        entity.DefectiveQuantity = request.DefectiveQuantity;
        entity.DefectiveWeight = request.DefectiveWeight;
        entity.ProblemDescription = request.ProblemDescription ?? entity.ProblemDescription;
        entity.OnSiteAction = request.OnSiteAction ?? entity.OnSiteAction;

        // G2
        entity.DisposalMethod = NcrDisposalKeys.NormalizeMulti(request.DisposalMethod) ?? entity.DisposalMethod;
        entity.DisposalRemark = request.DisposalRemark ?? entity.DisposalRemark;
        entity.DisposalCompleteDate = request.DisposalCompleteDate ?? entity.DisposalCompleteDate;
        entity.DisposalConfirmer = request.DisposalConfirmer ?? entity.DisposalConfirmer;

        // G3
        entity.RootCauseAnalysis = request.RootCauseAnalysis ?? entity.RootCauseAnalysis;
        entity.Severity = request.Severity ?? entity.Severity;
        entity.AnalysisConfirmer = request.AnalysisConfirmer ?? entity.AnalysisConfirmer;
        entity.AnalysisConfirmDate = request.AnalysisConfirmDate ?? entity.AnalysisConfirmDate;

        // G4
        entity.ResponsibilityCategory = request.ResponsibilityCategory ?? entity.ResponsibilityCategory;
        entity.ResponsibleDept = request.ResponsibleDept ?? entity.ResponsibleDept;
        entity.ResponsiblePerson = request.ResponsiblePerson ?? entity.ResponsiblePerson;
        entity.PersonDisposition = request.PersonDisposition ?? entity.PersonDisposition;
        entity.PersonConfirmer = request.PersonConfirmer ?? entity.PersonConfirmer;
        entity.PersonCompleteDate = request.PersonCompleteDate ?? entity.PersonCompleteDate;

        // G5
        entity.CorrectiveAction = request.CorrectiveAction ?? entity.CorrectiveAction;
        entity.ActionPlanner = request.ActionPlanner ?? entity.ActionPlanner;
        entity.ActionPlanDate = request.ActionPlanDate ?? entity.ActionPlanDate;
        entity.ActionVerifier = request.ActionVerifier ?? entity.ActionVerifier;
        entity.ActionVerifyDate = request.ActionVerifyDate ?? entity.ActionVerifyDate;
        entity.VerifyResult = request.VerifyResult ?? entity.VerifyResult;

        // 自动状态流转：G2 处置完结日期 + G3 分析日期有值 + 验证通过/不适用
        if (entity.Status != NcrStatus.Closed
            && IsClosable(entity.DisposalCompleteDate, entity.AnalysisConfirmDate,
                entity.VerifyResult))
        {
            entity.Status = NcrStatus.Closed;
        }

        await _context.SaveChangesAsync();

        var changes = new List<string>();
        if (entity.ReportDate != oldReportDate) changes.Add($"报告日期：{oldReportDate:yyyy-MM-dd} → {entity.ReportDate:yyyy-MM-dd}");
        if (entity.DefectiveQuantity != oldDefectiveQuantity) changes.Add($"次品支数：{oldDefectiveQuantity?.ToString() ?? "-"} → {entity.DefectiveQuantity?.ToString() ?? "-"}");
        if (entity.DefectiveWeight != oldDefectiveWeight) changes.Add($"次品重量：{oldDefectiveWeight?.ToString() ?? "-"} → {entity.DefectiveWeight?.ToString() ?? "-"}");
        if (entity.DisposalMethod != oldDisposalMethod) changes.Add($"处置方式：{oldDisposalMethod ?? "-"} → {entity.DisposalMethod ?? "-"}");
        if (entity.DisposalConfirmer != oldDisposalConfirmer) changes.Add($"处置确认人：{oldDisposalConfirmer ?? "-"} → {entity.DisposalConfirmer ?? "-"}");
        if (entity.DisposalCompleteDate != oldDisposalCompleteDate) changes.Add($"处置完结日期：{oldDisposalCompleteDate:yyyy-MM-dd} → {entity.DisposalCompleteDate:yyyy-MM-dd}");
        if (entity.Severity != oldSeverity) changes.Add($"严重程度：{EnumText(oldSeverity)} → {EnumText(entity.Severity)}");
        if (entity.ResponsibilityCategory != oldResponsibilityCategory) changes.Add($"责任类别：{oldResponsibilityCategory ?? "-"} → {entity.ResponsibilityCategory ?? "-"}");
        if (entity.ResponsibleDept != oldResponsibleDept) changes.Add($"责任部门：{oldResponsibleDept ?? "-"} → {entity.ResponsibleDept ?? "-"}");
        if (entity.ResponsiblePerson != oldResponsiblePerson) changes.Add($"责任人：{oldResponsiblePerson ?? "-"} → {entity.ResponsiblePerson ?? "-"}");
        if (entity.CorrectiveAction != oldCorrectiveAction) changes.Add($"纠正措施：{oldCorrectiveAction ?? "-"} → {entity.CorrectiveAction ?? "-"}");
        if (entity.ActionVerifier != oldActionVerifier) changes.Add($"验证人：{oldActionVerifier ?? "-"} → {entity.ActionVerifier ?? "-"}");
        if (entity.VerifyResult != oldVerifyResult) changes.Add($"验证结果：{EnumText(oldVerifyResult)} → {EnumText(entity.VerifyResult)}");
        if (entity.Status != oldStatus) changes.Add($"状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(entity.Status)}");
        if (changes.Count > 0)
            await LogOperationAsync(entity.Id, "变更", $"生产批号={entity.ProductionBatchNo}；" + string.Join("；", changes), entity.ProductionBatchNo);

        var dto = MapToDto(entity);
        await FillBatchInfoAsync(new[] { dto });
        return dto;
    }

    private static string EnumText<T>(T? value) where T : struct, Enum
        => value.HasValue ? EnumHelper.GetDisplayName(value.Value) : "-";

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.Ncrs.FindAsync(id)
            ?? throw new BusinessException("不合格品报告不存在");

        _context.Ncrs.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(entity.Id, "删除",
            $"生产批号={entity.ProductionBatchNo}；工单号={entity.WorkOrderNo ?? "-"}；来源类型={entity.SourceType ?? "-"}；处置方式={entity.DisposalMethod ?? "-"}；状态={EnumHelper.GetDisplayName(entity.Status)}；责任人={entity.ResponsiblePerson ?? "-"}",
            entity.ProductionBatchNo);
    }

    public async Task<NcrDto> UpdateStatusAsync(int id, UpdateNcrStatusRequest request)
    {
        var entity = await _context.Ncrs.FindAsync(id)
            ?? throw new BusinessException("不合格品报告不存在");

        var newStatus = request.Status;

        // 关闭时检查必要条件：G2 处置完结日期有值 + G3 分析日期有值 + 验证通过/不适用
        if (newStatus == NcrStatus.Closed)
        {
            if (!entity.DisposalCompleteDate.HasValue)
                throw new BusinessException("处置完结日期未填，不能关闭");
            if (!entity.AnalysisConfirmDate.HasValue)
                throw new BusinessException("原因分析日期未填，不能关闭");
            if (entity.VerifyResult != Core.Enums.VerifyResult.Passed && entity.VerifyResult != Core.Enums.VerifyResult.NotApplicable)
                throw new BusinessException("纠正措施验证未通过，不能关闭");
        }

        var oldStatus = entity.Status;
        entity.Status = newStatus;
        await _context.SaveChangesAsync();

        if (oldStatus != newStatus)
            await LogOperationAsync(entity.Id, "变更",
                $"生产批号={entity.ProductionBatchNo}；状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(newStatus)}",
                entity.ProductionBatchNo);

        var dto = MapToDto(entity);
        await FillBatchInfoAsync(new[] { dto });
        return dto;
    }

    public async Task<NcrLookupResultDto?> LookupBatchAsync(string batchNo)
    {
        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.ProductionBatchNo == batchNo)
            .Select(b => new { b.Id, b.WorkOrderNo, b.SalesOrderNo, b.TagNo, b.PlantGrade, b.Specification })
            .FirstOrDefaultAsync();
        if (batch == null) return null;

        // 手动输入生产批号时自动填入：该批次检验记录的次品支数合计 + 理论重量合计
        //（次品重量 = 各条记录「单支重 × 次品支数」之和）
        var processRecords = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Process)
            .Where(pi => pi.ProductionBatchId == batch.Id)
            .Select(pi => new { pi.Quantity, pi.Weight, pi.DefectTotalQuantity })
            .ToListAsync();
        var finalRecords = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Final)
            .Where(fi => fi.ProductionBatchId == batch.Id)
            .Select(fi => new { fi.Quantity, fi.Weight, fi.DefectTotalQuantity })
            .ToListAsync();

        var all = processRecords.Concat(finalRecords).ToList();
        var defectQty = all.Sum(r => r.DefectTotalQuantity ?? 0);
        var defectWeight = all.Sum(r => ComputeDefectWeight(r.DefectTotalQuantity, r.Quantity ?? 0, r.Weight) ?? 0);

        return new NcrLookupResultDto
        {
            ProductionBatchId = batch.Id,
            WorkOrderNo = batch.WorkOrderNo,
            SalesOrderNo = batch.SalesOrderNo,
            TagNo = batch.TagNo,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            DefectiveQuantity = defectQty,
            DefectiveWeight = defectWeight
        };
    }

    /// <summary>
    /// 取不合格报告「来源」关联的照片（建单/编辑页生产批号旁的照片入口、列表「照片」列，只读）。
    /// <para>
    /// 主动来源（自检反馈）传 <paramref name="feedbackId"/>；巡检来源传 <paramref name="patrolId"/>；
    /// 被动来源传 <paramref name="groupKey"/>
    /// （格式 <c>{来源类型}|{批次Id}|{生产模式}|{成检类型}|{检验项目}|{检验记录Id}</c>，与 <c>Ncr.SourceGroupKey</c> 同源）。
    /// 被动来源按<b>检验记录 Id</b> 精确定位该条记录的照片；<b>该记录无照片时返回空列表</b>（前端据此不渲染入口）。
    /// </para>
    /// </summary>
    public async Task<List<NcrSourcePhotoGroupDto>> GetSourcePhotosAsync(string? groupKey, int? feedbackId, int? patrolId = null)
    {
        var groups = new List<NcrSourcePhotoGroupDto>();

        // 主动来源：自检反馈单（唯一记录）
        if (feedbackId is > 0)
        {
            var feedback = await _context.NonconformingFeedbacks.AsNoTracking()
                .Where(f => f.Id == feedbackId)
                .Select(f => new { f.Id, f.ReportDate })
                .FirstOrDefaultAsync();
            if (feedback == null) return groups;

            var feedbackPhotos = await _context.NonconformingFeedbackAttachments.AsNoTracking()
                .Where(a => a.FeedbackId == feedback.Id)
                .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
                .Select(a => new NcrSourcePhotoDto { AttachmentId = a.Id, FileName = a.FileName, ContentType = a.ContentType })
                .ToListAsync();

            if (feedbackPhotos.Count > 0)
            {
                groups.Add(new NcrSourcePhotoGroupDto
                {
                    Kind = nameof(NcrPendingSourceType.NonconformingFeedback),
                    RecordId = feedback.Id,
                    RecordDate = feedback.ReportDate,
                    Photos = feedbackPhotos
                });
            }
            return groups;
        }

        // 巡检来源（2026-12-12）：Ncr.InspectionPatrolId 指向巡检单
        if (patrolId is > 0)
        {
            var patrol = await _context.InspectionPatrols.AsNoTracking()
                .Where(p => p.Id == patrolId)
                .Select(p => new { p.Id, p.PatrolDate, p.Inspector })
                .FirstOrDefaultAsync();
            if (patrol == null) return groups;

            var patrolPhotos = await _context.InspectionPatrolAttachments.AsNoTracking()
                .Where(a => a.PatrolId == patrol.Id)
                .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
                .Select(a => new NcrSourcePhotoDto { AttachmentId = a.Id, FileName = a.FileName, ContentType = a.ContentType })
                .ToListAsync();

            if (patrolPhotos.Count > 0)
            {
                groups.Add(new NcrSourcePhotoGroupDto
                {
                    Kind = nameof(NcrPendingSourceType.InspectionPatrol),
                    RecordId = patrol.Id,
                    RecordDate = patrol.PatrolDate,
                    Inspector = patrol.Inspector,
                    Photos = patrolPhotos
                });
            }
            return groups;
        }

        if (string.IsNullOrWhiteSpace(groupKey)) return groups;

        // 记录级定位键：{来源类型}|{批次Id}|{生产模式}|{成检类型}|{检验项目}|{检验记录Id}
        var parts = groupKey.Split('|');
        if (parts.Length < 6 || !int.TryParse(parts[5], out var recordId) || recordId <= 0) return groups;

        // 2026-10-18：过程检/成品检合并为 QualityInspectionRecord，附件同表（记录级键仍保留来源类型前缀）
        if (parts[0] == nameof(NcrPendingSourceType.ProcessInspection)
            || parts[0] == nameof(NcrPendingSourceType.FinalInspection))
        {
            var record = await _context.QualityInspectionRecords.AsNoTracking()
                .Where(fi => fi.Id == recordId)
                .Select(fi => new { fi.InspectionDate, fi.Inspector })
                .FirstOrDefaultAsync();
            if (record == null) return groups;

            var photos = await _context.QualityInspectionRecordAttachments.AsNoTracking()
                .Where(a => a.QualityInspectionRecordId == recordId)
                .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
                .Select(a => new NcrSourcePhotoDto { AttachmentId = a.Id, FileName = a.FileName, ContentType = a.ContentType })
                .ToListAsync();

            if (photos.Count > 0)
            {
                groups.Add(new NcrSourcePhotoGroupDto
                {
                    Kind = parts[0],
                    RecordId = recordId,
                    RecordDate = record.InspectionDate,
                    Inspector = record.Inspector,
                    Photos = photos
                });
            }
        }

        return groups;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.NcrFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var queryable = _context.Ncrs.AsNoTracking();

            // 注意：枚举列（Severity/VerifyResult/Status/来源类型等）与字典列（ResponsibilityCategory 责任类别走 NcrResponsibilityKey、
            // DisposalMethod 处置方式走 NcrDisposalKey）
            // 不在此处返回，由前端 EnumOptions/字典 options fallback 直接提供带中文 Display 的选项，避免映射丢失。
            var results = await queryable
                .Select(r => new
                {
                    r.SectionName,
                    r.Reporter,
                    r.ProductionBatchNo,
                    r.ProblemDescription,
                    r.DisposalRemark,
                    r.RootCauseAnalysis,
                    r.AnalysisConfirmer,
                    r.ResponsibleDept,
                    r.ResponsiblePerson,
                    r.PersonDisposition,
                    r.DisposalConfirmer,
                    r.PersonConfirmer,
                    r.CorrectiveAction,
                    r.ActionPlanner,
                    r.ActionVerifier,
                    r.WorkOrderNo,
                    r.PlantGrade,
                    r.Specification,
                    r.ReportDate,
                    r.DisposalCompleteDate,
                    r.AnalysisConfirmDate,
                    r.OnSiteAction,
                    r.PersonCompleteDate,
                    r.ActionPlanDate,
                    r.ActionVerifyDate
                })
                .ToListAsync();

            // 标准牌号筛选候选值（只读计算字段：按实体快照工单号/工厂牌号解析）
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
                ["SectionName"] = results.Select(x => x.SectionName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Reporter"] = results.Select(x => x.Reporter).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["StandardGrade"] = standardGrades,
                ["Specification"] = results.Select(x => x.Specification).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProblemDescription"] = results.Select(x => x.ProblemDescription).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DisposalRemark"] = results.Select(x => x.DisposalRemark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["RootCauseAnalysis"] = results.Select(x => x.RootCauseAnalysis).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["AnalysisConfirmer"] = results.Select(x => x.AnalysisConfirmer).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ResponsibleDept"] = results.Select(x => x.ResponsibleDept).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ResponsiblePerson"] = results.Select(x => x.ResponsiblePerson).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PersonDisposition"] = results.Select(x => x.PersonDisposition).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DisposalConfirmer"] = results.Select(x => x.DisposalConfirmer).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PersonConfirmer"] = results.Select(x => x.PersonConfirmer).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["CorrectiveAction"] = results.Select(x => x.CorrectiveAction).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ActionPlanner"] = results.Select(x => x.ActionPlanner).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ActionVerifier"] = results.Select(x => x.ActionVerifier).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ReportDate"] = results.Select(x => x.ReportDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["DisposalCompleteDate"] = results.Where(x => x.DisposalCompleteDate.HasValue).Select(x => x.DisposalCompleteDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["AnalysisConfirmDate"] = results.Where(x => x.AnalysisConfirmDate.HasValue).Select(x => x.AnalysisConfirmDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["OnSiteAction"] = results.Select(x => x.OnSiteAction).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PersonCompleteDate"] = results.Where(x => x.PersonCompleteDate.HasValue).Select(x => x.PersonCompleteDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ActionPlanDate"] = results.Where(x => x.ActionPlanDate.HasValue).Select(x => x.ActionPlanDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ActionVerifyDate"] = results.Where(x => x.ActionVerifyDate.HasValue).Select(x => x.ActionVerifyDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 私有方法 ==========

    public async Task<List<NcrPendingCheckDto>> GetPendingChecksAsync()
    {
        var results = new List<NcrPendingCheckDto>();

        // 阈值（2026-09-12 统一口径，不再按流向分设）：单条检验记录的不合格合计（让步放行 + 各流向）
        // 需同时【严格大于】绝对支数阈值与占比阈值才列为待处理
        var ncrThresholdCount = await GetConfigAsync("NcrThreshold", "Count", 5m);
        var ncrThresholdPercent = await GetConfigAsync("NcrThreshold", "Percent", 0.10m);

        // ======== 1. 过程检验分析（2026-09-13 起逐条记录判定，不再按「批次+生产模式」组合计）========
        var processRows = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Process)
            .Where(pi => pi.Quantity > 0)
            .Select(pi => new
            {
                pi.Id,
                pi.ProductionBatchId,
                pi.ProcessName,
                pi.SectionName,
                pi.ManufacturingSpec,
                pi.ProductionBatchNo,
                pi.InspectionDate,
                pi.CreatedTime,
                pi.Inspector,
                pi.DefectDescription,
                // 2026-11-02：不合格口径收敛为单值「严重次品支」
                DefectTotal = pi.DefectTotalQuantity ?? 0,
                Quantity = pi.Quantity ?? 0,
                Weight = pi.Weight,
            })
            .ToListAsync();

        var procBatchIds = processRows.Select(a => a.ProductionBatchId).Distinct().ToList();
        var procBatchLookup = await GetBatchLookupAsync(procBatchIds);

        foreach (var a in processRows)
        {
            if (a.Quantity <= 0) continue;

            // 该条记录的不合格合计 = 严重次品支（2026-11-02 起三档流向支收敛为单值）
            var defectQty = a.DefectTotal;
            var overageQty = defectQty;
            if (overageQty <= (int)ncrThresholdCount) continue;
            if ((decimal)overageQty / a.Quantity <= ncrThresholdPercent) continue;

            var batch = procBatchLookup.GetValueOrDefault(a.ProductionBatchId);
            results.Add(new NcrPendingCheckDto
            {
                ProductionBatchNo = a.ProductionBatchNo ?? batch?.ProductionBatchNo ?? "",
                ProductionBatchId = a.ProductionBatchId,
                WorkOrderNo = batch?.WorkOrderNo,
                SalesOrderNo = batch?.SalesOrderNo,
                PlantGrade = batch?.PlantGrade,
                Specification = a.ManufacturingSpec,
                ReportDate = a.InspectionDate,
                CreatedTime = a.CreatedTime,
                SourceType = nameof(NcrPendingSourceType.ProcessInspection),
                Bucket = NcrPendingBucket.OverageMissing,
                InspectionRecordId = a.Id,
                // 2026-10-18：过程检验已无「检验项目」字段，排重键该段恒空
                ProcessName = a.ProcessName,
                SectionName = a.SectionName,
                Inspector = a.Inspector,
                DefectDescription = a.DefectDescription,
                ReworkQuantity = 0,
                InProcessWarehouseQuantity = 0,
                ScrapQuantity = a.DefectTotal,
                FlowDirection = PickMajorFlowDirection(0, 0, 0, a.DefectTotal, 0),
                DefectQuantity = defectQty,
                // 次品理论重量 = 单支重 × 次品支数（过程检验取该记录重量）
                DefectiveWeight = ComputeDefectWeight(a.DefectTotal, a.Quantity, a.Weight),
                TotalQuantity = a.Quantity,
                Percentage = Math.Round((decimal)overageQty / a.Quantity * 100, 1)
            });
            results[^1].GroupKey = BuildGroupKey(results[^1]);
        }

        // ======== 2. 成品检验分析（2026-09-13 起逐条记录判定，不再按「批次+成检类型+检验项目」组合计）========
        var finalRows = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Final)
            .Where(fi => fi.Quantity > 0)
            .Select(fi => new
            {
                fi.Id,
                fi.ProductionBatchId,
                fi.ProcessName,
                fi.SectionName,
                fi.ProductionBatchNo,
                fi.InspectionDate,
                fi.CreatedTime,
                fi.DefectDescription,
                fi.Inspector,
                Specification = fi.ProductionBatch.Specification,
                WorkOrderNo = fi.ProductionBatch.WorkOrderNo,
                SalesOrderNo = fi.ProductionBatch.SalesOrderNo,
                PlantGrade = fi.ProductionBatch.PlantGrade,
                // 2026-11-02：不合格口径收敛为单值「严重次品支」
                DefectTotal = fi.DefectTotalQuantity ?? 0,
                Quantity = fi.Quantity ?? 0,
                Weight = fi.Weight,
            })
            .ToListAsync();

        foreach (var a in finalRows)
        {
            if (a.Quantity <= 0) continue;

            // 该条记录的不合格合计 = 严重次品支（2026-11-02 起三档流向支收敛为单值）
            var defectQty = a.DefectTotal;
            var overageQty = defectQty;
            if (overageQty <= (int)ncrThresholdCount) continue;
            if ((decimal)overageQty / a.Quantity <= ncrThresholdPercent) continue;

            results.Add(new NcrPendingCheckDto
            {
                ProductionBatchNo = a.ProductionBatchNo ?? "",
                ProductionBatchId = a.ProductionBatchId,
                WorkOrderNo = a.WorkOrderNo,
                SalesOrderNo = a.SalesOrderNo,
                PlantGrade = a.PlantGrade,
                Specification = a.Specification,
                ReportDate = a.InspectionDate,
                CreatedTime = a.CreatedTime,
                SourceType = nameof(NcrPendingSourceType.FinalInspection),
                Bucket = NcrPendingBucket.OverageMissing,
                InspectionRecordId = a.Id,
                // 工段列取记录自身工段（成品检验记录把工段存在 SectionName 列）
                SectionName = a.SectionName,
                InspectionItem = a.SectionName,
                // 成检类型（由生产模式名称推导；6 段排重键口径保持不变）：
                // 非「成检」生产模式一律 null（键段为空串）
                InspectionType = InspectionModeHelper.IsFinalInspectionMode(a.ProcessName)
                    ? nameof(InspectionStage.FormalInspection)
                    : null,
                // 2026-11-16 阶段 6：制造物品（OrderMatch 三档）均属成品 → 预填钢管类别固定「成品」
                MaterialName = MaterialForm.Finished.ToString(),
                Inspector = a.Inspector,
                DefectDescription = a.DefectDescription,
                ReworkQuantity = 0,
                FinishedWarehouseQuantity = 0,
                ScrapQuantity = a.DefectTotal,
                FlowDirection = PickMajorFlowDirection(0, 0, 0, a.DefectTotal, 0),
                DefectQuantity = defectQty,
                // 次品理论重量 = 单支重 × 次品支数（成品检验取该记录重量）
                DefectiveWeight = ComputeDefectWeight(a.DefectTotal, a.Quantity, a.Weight),
                TotalQuantity = a.Quantity,
                Percentage = Math.Round((decimal)overageQty / a.Quantity * 100, 1)
            });
            results[^1].GroupKey = BuildGroupKey(results[^1]);
        }

        // ======== 2.1 被动条去重：该记录已有 NCR 或该维度已有主动反馈的不再重复列出 ========
        // NCR 侧按 Ncr.SourceGroupKey 比对（记录级 6 段键；存量 5 段旧键视为覆盖该维度全部记录）；
        // 主动侧按「批次+生产模式」（过程检验口径）与「批次+检验项目」（成品检验口径）比对。
        var existingNcrGroupKeys = new HashSet<string>(
            await _context.Ncrs.AsNoTracking()
                .Where(n => n.SourceGroupKey != null && n.SourceGroupKey != "")
                .Select(n => n.SourceGroupKey!)
                .ToListAsync(),
            StringComparer.OrdinalIgnoreCase);

        // 2026-12-10 起自检反馈只做生产工段自报，排重键只剩「批次+生产模式」（原成品检验口径按检验项目排重的分支已随列删除）
        var feedbackKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in await _context.NonconformingFeedbacks.AsNoTracking()
                     .Select(f => new { f.ProductionBatchId, f.ProcessName })
                     .ToListAsync())
        {
            if (!string.IsNullOrEmpty(f.ProcessName))
                feedbackKeys.Add($"{f.ProductionBatchId}|{f.ProcessName}");
        }

        results.RemoveAll(r =>
        {
            if (r.Bucket != NcrPendingBucket.OverageMissing) return false;
            if (existingNcrGroupKeys.Contains(BuildGroupKey(r))) return true;
            // 存量兼容：记录级改造前登记的 NCR 只有 5 段旧键，视为该维度全部记录已处理
            if (existingNcrGroupKeys.Contains(BuildLegacyGroupKey(r))) return true;
            var dedupKey = r.SourceType == nameof(NcrPendingSourceType.ProcessInspection)
                ? $"{r.ProductionBatchId}|{r.ProcessName}"
                : $"{r.ProductionBatchId}|{r.InspectionItem}";
            return feedbackKeys.Contains(dedupKey);
        });

        // ======== 3. 自检反馈（人工上报）========
        // 不受 NcrThreshold 阈值约束：凡尚未生成 NCR 的反馈单一律列为待处理；
        // 是否「已处理」以 Ncr.NonconformingFeedbackId 是否引用该反馈单为准。
        var feedbacks = await _context.NonconformingFeedbacks
            .AsNoTracking()
            .Where(f => !_context.Ncrs.Any(n => n.NonconformingFeedbackId == f.Id))
            .Select(f => new
            {
                f.Id,
                f.ReportDate,
                f.CreatedTime,
                f.ProductionBatchNo,
                f.WorkOrderNo,
                f.PlantGrade,
                f.ManufacturingSpec,
                f.ProcessName,
                f.SectionName,
                f.ProductionBatchId,
                f.Reporter,
                f.ProblemDescription,
                f.OnSiteAction
            })
            .ToListAsync();

        foreach (var f in feedbacks)
        {
            // 自检反馈不再登记来料/不合格支数与重量（2026-12-10）→ 数量列留空语义：全 0 / 重量 null
            results.Add(new NcrPendingCheckDto
            {
                ProductionBatchNo = f.ProductionBatchNo,
                ProductionBatchId = f.ProductionBatchId,
                WorkOrderNo = f.WorkOrderNo,
                PlantGrade = f.PlantGrade,
                Specification = f.ManufacturingSpec,
                ReportDate = f.ReportDate,
                CreatedTime = f.CreatedTime,
                SourceType = nameof(NcrPendingSourceType.NonconformingFeedback),
                Bucket = NcrPendingBucket.NormalSubmitted,
                NonconformingFeedbackId = f.Id,
                ProcessName = f.ProcessName,
                SectionName = f.SectionName,
                Inspector = f.Reporter,
                DefectDescription = f.ProblemDescription,
                OnSiteAction = f.OnSiteAction,
                // 流向留空：人工上报不预设流向（无检验记录可带出），处置方式由质量负责人在 NCR 中判定
                FlowDirection = null,
                DefectQuantity = 0,
                DefectiveWeight = null,
                TotalQuantity = 0,
                Percentage = 0
            });
        }

        // ======== 4. 巡检 ========
        // 不受 NcrThreshold 阈值约束：巡检判定不合格且勾选「上报」、尚未生成 NCR 的一律列为待处理；
        // 是否「已处理」以 Ncr.InspectionPatrolId 是否引用该巡检单为准。
        var patrols = await _context.InspectionPatrols
            .AsNoTracking()
            .Where(p => p.ResultJudgment == InspectionResultJudgment.Fail
                     && p.NeedReportToNcr
                     && !_context.Ncrs.Any(n => n.InspectionPatrolId == p.Id))
            .Select(p => new
            {
                p.Id,
                p.PatrolDate,
                p.CreatedTime,
                p.ProductionBatchNo,
                p.ProductionBatchId,
                p.WorkOrderNo,
                p.PlantGrade,
                p.ManufacturingSpec,
                p.ProcessName,
                p.SectionName,
                p.Inspector,
                p.InspectionContent,
                p.OnSiteAction
            })
            .ToListAsync();

        foreach (var p in patrols)
        {
            results.Add(new NcrPendingCheckDto
            {
                ProductionBatchNo = p.ProductionBatchNo,
                ProductionBatchId = p.ProductionBatchId,
                WorkOrderNo = p.WorkOrderNo,
                PlantGrade = p.PlantGrade,
                Specification = p.ManufacturingSpec,
                ReportDate = p.PatrolDate,
                CreatedTime = p.CreatedTime,
                SourceType = nameof(NcrPendingSourceType.InspectionPatrol),
                Bucket = NcrPendingBucket.NormalSubmitted,
                InspectionPatrolId = p.Id,
                ProcessName = p.ProcessName,
                SectionName = p.SectionName,
                Inspector = p.Inspector,
                DefectDescription = p.InspectionContent,
                OnSiteAction = p.OnSiteAction,
                FlowDirection = null,
                DefectQuantity = 0,
                DefectiveWeight = null,
                TotalQuantity = 0,
                Percentage = 0
            });
        }

        await FillProductionBatchIdsAsync(results);

        return results;
    }

    /// <summary>
    /// 被动「待处理记录」定位键：<c>{来源类型}|{生产批次Id}|{生产模式}|{成检类型}|{检验项目}|{检验记录Id}</c>，不适用段为空。
    /// 与 <c>Ncr.SourceGroupKey</c> 一致（该条检验记录已有 NCR 时不再列出，含「忽略」状态）。
    /// </summary>
    private static string BuildGroupKey(NcrPendingCheckDto r)
        => $"{BuildLegacyGroupKey(r)}|{r.InspectionRecordId}";

    /// <summary>
    /// 记录级改造前（2026-09-13 之前）的 5 段旧键：<c>{来源类型}|{生产批次Id}|{生产模式}|{成检类型}|{检验项目}</c>。
    /// 仅用于存量 NCR 的排重兼容——旧键按「该维度全部检验记录已处理」处理。
    /// </summary>
    private static string BuildLegacyGroupKey(NcrPendingCheckDto r)
        => $"{r.SourceType}|{r.ProductionBatchId}|{r.ProcessName ?? ""}|{r.InspectionType ?? ""}|{r.InspectionItem ?? ""}";

    /// <summary>
    /// 取组内支数最多的流向作次品主流向（并列按 返整 &gt; 入在制库 &gt; 可入备库 &gt; 入次品库 &gt; 退货 定序）；
    /// 各档全为 0 时返回 null。
    /// </summary>
    private static FlowDirection? PickMajorFlowDirection(int rework, int inProcessWarehouse, int finishedWarehouse, int scrap, int ret)
    {
        var candidates = new (int Qty, FlowDirection Direction)[]
        {
            (rework, FlowDirection.Rework),
            (inProcessWarehouse, FlowDirection.InProcessWarehouse),
            (finishedWarehouse, FlowDirection.FinishedWarehouse),
            (scrap, FlowDirection.Scrap),
            (ret, FlowDirection.Return)
        };

        var best = candidates[0];
        foreach (var c in candidates)
        {
            if (c.Qty > best.Qty) best = c;
        }
        return best.Qty > 0 ? best.Direction : null;
    }

    /// <summary>
    /// 获取不合格品月度汇总：按（来源类型→责任类别→责任单位/工段→处置方式）四级分组，
    /// 12 个月次品支数/重量矩阵。自检反馈/巡检按「批」统计（每条报告 1 批，不累计支数/重量）。
    /// 分月基准 = 反馈日期（ReportDate）；来源为空归「人工录入」，其余空值归「未填写」。
    /// <b>状态为「忽略」的报告不纳入统计</b>（忽略 = 该组无需完整不合格报告，仅登记留痕）。
    /// 返回行已按 来源类型→责任类别→责任单位/工段→处置方式 排序、同组相邻，便于前端合并单元格。
    /// </summary>
    public async Task<NcrMonthlySummaryDto> GetMonthlySummaryAsync()
    {
        var year = DateTime.Today.Year;

        var ncrRows = await _context.Ncrs
            .AsNoTracking()
            .Where(n => n.ReportDate.Year == year && n.Status != NcrStatus.Ignored)
            .Select(n => new
            {
                n.ReportDate,
                n.SourceType,
                Category = n.ResponsibilityCategory,
                Dept = n.ResponsibleDept,
                n.DisposalMethod,
                Qty = n.DefectiveQuantity,
                Weight = n.DefectiveWeight
            })
            .ToListAsync();

        var rows = ncrRows
            .GroupBy(r => new
            {
                // 来源类型为空 = 新建页人工直接录入
                Source = string.IsNullOrWhiteSpace(r.SourceType) ? "" : r.SourceType.Trim(),
                Category = string.IsNullOrWhiteSpace(r.Category) ? "" : r.Category.Trim(),
                Dept = string.IsNullOrWhiteSpace(r.Dept) ? "" : r.Dept.Trim(),
                // 行维度 = 处置方式（8 档字典）；未判定归「未填写」
                Method = string.IsNullOrWhiteSpace(r.DisposalMethod)
                    ? ""
                    : r.DisposalMethod!.Trim()
            })
            .Select(g =>
            {
                // 自检反馈 / 巡检不含次品支数/重量口径，按月统计报告条数（每条 = 1 批）
                var countByBatch = g.Key.Source is nameof(NcrPendingSourceType.NonconformingFeedback)
                    or nameof(NcrPendingSourceType.InspectionPatrol);
                var months = new List<NcrMonthValueDto>(12);
                for (var m = 1; m <= 12; m++)
                {
                    months.Add(new NcrMonthValueDto
                    {
                        Quantity = g.Where(x => x.ReportDate.Month == m).Sum(x => x.Qty ?? 0),
                        Weight = g.Where(x => x.ReportDate.Month == m).Sum(x => x.Weight ?? 0),
                        Count = g.Count(x => x.ReportDate.Month == m)
                    });
                }
                return new NcrMonthlyRowDto
                {
                    SourceType = g.Key.Source,
                    SourceTypeDisplay = string.IsNullOrEmpty(g.Key.Source)
                        ? "人工录入"
                        : EnumHelper.GetDisplayName<NcrPendingSourceType>(g.Key.Source),
                    CountByBatch = countByBatch,
                    ResponsibilityCategory = g.Key.Category,
                    CategoryDisplay = string.IsNullOrEmpty(g.Key.Category)
                        ? "未填写"
                        : (DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, g.Key.Category) ?? g.Key.Category),
                    ResponsibleDept = string.IsNullOrEmpty(g.Key.Dept) ? "未填写" : g.Key.Dept,
                    DisposalMethod = g.Key.Method,
                    DisposalMethodDisplay = string.IsNullOrEmpty(g.Key.Method)
                        ? "未填写"
                        : GetDisposalMethodDisplay(g.Key.Method),
                    Months = months,
                    TotalQuantity = g.Sum(x => x.Qty ?? 0),
                    TotalWeight = g.Sum(x => x.Weight ?? 0),
                    TotalCount = g.Count()
                };
            })
            .OrderBy(r => GetSourceTypeSortOrder(r.SourceType))
            .ThenBy(r => string.IsNullOrEmpty(r.ResponsibilityCategory) ? 1 : 0)
            .ThenBy(r => r.CategoryDisplay, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ResponsibleDept, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.DisposalMethodDisplay, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new NcrMonthlySummaryDto
        {
            MonthLabels = Enumerable.Range(1, 12).Select(m => $"{year}-{m:D2}").ToList(),
            CurrentMonthIndex = DateTime.Today.Month - 1,
            Rows = rows
        };
    }

    // ========== 打印（PDF - QuestPDF） ==========

    public async Task<byte[]> PrintSelectedAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await _context.Ncrs
            .AsNoTracking()
            .Where(n => ids.Contains(n.Id))
            .OrderBy(n => n.CreatedTime)
            .Select(ToDto())
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的 NCR 报告数据");

        await FillBatchInfoAsync(items);
        var imagesByNcr = await LoadFeedbackImagesAsync(items);
        return NcrPrintHelper.GeneratePdf(items, imagesByNcr);
    }

    /// <summary>
    /// 按 NCR 记录 Id 装载关联自检反馈单的照片（用于单据式打印嵌入）。
    /// 无关联反馈单或反馈单无附件时不含该键；单张读取失败跳过该张，不阻断打印。
    /// </summary>
    private async Task<Dictionary<int, IReadOnlyList<NcrPrintHelper.PrintImage>>> LoadFeedbackImagesAsync(List<NcrDto> entities)
    {
        var result = new Dictionary<int, IReadOnlyList<NcrPrintHelper.PrintImage>>();
        var feedbackIds = entities
            .Where(n => n.NonconformingFeedbackId.HasValue)
            .Select(n => n.NonconformingFeedbackId!.Value)
            .Distinct()
            .ToList();
        if (feedbackIds.Count == 0) return result;

        var attachments = await _context.NonconformingFeedbackAttachments
            .AsNoTracking()
            .Where(a => feedbackIds.Contains(a.FeedbackId))
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .ToListAsync();
        if (attachments.Count == 0) return result;

        var byFeedback = attachments.GroupBy(a => a.FeedbackId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var n in entities)
        {
            if (!n.NonconformingFeedbackId.HasValue) continue;
            if (!byFeedback.TryGetValue(n.NonconformingFeedbackId.Value, out var atts)) continue;

            var images = new List<NcrPrintHelper.PrintImage>();
            foreach (var att in atts)
            {
                try
                {
                    var data = await _storage.ReadAsync(att.StoredName);
                    if (data is { Length: > 0 })
                        images.Add(new NcrPrintHelper.PrintImage { FileName = att.FileName, Data = data });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "NCR 打印读取照片失败：NcrId={NcrId} StoredName={StoredName}", n.Id, att.StoredName);
                }
            }
            if (images.Count > 0)
                result[n.Id] = images;
        }

        return result;
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    public Task<byte[]> PrintNcrListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 打印选中列表：列表显示模式（内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);
        return Task.FromResult(pdfBytes);
    }

    /// <summary>
    /// 批量查询 ProductionBatch 信息
    /// </summary>
    private async Task<Dictionary<int, BatchInfo>> GetBatchLookupAsync(List<int> batchIds)
    {
        if (batchIds.Count == 0) return new();

        return await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .Select(b => new BatchInfo
            {
                Id = b.Id,
                ProductionBatchNo = b.ProductionBatchNo,
                WorkOrderNo = b.WorkOrderNo,
                SalesOrderNo = b.SalesOrderNo,
                TagNo = b.TagNo,
                PlantGrade = b.PlantGrade
            })
            .ToDictionaryAsync(b => b.Id, b => b);
    }

    private class BatchInfo
    {
        public int Id { get; set; }
        public string ProductionBatchNo { get; set; } = null!;
        public string? WorkOrderNo { get; set; }
        public string? SalesOrderNo { get; set; }
        public string? TagNo { get; set; }
        public string? PlantGrade { get; set; }
    }

    /// <summary>请求未显式回传来源类型时，按来源外键 / 组定位键前缀推导</summary>
    private static string? ResolveSourceType(int? feedbackId, int? patrolId, string? sourceGroupKey)
    {
        if (feedbackId.HasValue) return nameof(NcrPendingSourceType.NonconformingFeedback);
        if (patrolId.HasValue) return nameof(NcrPendingSourceType.InspectionPatrol);
        if (!string.IsNullOrEmpty(sourceGroupKey))
        {
            var prefix = sourceGroupKey.Split('|', 2)[0];
            if (prefix == nameof(NcrPendingSourceType.ProcessInspection)
                || prefix == nameof(NcrPendingSourceType.FinalInspection))
                return prefix;
        }
        return null;
    }

    private static System.Linq.Expressions.Expression<Func<Ncr, NcrDto>> ToDto()
    {
        return r => new NcrDto
        {
            Id = r.Id,
            SourceType = r.SourceType,
            ReportDate = r.ReportDate,
            SectionName = r.SectionName,
            Reporter = r.Reporter,
            ProductionBatchNo = r.ProductionBatchNo,
            WorkOrderNo = r.WorkOrderNo,
            PlantGrade = r.PlantGrade,
            Specification = r.Specification,
            DefectiveQuantity = r.DefectiveQuantity,
            DefectiveWeight = r.DefectiveWeight,
            ProblemDescription = r.ProblemDescription,
            OnSiteAction = r.OnSiteAction,
            SourceGroupKey = r.SourceGroupKey,
            NonconformingFeedbackId = r.NonconformingFeedbackId,
            InspectionPatrolId = r.InspectionPatrolId,
            DisposalMethod = r.DisposalMethod,
            DisposalRemark = r.DisposalRemark,
            DisposalCompleteDate = r.DisposalCompleteDate,
            DisposalConfirmer = r.DisposalConfirmer,
            RootCauseAnalysis = r.RootCauseAnalysis,
            Severity = r.Severity,
            AnalysisConfirmer = r.AnalysisConfirmer,
            AnalysisConfirmDate = r.AnalysisConfirmDate,
            ResponsibilityCategory = r.ResponsibilityCategory,
            ResponsibleDept = r.ResponsibleDept,
            ResponsiblePerson = r.ResponsiblePerson,
            PersonDisposition = r.PersonDisposition,
            PersonConfirmer = r.PersonConfirmer,
            PersonCompleteDate = r.PersonCompleteDate,
            CorrectiveAction = r.CorrectiveAction,
            ActionPlanner = r.ActionPlanner,
            ActionPlanDate = r.ActionPlanDate,
            ActionVerifier = r.ActionVerifier,
            ActionVerifyDate = r.ActionVerifyDate,
            VerifyResult = r.VerifyResult,
            Status = r.Status,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime
        };
    }

    private static NcrDto MapToDto(Ncr entity)
    {
        return new NcrDto
        {
            Id = entity.Id,
            SourceType = entity.SourceType,
            ReportDate = entity.ReportDate,
            SectionName = entity.SectionName,
            Reporter = entity.Reporter,
            ProductionBatchNo = entity.ProductionBatchNo,
            WorkOrderNo = entity.WorkOrderNo,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            DefectiveQuantity = entity.DefectiveQuantity,
            DefectiveWeight = entity.DefectiveWeight,
            ProblemDescription = entity.ProblemDescription,
            OnSiteAction = entity.OnSiteAction,
            SourceGroupKey = entity.SourceGroupKey,
            NonconformingFeedbackId = entity.NonconformingFeedbackId,
            InspectionPatrolId = entity.InspectionPatrolId,
            DisposalMethod = entity.DisposalMethod,
            DisposalRemark = entity.DisposalRemark,
            DisposalCompleteDate = entity.DisposalCompleteDate,
            DisposalConfirmer = entity.DisposalConfirmer,
            RootCauseAnalysis = entity.RootCauseAnalysis,
            Severity = entity.Severity,
            AnalysisConfirmer = entity.AnalysisConfirmer,
            AnalysisConfirmDate = entity.AnalysisConfirmDate,
            ResponsibilityCategory = entity.ResponsibilityCategory,
            ResponsibleDept = entity.ResponsibleDept,
            ResponsiblePerson = entity.ResponsiblePerson,
            PersonDisposition = entity.PersonDisposition,
            PersonConfirmer = entity.PersonConfirmer,
            PersonCompleteDate = entity.PersonCompleteDate,
            CorrectiveAction = entity.CorrectiveAction,
            ActionPlanner = entity.ActionPlanner,
            ActionPlanDate = entity.ActionPlanDate,
            ActionVerifier = entity.ActionVerifier,
            ActionVerifyDate = entity.ActionVerifyDate,
            VerifyResult = entity.VerifyResult,
            Status = entity.Status,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>月度汇总来源类型排序：过程检验→成品检验→自检反馈→巡检→人工录入</summary>
    private static int GetSourceTypeSortOrder(string sourceType) => sourceType switch
    {
        nameof(NcrPendingSourceType.ProcessInspection) => 0,
        nameof(NcrPendingSourceType.FinalInspection) => 1,
        nameof(NcrPendingSourceType.NonconformingFeedback) => 2,
        nameof(NcrPendingSourceType.InspectionPatrol) => 3,
        _ => 4
    };

    /// <summary>处置方式显示：逗号分隔多 Key → 逐项中文、以「、」拼接（配置改名优先）</summary>
    private static string GetDisposalMethodDisplay(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return string.Join("、", value
            .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, k) ?? k));
    }

    /// <summary>
    /// 关闭条件（G2+G3 齐备才算闭环）：G2 处置完结日期有值、G3 分析日期有值、G5 验证结论为通过/不适用。
    /// </summary>
    private static bool IsClosable(DateTime? disposalCompleteDate, DateTime? analysisConfirmDate,
        VerifyResult? verifyResult)
        => disposalCompleteDate.HasValue
           && analysisConfirmDate.HasValue
           && (verifyResult == VerifyResult.Passed || verifyResult == VerifyResult.NotApplicable);

    /// <summary>按生产批号取生产批次快照（未命中返回 null）</summary>
    private async Task<BatchSnapshot?> GetBatchSnapshotAsync(string? batchNo)
    {
        if (string.IsNullOrWhiteSpace(batchNo)) return null;
        var map = await GetBatchSnapshotMapAsync(new[] { batchNo });
        return map.GetValueOrDefault(batchNo);
    }

    /// <summary>从 6 段组定位键末段解析检验记录 Id（非数字/空返回 null）</summary>
    private static int? ParseInspectionRecordId(string? groupKey)
    {
        if (string.IsNullOrEmpty(groupKey)) return null;
        var segments = groupKey.Split('|');
        return int.TryParse(segments[^1], out var id) ? id : null;
    }

    /// <summary>
    /// 按检验记录计算次品理论重量 = 次品支数 ×（检验重量 ÷ 检验支数），四舍五入到整数 kg（远离零）。
    /// 次品支数未回传时取记录自身的 <c>DefectTotalQuantity</c>；记录不存在或检验支数为 0 时返回 null。
    /// </summary>
    private async Task<int?> ComputeDefectWeightAsync(int? recordId, int? defectQuantity)
    {
        if (recordId is not > 0) return null;

        var record = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(r => r.Id == recordId)
            .Select(r => new { r.Quantity, r.Weight, r.DefectTotalQuantity })
            .FirstOrDefaultAsync();
        if (record == null) return null;

        var qty = defectQuantity ?? record.DefectTotalQuantity;
        if (record.Quantity is null) return null;
        return ComputeDefectWeight(qty, record.Quantity.Value, record.Weight);
    }

    /// <summary>次品理论重量（单支重 × 次品支数），整数 kg，远离零四舍五入；参数不全返回 null</summary>
    private static int? ComputeDefectWeight(int? defectQty, int inspectedQty, decimal? inspectedWeight)
    {
        if (defectQty is null || inspectedQty <= 0 || inspectedWeight is null) return null;
        return (int)Math.Round(defectQty.Value * (inspectedWeight.Value / inspectedQty),
            MidpointRounding.AwayFromZero);
    }
}
