using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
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
using MES.Data.Entities;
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

public class RepairOrderService : IRepairOrderService
{
    private readonly AppDbContext _context;
    private readonly IAttachmentStorage _storage;

    public RepairOrderService(AppDbContext context, IAttachmentStorage storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<PagedResult<RepairOrderListDto>> GetPagedAsync(RepairOrderQueryParams query)
    {
        // 先 JOIN Equipment 表，使设备字段可用于筛选和排序
        var baseQuery = from r in _context.RepairOrders
                        join e in _context.Equipment on r.EquipmentId equals e.Id
                        select new { Order = r, Equipment = e };

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            baseQuery = baseQuery.Where(x =>
                x.Order.RepairOrderNo.Contains(kw) ||
                x.Order.FaultDescription.Contains(kw) ||
                x.Order.ReportPerson.Contains(kw) ||
                (x.Equipment.EquipmentShortName != null && x.Equipment.EquipmentShortName.Contains(kw)) ||
                x.Equipment.EquipmentName.Contains(kw) ||
                x.Equipment.EquipmentCode.Contains(kw) ||
                x.Equipment.Location.Contains(kw) ||
                (x.Order.AcceptPerson != null && x.Order.AcceptPerson.Contains(kw)) ||
                (x.Order.RepairPerson != null && x.Order.RepairPerson.Contains(kw)) ||
                x.Order.Priority.Contains(kw) ||
                x.Order.RepairStatus.Contains(kw) ||
                (x.Order.RepairContent != null && x.Order.RepairContent.Contains(kw)));
        }

        if (query.EquipmentId.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.EquipmentId == query.EquipmentId.Value);

        if (query.RepairStatus.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.RepairStatus == query.RepairStatus.Value.ToString());

        if (query.Priority.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.Priority == query.Priority.Value.ToString());

        if (query.ReportTimeFrom.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.ReportTime >= query.ReportTimeFrom.Value);

        if (query.ReportTimeTo.HasValue)
            baseQuery = baseQuery.Where(x => x.Order.ReportTime < query.ReportTimeTo.Value.AddDays(1));

        // 处理 JOIN 匿名类型 { Order, Equipment } 上的字段筛选：
        // ApplyFilters 通过反射在匿名类型上找不到业务字段属性（只有 Order/Equipment），
        // 故 Equipment 关联字段与 RepairOrder 全部字段均需手动处理
        if (query.Filters != null)
        {
            // Equipment 关联字段（EquipmentName 单独处理：显示设备简写、无简写回退全称）
            var equipmentFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EquipmentCode", "EquipmentLocation" };
            // RepairOrder 表自身 string 字段（枚举字段 Priority/RepairStatus 实体存枚举英文名）
            var repairStringFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "RepairOrderNo", "FaultDescription", "Priority", "RepairStatus",
                "ReportPerson", "AcceptPerson", "RepairPerson", "RepairContent"
            };
            // RepairOrder 表自身日期字段
            var repairDateFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "ReportTime", "RepairStartTime", "RepairEndTime" };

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
                    // EquipmentLocation 在匿名类型中对应 Location，需要转换
                    var fieldName = f.Field.Equals("EquipmentLocation", StringComparison.OrdinalIgnoreCase) ? "Location" : f.Field;
                    if (op == "in" && f.Values?.Count > 0)
                    {
                        var values = f.Values;
                        baseQuery = baseQuery.Where(x => values.Contains(EF.Property<string>(x.Equipment, fieldName)));
                        handled = true;
                    }
                    else if (op == "contains" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Equipment, fieldName).Contains(val));
                        handled = true;
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value))
                    {
                        var val = f.Value;
                        baseQuery = baseQuery.Where(x => EF.Property<string>(x.Equipment, fieldName) == val);
                        handled = true;
                    }
                }
                else if (repairStringFields.Contains(f.Field))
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
                else if (repairDateFields.Contains(f.Field))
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
                            if (f.Field.Equals("ReportTime", StringComparison.OrdinalIgnoreCase))
                                baseQuery = baseQuery.Where(x => dates.Contains(EF.Property<DateTime>(x.Order, "ReportTime").Date));
                            else
                                baseQuery = baseQuery.Where(x => dates.Contains(EF.Property<DateTime?>(x.Order, f.Field)!.Value.Date));
                            handled = true;
                        }
                    }
                    else if (op == "equals" && !string.IsNullOrEmpty(f.Value) && DateTime.TryParse(f.Value, out var eqDate))
                    {
                        if (f.Field.Equals("ReportTime", StringComparison.OrdinalIgnoreCase))
                            baseQuery = baseQuery.Where(x => EF.Property<DateTime>(x.Order, "ReportTime").Date == eqDate.Date);
                        else
                            baseQuery = baseQuery.Where(x => EF.Property<DateTime?>(x.Order, f.Field)!.Value.Date == eqDate.Date);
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
            ("repairorderno", true) => baseQuery.OrderByDescending(x => x.Order.RepairOrderNo),
            ("repairorderno", false) => baseQuery.OrderBy(x => x.Order.RepairOrderNo),
            ("reporttime", true) => baseQuery.OrderByDescending(x => x.Order.ReportTime),
            ("reporttime", false) => baseQuery.OrderBy(x => x.Order.ReportTime),
            ("equipmentname", true) => baseQuery.OrderByDescending(x => x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName),
            ("equipmentname", false) => baseQuery.OrderBy(x => x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName),
            ("equipmentcode", true) => baseQuery.OrderByDescending(x => x.Equipment.EquipmentCode),
            ("equipmentcode", false) => baseQuery.OrderBy(x => x.Equipment.EquipmentCode),
            ("location", true) => baseQuery.OrderByDescending(x => x.Equipment.Location),
            ("location", false) => baseQuery.OrderBy(x => x.Equipment.Location),
            ("faultdescription", true) => baseQuery.OrderByDescending(x => x.Order.FaultDescription),
            ("faultdescription", false) => baseQuery.OrderBy(x => x.Order.FaultDescription),
            ("priority", true) => baseQuery.OrderByDescending(x => x.Order.Priority),
            ("priority", false) => baseQuery.OrderBy(x => x.Order.Priority),
            ("repairstatus", true) => baseQuery.OrderByDescending(x => x.Order.RepairStatus),
            ("repairstatus", false) => baseQuery.OrderBy(x => x.Order.RepairStatus),
            ("reportperson", true) => baseQuery.OrderByDescending(x => x.Order.ReportPerson),
            ("reportperson", false) => baseQuery.OrderBy(x => x.Order.ReportPerson),
            ("acceptperson", true) => baseQuery.OrderByDescending(x => x.Order.AcceptPerson ?? ""),
            ("acceptperson", false) => baseQuery.OrderBy(x => x.Order.AcceptPerson ?? ""),
            ("repairstarttime", true) => baseQuery.OrderByDescending(x => x.Order.RepairStartTime),
            ("repairstarttime", false) => baseQuery.OrderBy(x => x.Order.RepairStartTime),
            ("repairperson", true) => baseQuery.OrderByDescending(x => x.Order.RepairPerson ?? ""),
            ("repairperson", false) => baseQuery.OrderBy(x => x.Order.RepairPerson ?? ""),
            ("repairendtime", true) => baseQuery.OrderByDescending(x => x.Order.RepairEndTime),
            ("repairendtime", false) => baseQuery.OrderBy(x => x.Order.RepairEndTime),
            ("repaircontent", true) => baseQuery.OrderByDescending(x => x.Order.RepairContent ?? ""),
            ("repaircontent", false) => baseQuery.OrderBy(x => x.Order.RepairContent ?? ""),
            _ when query.IsDescending => baseQuery.OrderByDescending(x => x.Order.ReportTime),
            _ => baseQuery.OrderBy(x => x.Order.ReportTime)
        };

        var items = await baseQuery
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(x => new RepairOrderListDto
            {
                Id = x.Order.Id,
                RepairOrderNo = x.Order.RepairOrderNo,
                EquipmentId = x.Order.EquipmentId,
                EquipmentName = x.Equipment.EquipmentShortName ?? x.Equipment.EquipmentName,
                EquipmentCode = x.Equipment.EquipmentCode,
                EquipmentLocation = x.Equipment.Location,
                FaultDescription = x.Order.FaultDescription,
                Priority = Enum.Parse<RepairPriority>(x.Order.Priority),
                RepairStatus = x.Order.RepairStartTime != null
                    ? (x.Order.RepairEndTime != null ? RepairOrderStatus.Completed : RepairOrderStatus.InProgress)
                    : RepairOrderStatus.Pending,
                ReportPerson = x.Order.ReportPerson,
                ReportTime = x.Order.ReportTime,
                AcceptPerson = x.Order.AcceptPerson,
                RepairStartTime = x.Order.RepairStartTime,
                RepairPerson = x.Order.RepairPerson,
                RepairEndTime = x.Order.RepairEndTime,
                RepairContent = x.Order.RepairContent,
                AttachmentCount = _context.RepairOrderAttachments.Count(a => a.RepairOrderId == x.Order.Id)
            })
            .ToListAsync();

        return new PagedResult<RepairOrderListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<RepairOrderListDto> GetByIdAsync(int id)
    {
        var entity = await _context.RepairOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) throw new BusinessException("维修记录不存在");
        return await ToDtoAsync(entity);
    }

    public async Task<RepairOrderListDto> CreateAsync(CreateRepairOrderRequest request)
    {
        var equipment = await _context.Equipment
            .FirstOrDefaultAsync(e => e.Id == request.EquipmentId);
        if (equipment == null) throw new BusinessException("设备不存在");

        var orderNo = await GenerateOrderNoAsync("WX");

        var entity = new RepairOrder
        {
            RepairOrderNo = orderNo,
            EquipmentId = request.EquipmentId,
            FaultDescription = request.FaultDescription,
            Priority = request.Priority.ToString(),
            RepairStatus = DeriveRepairStatus(request.RepairStartTime, request.RepairEndTime).ToString(),
            ReportPerson = request.ReportPerson,
            ReportTime = request.ReportTime,
            AcceptPerson = request.AcceptPerson,
            RepairPerson = request.RepairPerson,
            RepairStartTime = request.RepairStartTime,
            RepairEndTime = request.RepairEndTime,
            RepairContent = request.RepairContent
        };

        _context.RepairOrders.Add(entity);

        // RepairEndTime 有值时回写设备最近维修日期
        if (request.RepairEndTime.HasValue)
        {
            if (!equipment.LastRepairDate.HasValue || request.RepairEndTime.Value > equipment.LastRepairDate.Value)
                equipment.LastRepairDate = request.RepairEndTime.Value;
        }

        await _context.SaveChangesAsync();
        // 同步更新设备运行状态
        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(_context, entity.EquipmentId);
        return await ToDtoAsync(entity);
    }

    public async Task<List<RepairOrderListDto>> CreateBatchAsync(List<CreateRepairOrderRequest> requests)
    {
        if (requests.Count == 0) return new List<RepairOrderListDto>();

        var results = new List<RepairOrderListDto>();
        foreach (var request in requests)
        {
            var dto = await CreateAsync(request);
            results.Add(dto);
        }
        return results;
    }

    public async Task<RepairOrderListDto> UpdateAsync(int id, UpdateRepairOrderRequest request)
    {
        var entity = await _context.RepairOrders
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) throw new BusinessException("维修记录不存在");

        if (request.FaultDescription != null) entity.FaultDescription = request.FaultDescription;
        if (request.Priority.HasValue) entity.Priority = request.Priority.Value.ToString();
        if (request.ReportPerson != null) entity.ReportPerson = request.ReportPerson;
        if (request.ReportTime.HasValue) entity.ReportTime = request.ReportTime.Value;
        // 维修信息：本方法是列表页整行内联编辑的唯一调用方，前端每次提交全部字段，
        // 故 null 表示「用户清空该字段」，必须直接覆盖。
        // （若沿用 null=忽略 的部分更新语义，清空接单人/开始时间/完成时间/维修人会被静默丢弃 → 表现为「保存无效」。）
        entity.AcceptPerson = request.AcceptPerson;
        entity.RepairPerson = request.RepairPerson;
        entity.RepairStartTime = request.RepairStartTime;
        entity.RepairEndTime = request.RepairEndTime;
        entity.RepairContent = request.RepairContent;

        // 根据字段完整度自动重算状态
        entity.RepairStatus = DeriveRepairStatus(entity.RepairStartTime, entity.RepairEndTime).ToString();

        // RepairEndTime 有值时回写设备最近维修日期
        if (request.RepairEndTime.HasValue)
        {
            var equipment = await _context.Equipment
                .FirstOrDefaultAsync(e => e.Id == entity.EquipmentId);
            if (equipment != null)
            {
                if (!equipment.LastRepairDate.HasValue || request.RepairEndTime.Value > equipment.LastRepairDate.Value)
                    equipment.LastRepairDate = request.RepairEndTime.Value;
            }
        }

        await _context.SaveChangesAsync();
        // 同步更新设备运行状态
        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(_context, entity.EquipmentId);
        return await ToDtoAsync(entity);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.RepairOrders
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) throw new BusinessException("维修记录不存在");

        var equipmentId = entity.EquipmentId;
        // 先取照片磁盘文件名：维修单删除后附件行由数据库级联删除，文件需在此 best-effort 删除
        var storedNames = await _context.RepairOrderAttachments
            .AsNoTracking()
            .Where(a => a.RepairOrderId == id)
            .Select(a => a.StoredName)
            .ToListAsync();

        _context.RepairOrders.Remove(entity);
        await _context.SaveChangesAsync();

        foreach (var storedName in storedNames)
        {
            if (string.IsNullOrWhiteSpace(storedName)) continue;
            try
            {
                await _storage.DeleteAsync(storedName);
            }
            catch (Exception ex)
            {
                // 文件删除失败不阻断已完成的删除（最坏只留孤儿文件，由附件保留期任务兜底）
                Console.WriteLine($"删除维修照片文件失败（记录已删除）：{storedName}，{ex.Message}");
            }
        }

        // 回退设备最近维修日期快照：删除后按剩余维修单 RepairEndTime 最大值重算，不再残留已删记录的日期
        var equipment = await _context.Equipment.FirstOrDefaultAsync(e => e.Id == equipmentId);
        if (equipment != null)
        {
            var lastRepairDate = (await _context.RepairOrders
                .AsNoTracking()
                .Where(r => r.EquipmentId == equipmentId && r.RepairEndTime != null)
                .Select(r => (DateTime?)r.RepairEndTime)
                .ToListAsync()).Max();
            equipment.LastRepairDate = lastRepairDate;
            await _context.SaveChangesAsync();
        }

        // 同步更新设备运行状态
        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(_context, equipmentId);
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var query = from r in _context.RepairOrders.AsNoTracking()
                    join e in _context.Equipment.AsNoTracking() on r.EquipmentId equals e.Id
                    select new
                    {
                        r.RepairOrderNo,
                        r.FaultDescription,
                        r.ReportPerson,
                        r.ReportTime,
                        r.AcceptPerson,
                        r.RepairStartTime,
                        r.RepairPerson,
                        r.RepairEndTime,
                        r.RepairContent,
                        e.EquipmentShortName,
                        e.EquipmentName,
                        e.EquipmentCode,
                        Location = e.Location
                    };

        var all = await query.ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["RepairOrderNo"] = all.Select(x => x.RepairOrderNo).Distinct().OrderBy(x => x).ToList(),
            ["EquipmentName"] = all.Select(x => x.EquipmentShortName ?? x.EquipmentName).Distinct().OrderBy(x => x).ToList(),
            ["EquipmentCode"] = all.Select(x => x.EquipmentCode).Distinct().OrderBy(x => x).ToList(),
            ["EquipmentLocation"] = all.Where(x => x.Location != null).Select(x => x.Location!).Distinct().OrderBy(x => x).ToList(),
            ["FaultDescription"] = all.Select(x => x.FaultDescription).Distinct().OrderBy(x => x).ToList(),
            ["ReportPerson"] = all.Select(x => x.ReportPerson).Distinct().OrderBy(x => x).ToList(),
            ["ReportTime"] = all.Select(x => x.ReportTime.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            ["AcceptPerson"] = all.Where(x => x.AcceptPerson != null).Select(x => x.AcceptPerson!).Distinct().OrderBy(x => x).ToList(),
            ["RepairStartTime"] = all.Where(x => x.RepairStartTime != null).Select(x => x.RepairStartTime!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            ["RepairPerson"] = all.Where(x => x.RepairPerson != null).Select(x => x.RepairPerson!).Distinct().OrderBy(x => x).ToList(),
            ["RepairEndTime"] = all.Where(x => x.RepairEndTime != null).Select(x => x.RepairEndTime!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            ["RepairContent"] = all.Where(x => x.RepairContent != null).Select(x => x.RepairContent!).Distinct().OrderBy(x => x).ToList(),
        };
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new RepairOrderQueryParams
        {
            PageIndex = 1,
            PageSize = int.MaxValue
        };
        var result = await GetPagedAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        return RepairOrderPrintHelper.GenerateBatchPdf(selected, columns);
    }

    public async Task<List<RepairOrderListDto>> GetPendingByEquipmentAsync(int equipmentId)
    {
        var query = from r in _context.RepairOrders
                    join e in _context.Equipment on r.EquipmentId equals e.Id
                    where r.EquipmentId == equipmentId
                          && r.RepairEndTime == null // 未完成的工单（Pending 或 InProgress）
                    orderby r.ReportTime descending
                    select new RepairOrderListDto
                    {
                        Id = r.Id,
                        RepairOrderNo = r.RepairOrderNo,
                        EquipmentId = r.EquipmentId,
                        EquipmentName = e.EquipmentShortName ?? e.EquipmentName,
                        EquipmentCode = e.EquipmentCode,
                        EquipmentLocation = e.Location,
                        FaultDescription = r.FaultDescription,
                        Priority = Enum.Parse<RepairPriority>(r.Priority),
                        RepairStatus = r.RepairStartTime != null
                            ? RepairOrderStatus.InProgress
                            : RepairOrderStatus.Pending,
                        ReportPerson = r.ReportPerson,
                        ReportTime = r.ReportTime,
                        AcceptPerson = r.AcceptPerson,
                        RepairStartTime = r.RepairStartTime,
                        RepairPerson = r.RepairPerson,
                        RepairEndTime = r.RepairEndTime,
                        RepairContent = r.RepairContent,
                        AttachmentCount = _context.RepairOrderAttachments.Count(a => a.RepairOrderId == r.Id)
                    };

        return await query.ToListAsync();
    }

    public async Task<OpenRepairSummaryDto> GetOpenRepairSummaryAsync(int take)
    {
        if (take < 1) take = 1;

        var openOrders = await (from r in _context.RepairOrders
                                join e in _context.Equipment on r.EquipmentId equals e.Id
                                where r.RepairEndTime == null
                                select new RepairOrderListDto
                                {
                                    Id = r.Id,
                                    RepairOrderNo = r.RepairOrderNo,
                                    EquipmentId = r.EquipmentId,
                                    EquipmentName = e.EquipmentShortName ?? e.EquipmentName,
                                    EquipmentCode = e.EquipmentCode,
                                    EquipmentLocation = e.Location,
                                    FaultDescription = r.FaultDescription,
                                    Priority = Enum.Parse<RepairPriority>(r.Priority),
                                    RepairStatus = r.RepairStartTime != null
                                        ? RepairOrderStatus.InProgress
                                        : RepairOrderStatus.Pending,
                                    ReportPerson = r.ReportPerson,
                                    ReportTime = r.ReportTime,
                                    AcceptPerson = r.AcceptPerson,
                                    RepairStartTime = r.RepairStartTime,
                                    RepairPerson = r.RepairPerson,
                                    RepairEndTime = r.RepairEndTime,
                                    RepairContent = r.RepairContent,
                                    AttachmentCount = _context.RepairOrderAttachments.Count(a => a.RepairOrderId == r.Id)
                                }).ToListAsync();

        // 待维修按报修时间升序（等得最久的在前）；维修中按接单时间升序（修得最久的在前）
        var pending = openOrders
            .Where(o => o.RepairStatus == RepairOrderStatus.Pending)
            .OrderBy(o => o.ReportTime)
            .ToList();
        var inProgress = openOrders
            .Where(o => o.RepairStatus == RepairOrderStatus.InProgress)
            .OrderBy(o => o.RepairStartTime ?? o.ReportTime)
            .ToList();

        return new OpenRepairSummaryDto
        {
            PendingCount = pending.Count,
            InProgressCount = inProgress.Count,
            PendingItems = pending.Take(take).ToList(),
            InProgressItems = inProgress.Take(take).ToList()
        };
    }

    public async Task<RepairOrderListDto> StartRepairAsync(int id, StartRepairRequest request)
    {
        var entity = await _context.RepairOrders
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) throw new BusinessException("维修记录不存在");
        if (entity.RepairStartTime != null) throw new BusinessException("该工单已开始维修");
        if (entity.RepairEndTime != null) throw new BusinessException("该工单已完成维修");

        entity.AcceptPerson = request.AcceptPerson;
        entity.RepairStartTime = DateTime.Now;
        entity.RepairStatus = nameof(RepairOrderStatus.InProgress);

        await _context.SaveChangesAsync();
        // 同步更新设备运行状态
        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(_context, entity.EquipmentId);
        return await ToDtoAsync(entity);
    }

    public async Task<RepairOrderListDto> CompleteRepairAsync(int id, CompleteRepairRequest request)
    {
        var entity = await _context.RepairOrders
            .FirstOrDefaultAsync(r => r.Id == id);
        if (entity == null) throw new BusinessException("维修记录不存在");
        if (entity.RepairStartTime == null) throw new BusinessException("该工单尚未开始维修，请先开始维修");
        if (entity.RepairEndTime != null) throw new BusinessException("该工单已完成维修");

        entity.RepairContent = request.RepairContent;
        entity.RepairEndTime = DateTime.Now;
        entity.RepairStatus = nameof(RepairOrderStatus.Completed);

        // 维修人（可多人，合并写入 RepairPerson，格式「姓名(工号)、姓名(工号)」）
        if (request.RepairPersons is { Count: > 0 })
        {
            var distinct = request.RepairPersons
                .Select(p => p.Trim())
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (distinct.Count > 0)
                entity.RepairPerson = string.Join("、", distinct);
        }

        // 回写设备最近维修日期
        var equipment = await _context.Equipment
            .FirstOrDefaultAsync(e => e.Id == entity.EquipmentId);
        if (equipment != null)
        {
            if (!equipment.LastRepairDate.HasValue || entity.RepairEndTime.Value > equipment.LastRepairDate.Value)
                equipment.LastRepairDate = entity.RepairEndTime.Value;
        }

        await _context.SaveChangesAsync();
        // 同步更新设备运行状态
        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(_context, entity.EquipmentId);
        return await ToDtoAsync(entity);
    }

    private static RepairOrderStatus DeriveRepairStatus(DateTime? startTime, DateTime? endTime)
    {
        if (endTime != null) return RepairOrderStatus.Completed;
        if (startTime != null) return RepairOrderStatus.InProgress;
        return RepairOrderStatus.Pending;
    }

    private async Task<string> GenerateOrderNoAsync(string prefix)
    {
        var today = DateTime.Now.ToString("yyyyMMdd");
        var pattern = $"{prefix}-{today}-";

        var maxNo = await _context.RepairOrders
            .Where(r => r.RepairOrderNo.StartsWith(pattern))
            .OrderByDescending(r => r.RepairOrderNo)
            .Select(r => r.RepairOrderNo)
            .FirstOrDefaultAsync();

        if (maxNo == null) return $"{pattern}001";

        var seq = int.Parse(maxNo[^3..]) + 1;
        return $"{pattern}{seq:D3}";
    }

    private async Task<RepairOrderListDto> ToDtoAsync(RepairOrder entity)
    {
        var equipment = await _context.Equipment
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == entity.EquipmentId);

        return new RepairOrderListDto
        {
            Id = entity.Id,
            RepairOrderNo = entity.RepairOrderNo,
            EquipmentId = entity.EquipmentId,
            EquipmentName = equipment?.EquipmentShortName ?? equipment?.EquipmentName ?? "",
            EquipmentCode = equipment?.EquipmentCode,
            EquipmentLocation = equipment?.Location,
            FaultDescription = entity.FaultDescription,
            Priority = Enum.Parse<RepairPriority>(entity.Priority),
            RepairStatus = DeriveRepairStatus(entity.RepairStartTime, entity.RepairEndTime),
            ReportPerson = entity.ReportPerson,
            ReportTime = entity.ReportTime,
            AcceptPerson = entity.AcceptPerson,
            RepairStartTime = entity.RepairStartTime,
            RepairPerson = entity.RepairPerson,
            RepairEndTime = entity.RepairEndTime,
            RepairContent = entity.RepairContent,
            AttachmentCount = await _context.RepairOrderAttachments.CountAsync(a => a.RepairOrderId == entity.Id)
        };
    }

    // ========== 照片附件（2026-12-12，每条维修单上限 4 张） ==========

    public int MaxAttachmentCount => RepairOrderPhotoLimits.PerRecord;

    public async Task<List<RepairOrderAttachmentDto>> GetAttachmentsAsync(int id)
    {
        return await _context.RepairOrderAttachments
            .AsNoTracking()
            .Where(a => a.RepairOrderId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new RepairOrderAttachmentDto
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

    public async Task<RepairOrderAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType)
    {
        var exists = await _context.RepairOrders.AnyAsync(r => r.Id == id);
        if (!exists) throw new BusinessException($"维修记录不存在(Id={id})");

        var count = await _context.RepairOrderAttachments.CountAsync(a => a.RepairOrderId == id);
        if (count >= RepairOrderPhotoLimits.PerRecord)
            throw new BusinessException($"照片数量已达上限（{RepairOrderPhotoLimits.PerRecord} 张）");

        // IFormFile 流可寻址，直接取长度；不可寻址时由后端兜底为 0（仅展示用途）
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new RepairOrderAttachment
        {
            RepairOrderId = id,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.RepairOrderAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new RepairOrderAttachmentDto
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
        var att = await _context.RepairOrderAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.RepairOrderId == id);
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
        var att = await _context.RepairOrderAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.RepairOrderId == id)
            ?? throw new BusinessException("照片不存在");

        _context.RepairOrderAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }
}
