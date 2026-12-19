using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Services.Helpers;

namespace MES.Services.Materials;

/// <summary>
/// 委外制成品单服务（扁平单行，无子表）。
/// 出库/回收入库均以 <c>SourceOrderNo = 单号(WZ*)</c> 关联；
/// 实发量由出库记录现算，回收量由入库批汇总回写。
/// </summary>
public class SubcontractFinishedOrderService : ISubcontractFinishedOrderService
{
    private readonly AppDbContext _context;
    private readonly IWorkOrderExecutionService? _workOrderExecutionService;
    private readonly ILogger<SubcontractFinishedOrderService>? _logger;
    private readonly IConfigParameterService? _configService;

    public SubcontractFinishedOrderService(AppDbContext context,
        IWorkOrderExecutionService? workOrderExecutionService = null,
        ILogger<SubcontractFinishedOrderService>? logger = null,
        IConfigParameterService? configService = null)
    {
        _context = context;
        _workOrderExecutionService = workOrderExecutionService;
        _logger = logger;
        _configService = configService;
    }

    /// <summary>
    /// 刷新关联工单执行读模型（委外制成品域「生产侧/检验侧」两组列取数源）。
    /// 单测直接 new 时该依赖为 null，刷新静默跳过；失败不阻断主流程。
    /// </summary>
    private async Task TryRefreshExecutionSummaryAsync(params string?[] workOrderNos)
    {
        if (_workOrderExecutionService == null || workOrderNos.Length == 0) return;

        var nos = workOrderNos
            .Select(NormalizeWorkOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Where(n => !string.Equals(n, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (nos.Count == 0) return;

        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(nos);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "工单执行状况刷新失败（不影响主流程）: WorkOrderNos={WorkOrderNos}", string.Join(",", nos));
        }
    }

    /// <summary>
    /// 关联工单号归一：全角→半角（输入法常把 <c>:</c> 打成 <c>：</c>，如 <c>181#：3</c> 与工单 <c>181#:3</c> 匹配不上）。
    /// 空白归一为 null。
    /// </summary>
    private static string? NormalizeWorkOrderNo(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return TextWidthHelper.ToHalfWidth(value)!.Trim();
    }

    public async Task<PagedResult<SubcontractFinishedOrderDto>> GetPagedAsync(SubcontractFinishedOrderQueryParams query, SubcontractFinishedLinkFilterDto? linkFilter = null)
    {
        var queryable = _context.SubcontractFinishedOrders.AsNoTracking().AsQueryable();

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.OrderNo.Contains(kw) ||
                (s.WorkOrderNo != null && s.WorkOrderNo.Contains(kw)) ||
                (s.SupplierName != null && s.SupplierName.Contains(kw)) ||
                (s.OutPlantGrade != null && s.OutPlantGrade.Contains(kw)) ||
                s.OutSpecification.Contains(kw) ||
                (s.ProcessContent != null && s.ProcessContent.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)));
        }

        if (!string.IsNullOrEmpty(query.Status) && Enum.TryParse<SubcontractOrderStatus>(query.Status, out var parsedStatus))
        {
            queryable = queryable.Where(s => s.Status == parsedStatus);
        }

        if (query.DateFrom.HasValue)
        {
            var from = query.DateFrom.Value.Date;
            queryable = queryable.Where(s => s.OrderDate >= from);
        }
        if (query.DateTo.HasValue)
        {
            var to = query.DateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.OrderDate < to);
        }

        // 标准牌号（只读派生列）筛选：有工单号（归一后非哨兵）→ 工单标准牌号；否则按 OutPlantGrade 查对照表 → 兜底 OutPlantGrade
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
                            .Where(w => s.WorkOrderNo != null && s.WorkOrderNo != "" && s.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder
                                && (w.WorkOrderNo == s.WorkOrderNo || w.WorkOrderNo == (s.WorkOrderNo ?? "").Replace("：", ":"))
                                && w.StandardGrade != null && w.StandardGrade != "")
                            .Select(w => w.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? s.OutPlantGrade)!));
                }
                query.Filters.Remove(standardGradeFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);
        if (string.Equals(query.SortBy, "standardgrade", StringComparison.OrdinalIgnoreCase))
        {
            Expression<Func<SubcontractFinishedOrder, string?>> standardGradeSelector = s =>
                _context.WorkOrders
                    .Where(w => s.WorkOrderNo != null && s.WorkOrderNo != "" && s.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder
                        && (w.WorkOrderNo == s.WorkOrderNo || w.WorkOrderNo == (s.WorkOrderNo ?? "").Replace("：", ":"))
                        && w.StandardGrade != null && w.StandardGrade != "")
                    .Select(w => w.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? _context.StandardGradeMappings
                    .Where(m => m.PlantGrade.Trim() == (s.OutPlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                    .Select(m => m.StandardGrade).FirstOrDefault()
                ?? s.OutPlantGrade;
            queryable = query.IsDescending
                ? queryable.OrderByDescending(standardGradeSelector)
                : queryable.OrderBy(standardGradeSelector);
        }
        else
        {
            queryable = queryable.ApplySort(query.SortBy, query.IsDescending);
        }

        // 未完成卡片点击联动：需派生实发/回收量 + 工单紧急性 → 全量加载后内存筛选再分页（单表数据量极小）
        if (linkFilter != null)
        {
            var allEntities = await queryable.ToListAsync();
            var allItems = allEntities.Select(ToDto).ToList();
            await FillDerivedFieldsAsync(allItems);

            var filterSupplier = string.IsNullOrWhiteSpace(linkFilter.SupplierName) ? null : linkFilter.SupplierName.Trim();
            allItems = allItems.Where(item =>
            {
                if (!IsUnfinished(item))
                    return false;
                var pending = Math.Max(0m, (item.ActualOutWeight ?? 0m) - (item.InWeight ?? 0m));
                if (pending <= 0)
                    return false;

                var supplier = string.IsNullOrWhiteSpace(item.SupplierName) ? "未填写单位" : item.SupplierName.Trim();
                if (filterSupplier != null && !string.Equals(supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
                    return false;

                if (linkFilter.UrgencyKey != null)
                {
                    var key = string.IsNullOrWhiteSpace(item.WorkOrderNo)
                        ? ""
                        : (UrgencyLevelKeys.ToKey(item.UrgencyLevel) ?? "");
                    if (!string.Equals(key, linkFilter.UrgencyKey, StringComparison.Ordinal))
                        return false;
                }
                return true;
            }).ToList();

            var linkedTotal = allItems.Count;
            var linkedItems = allItems.Skip(query.Skip).Take(query.PageSize).ToList();
            return new PagedResult<SubcontractFinishedOrderDto>
            {
                Items = linkedItems,
                TotalCount = linkedTotal,
                PageIndex = query.PageIndex,
                PageSize = query.PageSize
            };
        }

        var totalCount = await queryable.CountAsync();
        var entities = await queryable.Skip(query.Skip).Take(query.PageSize).ToListAsync();

        var items = entities.Select(ToDto).ToList();
        await FillDerivedFieldsAsync(items);

        return new PagedResult<SubcontractFinishedOrderDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<SubcontractFinishedOrderDto> GetByIdAsync(int id)
    {
        var entity = await _context.SubcontractFinishedOrders.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外制成品单不存在");

        var dto = ToDto(entity);
        await FillDerivedFieldsAsync(new List<SubcontractFinishedOrderDto> { dto });
        return dto;
    }

    public async Task<SubcontractFinishedOrderDto> CreateAsync(CreateSubcontractFinishedOrderRequest request)
    {
        ValidateRequest(request.SupplierId, request.OutPlantGrade, request.OutSpecification, request.TargetSpecification,
            request.OutQuantity, request.OutWeight, request.TargetQuantity, request.TargetWeight,
            request.RequiredRecoveryRate, request.RequireRecoveryDate);

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var orderNo = await GenerateOrderNoAsync();
            var supplierName = await _context.SupplierProfiles
                .Where(s => s.Id == request.SupplierId)
                .Select(s => s.SupplierName ?? s.SupplierFullName)
                .FirstOrDefaultAsync();
            if (supplierName == null) throw new BusinessException("委外单位不存在");

            var entity = new SubcontractFinishedOrder
            {
                OrderNo = orderNo,
                SupplierId = request.SupplierId,
                SupplierName = supplierName,
                OrderDate = request.OrderDate,
                WorkOrderNo = NormalizeWorkOrderNo(request.WorkOrderNo),
                OutMaterialForm = request.OutMaterialForm,
                OutPlantGrade = request.OutPlantGrade,
                OutSpecification = request.OutSpecification,
                OutQuantity = request.OutQuantity,
                OutWeight = request.OutWeight,
                OutManufacturingStatus = request.OutManufacturingStatus,
                OutManufacturingStatusAppendix = request.OutManufacturingStatusAppendix,
                ProcessContent = request.ProcessContent,
                TargetSpecification = request.TargetSpecification,
                TargetManufacturingStatus = request.TargetManufacturingStatus,
                TargetManufacturingStatusAppendix = request.TargetManufacturingStatusAppendix,
                TargetQuantity = request.TargetQuantity,
                TargetWeight = request.TargetWeight,
                PricingUnit = request.PricingUnit,
                UnitPrice = request.UnitPrice,
                RequiredRecoveryRate = request.RequiredRecoveryRate,
                RequireRecoveryDate = request.RequireRecoveryDate,
                Status = SubcontractOrderStatus.Sent,
                Remark = request.Remark
            };

            _context.SubcontractFinishedOrders.Add(entity);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);

            var dto = ToDto(entity);
            await FillDerivedFieldsAsync(new List<SubcontractFinishedOrderDto> { dto });
            return dto;
        }
    }

    public async Task<SubcontractFinishedOrderDto> UpdateAsync(int id, UpdateSubcontractFinishedOrderRequest request)
    {
        var entity = await _context.SubcontractFinishedOrders.FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外制成品单不存在");

        ValidateRequest(request.SupplierId, request.OutPlantGrade, request.OutSpecification, request.TargetSpecification,
            request.OutQuantity, request.OutWeight, request.TargetQuantity, request.TargetWeight,
            request.RequiredRecoveryRate, request.RequireRecoveryDate);

        var supplierName = await _context.SupplierProfiles
            .Where(s => s.Id == request.SupplierId)
            .Select(s => s.SupplierName ?? s.SupplierFullName)
            .FirstOrDefaultAsync();
        if (supplierName == null) throw new BusinessException("委外单位不存在");

        // 关联工单号可能被改写：旧值须一并刷新，避免旧工单读模型残留
        var oldWorkOrderNo = entity.WorkOrderNo;

        entity.SupplierId = request.SupplierId;
        entity.SupplierName = supplierName;
        entity.WorkOrderNo = NormalizeWorkOrderNo(request.WorkOrderNo);
        entity.OutMaterialForm = request.OutMaterialForm;
        entity.OutPlantGrade = request.OutPlantGrade;
        entity.OutSpecification = request.OutSpecification;
        entity.OutQuantity = request.OutQuantity;
        entity.OutWeight = request.OutWeight;
        entity.OutManufacturingStatus = request.OutManufacturingStatus;
        entity.OutManufacturingStatusAppendix = request.OutManufacturingStatusAppendix;
        entity.ProcessContent = request.ProcessContent;
        entity.TargetSpecification = request.TargetSpecification;
        entity.TargetManufacturingStatus = request.TargetManufacturingStatus;
        entity.TargetManufacturingStatusAppendix = request.TargetManufacturingStatusAppendix;
        entity.TargetQuantity = request.TargetQuantity;
        entity.TargetWeight = request.TargetWeight;
        entity.PricingUnit = request.PricingUnit;
        entity.UnitPrice = request.UnitPrice;
        entity.IsForceCompleted = request.IsForceCompleted;
        entity.RequiredRecoveryRate = request.RequiredRecoveryRate;
        entity.RequireRecoveryDate = request.RequireRecoveryDate;
        entity.Remark = request.Remark;

        await _context.SaveChangesAsync();

        // 要求回收率/计划量变化可能影响完成判定，按现有回收量重算
        await SyncRecoveryAsync(entity.OrderNo);

        await TryRefreshExecutionSummaryAsync(oldWorkOrderNo, entity.WorkOrderNo);

        var dto = ToDto(entity);
        await FillDerivedFieldsAsync(new List<SubcontractFinishedOrderDto> { dto });
        return dto;
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.SubcontractFinishedOrders.FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外制成品单不存在");

        var referenced = await _context.OutboundRecords.AsNoTracking()
                                .AnyAsync(r => r.SourceOrderNo == entity.OrderNo)
                            || await _context.InventoryBatches.AsNoTracking()
                                .AnyAsync(b => b.SourceOrderNo == entity.OrderNo);
        if (referenced)
            throw new BusinessException($"委外制成品单「{entity.OrderNo}」已有出入库记录引用，不能删除");

        var workOrderNo = entity.WorkOrderNo;
        _context.SubcontractFinishedOrders.Remove(entity);
        await _context.SaveChangesAsync();

        await TryRefreshExecutionSummaryAsync(workOrderNo);
    }

    public async Task<bool> ExistsByOrderNoAsync(string orderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) return false;
        return await _context.SubcontractFinishedOrders.AsNoTracking().AnyAsync(s => s.OrderNo == orderNo);
    }

    public async Task SyncRecoveryAsync(string orderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) return;

        var entity = await _context.SubcontractFinishedOrders.FirstOrDefaultAsync(s => s.OrderNo == orderNo);
        if (entity == null) return;

        // 回收重量合计（目标品 + 非目标品两档之和，完成判定按合计量）
        var inWeight = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo == orderNo)
            .SumAsync(b => (decimal?)b.InitialWeight) ?? 0m;

        var actualOut = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.SourceOrderNo == orderNo && r.OutboundType == OutboundType.SubcontractManufacturingOut)
            .GroupBy(r => 1)
            .Select(g => new { Weight = g.Sum(r => (decimal?)r.OutboundWeight) })
            .FirstOrDefaultAsync();
        var actualOutWeight = actualOut?.Weight ?? 0m;

        entity.Status = ComputeStatus(entity, actualOutWeight, inWeight);

        await _context.SaveChangesAsync();

        // 入库/出库两路均经 SyncSourceOrdersAsync → 此处统一刷新关联工单读模型
        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0) throw new BusinessException("请先选择要打印的委外制成品单");

        var entities = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();
        var dtos = entities.Select(ToDto).ToList();
        await FillDerivedFieldsAsync(dtos);

        var rows = dtos.Select(ToPrintDict).ToList();
        // 护栏：前端请求打印列必须已在 ToPrintDict 注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影(ToPrintDict)中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("委外制成品列表", rows, columns ?? []);
    }

    /// <summary>打印投影（与前端 RenderCell 显示口径保持一致）</summary>
    private static Dictionary<string, object> ToPrintDict(SubcontractFinishedOrderDto dto) => new()
    {
        ["OrderNo"] = dto.OrderNo,
        ["WorkOrderNo"] = (object?)dto.WorkOrderNo ?? "-",
        ["UrgencyLevel"] = string.IsNullOrWhiteSpace(dto.UrgencyLevel)
            ? "-"
            : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, dto.UrgencyLevel)
               ?? UrgencyLevelKeys.ToChinese(dto.UrgencyLevel) ?? "-"),
        ["OrderDate"] = dto.OrderDate,
        ["SupplierName"] = dto.SupplierName,
        ["ProcessContent"] = (object?)dto.ProcessContent ?? "",
        ["RequiredRecoveryRate"] = dto.RequiredRecoveryRate.ToString("0.0") + "%",
        ["RequireRecoveryDate"] = dto.RequireRecoveryDate?.ToString("yyyy-MM-dd") ?? "",
        ["Remark"] = (object?)dto.Remark ?? "",
        ["OutMaterialForm"] = EnumHelper.GetDisplayName(dto.OutMaterialForm),
        ["StandardGrade"] = (object?)dto.StandardGrade ?? "",
        ["OutPlantGrade"] = (object?)dto.OutPlantGrade ?? "",
        ["OutSpecification"] = dto.OutSpecification,
        ["OutManufacturingStatus"] = dto.OutManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(dto.OutManufacturingStatus.Value) : "-",
        ["OutManufacturingStatusAppendix"] = (object?)dto.OutManufacturingStatusAppendix ?? "-",
        ["OutQuantity"] = dto.OutQuantity,
        ["OutWeight"] = (int)dto.OutWeight,
        ["PricingUnit"] = dto.PricingUnit.HasValue ? EnumHelper.GetDisplayName(dto.PricingUnit.Value) : "-",
        ["UnitPrice"] = dto.UnitPrice?.ToString("G29") ?? "-",
        ["TotalAmount"] = dto.TotalAmount?.ToString("G29") ?? "-",
        ["ActualOut"] = dto.ActualOutQuantity.HasValue
            ? $"{dto.ActualOutQuantity.Value}支/{(int)(dto.ActualOutWeight ?? 0m)}kg"
            : "-",
        ["TargetSpecification"] = (object?)dto.TargetSpecification ?? "-",
        ["TargetManufacturingStatus"] = dto.TargetManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(dto.TargetManufacturingStatus.Value) : "-",
        ["TargetManufacturingStatusAppendix"] = (object?)dto.TargetManufacturingStatusAppendix ?? "-",
        ["TargetQuantity"] = dto.TargetQuantity,
        ["TargetWeight"] = (int)dto.TargetWeight,
        ["Status"] = dto.Status,
        ["IsForceCompleted"] = dto.IsForceCompleted,
        ["TargetRecovered"] = $"{dto.TargetInQuantity ?? 0}支/{(int)(dto.TargetInWeight ?? 0m)}kg",
        ["NonTargetRecovered"] = $"{dto.NonTargetInQuantity ?? 0}支/{(int)(dto.NonTargetInWeight ?? 0m)}kg",
        ["TargetForm"] = (object?)dto.TargetForm ?? "-",
        ["MadeCategory"] = (object?)dto.MadeCategory ?? "-",
        ["CreatedBy"] = string.IsNullOrEmpty(dto.CreatedBy) ? "-" : dto.CreatedBy,
        ["CreatedTime"] = dto.CreatedTime == default ? "-" : dto.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        ["UpdatedBy"] = string.IsNullOrEmpty(dto.UpdatedBy) ? "-" : dto.UpdatedBy,
        ["UpdatedTime"] = dto.UpdatedTime == default ? "-" : dto.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
    };

    // ========== 内部 ==========

    private static void ValidateRequest(int supplierId, string? plantGrade, string? specification, string? targetSpecification,
        int outQuantity, decimal outWeight, int targetQuantity, decimal targetWeight,
        decimal rate, DateTime? requireRecoveryDate)
    {
        if (supplierId <= 0) throw new BusinessException("请选择委外单位");
        if (string.IsNullOrWhiteSpace(plantGrade)) throw new BusinessException("工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(specification)) throw new BusinessException("发出规格不能为空");
        if (string.IsNullOrWhiteSpace(targetSpecification)) throw new BusinessException("目标规格不能为空");
        if (requireRecoveryDate == null) throw new BusinessException("回收日期不能为空");
        if (outQuantity < 0) throw new BusinessException("计划发出支数不能为负数");
        if (outWeight <= 0) throw new BusinessException("计划发出重量必须大于 0");
        if (targetQuantity <= 0) throw new BusinessException("目标成品支数必须大于 0");
        if (targetWeight <= 0) throw new BusinessException("目标成品重量必须大于 0");
        if (rate <= 0m || rate > 100m) throw new BusinessException("要求回收率必须在 0~100 之间");
    }

    /// <summary>完成判定：强制完成优先；否则净回收重量 ≥ 实发重量 × 要求回收率。</summary>
    internal static SubcontractOrderStatus ComputeStatus(SubcontractFinishedOrder entity, decimal actualOutWeight, decimal inWeight)
    {
        if (entity.IsForceCompleted) return SubcontractOrderStatus.Completed;

        if (actualOutWeight <= 0m || inWeight <= 0m) return SubcontractOrderStatus.Sent;

        var target = actualOutWeight * entity.RequiredRecoveryRate / 100m;
        return inWeight >= target ? SubcontractOrderStatus.Completed : SubcontractOrderStatus.PartialReturned;
    }

    /// <summary>查询期派生字段：实发量（出库记录聚合）+ 已回收量（入库批聚合），均不落库。</summary>
    private async Task FillDerivedFieldsAsync(List<SubcontractFinishedOrderDto> items)
    {
        if (items.Count == 0) return;

        var orderNos = items.Select(i => i.OrderNo).ToList();

        var outSummary = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                        && r.SourceOrderNo != null
                        && orderNos.Contains(r.SourceOrderNo))
            .GroupBy(r => r.SourceOrderNo)
            .Select(g => new
            {
                OrderNo = g.Key!,
                Quantity = g.Sum(r => (int?)r.OutboundQuantity),
                Weight = g.Sum(r => (decimal?)r.OutboundWeight)
            })
            .ToListAsync();

        var outMap = outSummary.ToDictionary(x => x.OrderNo, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (outMap.TryGetValue(item.OrderNo, out var s))
            {
                item.ActualOutQuantity = s.Quantity;
                item.ActualOutWeight = s.Weight;
            }
        }

        // 回收批按仓库拆两档：外来成品待检区（EXTERNAL_FG）= 目标品，其余仓库 = 非目标品
        var inRows = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Join(_context.Warehouses.AsNoTracking(),
                b => b.WarehouseId, w => w.Id,
                (b, w) => new { OrderNo = b.SourceOrderNo!, b.InitialQuantity, b.InitialWeight, w.Code })
            .ToListAsync();

        var inMap = inRows
            .GroupBy(x => x.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => new
            {
                Quantity = (int?)g.Sum(x => x.InitialQuantity),
                Weight = (decimal?)g.Sum(x => x.InitialWeight),
                TargetQuantity = (int?)g.Where(x => IsTargetWarehouse(x.Code)).Sum(x => x.InitialQuantity),
                TargetWeight = (decimal?)g.Where(x => IsTargetWarehouse(x.Code)).Sum(x => x.InitialWeight),
                NonTargetQuantity = (int?)g.Where(x => !IsTargetWarehouse(x.Code)).Sum(x => x.InitialQuantity),
                NonTargetWeight = (decimal?)g.Where(x => !IsTargetWarehouse(x.Code)).Sum(x => x.InitialWeight),
            }, StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (inMap.TryGetValue(item.OrderNo, out var s))
            {
                item.InQuantity = s.Quantity;
                item.InWeight = s.Weight;
                item.TargetInQuantity = s.TargetQuantity;
                item.TargetInWeight = s.TargetWeight;
                item.NonTargetInQuantity = s.NonTargetQuantity;
                item.NonTargetInWeight = s.NonTargetWeight;
            }
        }

        await FillTargetFormAndCategoryAsync(items);
        await FillStandardGradeAsync(items);
    }

    /// <summary>
    /// 标准牌号（只读计算字段，不落库）：有工单号（归一后非「非工单」哨兵）→ 工单标准牌号；
    /// 否则按发出工厂牌号查对照表（国数→美数→欧数）；兜底发出工厂牌号。
    /// </summary>
    private async Task FillStandardGradeAsync(List<SubcontractFinishedOrderDto> items)
    {
        var validWorkOrderNos = items
            .Select(i => NormalizeWorkOrderNo(i.WorkOrderNo))
            .Where(no => no != null && !string.Equals(no, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
            .Select(no => no!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var woGrades = await StandardGradeResolver.LoadWorkOrderGradesAsync(_context, validWorkOrderNos);

        foreach (var item in items)
        {
            var woNo = NormalizeWorkOrderNo(item.WorkOrderNo);
            var effectiveWoNo = woNo != null && !string.Equals(woNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal)
                ? woNo
                : null;
            item.StandardGrade = StandardGradeResolver.Resolve(effectiveWoNo, item.OutPlantGrade, woGrades, lookup);
        }
    }

    /// <summary>
    /// 目标形态 / 委外制成类（纯计算，不落库）：
    /// 目标形态 = 目标规格 vs 委外工单规格；委外制成类 = 目标规格 vs 本单发出规格。均按数值序列比较。
    /// </summary>
    private async Task FillTargetFormAndCategoryAsync(List<SubcontractFinishedOrderDto> items)
    {
        var workOrderNos = items
            .Select(i => NormalizeWorkOrderNo(i.WorkOrderNo))
            .Where(no => no != null && !string.Equals(no, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var specMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var salesOrderMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var urgencyMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count > 0)
        {
            var rows = await _context.WorkOrders.AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.Specification, w.SalesOrderNo })
                .ToListAsync();
            foreach (var row in rows)
            {
                specMap[row.WorkOrderNo] = row.Specification;
                salesOrderMap[row.WorkOrderNo] = row.SalesOrderNo;
            }

            // 工单紧急性（工单执行状况读模型；无记录 → null，仅展示用）
            var execRows = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                .Where(e => workOrderNos.Contains(e.WorkOrderNo))
                .Select(e => new { e.WorkOrderNo, e.UrgencyLevel })
                .ToListAsync();
            foreach (var row in execRows)
                urgencyMap[row.WorkOrderNo] = row.UrgencyLevel;
        }

        foreach (var item in items)
        {
            var woNo = NormalizeWorkOrderNo(item.WorkOrderNo);
            item.SalesOrderNo = woNo != null && salesOrderMap.TryGetValue(woNo, out var so) ? so : null;
            item.UrgencyLevel = woNo != null && urgencyMap.TryGetValue(woNo, out var urgency) ? urgency : null;
            if (woNo == null || string.Equals(woNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
            {
                item.TargetForm = "-";
            }
            else if (specMap.TryGetValue(woNo, out var workOrderSpec))
            {
                item.TargetForm = SpecificationComparer.AreEquivalent(item.TargetSpecification, workOrderSpec) switch
                {
                    true => "成品",
                    false => "半成品",
                    _ => "-"
                };
            }
            else
            {
                item.TargetForm = "-";
            }

            item.MadeCategory = SpecificationComparer.AreEquivalent(item.TargetSpecification, item.OutSpecification) switch
            {
                true => "检验侧",
                false => "生产侧",
                _ => "-"
            };
        }
    }

    /// <summary>
    /// 未完成单据（排除强制完成 / 已完成）。本模块状态仅 Sent / PartialReturned / Completed，
    /// OverReceived 一并排除以防未来扩展。
    /// </summary>
    private static bool IsUnfinished(SubcontractFinishedOrderDto d)
        => !d.IsForceCompleted
           && d.Status is not (SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived);

    /// <summary>委外单位归行名：空 → 「未填写单位」。</summary>
    private static string SupplierOf(SubcontractFinishedOrderDto d)
        => string.IsNullOrWhiteSpace(d.SupplierName) ? "未填写单位" : d.SupplierName.Trim();

    /// <summary>在外未回量(kg) = Max(0, 实发重量 - 已回收重量)。</summary>
    private static decimal PendingWeightOf(SubcontractFinishedOrderDto d)
        => Math.Max(0m, (d.ActualOutWeight ?? 0m) - (d.InWeight ?? 0m));

    /// <summary>
    /// 委外制成品未完成（二维：委外单位×工单紧急性）：在外未回量 = Max(0, 实发 - 已回收)，
    /// 仅统计未完成单据；含合计行。与主表联动筛选同源。
    /// </summary>
    public async Task<SubcontractFinishedInProgressResultDto> GetInProgressAsync()
    {
        var result = new SubcontractFinishedInProgressResultDto();

        var entities = await _context.SubcontractFinishedOrders.AsNoTracking().ToListAsync();
        var items = entities.Select(ToDto).ToList();
        await FillDerivedFieldsAsync(items);

        var unfinished = items
            .Where(IsUnfinished)
            .Select(d =>
            {
                var pending = PendingWeightOf(d);
                // 紧急性 Key（无关联工单 / 工单无执行记录 / 非法值 → 空 = 未分级）
                var urgencyKey = string.IsNullOrWhiteSpace(d.WorkOrderNo)
                    ? ""
                    : (UrgencyLevelKeys.ToKey(d.UrgencyLevel) ?? "");
                return new { Supplier = SupplierOf(d), Pending = pending, UrgencyKey = urgencyKey };
            })
            .Where(x => x.Pending > 0)
            .ToList();

        if (unfinished.Count == 0)
        {
            // 无数据时仅保留全 0 合计行，前端仍可渲染表结构
            result.UrgencyLevels = UrgencyLevelKeys.All.ToList();
            result.Rows.Add(new SubcontractFinishedInProgressRowDto
            {
                SupplierName = "合计",
                UrgencyCells = result.UrgencyLevels.ToDictionary(k => k, _ => 0m, StringComparer.Ordinal)
            });
            return result;
        }

        var urgencyBySupplier = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        var totalBySupplier = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var urgencyTotals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var hasUnclassified = false;
        foreach (var x in unfinished)
        {
            if (!urgencyBySupplier.TryGetValue(x.Supplier, out var supplierUrgency))
            {
                supplierUrgency = new Dictionary<string, decimal>(StringComparer.Ordinal);
                urgencyBySupplier[x.Supplier] = supplierUrgency;
            }
            supplierUrgency[x.UrgencyKey] = supplierUrgency.GetValueOrDefault(x.UrgencyKey) + x.Pending;
            totalBySupplier[x.Supplier] = totalBySupplier.GetValueOrDefault(x.Supplier) + x.Pending;
            urgencyTotals[x.UrgencyKey] = urgencyTotals.GetValueOrDefault(x.UrgencyKey) + x.Pending;
            if (x.UrgencyKey.Length == 0) hasUnclassified = true;
        }

        // 紧急性列：固定六档；仅当存在未分级在外未回量时末尾追加空键（前端显示「未分级」）
        result.UrgencyLevels = UrgencyLevelKeys.All.ToList();
        if (hasUnclassified) result.UrgencyLevels.Add("");

        foreach (var kvp in urgencyBySupplier.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            result.Rows.Add(new SubcontractFinishedInProgressRowDto
            {
                SupplierName = kvp.Key,
                TotalWeight = totalBySupplier.GetValueOrDefault(kvp.Key),
                UrgencyCells = result.UrgencyLevels.ToDictionary(
                    k => k,
                    k => kvp.Value.GetValueOrDefault(k),
                    StringComparer.Ordinal)
            });
        }

        result.Rows.Add(new SubcontractFinishedInProgressRowDto
        {
            SupplierName = "合计",
            TotalWeight = result.Rows.Sum(r => r.TotalWeight),
            UrgencyCells = result.UrgencyLevels.ToDictionary(
                k => k,
                k => urgencyTotals.GetValueOrDefault(k),
                StringComparer.Ordinal)
        });

        return result;
    }

    /// <summary>
    /// 委外制成品未完成二维表单元格下钻：一行 = 一张委外制成品单（WZ 单号）。
    /// 与 <see cref="GetInProgressAsync"/> 同源同口径（未完成 + 在外未回 &gt; 0 + 委外单位归行 + 工单紧急性分档），
    /// 故弹窗合计 ≡ 所点单元格数值。
    /// supplierName = null 不限委外单位；urgencyKey = null 不限，空串 = 仅未分级。
    /// </summary>
    public async Task<List<SubcontractFinishedInProgressOrderDto>> GetInProgressOrdersAsync(string? supplierName, string? urgencyKey = null)
    {
        var filterSupplier = string.IsNullOrWhiteSpace(supplierName) ? null : supplierName.Trim();

        var entities = await _context.SubcontractFinishedOrders.AsNoTracking().ToListAsync();
        var items = entities.Select(ToDto).ToList();
        await FillDerivedFieldsAsync(items);

        var matched = items
            .Where(IsUnfinished)
            .Select(d => new
            {
                Dto = d,
                Supplier = SupplierOf(d),
                Pending = PendingWeightOf(d),
                UrgencyKey = string.IsNullOrWhiteSpace(d.WorkOrderNo)
                    ? ""
                    : (UrgencyLevelKeys.ToKey(d.UrgencyLevel) ?? "")
            })
            .Where(x => x.Pending > 0)
            .Where(x => filterSupplier == null || string.Equals(x.Supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
            .Where(x => urgencyKey == null || string.Equals(x.UrgencyKey, urgencyKey, StringComparison.Ordinal))
            .ToList();

        if (matched.Count == 0) return new List<SubcontractFinishedInProgressOrderDto>();

        // 关联工单号（排除空与「非工单」）→ 反查工单（业务员/客户简称/订单号）与工单执行读模型
        var workOrderNos = matched
            .Select(x => NormalizeWorkOrderNo(x.Dto.WorkOrderNo))
            .Where(no => no != null && !string.Equals(no, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
            .Select(no => no!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var woMap = new Dictionary<string, (string Salesman, string? CustomerShortName, string? SalesOrderNo)>(StringComparer.OrdinalIgnoreCase);
        var execMap = new Dictionary<string, (int ScheduleStage, string? RawMaterialLockRemark, string? UrgencyLevel)>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count > 0)
        {
            var woRows = await _context.WorkOrders.AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.Salesman, w.CustomerShortName, w.SalesOrderNo })
                .ToListAsync();
            foreach (var w in woRows)
                woMap[w.WorkOrderNo] = (w.Salesman ?? "", w.CustomerShortName, w.SalesOrderNo);

            var execRows = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                .Where(e => workOrderNos.Contains(e.WorkOrderNo))
                .Select(e => new { e.WorkOrderNo, e.ScheduleStage, e.RawMaterialLockRemark, e.UrgencyLevel })
                .ToListAsync();
            foreach (var e in execRows)
                execMap[e.WorkOrderNo] = (e.ScheduleStage, e.RawMaterialLockRemark, e.UrgencyLevel);
        }

        return matched
            .OrderBy(x => x.Dto.OrderNo, StringComparer.OrdinalIgnoreCase)
            .Select(x =>
            {
                var woNo = NormalizeWorkOrderNo(x.Dto.WorkOrderNo);
                var hasWorkOrder = woNo != null && !string.Equals(woNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal);
                (string Salesman, string? CustomerShortName, string? SalesOrderNo) wo = default;
                var hasWo = hasWorkOrder && woMap.TryGetValue(woNo!, out wo);
                int? execStage = null;
                string? execUrgency = null;
                string? execLock = null;
                if (hasWorkOrder && execMap.TryGetValue(woNo!, out var exec))
                {
                    execStage = exec.ScheduleStage;
                    execUrgency = exec.UrgencyLevel;
                    execLock = exec.RawMaterialLockRemark;
                }

                return new SubcontractFinishedInProgressOrderDto
                {
                    OrderNo = x.Dto.OrderNo,
                    WorkOrderNo = woNo ?? "-",
                    SalesOrderNo = hasWo ? wo.SalesOrderNo : null,
                    SupplierName = x.Supplier,
                    Salesman = hasWo ? (wo.Salesman ?? "") : "",
                    CustomerShortName = hasWo ? wo.CustomerShortName : null,
                    ExecutionScheduleStage = execStage,
                    ExecutionRawMaterialLockRemark = execLock,
                    ExecutionUrgencyLevel = execUrgency,
                    OutMaterialForm = x.Dto.OutMaterialForm,
                    OutPlantGrade = x.Dto.OutPlantGrade,
                    OutSpecification = x.Dto.OutSpecification,
                    OutWeight = x.Dto.OutWeight,
                    ActualOutWeight = x.Dto.ActualOutWeight ?? 0m,
                    InWeight = x.Dto.InWeight ?? 0m,
                    PendingWeight = x.Pending,
                    OrderDate = x.Dto.OrderDate,
                    RequireRecoveryDate = x.Dto.RequireRecoveryDate
                };
            })
            .ToList();
    }

    /// <summary>
    /// 委外制成品月度（二维：委外单位×1~12月）：发 = 该月真实出库重量（出库日期），回 = 该月真实入库重量（入库日期）；
    /// 在外未回 = 未完成单据的 Max(0, 实发 - 已回收)（不分月份）；含合计行。发/回仅统计本年度。
    /// </summary>
    public async Task<SubcontractFinishedMonthlyResultDto> GetMonthlyAsync()
    {
        var result = new SubcontractFinishedMonthlyResultDto();
        var year = DateTime.Today.Year;
        var labels = Enumerable.Range(1, 12).Select(m => $"{year}-{m:00}").ToList();
        result.MonthLabels = labels;

        var entities = await _context.SubcontractFinishedOrders.AsNoTracking().ToListAsync();
        var dtos = entities.Select(ToDto).ToList();
        if (dtos.Count == 0)
        {
            result.Rows.Add(new SubcontractFinishedMonthlyRowDto
            {
                SupplierName = "合计",
                Months = labels.Select(_ => new SubcontractFinishedMonthlyValueDto()).ToList()
            });
            return result;
        }

        await FillDerivedFieldsAsync(dtos);
        var dtoByNo = dtos.ToDictionary(d => d.OrderNo, StringComparer.OrdinalIgnoreCase);

        var rowMap = new Dictionary<string, SubcontractFinishedMonthlyRowDto>(StringComparer.OrdinalIgnoreCase);
        SubcontractFinishedMonthlyRowDto GetRow(string supplier)
        {
            if (!rowMap.TryGetValue(supplier, out var row))
            {
                row = new SubcontractFinishedMonthlyRowDto
                {
                    SupplierName = supplier,
                    Months = labels.Select(_ => new SubcontractFinishedMonthlyValueDto()).ToList()
                };
                rowMap[supplier] = row;
            }
            return row;
        }

        var orderNos = dtos.Select(d => d.OrderNo).ToList();

        // 发：真实出库记录（出库日期分月）
        var outRows = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                        && r.SourceOrderNo != null && orderNos.Contains(r.SourceOrderNo))
            .Select(r => new { OrderNo = r.SourceOrderNo!, r.OutboundDate, r.OutboundWeight })
            .ToListAsync();
        foreach (var r in outRows)
        {
            if (r.OutboundDate.Year != year) continue;
            if (!dtoByNo.TryGetValue(r.OrderNo, out var dto)) continue;
            var row = GetRow(SupplierOf(dto));
            var idx = r.OutboundDate.Month - 1;
            row.Months[idx].SendWeight += r.OutboundWeight;
            row.Total.SendWeight += r.OutboundWeight;
        }

        // 回：真实入库批（入库日期分月）
        var inRows = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Select(b => new { OrderNo = b.SourceOrderNo!, b.InboundDate, b.InitialWeight })
            .ToListAsync();
        foreach (var r in inRows)
        {
            if (r.InboundDate.Year != year) continue;
            if (!dtoByNo.TryGetValue(r.OrderNo, out var dto)) continue;
            var row = GetRow(SupplierOf(dto));
            var idx = r.InboundDate.Month - 1;
            row.Months[idx].RecoverWeight += r.InitialWeight;
            row.Total.RecoverWeight += r.InitialWeight;
        }

        // 在外未回 = 未完成单据的 Max(0, 实发 - 已回收)
        foreach (var dto in dtos)
        {
            if (!IsUnfinished(dto)) continue;
            var pending = PendingWeightOf(dto);
            if (pending > 0) GetRow(SupplierOf(dto)).NowInProgress += pending;
        }

        result.Rows = rowMap.Values.OrderBy(x => x.SupplierName, StringComparer.OrdinalIgnoreCase).ToList();

        // 合计行
        var totalRow = new SubcontractFinishedMonthlyRowDto
        {
            SupplierName = "合计",
            Months = labels.Select(_ => new SubcontractFinishedMonthlyValueDto()).ToList()
        };
        foreach (var r in result.Rows)
        {
            for (var i = 0; i < labels.Count; i++)
            {
                totalRow.Months[i].SendWeight += r.Months[i].SendWeight;
                totalRow.Months[i].RecoverWeight += r.Months[i].RecoverWeight;
            }
            totalRow.Total.SendWeight += r.Total.SendWeight;
            totalRow.Total.RecoverWeight += r.Total.RecoverWeight;
            totalRow.NowInProgress += r.NowInProgress;
        }
        result.Rows.Add(totalRow);

        return result;
    }

    /// <summary>回收批所在仓库是否为「外来成品待检区」（= 已回收目标品）。</summary>
    private static bool IsTargetWarehouse(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.ExternalFinished, StringComparison.OrdinalIgnoreCase);

    private async Task<string> GenerateOrderNoAsync()
    {
        var prefix = $"WZ{DateTime.Now:yyMMdd}";
        decimal? configuredDigits = null;
        if (_configService != null)
        {
            var map = await _configService.GetConfigMapAsync(NumberingRuleKeys.Category);
            if (map.TryGetValue(NumberingRuleKeys.SubcontractFinishedSeqDigitsKey, out var v))
                configuredDigits = v;
        }
        var seqDigits = DocumentNumberHelper.ResolveDigits(
            configuredDigits, NumberingRuleKeys.SubcontractFinishedSeqDigitsDefault);
        var existingNos = await _context.SubcontractFinishedOrders
            .Where(s => s.OrderNo.StartsWith(prefix) && s.OrderNo.Length == prefix.Length + seqDigits)
            .Select(s => s.OrderNo)
            .ToListAsync();

        int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

        return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
    }

    private static SubcontractFinishedOrderDto ToDto(SubcontractFinishedOrder entity) => new()
    {
        Id = entity.Id,
        OrderNo = entity.OrderNo,
        SupplierId = entity.SupplierId,
        SupplierName = entity.SupplierName ?? "",
        OrderDate = entity.OrderDate,
        WorkOrderNo = entity.WorkOrderNo,
        OutMaterialForm = entity.OutMaterialForm,
        OutPlantGrade = entity.OutPlantGrade,
        OutSpecification = entity.OutSpecification,
        OutQuantity = entity.OutQuantity,
        OutWeight = entity.OutWeight,
        OutManufacturingStatus = entity.OutManufacturingStatus,
        OutManufacturingStatusAppendix = entity.OutManufacturingStatusAppendix,
        ProcessContent = entity.ProcessContent,
        TargetSpecification = entity.TargetSpecification,
        TargetManufacturingStatus = entity.TargetManufacturingStatus,
        TargetManufacturingStatusAppendix = entity.TargetManufacturingStatusAppendix,
        TargetQuantity = entity.TargetQuantity,
        TargetWeight = entity.TargetWeight,
        PricingUnit = entity.PricingUnit,
        UnitPrice = entity.UnitPrice,
        RequiredRecoveryRate = entity.RequiredRecoveryRate,
        RequireRecoveryDate = entity.RequireRecoveryDate,
        Status = entity.Status,
        IsForceCompleted = entity.IsForceCompleted,
        Remark = entity.Remark,
        CreatedBy = entity.CreatedBy,
        CreatedTime = entity.CreatedTime,
        UpdatedBy = entity.UpdatedBy,
        UpdatedTime = entity.UpdatedTime
    };
}
