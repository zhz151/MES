using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Equipment;

using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.Equipment;

public class EquipmentService : IEquipmentService
{
    private readonly AppDbContext _context;

    public EquipmentService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<EquipmentListDto>> GetPagedAsync(EquipmentQueryParams query)
    {
        var today = DateTime.Today;
        var q = _context.Equipment
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            q = q.Where(e =>
                e.EquipmentCode.Contains(kw) ||
                (e.EquipmentShortName != null && e.EquipmentShortName.Contains(kw)) ||
                e.EquipmentName.Contains(kw) ||
                (e.ModelNumber != null && e.ModelNumber.Contains(kw)) ||
                (e.TechnicalParams != null && e.TechnicalParams.Contains(kw)) ||
                (e.Manufacturer != null && e.Manufacturer.Contains(kw)) ||
                (e.Location != null && e.Location.Contains(kw)) ||
                (e.RelatedSection != null && e.RelatedSection.Contains(kw)) ||
                (e.RelatedProcessKey != null && e.RelatedProcessKey.Contains(kw)) ||
                (e.Remark != null && e.Remark.Contains(kw)) ||
                (e.InspectionPerson != null && e.InspectionPerson.Contains(kw)) ||
                (e.MaintPerson != null && e.MaintPerson.Contains(kw)) ||
                e.LifecycleStatus.Contains(kw) ||
                e.UsageType.Contains(kw));
        }

        if (query.LifecycleStatus.HasValue)
            q = q.Where(e => e.LifecycleStatus == query.LifecycleStatus.Value.ToString());
        if (query.UsageType.HasValue)
            q = q.Where(e => e.UsageType == query.UsageType.Value.ToString());
        if (!string.IsNullOrEmpty(query.Location))
            q = q.Where(e => e.Location == query.Location);
        // 关联工段存多值逗号串（英文 Key），按分量匹配而不是整串等值
        if (!string.IsNullOrEmpty(query.RelatedSection))
        {
            var sec = query.RelatedSection;
            q = q.Where(e => e.RelatedSection != null
                && ("," + e.RelatedSection + ",").Contains("," + sec + ","));
        }

        if (query.RunningStatus.HasValue)
            q = q.Where(e => e.RunningStatus == query.RunningStatus.Value.ToString());

        // 点检/保养状况已改为查询时实时计算：ExcelFilter 中的状态列无法由通用 ApplyFilters 命中，先摘出单独处理
        var filters = query.Filters?.ToList() ?? new List<FilterDescriptor>();
        var inspWanted = ResolveTaskStatusFilter(filters, nameof(EquipmentListDto.InspectionStatus), query.InspectionStatus);
        var maintWanted = ResolveTaskStatusFilter(filters, nameof(EquipmentListDto.MaintStatus), query.MaintStatus);
        if (inspWanted != null)
            q = ApplyInspectionStatusFilter(q, inspWanted, today);
        if (maintWanted != null)
            q = ApplyMaintStatusFilter(q, maintWanted, today);

        // 多值字段（关联工段/生产模式 = 逗号串；负责人 = 「、」串）的 ExcelFilter 需按分量匹配
        var sectionFilter = ResolveMultiValueFilter(filters, nameof(EquipmentListDto.RelatedSection));
        if (sectionFilter.Count > 0)
            q = ApplyMultiValueContainsFilter(q, nameof(MES.Data.Entities.Equipment.Equipment.RelatedSection), sectionFilter, ",");
        var processFilter = ResolveMultiValueFilter(filters, nameof(EquipmentListDto.RelatedProcessKey));
        if (processFilter.Count > 0)
            q = ApplyMultiValueContainsFilter(q, nameof(MES.Data.Entities.Equipment.Equipment.RelatedProcessKey), processFilter, ",");
        var inspPersonFilter = ResolveMultiValueFilter(filters, nameof(EquipmentListDto.InspectionPerson));
        if (inspPersonFilter.Count > 0)
            q = ApplyMultiValueContainsFilter(q, nameof(MES.Data.Entities.Equipment.Equipment.InspectionPerson), inspPersonFilter, "、");
        var maintPersonFilter = ResolveMultiValueFilter(filters, nameof(EquipmentListDto.MaintPerson));
        if (maintPersonFilter.Count > 0)
            q = ApplyMultiValueContainsFilter(q, nameof(MES.Data.Entities.Equipment.Equipment.MaintPerson), maintPersonFilter, "、");

        q = q.ApplyFilters(filters);

        // 排序：实时计算的列无法走反射排序，单独处理
        var sortKey = string.IsNullOrWhiteSpace(query.SortBy) ? "equipmentcode" : query.SortBy;
        q = sortKey.ToLowerInvariant() switch
        {
            "inspectionstatus" => OrderByInspectionStatus(q, query.IsDescending, today),
            "maintstatus" => OrderByMaintStatus(q, query.IsDescending, today),
            "lastinspectiondate" => OrderByLastInspectionDate(q, query.IsDescending),
            "lastmaintdate" => OrderByLastMaintDate(q, query.IsDescending),
            _ => q.ApplySort(sortKey, query.IsDescending)
        };

        var totalCount = await q.CountAsync();

        var items = await q
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(e => new EquipmentListDto
            {
                Id = e.Id,
                EquipmentCode = e.EquipmentCode,
                EquipmentShortName = e.EquipmentShortName,
                EquipmentName = e.EquipmentName,
                ModelNumber = e.ModelNumber,
                TechnicalParams = e.TechnicalParams,
                Manufacturer = e.Manufacturer,
                InstallationDate = e.InstallationDate,
                Remark = e.Remark,
                Location = e.Location,
                RelatedSection = e.RelatedSection,
                RelatedProcessKey = e.RelatedProcessKey,
                NeedInspection = e.NeedInspection,
                InspectionPerson = e.InspectionPerson,
                InspectionCycleDays = e.InspectionCycleDays,
                NeedMaintenance = e.NeedMaintenance,
                MaintPerson = e.MaintPerson,
                MaintCycleDays = e.MaintCycleDays,
                LastRepairDate = e.LastRepairDate,
                // 最近点检/保养日取对应记录的实际日期（与状态判定同源）
                LastInspectionDate = _context.InspectionRecords
                    .Where(r => r.EquipmentId == e.Id && r.ActualDate != null)
                    .Max(r => r.ActualDate),
                LastMaintDate = _context.MaintenanceOrders
                    .Where(m => m.EquipmentId == e.Id && m.ActualDate != null)
                    .Max(m => m.ActualDate),
                LifecycleStatus = ToLifecycleStatus(e.LifecycleStatus),
                UsageType = ToUsageType(e.UsageType),
                RunningStatus = Enum.Parse<RunningStatus>(e.RunningStatus),
                CreatedTime = e.CreatedTime,
                UpdatedTime = e.UpdatedTime,
            })
            .ToListAsync();

        foreach (var dto in items)
        {
            dto.InspectionStatus = ComputeTaskStatus(dto.NeedInspection, dto.InspectionCycleDays, dto.LastInspectionDate, today);
            dto.MaintStatus = ComputeTaskStatus(dto.NeedMaintenance, dto.MaintCycleDays, dto.LastMaintDate, today);
        }

        return new PagedResult<EquipmentListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 点检/保养到位判定：无记录 → 超期；最近一次距今 &lt; 周期 → 正常；否则（含恰好等于周期）→ 超期。
    /// </summary>
    private static EquipmentTaskStatus ComputeTaskStatus(bool need, int cycleDays, DateTime? lastDate, DateTime today)
    {
        if (!need) return EquipmentTaskStatus.NotApplicable;
        if (lastDate == null) return EquipmentTaskStatus.Overdue;
        return (today.Date - lastDate.Value.Date).Days < cycleDays
            ? EquipmentTaskStatus.Normal
            : EquipmentTaskStatus.Overdue;
    }

    /// <summary>
    /// 从 ExcelFilter 列表中摘出状态列，并与查询参数字段合并为待筛选状态集合。
    /// </summary>
    private static List<string>? ResolveTaskStatusFilter(
        List<FilterDescriptor> filters, string field, EquipmentTaskStatus? queryValue)
    {
        var entry = filters.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase));
        List<string>? raw = null;
        if (entry != null)
        {
            filters.Remove(entry);
            raw = entry.Values is { Count: > 0 }
                ? entry.Values
                : !string.IsNullOrEmpty(entry.Value) ? new List<string> { entry.Value } : null;
        }
        if (raw == null && queryValue.HasValue)
            raw = new List<string> { queryValue.Value.ToString() };
        return raw;
    }

    private static HashSet<EquipmentTaskStatus> ParseTaskStatuses(List<string> raw) => raw
        .Select(v => Enum.TryParse<EquipmentTaskStatus>(v, ignoreCase: true, out var st) ? (EquipmentTaskStatus?)st : null)
        .Where(v => v.HasValue)
        .Select(v => v!.Value)
        .ToHashSet();

    /// <summary>
    /// 从 ExcelFilter 列表中摘出多值字段（逗号串存储），返回选中的单值集合。
    /// </summary>
    private static List<string> ResolveMultiValueFilter(List<FilterDescriptor> filters, string field)
    {
        var entry = filters.FirstOrDefault(f => string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return new List<string>();
        filters.Remove(entry);

        if (entry.Values is { Count: > 0 })
            return entry.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
        if (!string.IsNullOrWhiteSpace(entry.Value))
            return new List<string> { entry.Value.Trim() };
        return new List<string>();
    }

    /// <summary>
    /// 多值字段筛选：按分隔符分量匹配（多个选中值为 OR）。
    /// 关联工段/生产模式用英文逗号；负责人用「、」（与人员多选惯例一致）。
    /// </summary>
    private static IQueryable<MES.Data.Entities.Equipment.Equipment> ApplyMultiValueContainsFilter(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, string propertyName, List<string> values, string separator)
    {
        System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, bool>>? pred = null;
        foreach (var raw in values)
        {
            var v = raw;
            var field = propertyName;
            var sep = separator;
            System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, bool>> one =
                e => EF.Property<string>(e, field) != null
                    && (sep + EF.Property<string>(e, field) + sep).Contains(sep + v + sep);
            pred = pred == null ? one : OrElse(pred, one);
        }
        return pred == null ? q : q.Where(pred);
    }

    /// <summary>合并两个同参数谓词为 OR（EF 无法翻译 Expression.Invoke，须做参数替换）。</summary>
    private static System.Linq.Expressions.Expression<Func<T, bool>> OrElse<T>(
        System.Linq.Expressions.Expression<Func<T, bool>> left,
        System.Linq.Expressions.Expression<Func<T, bool>> right)
    {
        var param = left.Parameters[0];
        var body = System.Linq.Expressions.Expression.OrElse(
            left.Body,
            new ParameterReplaceVisitor(right.Parameters[0], param).Visit(right.Body));
        return System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, param);
    }

    private sealed class ParameterReplaceVisitor : System.Linq.Expressions.ExpressionVisitor
    {
        private readonly System.Linq.Expressions.ParameterExpression _from;
        private readonly System.Linq.Expressions.ParameterExpression _to;

        public ParameterReplaceVisitor(
            System.Linq.Expressions.ParameterExpression from,
            System.Linq.Expressions.ParameterExpression to)
        {
            _from = from;
            _to = to;
        }

        protected override System.Linq.Expressions.Expression VisitParameter(
            System.Linq.Expressions.ParameterExpression node)
            => node == _from ? _to : base.VisitParameter(node);
    }

    /// <summary>把逗号串字段拆成分量后去重排序（筛选上下文用）。</summary>
    private static List<string> SplitMultiValues(IEnumerable<string?> raw)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            foreach (var part in item.Split(
                new[] { ',', '，', '、', ';', '；' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                set.Add(part);
            }
        }
        return set.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> ApplyInspectionStatusFilter(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, List<string> raw, DateTime today)
    {
        var wanted = ParseTaskStatuses(raw);
        if (wanted.Count == 0) return q;

        var anyNotApplicable = wanted.Contains(EquipmentTaskStatus.NotApplicable);
        var anyNormal = wanted.Contains(EquipmentTaskStatus.Normal);
        var anyOverdue = wanted.Contains(EquipmentTaskStatus.Overdue);
        if (!anyNotApplicable && !anyNormal && !anyOverdue)
            return q.Where(e => false);

        return q.Where(e =>
            (anyNotApplicable && !e.NeedInspection) ||
            (anyNormal && e.NeedInspection &&
                _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate) != null &&
                EF.Functions.DateDiffDay(
                    _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate),
                    today) < e.InspectionCycleDays) ||
            (anyOverdue && e.NeedInspection &&
                (_context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate) == null ||
                 EF.Functions.DateDiffDay(
                    _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate),
                    today) >= e.InspectionCycleDays)));
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> ApplyMaintStatusFilter(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, List<string> raw, DateTime today)
    {
        var wanted = ParseTaskStatuses(raw);
        if (wanted.Count == 0) return q;

        var anyNotApplicable = wanted.Contains(EquipmentTaskStatus.NotApplicable);
        var anyNormal = wanted.Contains(EquipmentTaskStatus.Normal);
        var anyOverdue = wanted.Contains(EquipmentTaskStatus.Overdue);
        if (!anyNotApplicable && !anyNormal && !anyOverdue)
            return q.Where(e => false);

        return q.Where(e =>
            (anyNotApplicable && !e.NeedMaintenance) ||
            (anyNormal && e.NeedMaintenance &&
                _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate) != null &&
                EF.Functions.DateDiffDay(
                    _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate),
                    today) < e.MaintCycleDays) ||
            (anyOverdue && e.NeedMaintenance &&
                (_context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate) == null ||
                 EF.Functions.DateDiffDay(
                    _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate),
                    today) >= e.MaintCycleDays)));
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> OrderByInspectionStatus(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, bool descending, DateTime today)
    {
        var key = (System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, int>>)(e =>
            !e.NeedInspection ? (int)EquipmentTaskStatus.NotApplicable
            : EF.Functions.DateDiffDay(
                _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate),
                today) < e.InspectionCycleDays
                ? (int)EquipmentTaskStatus.Normal
                : (int)EquipmentTaskStatus.Overdue);
        return descending ? q.OrderByDescending(key) : q.OrderBy(key);
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> OrderByMaintStatus(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, bool descending, DateTime today)
    {
        var key = (System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, int>>)(e =>
            !e.NeedMaintenance ? (int)EquipmentTaskStatus.NotApplicable
            : EF.Functions.DateDiffDay(
                _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate),
                today) < e.MaintCycleDays
                ? (int)EquipmentTaskStatus.Normal
                : (int)EquipmentTaskStatus.Overdue);
        return descending ? q.OrderByDescending(key) : q.OrderBy(key);
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> OrderByLastInspectionDate(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, bool descending)
    {
        var key = (System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, DateTime?>>)(e =>
            _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate));
        return descending ? q.OrderByDescending(key) : q.OrderBy(key);
    }

    private IQueryable<MES.Data.Entities.Equipment.Equipment> OrderByLastMaintDate(
        IQueryable<MES.Data.Entities.Equipment.Equipment> q, bool descending)
    {
        var key = (System.Linq.Expressions.Expression<Func<MES.Data.Entities.Equipment.Equipment, DateTime?>>)(e =>
            _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate));
        return descending ? q.OrderByDescending(key) : q.OrderBy(key);
    }

    public async Task<List<EquipmentListDto>> GetAllAsync()
    {
        var result = await GetPagedAsync(new EquipmentQueryParams
        {
            PageIndex = 1,
            PageSize = int.MaxValue
        });
        return result.Items
            .Where(i => i.LifecycleStatus != LifecycleStatus.Scrapped)
            .OrderBy(i => i.EquipmentCode, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 设备下拉选项（维修记录建单页）。
    /// ⚠️ 有意不过滤「报废」：该页「区域车间」候选由本列表去重得出，
    /// 若排除报废设备，只在报废设备上出现过的区域会整块消失（台账有 N 个区域、下拉却少一个）。
    /// </summary>
    public async Task<List<EquipmentOptionDto>> GetOptionsAsync()
    {
        return await _context.Equipment
            .AsNoTracking()
            .OrderBy(e => e.EquipmentCode)
            .Select(e => new EquipmentOptionDto
            {
                Id = e.Id,
                EquipmentCode = e.EquipmentCode,
                EquipmentShortName = e.EquipmentShortName,
                EquipmentName = e.EquipmentName,
                Location = e.Location,
                RelatedSection = e.RelatedSection,
                RelatedProcessKey = e.RelatedProcessKey
            })
            .ToListAsync();
    }

    /// <summary>设备编码前缀（真库现存形态 EQ-001、EQ-002…）</summary>
    private const string EquipmentCodePrefix = "EQ-";

    /// <summary>
    /// 取下一个可用的设备编码（EQ-### 连续流水）。
    /// 只解析「EQ- + 整数」形态，其它格式的手工编码忽略；返回 count 个连续编号。
    /// 仅作新建页预填，并发撞号由 CreateAsync 的唯一性校验兜底。
    /// </summary>
    public async Task<List<string>> GetNextCodesAsync(int count)
    {
        if (count < 1) count = 1;
        if (count > 200) count = 200;

        var codes = await _context.Equipment
            .AsNoTracking()
            .Where(e => e.EquipmentCode.StartsWith(EquipmentCodePrefix))
            .Select(e => e.EquipmentCode)
            .ToListAsync();

        var maxSeq = 0;
        foreach (var code in codes)
        {
            if (int.TryParse(code[EquipmentCodePrefix.Length..], out var seq) && seq > maxSeq)
                maxSeq = seq;
        }

        return Enumerable.Range(maxSeq + 1, count)
            .Select(seq => $"{EquipmentCodePrefix}{seq:D3}")
            .ToList();
    }

    public async Task<EquipmentDetailDto> GetByIdAsync(int id)
    {
        var entity = await _context.Equipment
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id);
        if (entity == null) throw new BusinessException("设备不存在");

        var lastInspectionDate = await _context.InspectionRecords
            .AsNoTracking()
            .Where(r => r.EquipmentId == id && r.ActualDate != null)
            .MaxAsync(r => r.ActualDate);
        var lastMaintDate = await _context.MaintenanceOrders
            .AsNoTracking()
            .Where(m => m.EquipmentId == id && m.ActualDate != null)
            .MaxAsync(m => m.ActualDate);

        return ToDetailDto(ToDto(entity, lastInspectionDate, lastMaintDate, DateTime.Today));
    }

    public async Task<EquipmentDetailDto> CreateAsync(CreateEquipmentRequest request)
    {
        var exists = await _context.Equipment
            .AnyAsync(e => e.EquipmentCode == request.EquipmentCode);
        if (exists) throw new BusinessException($"设备编号 {request.EquipmentCode} 已存在");

        var entity = new MES.Data.Entities.Equipment.Equipment
        {
            EquipmentCode = request.EquipmentCode,
            EquipmentShortName = request.EquipmentShortName,
            EquipmentName = request.EquipmentName,
            ModelNumber = request.ModelNumber,
            TechnicalParams = request.TechnicalParams,
            Manufacturer = request.Manufacturer,
            InstallationDate = request.InstallationDate,
            Remark = request.Remark,
            Location = request.Location,
            RelatedSection = request.RelatedSection,
            RelatedProcessKey = request.RelatedProcessKey,
            NeedInspection = request.NeedInspection,
            InspectionPerson = request.InspectionPerson,
            InspectionCycleDays = request.InspectionCycleDays,
            NeedMaintenance = request.NeedMaintenance,
            MaintPerson = request.MaintPerson,
            MaintCycleDays = request.MaintCycleDays,
            LifecycleStatus = request.LifecycleStatus.ToString(),
            UsageType = request.UsageType.ToString()
        };

        _context.Equipment.Add(entity);
        await _context.SaveChangesAsync();

        // 创建后计算并持久化初始物化状态（仅运行状态；点检/保养状况查询时实时计算）
        await EquipmentStatusCalculator.RecalculateAndSaveAsync(_context, entity.Id);

        return await GetByIdAsync(entity.Id);
    }

    public async Task<EquipmentDetailDto> UpdateAsync(int id, UpdateEquipmentRequest request)
    {
        var entity = await _context.Equipment
            .FirstOrDefaultAsync(e => e.Id == id);
        if (entity == null) throw new BusinessException("设备不存在");

        if (entity.EquipmentCode != request.EquipmentCode)
        {
            var exists = await _context.Equipment
                .AnyAsync(e => e.EquipmentCode == request.EquipmentCode && e.Id != id);
            if (exists) throw new BusinessException($"设备编号 {request.EquipmentCode} 已存在");
        }

        // 直接赋值（不做 ?? 保留旧值），以支持行内编辑清空可选字段（关联工段/生产模式/负责人等）
        entity.EquipmentCode = request.EquipmentCode;
        entity.EquipmentShortName = request.EquipmentShortName;
        entity.EquipmentName = request.EquipmentName;
        entity.ModelNumber = request.ModelNumber;
        entity.TechnicalParams = request.TechnicalParams;
        entity.Manufacturer = request.Manufacturer;
        entity.InstallationDate = request.InstallationDate;
        entity.Remark = request.Remark;
        entity.Location = request.Location;
        entity.RelatedSection = request.RelatedSection;
        entity.RelatedProcessKey = request.RelatedProcessKey;

        entity.NeedInspection = request.NeedInspection;
        entity.InspectionPerson = request.InspectionPerson;
        entity.InspectionCycleDays = request.InspectionCycleDays;

        entity.NeedMaintenance = request.NeedMaintenance;
        entity.MaintPerson = request.MaintPerson;
        entity.MaintCycleDays = request.MaintCycleDays;

        entity.LifecycleStatus = request.LifecycleStatus.ToString();
        entity.UsageType = request.UsageType.ToString();

        await _context.SaveChangesAsync();

        // 更新后重算运行状态（点检/保养状况为查询时实时计算，无需落库）
        await EquipmentStatusCalculator.RecalculateAndSaveAsync(_context, entity.Id);

        return await GetByIdAsync(entity.Id);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.Equipment
            .FirstOrDefaultAsync(e => e.Id == id);
        if (entity == null) throw new BusinessException("设备不存在");

        _context.Equipment.Remove(entity);
        await _context.SaveChangesAsync();
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await GetPagedAsync(new EquipmentQueryParams
        {
            PageIndex = 1,
            PageSize = int.MaxValue
        });
        var selected = items.Items.Where(i => ids.Contains(i.Id)).ToList();

        // 关联工段/关联生产模式按配置表显示名打印（Key 原样兜底）
        var processNameMap = await _context.Set<MES.Data.Entities.Configuration.ProcessDefinition>()
            .AsNoTracking()
            .ToDictionaryAsync(p => p.ProcessKey, p => p.ProcessName);
        var sectionNameMap = (await _context.Set<MES.Data.Entities.Configuration.StandardWorkDay>()
                .AsNoTracking()
                .Where(s => s.SectionKey != null && s.SectionKey != "")
                .Select(s => new { s.SectionKey, s.SectionName })
                .ToListAsync())
            .ToDictionary(s => s.SectionKey!, s => s.SectionName);

        return EquipmentPrintHelper.GenerateBatchPdf(selected, columns, processNameMap, sectionNameMap);
    }

    private static EquipmentListDto ToDto(
        MES.Data.Entities.Equipment.Equipment e,
        DateTime? lastInspectionDate,
        DateTime? lastMaintDate,
        DateTime today) => new()
    {
        Id = e.Id,
        EquipmentCode = e.EquipmentCode,
        EquipmentShortName = e.EquipmentShortName,
        EquipmentName = e.EquipmentName,
        ModelNumber = e.ModelNumber,
        TechnicalParams = e.TechnicalParams,
        Manufacturer = e.Manufacturer,
        InstallationDate = e.InstallationDate,
        Remark = e.Remark,
        Location = e.Location,
        RelatedSection = e.RelatedSection,
        RelatedProcessKey = e.RelatedProcessKey,
        NeedInspection = e.NeedInspection,
        InspectionPerson = e.InspectionPerson,
        InspectionCycleDays = e.InspectionCycleDays,
        LastInspectionDate = lastInspectionDate,
        NeedMaintenance = e.NeedMaintenance,
        MaintPerson = e.MaintPerson,
        MaintCycleDays = e.MaintCycleDays,
        LastMaintDate = lastMaintDate,
        LastRepairDate = e.LastRepairDate,
        LifecycleStatus = Enum.TryParse<LifecycleStatus>(e.LifecycleStatus, out var ls) ? ls : default,
        UsageType = Enum.TryParse<UsageType>(e.UsageType, out var ut) ? ut : default,
        RunningStatus = Enum.Parse<RunningStatus>(e.RunningStatus),
        InspectionStatus = ComputeTaskStatus(e.NeedInspection, e.InspectionCycleDays, lastInspectionDate, today),
        MaintStatus = ComputeTaskStatus(e.NeedMaintenance, e.MaintCycleDays, lastMaintDate, today),
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
    };

    private static EquipmentDetailDto ToDetailDto(EquipmentListDto dto)
    {
        var detail = new EquipmentDetailDto();
        foreach (var prop in typeof(EquipmentListDto).GetProperties())
        {
            if (!prop.CanWrite) continue;
            prop.SetValue(detail, prop.GetValue(dto));
        }
        return detail;
    }

    /// <summary>
    /// 区域车间候选 = 区域车间字典（启用项，按配置顺序）∪ 设备台账现有 Location 值。
    /// 供新建页/列表页行内下拉；仍允许手填档案外值。
    /// </summary>
    public async Task<List<string>> GetLocationOptionsAsync()
    {
        var dictNames = await _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey && d.IsEnabled)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.DisplayName)
            .Select(d => d.DisplayName)
            .ToListAsync();

        var equipmentNames = await _context.Equipment
            .AsNoTracking()
            .Where(e => e.Location != null && e.Location != "")
            .Select(e => e.Location!)
            .Distinct()
            .ToListAsync();

        var result = dictNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var extras = equipmentNames
            .Where(v => !string.IsNullOrWhiteSpace(v)
                && !result.Contains(v.Trim(), StringComparer.OrdinalIgnoreCase))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase);
        result.AddRange(extras);
        return result;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var contexts = new Dictionary<string, List<string>>();

        contexts["EquipmentCode"] = await _context.Equipment
            .AsNoTracking().Where(e => e.EquipmentCode != null)
            .Select(e => e.EquipmentCode).Distinct().ToListAsync()!;
        contexts["EquipmentShortName"] = await _context.Equipment
            .AsNoTracking().Where(e => e.EquipmentShortName != null)
            .Select(e => e.EquipmentShortName!).Distinct().ToListAsync()!;
        contexts["EquipmentName"] = await _context.Equipment
            .AsNoTracking().Where(e => e.EquipmentName != null)
            .Select(e => e.EquipmentName).Distinct().ToListAsync()!;
        contexts["ModelNumber"] = await _context.Equipment
            .AsNoTracking().Where(e => e.ModelNumber != null)
            .Select(e => e.ModelNumber!).Distinct().ToListAsync()!;
        contexts["Location"] = await _context.Equipment
            .AsNoTracking().Where(e => e.Location != null)
            .Select(e => e.Location!).Distinct().ToListAsync()!;
        // 关联工段/关联生产模式为多值逗号串，按分量拆分去重
        contexts["RelatedSection"] = SplitMultiValues(await _context.Equipment
            .AsNoTracking().Where(e => e.RelatedSection != null)
            .Select(e => e.RelatedSection!).ToListAsync());
        contexts["RelatedProcessKey"] = SplitMultiValues(await _context.Equipment
            .AsNoTracking().Where(e => e.RelatedProcessKey != null)
            .Select(e => e.RelatedProcessKey!).ToListAsync());
        contexts["TechnicalParams"] = await _context.Equipment
            .AsNoTracking().Where(e => e.TechnicalParams != null)
            .Select(e => e.TechnicalParams!).Distinct().ToListAsync()!;
        contexts["Manufacturer"] = await _context.Equipment
            .AsNoTracking().Where(e => e.Manufacturer != null)
            .Select(e => e.Manufacturer!).Distinct().ToListAsync()!;
        // 负责人可为多人（「、」拼接），按分量拆分为筛选候选
        contexts["InspectionPerson"] = SplitMultiValues(await _context.Equipment
            .AsNoTracking().Where(e => e.InspectionPerson != null)
            .Select(e => e.InspectionPerson!).ToListAsync());
        contexts["MaintPerson"] = SplitMultiValues(await _context.Equipment
            .AsNoTracking().Where(e => e.MaintPerson != null)
            .Select(e => e.MaintPerson!).ToListAsync());
        contexts["Remark"] = await _context.Equipment
            .AsNoTracking().Where(e => e.Remark != null)
            .Select(e => e.Remark!).Distinct().ToListAsync()!;

        // 日期列按「精确到天」提供筛选项（与 ApplyFilters 的 DateTime in 分支匹配）
        contexts["InstallationDate"] = (await _context.Equipment
            .AsNoTracking().Where(e => e.InstallationDate != null)
            .Select(e => e.InstallationDate!.Value.Date).Distinct().OrderBy(d => d).ToListAsync())
            .Select(d => d.ToString("yyyy-MM-dd")).ToList();
        contexts["LastRepairDate"] = (await _context.Equipment
            .AsNoTracking().Where(e => e.LastRepairDate != null)
            .Select(e => e.LastRepairDate!.Value.Date).Distinct().OrderBy(d => d).ToListAsync())
            .Select(d => d.ToString("yyyy-MM-dd")).ToList();

        return contexts;
    }

    public async Task<EquipmentAttentionSummaryDto> GetAttentionSummaryAsync(int take)
    {
        if (take < 1) take = 1;
        var today = DateTime.Today;

        // 待点检：需点检且（从未点检 或 距最近一次 ≥ 周期）—— 与台账「点检状况=逾期」同口径
        var inspQuery = _context.Equipment.AsNoTracking()
            .Where(e => e.NeedInspection
                && (_context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate) == null
                    || EF.Functions.DateDiffDay(
                        _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate),
                        today) >= e.InspectionCycleDays));

        var inspCount = await inspQuery.CountAsync();
        // 最久未点检的排前（从未点检 = null，SQL Server ASC 下 null 最前）
        var inspItems = await inspQuery
            .OrderBy(e => _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate))
            .Take(take)
            .Select(e => new EquipmentAttentionItemDto
            {
                Id = e.Id,
                EquipmentCode = e.EquipmentCode,
                EquipmentName = e.EquipmentShortName ?? e.EquipmentName,
                Location = e.Location,
                LastDate = _context.InspectionRecords.Where(r => r.EquipmentId == e.Id && r.ActualDate != null).Max(r => r.ActualDate),
                CycleDays = e.InspectionCycleDays,
                Person = e.InspectionPerson
            }).ToListAsync();

        // 待保养：需保养且（从未保养 或 距最近一次 ≥ 周期）—— 与台账「保养状况=逾期」同口径
        var maintQuery = _context.Equipment.AsNoTracking()
            .Where(e => e.NeedMaintenance
                && (_context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate) == null
                    || EF.Functions.DateDiffDay(
                        _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate),
                        today) >= e.MaintCycleDays));

        var maintCount = await maintQuery.CountAsync();
        var maintItems = await maintQuery
            .OrderBy(e => _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate))
            .Take(take)
            .Select(e => new EquipmentAttentionItemDto
            {
                Id = e.Id,
                EquipmentCode = e.EquipmentCode,
                EquipmentName = e.EquipmentShortName ?? e.EquipmentName,
                Location = e.Location,
                LastDate = _context.MaintenanceOrders.Where(m => m.EquipmentId == e.Id && m.ActualDate != null).Max(m => m.ActualDate),
                CycleDays = e.MaintCycleDays,
                Person = e.MaintPerson
            }).ToListAsync();

        return new EquipmentAttentionSummaryDto
        {
            OverdueInspectionCount = inspCount,
            OverdueInspectionItems = inspItems,
            OverdueMaintCount = maintCount,
            OverdueMaintItems = maintItems
        };
    }

    private static LifecycleStatus ToLifecycleStatus(string? value)
        => Enum.TryParse<LifecycleStatus>(value ?? "", out var r) ? r : default;

    private static UsageType ToUsageType(string? value)
        => Enum.TryParse<UsageType>(value ?? "", out var r) ? r : default;
}
