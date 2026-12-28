using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Equipment;

using MES.Services.Helpers;

namespace MES.Services.Equipment;

public class MaintenanceOrderService : IMaintenanceOrderService
{
    private readonly AppDbContext _context;
    private readonly INumberingRuleConfigService? _numberingRuleService;

    public MaintenanceOrderService(AppDbContext context, INumberingRuleConfigService? numberingRuleService = null)
    {
        _context = context;
        _numberingRuleService = numberingRuleService;
    }

    public async Task<PagedResult<MaintenanceOrderListDto>> GetPagedAsync(MaintenanceOrderQueryParams query)
    {
        // 先 JOIN Equipment 表，使设备字段可用于筛选和排序
        var baseQuery = from m in _context.MaintenanceOrders
                        join e in _context.Equipment on m.EquipmentId equals e.Id
                        select new { Order = m, Equipment = e };

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            baseQuery = baseQuery.Where(x =>
                x.Order.MaintOrderNo.Contains(kw) ||
                (x.Equipment.EquipmentShortName != null && x.Equipment.EquipmentShortName.Contains(kw)) ||
                x.Equipment.EquipmentName.Contains(kw) ||
                x.Equipment.EquipmentCode.Contains(kw) ||
                x.Equipment.Location.Contains(kw) ||
                (x.Order.Executor != null && x.Order.Executor.Contains(kw)) ||
                (x.Order.ExecutionSummary != null && x.Order.ExecutionSummary.Contains(kw)) ||
                (x.Order.Remark != null && x.Order.Remark.Contains(kw)));
        }

        if (query.EquipmentId.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.EquipmentId == query.EquipmentId.Value);

        // 处理 JOIN 匿名类型 { Order, Equipment } 上的字段筛选：
        // ApplyFilters 通过反射在匿名类型上找不到业务字段属性（只有 Order/Equipment），
        // 故 Equipment 关联字段与 MaintenanceOrder 全部字段均需手动处理
        if (query.Filters != null)
        {
            // Equipment 关联字段（EquipmentName 单独处理：显示设备简写、无简写回退全称）
            var equipmentFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EquipmentCode", "Location" };
            // MaintenanceOrder 表自身 string 字段
            var orderStringFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "MaintOrderNo", "Executor", "ExecutionSummary", "Remark" };
            // MaintenanceOrder 表自身日期字段
            var orderDateFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "ActualDate" };

            foreach (var f in query.Filters.ToList())
            {
                if (string.IsNullOrWhiteSpace(f.Field)) continue;
                var op = f.Operator?.ToLowerInvariant() ?? "contains";
                var handled = false;

                if (f.Field.Equals("EquipmentName", StringComparison.OrdinalIgnoreCase))
                {
                    // 设备名称显示设备台账「设备简写」，无简写回退「设备全称」
                    if (op == "in" && f.Values?.Count > 0)
                    {
                        var values = f.Values;
                        baseQuery = baseQuery.Where(x => values.Contains(x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName));
                        handled = true;
                    }
                    else if (op == "contains" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => (x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName).Contains(val));
                        handled = true;
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => (x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName) == val);
                        handled = true;
                    }
                }
                else if (equipmentFields.Contains(f.Field))
                {
                    if (op == "in" && f.Values?.Count > 0)
                    {
                        var values = f.Values;
                        var fieldName = f.Field;
                        baseQuery = baseQuery.Where(x => values.Contains(EF.Property<string>(x.Equipment, fieldName)));
                        handled = true;
                    }
                    else if (op == "contains" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        var fieldName = f.Field;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Equipment, fieldName).Contains(val));
                        handled = true;
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        var fieldName = f.Field;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Equipment, fieldName) == val);
                        handled = true;
                    }
                }
                else if (orderStringFields.Contains(f.Field))
                {
                    if (op == "in" && f.Values?.Count > 0)
                    {
                        var values = f.Values;
                        baseQuery = baseQuery.Where(x => values.Contains(EF.Property<string>(x.Order, f.Field)));
                        handled = true;
                    }
                    else if (op == "contains" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Order, f.Field).Contains(val));
                        handled = true;
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Order, f.Field) == val);
                        handled = true;
                    }
                }
                else if (orderDateFields.Contains(f.Field))
                {
                    // 日期按「精确到天」匹配（与 QueryableExtensions 的 DateTime in 分支一致）
                    if (op == "in" && f.Values?.Count > 0)
                    {
                        var dates = f.Values
                            .Select(v => DateTime.TryParse(v, out var dt) ? (DateTime?)dt.Date : null)
                            .Where(v => v.HasValue)
                            .Select(v => v!.Value)
                            .ToList();
                        if (dates.Count > 0)
                        {
                            baseQuery = baseQuery.Where(x => dates.Contains(EF.Property<DateTime?>(x.Order, "ActualDate")!.Value.Date));
                            handled = true;
                        }
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value) && DateTime.TryParse(f.Value, out var eqDate))
                    {
                        baseQuery = baseQuery.Where(x => EF.Property<DateTime?>(x.Order, "ActualDate")!.Value.Date == eqDate.Date);
                        handled = true;
                    }
                }

                if (handled) query.Filters.Remove(f);
            }
        }
        baseQuery = baseQuery.ApplyFilters(query.Filters);

        var totalCount = await baseQuery.CountAsync();

        // Apply sorting (含设备关联字段)
        baseQuery = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("maintorderno", true) => baseQuery.OrderByDescending(x => x.Order.MaintOrderNo),
            ("maintorderno", false) => baseQuery.OrderBy(x => x.Order.MaintOrderNo),
            ("actualdate", true) => baseQuery.OrderByDescending(x => x.Order.ActualDate),
            ("actualdate", false) => baseQuery.OrderBy(x => x.Order.ActualDate),
            ("equipmentname", true) => baseQuery.OrderByDescending(x => x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName),
            ("equipmentname", false) => baseQuery.OrderBy(x => x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName),
            ("equipmentcode", true) => baseQuery.OrderByDescending(x => x.Equipment.EquipmentCode),
            ("equipmentcode", false) => baseQuery.OrderBy(x => x.Equipment.EquipmentCode),
            ("location", true) => baseQuery.OrderByDescending(x => x.Equipment.Location),
            ("location", false) => baseQuery.OrderBy(x => x.Equipment.Location),
            ("executor", true) => baseQuery.OrderByDescending(x => x.Order.Executor ?? ""),
            ("executor", false) => baseQuery.OrderBy(x => x.Order.Executor ?? ""),
            ("executionsummary", true) => baseQuery.OrderByDescending(x => x.Order.ExecutionSummary ?? ""),
            ("executionsummary", false) => baseQuery.OrderBy(x => x.Order.ExecutionSummary ?? ""),
            ("remark", true) => baseQuery.OrderByDescending(x => x.Order.Remark ?? ""),
            ("remark", false) => baseQuery.OrderBy(x => x.Order.Remark ?? ""),
            _ when query.IsDescending => baseQuery.OrderByDescending(x => x.Order.Id),
            _ => baseQuery.OrderBy(x => x.Order.Id)
        };

        var items = await baseQuery
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(x => new MaintenanceOrderListDto
            {
                Id = x.Order.Id,
                MaintOrderNo = x.Order.MaintOrderNo,
                EquipmentId = x.Order.EquipmentId,
                EquipmentName = x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName,
                EquipmentCode = x.Equipment.EquipmentCode,
                Location = x.Equipment.Location,
                ActualDate = x.Order.ActualDate,
                Executor = x.Order.Executor,
                ExecutionSummary = x.Order.ExecutionSummary,
                Remark = x.Order.Remark
            })
            .ToListAsync();

        return new PagedResult<MaintenanceOrderListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<MaintenanceOrderListDto> GetByIdAsync(int id)
    {
        var entity = await _context.MaintenanceOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id);
        if (entity == null) throw new BusinessException("保养记录不存在");
        return await ToDtoAsync(entity);
    }

    public async Task<MaintenanceOrderListDto> CreateAsync(CreateMaintenanceOrderRequest request)
    {
        var equipment = await _context.Equipment
            .FirstOrDefaultAsync(e => e.Id == request.EquipmentId);
        if (equipment == null) throw new BusinessException("设备不存在");

        // 保养人必填（挡空值）
        if (string.IsNullOrWhiteSpace(request.Executor))
            throw new BusinessException("保养人不能为空");

        var orderNo = await GenerateOrderNoAsync(NumberingRuleKeys.EquipmentMaintenance);

        var entity = new MaintenanceOrder
        {
            MaintOrderNo = orderNo,
            EquipmentId = request.EquipmentId,
            ActualDate = request.ActualDate,
            Executor = request.Executor,
            ExecutionSummary = request.ExecutionSummary,
            Remark = request.Remark
        };

        _context.MaintenanceOrders.Add(entity);

        // 回写设备保养参数
        if (request.ActualDate.HasValue)
        {
            if (!equipment.LastMaintDate.HasValue || request.ActualDate.Value > equipment.LastMaintDate.Value)
                equipment.LastMaintDate = request.ActualDate.Value;
        }

        await _context.SaveChangesAsync();
        return await ToDtoAsync(entity);
    }

    public async Task<List<MaintenanceOrderListDto>> CreateBatchAsync(List<CreateMaintenanceOrderRequest> requests)
    {
        if (requests.Count == 0) return new List<MaintenanceOrderListDto>();

        var results = new List<MaintenanceOrderListDto>();
        foreach (var request in requests)
        {
            var dto = await CreateAsync(request);
            results.Add(dto);
        }
        return results;
    }

    public async Task<MaintenanceOrderListDto> UpdateAsync(int id, UpdateMaintenanceRequest request)
    {
        var entity = await _context.MaintenanceOrders
            .FirstOrDefaultAsync(m => m.Id == id);
        if (entity == null) throw new BusinessException("保养记录不存在");

        // 保养人必填（挡空值）：null = 不修改，传空白拒绝；按最终生效值（新传入值 ?? 库值）判定
        if (request.Executor != null && string.IsNullOrWhiteSpace(request.Executor))
            throw new BusinessException("保养人不能为空");
        var effectiveExecutor = request.Executor ?? entity.Executor;
        if (string.IsNullOrWhiteSpace(effectiveExecutor))
            throw new BusinessException("保养人不能为空");

        entity.ActualDate = request.ActualDate ?? entity.ActualDate;
        if (request.Executor != null) entity.Executor = request.Executor;
        if (request.ExecutionSummary != null) entity.ExecutionSummary = request.ExecutionSummary;
        if (request.Remark != null) entity.Remark = request.Remark;

        // ActualDate 填入时回写设备保养参数
        if (request.ActualDate.HasValue)
        {
            var equipment = await _context.Equipment
                .FirstOrDefaultAsync(e => e.Id == entity.EquipmentId);
            if (equipment != null)
            {
                if (!equipment.LastMaintDate.HasValue || request.ActualDate.Value > equipment.LastMaintDate.Value)
                    equipment.LastMaintDate = request.ActualDate.Value;
                equipment.MaintPerson ??= request.Executor;
            }
        }

        await _context.SaveChangesAsync();
        return await ToDtoAsync(entity);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.MaintenanceOrders
            .FirstOrDefaultAsync(m => m.Id == id);
        if (entity == null) throw new BusinessException("保养记录不存在");

        var equipmentId = entity.EquipmentId;
        _context.MaintenanceOrders.Remove(entity);
        await _context.SaveChangesAsync();

        // 回退设备最近保养日期快照：删除后按剩余保养单 ActualDate 最大值重算，不再残留已删记录的日期
        var equipment = await _context.Equipment.FirstOrDefaultAsync(e => e.Id == equipmentId);
        if (equipment != null)
        {
            var lastMaintDate = (await _context.MaintenanceOrders
                .AsNoTracking()
                .Where(m => m.EquipmentId == equipmentId && m.ActualDate != null)
                .Select(m => (DateTime?)m.ActualDate)
                .ToListAsync()).DefaultIfEmpty().Max();
            equipment.LastMaintDate = lastMaintDate;
            await _context.SaveChangesAsync();
        }
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var query = from m in _context.MaintenanceOrders.AsNoTracking()
                    join e in _context.Equipment.AsNoTracking() on m.EquipmentId equals e.Id
                    select new
                    {
                        m.MaintOrderNo,
                        m.ActualDate,
                        m.Executor,
                        m.ExecutionSummary,
                        m.Remark,
                        e.EquipmentShortName,
                        e.EquipmentName,
                        e.EquipmentCode,
                        e.Location
                    };

        var all = await query.ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["MaintOrderNo"] = all.Select(x => x.MaintOrderNo).Distinct().OrderBy(x => x).ToList(),
            ["EquipmentName"] = all.Select(x => x.EquipmentShortName ?? x.EquipmentName).Distinct().OrderBy(x => x).ToList(),
            ["EquipmentCode"] = all.Select(x => x.EquipmentCode).Distinct().OrderBy(x => x).ToList(),
            ["Location"] = all.Where(x => x.Location != null).Select(x => x.Location!).Distinct().OrderBy(x => x).ToList(),
            ["ActualDate"] = all.Where(x => x.ActualDate != null).Select(x => x.ActualDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            ["Executor"] = all.Where(x => x.Executor != null).Select(x => x.Executor!).Distinct().OrderBy(x => x).ToList(),
            ["ExecutionSummary"] = all.Where(x => x.ExecutionSummary != null).Select(x => x.ExecutionSummary!).Distinct().OrderBy(x => x).ToList(),
            ["Remark"] = all.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList(),
        };
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new MaintenanceOrderQueryParams
        {
            PageIndex = 1,
            PageSize = int.MaxValue
        };
        var result = await GetPagedAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        return MaintenanceOrderPrintHelper.GenerateBatchPdf(selected, columns);
    }

    private async Task<string> GenerateOrderNoAsync(string ruleKey)
    {
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, ruleKey);
        var pattern = rule.BuildPrefix(DateTime.Now);
        var seqDigits = rule.SeqDigits;

        var existingNos = await _context.MaintenanceOrders
            .Where(m => m.MaintOrderNo.StartsWith(pattern))
            .Select(m => m.MaintOrderNo)
            .ToListAsync();

        var maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, pattern, seqDigits);
        return DocumentNumberHelper.FormatSequence(pattern, maxSeq + 1, seqDigits);
    }

    private async Task<MaintenanceOrderListDto> ToDtoAsync(MaintenanceOrder entity)
    {
        var equipment = await _context.Equipment
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == entity.EquipmentId);

        return new MaintenanceOrderListDto
        {
            Id = entity.Id,
            MaintOrderNo = entity.MaintOrderNo,
            EquipmentId = entity.EquipmentId,
            EquipmentName = equipment?.EquipmentShortName ?? equipment?.EquipmentName ?? "",
            EquipmentCode = equipment?.EquipmentCode,
            Location = equipment?.Location,
            ActualDate = entity.ActualDate,
            Executor = entity.Executor,
            ExecutionSummary = entity.ExecutionSummary,
            Remark = entity.Remark
        };
    }
}
