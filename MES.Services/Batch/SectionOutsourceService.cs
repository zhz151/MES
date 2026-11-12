using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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
using MES.Core.Helpers;
using MES.Core.Constants;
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
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;
using MES.Services.Helpers;
using MES.Services.Printing;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Batch;

public class SectionOutsourceService : ISectionOutsourceService
{
    private readonly AppDbContext _context;
    private readonly ILogger<SectionOutsourceService> _logger;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;

    public SectionOutsourceService(AppDbContext context, ILogger<SectionOutsourceService> logger,
        IProductionRecordService productionRecordService, IConfigParameterService configService, IMemoryCache cache,
        ISectionNameDisplayService sectionNameDisplay, IProcessDefinitionService processDefService)
    {
        _context = context;
        _logger = logger;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _cache = cache;
        _sectionNameDisplay = sectionNameDisplay;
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

    // ========== 工段委外 ==========

    public async Task<List<SectionOutsourceDto>> GetByIdsAsync(string ids)
    {
        var idList = ids.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => int.TryParse(id, out var parsed) ? parsed : (int?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .ToArray();
        if (idList.Length == 0) return new List<SectionOutsourceDto>();
        return await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .Where(s => idList.Contains(s.Id))
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                TotalRecoveredQuantity = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity),
                TotalRecoveredWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight),
                TotalUnprocessedQuantity = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity),
                TotalUnprocessedWeight = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight),
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .OrderByDescending(r => r.RecoveryDate)
                    .Select(r => r.Remark)
                    .FirstOrDefault(),
                ProductStatus = s.ProductStatus
            })
            .ToListAsync();
    }

    public async Task<PagedResult<SectionOutsourceDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .AsQueryable();

        // 关键字搜索
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.OutsourceVendor.Contains(kw) ||
                s.ProcessName.Contains(kw) ||
                s.SectionName.Contains(kw) ||
                s.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (s.ProductionBatch.WorkOrderNo != null && s.ProductionBatch.WorkOrderNo.Contains(kw)) ||
                (s.ProductionBatch.SalesOrderNo != null && s.ProductionBatch.SalesOrderNo.Contains(kw)) ||
                (s.TagNo != null && s.TagNo.Contains(kw)) ||
                (s.ManufacturingSpec != null && s.ManufacturingSpec.Contains(kw)) ||
                (s.PlantGrade != null && s.PlantGrade.Contains(kw)) ||
                (s.OutsourceSpec != null && s.OutsourceSpec.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)) ||
                s.OutsourceRecoveries.Any(r => r.Remark != null && r.Remark.Contains(kw)));
        }

        // 发出日期范围筛选
        if (query.SendOutDateFrom.HasValue)
        {
            var from = query.SendOutDateFrom.Value.Date;
            queryable = queryable.Where(s => s.SendOutDate >= from);
        }
        if (query.SendOutDateTo.HasValue)
        {
            var to = query.SendOutDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.SendOutDate < to);
        }

        // 实际回收日期范围筛选（需关联回收记录）
        if (query.ActualRecoveryDateFrom.HasValue)
        {
            var from = query.ActualRecoveryDateFrom.Value.Date;
            queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => r.RecoveryDate >= from));
        }
        if (query.ActualRecoveryDateTo.HasValue)
        {
            var to = query.ActualRecoveryDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => r.RecoveryDate < to));
        }

        // 处理批次导航属性筛选（SectionOutsource 实体无 ProductionBatchNo/WorkOrderNo/SalesOrderNo 属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && batchNoFilter.Values.Contains(s.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var workOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("WorkOrderNo", StringComparison.OrdinalIgnoreCase));
            if (workOrderNoFilter != null && workOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.WorkOrderNo != null
                    && workOrderNoFilter.Values.Contains(s.ProductionBatch.WorkOrderNo));
                query.Filters.Remove(workOrderNoFilter);
            }

            var salesOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SalesOrderNo", StringComparison.OrdinalIgnoreCase));
            if (salesOrderNoFilter != null && salesOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.SalesOrderNo != null
                    && salesOrderNoFilter.Values.Contains(s.ProductionBatch.SalesOrderNo));
                query.Filters.Remove(salesOrderNoFilter);
            }

        }

        // 处理 ActualRecoveryDate 计算字段筛选（从 OutsourceRecoveries 聚合，非实体属性）
        if (query.Filters != null)
        {
            var actualRecoveryFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ActualRecoveryDate", StringComparison.OrdinalIgnoreCase));
            if (actualRecoveryFilter != null && actualRecoveryFilter.Values?.Count > 0)
            {
                var parsedDates = actualRecoveryFilter.Values
                    .Select(v => DateTime.TryParse(v, out var d) ? (DateTime?)d.Date : null)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .ToHashSet();
                if (parsedDates.Count > 0)
                {
                    queryable = queryable.Where(s => s.OutsourceRecoveries.Any(r => parsedDates.Contains(r.RecoveryDate.Date)));
                }
                query.Filters.Remove(actualRecoveryFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        // 排序
        queryable = ApplyOutsourceSort(queryable, query.SortBy, query.IsDescending);

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                TotalRecoveredQuantity = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity),
                TotalRecoveredWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight),
                TotalUnprocessedQuantity = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity),
                TotalUnprocessedWeight = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight),
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .OrderByDescending(r => r.RecoveryDate)
                    .Select(r => r.Remark)
                    .FirstOrDefault(),
                ProductStatus = s.ProductStatus
            })
            .ToListAsync();

        return new PagedResult<SectionOutsourceDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 委外列表排序白名单（GetPagedAsync 专用）。
    /// 抽为私有静态方法，便于用反射 + <c>ToQueryString()</c> 做 SQL 可翻译性回归（导航集合聚合列易踩不可翻译坑）。
    /// </summary>
    private static IOrderedQueryable<SectionOutsource> ApplyOutsourceSort(
        IQueryable<SectionOutsource> queryable, string? sortBy, bool isDescending)
    {
        return (sortBy?.ToLower(), isDescending) switch
        {
            ("productionbatchno", false) => queryable.OrderBy(s => s.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(s => s.ProductionBatch.ProductionBatchNo),
            ("workorderno", false) => queryable.OrderBy(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("processname", false) => queryable.OrderBy(s => s.ProcessName),
            ("processname", true) => queryable.OrderByDescending(s => s.ProcessName),
            ("sectionname", false) => queryable.OrderBy(s => s.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(s => s.SectionName),
            ("outsourcevendor", false) => queryable.OrderBy(s => s.OutsourceVendor),
            ("outsourcevendor", true) => queryable.OrderByDescending(s => s.OutsourceVendor),
            ("sendoutdate", false) => queryable.OrderBy(s => s.SendOutDate),
            ("sendoutdate", true) => queryable.OrderByDescending(s => s.SendOutDate),
            ("sendquantity", false) => queryable.OrderBy(s => s.SendQuantity ?? 0),
            ("sendquantity", true) => queryable.OrderByDescending(s => s.SendQuantity ?? 0),
            ("sendweight", false) => queryable.OrderBy(s => s.SendWeight ?? 0),
            ("sendweight", true) => queryable.OrderByDescending(s => s.SendWeight ?? 0),
            ("pricingunit", false) => queryable.OrderBy(s => s.PricingUnit),
            ("pricingunit", true) => queryable.OrderByDescending(s => s.PricingUnit),
            ("unitprice", false) => queryable.OrderBy(s => s.UnitPrice ?? 0),
            ("unitprice", true) => queryable.OrderByDescending(s => s.UnitPrice ?? 0),
            ("totalamount", false) => queryable.OrderBy(s => s.TotalAmount ?? 0),
            ("totalamount", true) => queryable.OrderByDescending(s => s.TotalAmount ?? 0),
            ("status", false) => queryable.OrderBy(s => s.Status),
            ("status", true) => queryable.OrderByDescending(s => s.Status),
            ("expectedreturndate", false) => queryable.OrderBy(s => s.ExpectedReturnDate ?? DateTime.MaxValue),
            ("expectedreturndate", true) => queryable.OrderByDescending(s => s.ExpectedReturnDate),
            ("manufacturingspec", false) => queryable.OrderBy(s => s.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(s => s.ManufacturingSpec ?? ""),
            ("sequencenumber", false) => queryable.OrderBy(s => s.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(s => s.SequenceNumber),
            ("tagno", false) => queryable.OrderBy(s => s.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(s => s.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(s => s.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(s => s.PlantGrade ?? ""),
            ("outsourcespec", false) => queryable.OrderBy(s => s.OutsourceSpec ?? ""),
            ("outsourcespec", true) => queryable.OrderByDescending(s => s.OutsourceSpec ?? ""),
            ("isurgent", false) => queryable.OrderBy(s => s.IsUrgent),
            ("isurgent", true) => queryable.OrderByDescending(s => s.IsUrgent),
            ("isinternal", false) => queryable.OrderBy(s => s.IsInternal),
            ("isinternal", true) => queryable.OrderByDescending(s => s.IsInternal),
            ("remark", false) => queryable.OrderBy(s => s.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(s => s.Remark ?? ""),
            ("productstatus", false) => queryable.OrderBy(s => s.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(s => s.ProductStatus ?? ""),
            ("datasource", false) => queryable.OrderBy(s => s.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(s => s.DataSource ?? ""),
            ("updatedtime", false) => queryable.OrderBy(s => s.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(s => s.UpdatedTime),
            // 回收聚合列（导航集合子查询）：升序时无回收记录的排最后，降序时 SQL NULL 自然排最后
            ("actualrecoverydate", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate) ?? DateTime.MaxValue),
            ("actualrecoverydate", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate)),
            ("totalrecoveredquantity", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0),
            ("totalrecoveredquantity", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0),
            ("totalrecoveredweight", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0m),
            ("totalrecoveredweight", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0m),
            ("totalunprocessedquantity", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0),
            ("totalunprocessedquantity", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0),
            ("totalunprocessedweight", false) => queryable.OrderBy(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0m),
            ("totalunprocessedweight", true) => queryable.OrderByDescending(s => s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0m),
            _ => isDescending
                ? queryable.OrderByDescending(s => s.CreatedTime)
                : queryable.OrderBy(s => s.CreatedTime)
        };
    }

    public async Task<SectionOutsourceDto> CreateAsync(CreateSectionOutsourceRequest request)
    {
        var batch = await _context.ProductionBatches
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"批次不存在: {request.ProductionBatchNo}");

        // 委外单位必须命中档案（厂内=本厂车间档案 IsWorkshop），由档案驱动 IsInternal 与是否计价
        if (string.IsNullOrWhiteSpace(request.OutsourceVendor))
            throw new BusinessException("委外单位不能为空");
        var profiles = await LoadVendorProfilesAsync();
        // 报错文案取配置表显示名：6 个自定义工段（冷拔/切头尾/喷印/色标/倒角/其它变形）不在 SectionKeys 内，
        // 仅靠 SectionKeys.ToChinese 会漏出英文 Key
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var profile = ResolveProfile(profiles, request.OutsourceVendor, request.SectionName);
        if (profile == null)
            throw new BusinessException($"委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」无档案，请先在委外单位管理建档");
        if (!profile.IsActive)
            throw new BusinessException($"委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」档案已停用，无法使用");
        // 厂内（虚拟发外）自 2026-11-03 起放开至全部工段，不再限定冷轧
        var isInternal = profile.IsWorkshop;

        // 发出重量必填（回收 99% 结清判据的基数；厂内同样必填，否则阈值退化为 0）
        if (request.SendWeight is null || request.SendWeight <= 0)
            throw new BusinessException("发出重量必填且必须大于 0");

        // 委外规格必填 + 发出重量不超过批次领料重量（与批量入口 BatchCreateAsync 口径一致）
        if (string.IsNullOrWhiteSpace(request.OutsourceSpec))
            throw new BusinessException("委外规格不能为空");
        if (request.SendWeight > batch.InputWeight)
            throw new BusinessException($"发出重量({request.SendWeight})不能大于批次领料重量({batch.InputWeight})");

        // 计价默认：厂内无价；厂外缺省元/Kg（单价须人工填写），总价手填优先否则按单价自动
        var pricingUnit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
        decimal? unitPrice = null;
        decimal? totalAmount = null;
        if (!isInternal)
        {
            unitPrice = request.UnitPrice;
            totalAmount = request.TotalAmount ?? MaterialPricingDefaults.ComputeTotal(pricingUnit, unitPrice, request.SendWeight, request.SendQuantity, null);
        }

        // 自动解析 ProcessGroupId 和 SequenceNumber（语义A：序号=工段步骤号，始终对齐生产模式；工段不存在时下方抛错）
        var processGroupId = request.ProcessGroupId;
        var sequenceNumber = request.SequenceNumber;
        if (processGroupId == null || processGroupId == 0)
        {
            var pg = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == batch.Id
                    && pg.ProcessName == request.ProcessName
                    && pg.ManufacturingSpec == request.ManufacturingSpec)
                .FirstOrDefaultAsync();
            processGroupId = pg?.Id ?? 0;
            if (pg != null)
                sequenceNumber = pg.GetSectionSequence(request.SectionName) ?? 0;
        }
        else
        {
            var pg = await _context.ProcessGroups.FindAsync(processGroupId.Value);
            if (pg != null)
                sequenceNumber = pg.GetSectionSequence(request.SectionName) ?? 0;
        }

        if (sequenceNumber == 0)
        {
            var processNameMap = await _processDefService.GetProcessNameMapAsync();
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(request.ProcessName, processNameMap)}」中，无法提交");
        }

        // 去油/酸洗：本厂入缸（ProductionRecord）与委外（SectionOutsource）二选一，禁止并存
        if (IsPicklingSectionName(request.SectionName))
        {
            var hasLocalRecord = await _context.ProductionRecords
                .AnyAsync(r => r.ProductionBatchId == batch.Id
                    && r.ProcessGroupId == processGroupId
                    && r.SectionName == request.SectionName);
            if (hasLocalRecord)
                throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式已存在本厂入缸记录，不能同时登记委外；请先删除入缸记录");
        }

        // 与数据库唯一索引 UK_SectionOutsource_Section_Vendor 对齐：同批次+同生产模式+同工段+同委外单位只允许一条委外
        // 同一工段允许分包给多家委外单位（SQL Server 排序规则为 CI，字符串比较天然忽略大小写）
        var vendorName = request.OutsourceVendor.Trim();
        var dupOutsource = await _context.SectionOutsources
            .AnyAsync(s => s.ProductionBatchId == batch.Id
                && s.ProcessGroupId == processGroupId
                && s.SectionName == request.SectionName
                && s.OutsourceVendor == vendorName);
        if (dupOutsource)
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式下已向委外单位「{vendorName}」提交过委外，不能重复创建");

        var entity = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = processGroupId ?? 0,
            ProcessName = request.ProcessName,
            ManufacturingSpec = request.ManufacturingSpec,
            SectionName = request.SectionName,
            SequenceNumber = sequenceNumber,
            OutsourceVendor = request.OutsourceVendor.Trim(),
            SendOutDate = request.SendOutDate,
            SendQuantity = request.SendQuantity ?? 0,
            SendWeight = request.SendWeight ?? 0,
            IsInternal = isInternal,
            PricingUnit = isInternal ? null : pricingUnit,
            UnitPrice = unitPrice,
            TotalAmount = totalAmount,
            Status = isInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery,
            TagNo = request.TagNo ?? batch.TagNo,
            PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
            OutsourceSpec = request.OutsourceSpec,
            ExpectedReturnDate = request.ExpectedReturnDate,
            IsUrgent = request.IsUrgent,
            Remark = request.Remark,
            DataSource = request.DataSource ?? "MANUAL"
        };

        // 计算产类
        var processGroups = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();
        entity.ProductStatus = ProductStatusHelper.Calculate(
            entity.ProcessName, entity.ManufacturingSpec, batch.ManufacturingItem, processGroups, batch.Specification);

        _context.SectionOutsources.Add(entity);
        await _context.SaveChangesAsync();

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);

        _logger.LogInformation("创建工段委外 {SectionName}/{ProcessName} → 批次 {ProductionBatchNo}",
            request.SectionName, request.ProcessName, request.ProductionBatchNo);

        return ToDto(entity, batch.ProductionBatchNo);
    }

    public async Task<List<SectionOutsourceDto>> BatchCreateAsync(List<CreateSectionOutsourceRequest> requests)
    {
        if (requests.Count == 0)
            return new List<SectionOutsourceDto>();

        // 生产模式显示名映射（配置表 ProcessDefinitions，校验文案用）
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        // 预加载所有涉及的批次
        var batchNos = requests.Select(r => r.ProductionBatchNo).Distinct().ToList();
        var batchLookup = await _context.ProductionBatches
            .Where(b => batchNos.Contains(b.ProductionBatchNo))
            .ToDictionaryAsync(b => b.ProductionBatchNo);
        foreach (var bn in batchNos)
        {
            if (!batchLookup.ContainsKey(bn))
                throw new BusinessException($"批次不存在: {bn}");
        }

        // 预加载所有涉及批次的生产模式
        var allBatchIds = batchLookup.Values.Select(b => b.Id).ToList();
        var processGroups = await _context.ProcessGroups
            .Where(pg => allBatchIds.Contains(pg.ProductionBatchId))
            .ToListAsync();
        var pgByBatch = processGroups.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预加载委外单位档案（全量小表）：厂内判定与计价由档案驱动
        var vendorProfiles = await LoadVendorProfilesAsync();
        // 报错文案取配置表显示名（含不在 SectionKeys 内的自定义工段）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();

        // 预查询：去油/酸洗的本厂入缸记录（与委外形态互斥校验用）
        var picklingLocalRecords = await _context.ProductionRecords
            .Where(r => allBatchIds.Contains(r.ProductionBatchId)
                && (r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle))
            .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.SectionName })
            .ToListAsync();

        // ========== 业务规则验证 ==========
        var requestErrors = new List<string>();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];

            // 1) 制造规格不能为空
            if (string.IsNullOrWhiteSpace(request.ManufacturingSpec))
                requestErrors.Add($"第{i + 1}行：制造规格不能为空");

            // 2) 委外规格不能为空
            if (string.IsNullOrWhiteSpace(request.OutsourceSpec))
                requestErrors.Add($"第{i + 1}行：委外规格不能为空");

            // 委外单位必须命中档案（厂内=本厂车间档案 IsWorkshop，可挂任意工段）
            if (string.IsNullOrWhiteSpace(request.OutsourceVendor))
                requestErrors.Add($"第{i + 1}行：委外单位不能为空");
            var vendorProfile = string.IsNullOrWhiteSpace(request.OutsourceVendor)
                ? null
                : ResolveProfile(vendorProfiles, request.OutsourceVendor, request.SectionName);
            if (vendorProfile == null)
                requestErrors.Add($"第{i + 1}行：委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」无档案，请先在委外单位管理建档");
            else if (!vendorProfile.IsActive)
                requestErrors.Add($"第{i + 1}行：委外单位「{request.OutsourceVendor}」在工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」档案已停用，无法使用");
            var isInternalRow = vendorProfile?.IsWorkshop == true;

            // 3) 发出重量必填且大于 0；不能大于批次领料重量
            if (!request.SendWeight.HasValue || request.SendWeight <= 0)
                requestErrors.Add($"第{i + 1}行：发出重量必填且必须大于 0");
            else if (request.SendWeight > batch.InputWeight)
                requestErrors.Add($"第{i + 1}行：发出重量({request.SendWeight})不能大于批次领料重量({batch.InputWeight})");

            // 4) 验证工段存在于生产模式中（非0值）
            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batch.Id)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId > 0)
            {
                var pg = processGroups.FirstOrDefault(pg => pg.Id == pgId.Value);
                if (pg != null && pg.GetSectionSequence(request.SectionName).GetValueOrDefault() == 0)
                    requestErrors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(pg.ProcessName, processNameMap)}」中，无法提交");
            }
        }
        if (requestErrors.Any())
            throw new BusinessException(string.Join("；", requestErrors));

        // 预查询：各批次已有的工段委外记录（用于重复校验）
        var allExistingOutsources = await _context.SectionOutsources
            .Where(s => allBatchIds.Contains(s.ProductionBatchId))
            .ToListAsync();
        var existingOutsourceByBatch = allExistingOutsources
            .GroupBy(s => s.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5) 重复校验：与唯一索引 UK_SectionOutsource_Section_Vendor 对齐 —— 同批次+同生产模式+同工段+同委外单位 → 重复
        // 既查数据库已有记录，也查本次提交中前面的行（避免批量内重复）；同一工段可分包给多家委外单位
        var pendingKeys = new HashSet<(int batchId, int pgId, string section, string vendor)>();
        // 去油/酸洗：本厂入缸（ProductionRecord）与委外二选一
        var localPicklingKeys = picklingLocalRecords
            .Select(r => (r.ProductionBatchId, r.ProcessGroupId, r.SectionName))
            .ToHashSet();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId == null || pgId == 0)
                continue;

            if (string.IsNullOrWhiteSpace(request.OutsourceVendor))
                continue;

            // 查数据库已有记录（内存比较按 OrdinalIgnoreCase，与 SQL Server CI 排序规则口径一致）
            var vendorName = request.OutsourceVendor.Trim();
            var existing = existingOutsourceByBatch.GetValueOrDefault(batchId, new List<SectionOutsource>());
            var dupInDb = existing.Any(s =>
                s.ProcessGroupId == pgId.Value &&
                s.SectionName == request.SectionName &&
                string.Equals(s.OutsourceVendor, vendorName, StringComparison.OrdinalIgnoreCase));

            // 查本次提交中已处理的行（单位归一为 ToUpperInvariant 后比对）
            var key = (batchId, pgId.Value, request.SectionName, vendorName.ToUpperInvariant());
            var dupInPending = pendingKeys.Contains(key);

            if (dupInDb || dupInPending)
                requestErrors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式下已向委外单位「{vendorName}」提交过委外，不能重复创建");
            else
                pendingKeys.Add(key);

            // 去油/酸洗：该工段已存在本厂入缸记录时禁止并存
            if (IsPicklingSectionName(request.SectionName)
                && localPicklingKeys.Contains((batchId, pgId.Value, request.SectionName)))
                requestErrors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式已存在本厂入缸记录，不能同时登记委外");
        }
        if (requestErrors.Any())
            throw new BusinessException(string.Join("；", requestErrors));

        var entities = new List<SectionOutsource>();
        foreach (var request in requests)
        {
            var batch = batchLookup[request.ProductionBatchNo];

            // 自动解析 ProcessGroupId
            var processGroupId = request.ProcessGroupId;
            if (processGroupId == null || processGroupId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batch.Id)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                processGroupId = matchedPg?.Id;
            }

            // 自动解析 SequenceNumber（语义A：序号=工段步骤号，始终对齐生产模式；工段必须存在已在校验阶段保证）
            var sequenceNumber = request.SequenceNumber;
            if (processGroupId > 0)
            {
                var pg = processGroups.FirstOrDefault(pg => pg.Id == processGroupId.Value);
                if (pg != null)
                    sequenceNumber = pg.GetSectionSequence(request.SectionName) ?? 0;
            }

            // 计算产类
            var batchProcessGroups = pgByBatch.GetValueOrDefault(batch.Id, new List<ProcessGroup>());
            var productStatus = ProductStatusHelper.Calculate(
                request.ProcessName,
                request.ManufacturingSpec,
                batch.ManufacturingItem,
                batchProcessGroups,
                batch.Specification);

            // 计价默认（校验循环已保证档外/停用不会进入此处）：厂内无价；厂外缺省元/Kg（单价须人工填写），总价手填优先否则按单价自动
            var rowProfile = ResolveProfile(vendorProfiles, request.OutsourceVendor, request.SectionName);
            var isInternal = rowProfile?.IsWorkshop == true;
            var unit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
            decimal? unitPrice = null;
            decimal? totalAmount = null;
            if (!isInternal)
            {
                unitPrice = request.UnitPrice;
                totalAmount = request.TotalAmount ?? MaterialPricingDefaults.ComputeTotal(unit, unitPrice, request.SendWeight, request.SendQuantity, null);
            }

            entities.Add(new SectionOutsource
            {
                ProductionBatchId = batch.Id,
                ProcessGroupId = processGroupId ?? 0,
                ProcessName = request.ProcessName,
                ManufacturingSpec = request.ManufacturingSpec,
                SectionName = request.SectionName,
                SequenceNumber = sequenceNumber,
                OutsourceVendor = request.OutsourceVendor.Trim(),
                SendOutDate = request.SendOutDate,
                SendQuantity = request.SendQuantity ?? 0,
                SendWeight = request.SendWeight ?? 0,
                IsInternal = isInternal,
                PricingUnit = isInternal ? null : unit,
                UnitPrice = unitPrice,
                TotalAmount = totalAmount,
                Status = isInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery,
                TagNo = request.TagNo ?? batch.TagNo,
                PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
                OutsourceSpec = request.OutsourceSpec,
                ExpectedReturnDate = request.ExpectedReturnDate,
                IsUrgent = request.IsUrgent,
                Remark = request.Remark,
                DataSource = request.DataSource ?? "MANUAL",
                ProductStatus = productStatus
            });
        }

        _context.SectionOutsources.AddRange(entities);
        await _context.SaveChangesAsync();

        // 批量刷新跟踪字段
        var distinctBatchIds = entities.Select(e => e.ProductionBatchId).Distinct().ToList();
        await _productionRecordService.BatchUpdateBatchTrackingAsync(distinctBatchIds);

        _logger.LogInformation("批量创建工段委外 {Count} 条，涉及 {BatchCount} 个批次",
            entities.Count, distinctBatchIds.Count);

        return entities.Select(e => ToDto(e, batchLookup.Values.First(b => b.Id == e.ProductionBatchId).ProductionBatchNo)).ToList();
    }

    public async Task<SectionOutsourceDto> UpdateAsync(int id, UpdateSectionOutsourceRequest request)
    {
        var entity = await _context.SectionOutsources
            .Include(s => s.ProductionBatch)
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new BusinessException($"工段委外记录不存在 (Id={id})");

        // 发出重量下调不得低于已回收量（正常 + 非正常）：回收允许超出 105%（表面带油/磅差）
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        if (request.SendWeight.HasValue)
        {
            var recoveredWeight = await _context.OutsourceRecoveries
                .Where(r => r.SectionOutsourceId == entity.Id)
                .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));
            if (request.SendWeight.Value * overRatio < recoveredWeight)
                throw new BusinessException($"发出重量({request.SendWeight})不能小于已回收重量({recoveredWeight})：按 {overRatio:P0} 超额上限，发出重量至少应为 {recoveredWeight / overRatio:0.#}");
        }

        entity.SendQuantity = request.SendQuantity ?? entity.SendQuantity;
        entity.SendWeight = request.SendWeight ?? entity.SendWeight;
        if (request.OutsourceSpec != null) entity.OutsourceSpec = request.OutsourceSpec;
        entity.ExpectedReturnDate = request.ExpectedReturnDate ?? entity.ExpectedReturnDate;
        if (request.IsUrgent.HasValue) entity.IsUrgent = request.IsUrgent.Value;
        if (request.Remark != null) entity.Remark = request.Remark;

        // 厂内判定由委外单位档案驱动（本厂车间 IsWorkshop=厂内）；委外单位被改时须命中档案
        if (request.OutsourceVendor != null)
        {
            var newVendor = request.OutsourceVendor.Trim();
            if (string.IsNullOrWhiteSpace(newVendor))
                throw new BusinessException("委外单位不能为空");
            if (!string.Equals(entity.OutsourceVendor, newVendor, StringComparison.OrdinalIgnoreCase))
            {
                var profiles = await LoadVendorProfilesAsync();
                var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
                var profile = ResolveProfile(profiles, newVendor, entity.SectionName);
                if (profile == null)
                    throw new BusinessException($"委外单位「{newVendor}」在工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」无档案，请先在委外单位管理建档");
                if (!profile.IsActive)
                    throw new BusinessException($"委外单位「{newVendor}」在工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」档案已停用，无法使用");

                // 委外单位是唯一键（同批次+同生产模式+同工段+同委外单位）的一部分：改单位后不得与既有记录撞键
                var dupVendor = await _context.SectionOutsources.AnyAsync(s =>
                    s.Id != entity.Id
                    && s.ProductionBatchId == entity.ProductionBatchId
                    && s.ProcessGroupId == entity.ProcessGroupId
                    && s.SectionName == entity.SectionName
                    && s.OutsourceVendor == newVendor);
                if (dupVendor)
                    throw new BusinessException($"工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」在该批次该生产模式下已向委外单位「{newVendor}」提交过委外，不能重复");

                var newInternal = profile.IsWorkshop;
                if (newInternal != entity.IsInternal)
                {
                    if (newInternal)
                    {
                        // 厂内（虚拟发外）可挂任意工段；仅要求尚无回收记录
                        var hasRecovery = await _context.OutsourceRecoveries.AnyAsync(r => r.SectionOutsourceId == entity.Id);
                        if (hasRecovery)
                            throw new BusinessException("该委外已有回收记录，不能改为厂内（虚拟发外）");
                        entity.Status = SectionOutsourceStatus.Virtual;
                    }
                    else
                    {
                        entity.Status = SectionOutsourceStatus.PendingRecovery;
                    }
                }
                entity.OutsourceVendor = newVendor;
                entity.IsInternal = newInternal;
            }
        }

        // 计价联动：厂内（本厂车间）无价清空；厂外保持手填单价并按取量自动算总价（手填优先）
        if (entity.IsInternal)
        {
            entity.PricingUnit = null;
            entity.UnitPrice = null;
            entity.TotalAmount = null;
        }
        else
        {
            if (request.PricingUnit.HasValue) entity.PricingUnit = request.PricingUnit.Value;
            else entity.PricingUnit ??= MaterialPricingDefaults.DefaultPricingUnit;
            if (request.UnitPrice.HasValue) entity.UnitPrice = request.UnitPrice.Value;
            var unit = entity.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
            entity.TotalAmount = request.TotalAmount
                ?? MaterialPricingDefaults.ComputeTotal(unit, entity.UnitPrice, entity.SendWeight, entity.SendQuantity, null);
        }

        // 重算产品状态（产类）：与生产记录行为一致，更新时基于批次最新信息刷新
        if (entity.ProductionBatch != null)
        {
            var processGroups = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                .ToListAsync();

            // 语义A：更新时重对齐序号 = 工段步骤号（生产模式编辑后纠正漂移；工段不在生产模式时保留原值）
            var osPg = processGroups.FirstOrDefault(pg => pg.Id == entity.ProcessGroupId);
            if (osPg != null)
            {
                var osSeq = osPg.GetSectionSequence(entity.SectionName);
                if (osSeq.HasValue)
                    entity.SequenceNumber = osSeq.Value;
            }

            entity.ProductStatus = ProductStatusHelper.Calculate(
                entity.ProcessName, entity.ManufacturingSpec, entity.ProductionBatch.ManufacturingItem, processGroups, entity.ProductionBatch.Specification);
        }

        await _context.SaveChangesAsync();

        // 发出重量/单位变更后重算回收状态，再刷新批次跟踪字段（先状态、后跟踪，顺序不可颠倒）
        await UpdateOutsourceStatusByWeightAsync(entity);
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        _logger.LogInformation("更新工段委外 (Id={Id})", id);

        return ToDto(entity, entity.ProductionBatch?.ProductionBatchNo ?? "");
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.SectionOutsources
            .Include(s => s.OutsourceRecoveries)
            .FirstOrDefaultAsync(s => s.Id == id)
            ?? throw new BusinessException("工段委外记录不存在");

        if (entity.OutsourceRecoveries.Count > 0)
            throw new BusinessException("该委外已有回收记录，无法删除");

        var batchId = entity.ProductionBatchId;
        _context.SectionOutsources.Remove(entity);
        await _context.SaveChangesAsync();

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batchId);

        _logger.LogInformation("删除工段委外 (Id={Id})", id);
    }

    // ========== 委外回收 ==========

    public async Task<PagedResult<OutsourceRecoveryDto>> GetRecoveriesPagedAsync(QueryParams query)
    {
        var queryable = _context.OutsourceRecoveries
            .AsNoTracking()
            .Include(r => r.SectionOutsource)
                .ThenInclude(s => s.ProductionBatch)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.SectionOutsource.OutsourceVendor.Contains(kw) ||
                r.SectionOutsource.ProcessName.Contains(kw) ||
                r.SectionOutsource.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (r.Remark != null && r.Remark.Contains(kw)) ||
                (r.SectionOutsource.SectionName != null && r.SectionOutsource.SectionName.Contains(kw)) ||
                (r.SectionOutsource.OutsourceSpec != null && r.SectionOutsource.OutsourceSpec.Contains(kw)) ||
                (r.SectionOutsource.ManufacturingSpec != null && r.SectionOutsource.ManufacturingSpec.Contains(kw)) ||
                (r.SectionOutsource.TagNo != null && r.SectionOutsource.TagNo.Contains(kw)) ||
                (r.SectionOutsource.PlantGrade != null && r.SectionOutsource.PlantGrade.Contains(kw)));
        }

        // 回收日期范围筛选
        if (query.RecoveryDateFrom.HasValue)
        {
            var from = query.RecoveryDateFrom.Value.Date;
            queryable = queryable.Where(r => r.RecoveryDate >= from);
        }
        if (query.RecoveryDateTo.HasValue)
        {
            var to = query.RecoveryDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(r => r.RecoveryDate < to);
        }

        // 处理导航属性筛选（OutsourceRecovery 实体无这些属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo != null
                    && batchNoFilter.Values.Contains(r.SectionOutsource.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var vendorFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("OutsourceVendor", StringComparison.OrdinalIgnoreCase));
            if (vendorFilter != null && vendorFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.OutsourceVendor != null
                    && vendorFilter.Values.Contains(r.SectionOutsource.OutsourceVendor));
                query.Filters.Remove(vendorFilter);
            }

            var processFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProcessName", StringComparison.OrdinalIgnoreCase));
            if (processFilter != null && processFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => processFilter.Values.Contains(r.SectionOutsource.ProcessName));
                query.Filters.Remove(processFilter);
            }

            var sectionFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SectionName", StringComparison.OrdinalIgnoreCase));
            if (sectionFilter != null && sectionFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.SectionName != null
                    && sectionFilter.Values.Contains(r.SectionOutsource.SectionName));
                query.Filters.Remove(sectionFilter);
            }

            var mfgSpecFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ManufacturingSpec", StringComparison.OrdinalIgnoreCase));
            if (mfgSpecFilter != null && mfgSpecFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.ManufacturingSpec != null
                    && mfgSpecFilter.Values.Contains(r.SectionOutsource.ManufacturingSpec));
                query.Filters.Remove(mfgSpecFilter);
            }

            var outsourceSpecFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("OutsourceSpec", StringComparison.OrdinalIgnoreCase));
            if (outsourceSpecFilter != null && outsourceSpecFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.OutsourceSpec != null
                    && outsourceSpecFilter.Values.Contains(r.SectionOutsource.OutsourceSpec));
                query.Filters.Remove(outsourceSpecFilter);
            }

            var tagNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("TagNo", StringComparison.OrdinalIgnoreCase));
            if (tagNoFilter != null && tagNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.TagNo != null
                    && tagNoFilter.Values.Contains(r.SectionOutsource.TagNo));
                query.Filters.Remove(tagNoFilter);
            }

            var plantGradeFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("PlantGrade", StringComparison.OrdinalIgnoreCase));
            if (plantGradeFilter != null && plantGradeFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.SectionOutsource.PlantGrade != null
                    && plantGradeFilter.Values.Contains(r.SectionOutsource.PlantGrade));
                query.Filters.Remove(plantGradeFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("recoverydate", false) => queryable.OrderBy(r => r.RecoveryDate),
            ("recoverydate", true) => queryable.OrderByDescending(r => r.RecoveryDate),
            ("recoveryquantity", false) => queryable.OrderBy(r => r.RecoveryQuantity ?? 0),
            ("recoveryquantity", true) => queryable.OrderByDescending(r => r.RecoveryQuantity ?? 0),
            ("recoveryweight", false) => queryable.OrderBy(r => r.RecoveryWeight ?? 0),
            ("recoveryweight", true) => queryable.OrderByDescending(r => r.RecoveryWeight ?? 0),
            ("unprocessedquantity", false) => queryable.OrderBy(r => r.UnprocessedQuantity ?? 0),
            ("unprocessedquantity", true) => queryable.OrderByDescending(r => r.UnprocessedQuantity ?? 0),
            ("unprocessedweight", false) => queryable.OrderBy(r => r.UnprocessedWeight ?? 0),
            ("unprocessedweight", true) => queryable.OrderByDescending(r => r.UnprocessedWeight ?? 0),
            ("remark", false) => queryable.OrderBy(r => r.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(r => r.Remark ?? ""),
            ("productionbatchno", false) => queryable.OrderBy(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(r => r.SectionOutsource.ProductionBatch.ProductionBatchNo),
            ("outsourcevendor", false) => queryable.OrderBy(r => r.SectionOutsource.OutsourceVendor),
            ("outsourcevendor", true) => queryable.OrderByDescending(r => r.SectionOutsource.OutsourceVendor),
            ("processname", false) => queryable.OrderBy(r => r.SectionOutsource.ProcessName),
            ("processname", true) => queryable.OrderByDescending(r => r.SectionOutsource.ProcessName),
            ("sectionname", false) => queryable.OrderBy(r => r.SectionOutsource.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(r => r.SectionOutsource.SectionName),
            ("manufacturingspec", false) => queryable.OrderBy(r => r.SectionOutsource.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(r => r.SectionOutsource.ManufacturingSpec ?? ""),
            ("outsourcespec", false) => queryable.OrderBy(r => r.SectionOutsource.OutsourceSpec ?? ""),
            ("outsourcespec", true) => queryable.OrderByDescending(r => r.SectionOutsource.OutsourceSpec ?? ""),
            ("tagno", false) => queryable.OrderBy(r => r.SectionOutsource.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(r => r.SectionOutsource.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(r => r.SectionOutsource.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(r => r.SectionOutsource.PlantGrade ?? ""),
            ("sendquantity", false) => queryable.OrderBy(r => r.SectionOutsource.SendQuantity ?? 0),
            ("sendquantity", true) => queryable.OrderByDescending(r => r.SectionOutsource.SendQuantity ?? 0),
            ("sendweight", false) => queryable.OrderBy(r => r.SectionOutsource.SendWeight ?? 0),
            ("sendweight", true) => queryable.OrderByDescending(r => r.SectionOutsource.SendWeight ?? 0),
            ("datasource", false) => queryable.OrderBy(r => r.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(r => r.DataSource ?? ""),
            _ => query.IsDescending
                ? queryable.OrderByDescending(r => r.CreatedTime)
                : queryable.OrderBy(r => r.CreatedTime)
        };

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(r => new OutsourceRecoveryDto
            {
                Id = r.Id,
                SectionOutsourceId = r.SectionOutsourceId,
                RecoveryDate = r.RecoveryDate,
                RecoveryQuantity = r.RecoveryQuantity,
                RecoveryWeight = r.RecoveryWeight,
                UnprocessedQuantity = r.UnprocessedQuantity,
                UnprocessedWeight = r.UnprocessedWeight,
                Remark = r.Remark,
                DataSource = r.DataSource,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime,
                ProductionBatchNo = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
                OutsourceVendor = r.SectionOutsource.OutsourceVendor,
                ProcessName = r.SectionOutsource.ProcessName,
                SectionName = r.SectionOutsource.SectionName,
                ManufacturingSpec = r.SectionOutsource.ManufacturingSpec,
                OutsourceSpec = r.SectionOutsource.OutsourceSpec,
                SendQuantity = r.SectionOutsource.SendQuantity,
                SendWeight = r.SectionOutsource.SendWeight,
                TagNo = r.SectionOutsource.TagNo,
                PlantGrade = r.SectionOutsource.PlantGrade
            })
            .ToListAsync();

        return new PagedResult<OutsourceRecoveryDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<OutsourceRecoveryDto> CreateRecoveryAsync(CreateOutsourceRecoveryRequest request)
    {
        var outsource = await _context.SectionOutsources.FindAsync(request.SectionOutsourceId)
            ?? throw new BusinessException("工段委外记录不存在");

        // 已回收重量（不含本次）—— 正常 + 非正常
        var existingWeight = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == request.SectionOutsourceId)
            .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));

        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        ValidateRecovery(outsource, request.RecoveryDate, request.RecoveryWeight, request.UnprocessedWeight,
            existingWeight, overRatio, "", recoveryErrors);
        if (recoveryErrors.Count > 0)
            throw new BusinessException(string.Join("；", recoveryErrors));

        var entity = new OutsourceRecovery
        {
            SectionOutsourceId = request.SectionOutsourceId,
            RecoveryDate = request.RecoveryDate,
            RecoveryQuantity = request.RecoveryQuantity,
            RecoveryWeight = request.RecoveryWeight,
            UnprocessedQuantity = request.UnprocessedQuantity,
            UnprocessedWeight = request.UnprocessedWeight,
            Remark = request.Remark,
            DataSource = request.DataSource ?? "MANUAL"
        };

        _context.OutsourceRecoveries.Add(entity);
        await _context.SaveChangesAsync();

        // 按重量 99% 阈值更新委外状态
        await UpdateOutsourceStatusByWeightAsync(outsource);

        await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);

        _logger.LogInformation("创建委外回收 (SectionOutsourceId={Id})", request.SectionOutsourceId);

        return new OutsourceRecoveryDto
        {
            Id = entity.Id,
            SectionOutsourceId = entity.SectionOutsourceId,
            RecoveryDate = entity.RecoveryDate,
            RecoveryQuantity = entity.RecoveryQuantity,
            RecoveryWeight = entity.RecoveryWeight,
            UnprocessedQuantity = entity.UnprocessedQuantity,
            UnprocessedWeight = entity.UnprocessedWeight,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<List<OutsourceRecoveryDto>> BatchCreateRecoveriesAsync(List<CreateOutsourceRecoveryRequest> requests)
    {
        if (requests.Count == 0)
            return new List<OutsourceRecoveryDto>();

        // 预加载所有涉及的委外记录
        var outsourceIds = requests.Select(r => r.SectionOutsourceId).Distinct().ToList();
        var outsourceLookup = await _context.SectionOutsources
            .Where(s => outsourceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id);

        foreach (var id in outsourceIds)
        {
            if (!outsourceLookup.ContainsKey(id))
                throw new BusinessException($"工段委外记录不存在: {id}");
        }

        // 预查询：已存在的委外回收记录（用于重复校验 + 回收总重量计算）
        var existingRecoveries = await _context.OutsourceRecoveries
            .Where(r => outsourceIds.Contains(r.SectionOutsourceId))
            .ToListAsync();
        // 已回收重量口径 = 正常回收 + 非正常回收（与状态机 1519/1564 行一致，杜绝两处口径漂移）
        var existingWeightByOutsource = existingRecoveries
            .GroupBy(r => r.SectionOutsourceId)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m)));

        // 批量校验
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        // 跟踪本次提交中已累积的回收重量（用于同批次多行累计校验）
        var pendingWeightByOutsource = new Dictionary<int, decimal>();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var outsource = outsourceLookup[request.SectionOutsourceId];

            var rowPrefix = $"第{i + 1}行：";
            var existingWeight = existingWeightByOutsource.GetValueOrDefault(request.SectionOutsourceId, 0m);
            var pendingWeight = pendingWeightByOutsource.GetValueOrDefault(request.SectionOutsourceId, 0m);

            // 1) 日期/重量/负数/早于发出日期/累计超发 —— 与单条创建、更新三路径共用同一规则
            ValidateRecovery(outsource, request.RecoveryDate, request.RecoveryWeight, request.UnprocessedWeight,
                existingWeight + pendingWeight, overRatio, rowPrefix, recoveryErrors);

            // 2) 重复校验：同委外记录 + 同回收日期 → 重复
            var dup = existingRecoveries.Any(r =>
                r.SectionOutsourceId == request.SectionOutsourceId &&
                r.RecoveryDate.Date == request.RecoveryDate.Date);
            if (dup)
                recoveryErrors.Add($"{rowPrefix}该委外记录在 {request.RecoveryDate:yyyy-MM-dd} 已存在回收记录，不能重复创建");

            // 3) 累积本次提交内的重量（正常 + 非正常），供同一委外记录的多行累计校验
            if (request.RecoveryWeight is > 0)
                pendingWeightByOutsource[request.SectionOutsourceId] =
                    pendingWeight + request.RecoveryWeight.Value + (request.UnprocessedWeight ?? 0m);
        }
        if (recoveryErrors.Any())
            throw new BusinessException(string.Join("；", recoveryErrors));

        var entities = new List<OutsourceRecovery>();
        foreach (var request in requests)
        {
            entities.Add(new OutsourceRecovery
            {
                SectionOutsourceId = request.SectionOutsourceId,
                RecoveryDate = request.RecoveryDate,
                RecoveryQuantity = request.RecoveryQuantity,
                RecoveryWeight = request.RecoveryWeight,
                UnprocessedQuantity = request.UnprocessedQuantity,
                UnprocessedWeight = request.UnprocessedWeight,
                Remark = request.Remark,
                DataSource = request.DataSource ?? "MANUAL"
            });
        }

        _context.OutsourceRecoveries.AddRange(entities);
        await _context.SaveChangesAsync();

        // 批量更新委外状态（单次查询 + 单次 SaveChangesAsync）
        var modifiedOutsourceIds = requests.Select(r => r.SectionOutsourceId).Distinct().ToList();
        var affectedOutsources = modifiedOutsourceIds.Select(oid => outsourceLookup[oid]).ToList();
        var batchIds = new HashSet<int>(affectedOutsources.Select(o => o.ProductionBatchId));

        await BatchUpdateOutsourceStatusByWeightAsync(affectedOutsources);

        // 批量刷新跟踪字段
        await _productionRecordService.BatchUpdateBatchTrackingAsync(batchIds);

        _logger.LogInformation("批量创建委外回收 {Count} 条，涉及 {BatchCount} 个批次",
            entities.Count, batchIds.Count);

        return entities.Select(e => new OutsourceRecoveryDto
        {
            Id = e.Id,
            SectionOutsourceId = e.SectionOutsourceId,
            RecoveryDate = e.RecoveryDate,
            RecoveryQuantity = e.RecoveryQuantity,
            RecoveryWeight = e.RecoveryWeight,
            UnprocessedQuantity = e.UnprocessedQuantity,
            UnprocessedWeight = e.UnprocessedWeight,
            Remark = e.Remark,
            DataSource = e.DataSource,
            CreatedTime = e.CreatedTime
        }).ToList();
    }

    public async Task<OutsourceRecoveryDto> UpdateRecoveryAsync(int id, UpdateOutsourceRecoveryRequest request)
    {
        var entity = await _context.OutsourceRecoveries.FindAsync(id)
            ?? throw new BusinessException($"委外回收记录不存在 (Id={id})");
        var outsource = await _context.SectionOutsources.FindAsync(entity.SectionOutsourceId)
            ?? throw new BusinessException($"工段委外记录不存在 (Id={entity.SectionOutsourceId})");

        // 合并后的最终值（request 中 null 表示「不修改」）
        var recoveryDate = request.RecoveryDate ?? entity.RecoveryDate;
        var recoveryWeight = request.RecoveryWeight ?? entity.RecoveryWeight;
        var unprocessedWeight = request.UnprocessedWeight ?? entity.UnprocessedWeight;

        // 其它回收记录的已回收重量（排除本行，避免把自身旧值重复计入）
        var otherWeight = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == entity.SectionOutsourceId && r.Id != id)
            .SumAsync(r => (r.RecoveryWeight ?? 0m) + (r.UnprocessedWeight ?? 0m));

        // 与单条创建、批量创建共用同一套校验规则
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractOverRatio", 1.05m);
        var recoveryErrors = new List<string>();
        ValidateRecovery(outsource, recoveryDate, recoveryWeight, unprocessedWeight,
            otherWeight, overRatio, "", recoveryErrors);
        if (recoveryErrors.Count > 0)
            throw new BusinessException(string.Join("；", recoveryErrors));

        // 同委外记录 + 同回收日期去重（排除本行）
        var dup = await _context.OutsourceRecoveries.AnyAsync(r =>
            r.SectionOutsourceId == entity.SectionOutsourceId &&
            r.Id != id &&
            r.RecoveryDate.Date == recoveryDate.Date);
        if (dup)
            throw new BusinessException($"该委外记录在 {recoveryDate:yyyy-MM-dd} 已存在回收记录，不能重复");

        entity.RecoveryDate = recoveryDate;
        entity.RecoveryQuantity = request.RecoveryQuantity ?? entity.RecoveryQuantity;
        entity.RecoveryWeight = recoveryWeight;
        entity.UnprocessedQuantity = request.UnprocessedQuantity ?? entity.UnprocessedQuantity;
        entity.UnprocessedWeight = unprocessedWeight;
        if (request.Remark != null) entity.Remark = request.Remark;

        await _context.SaveChangesAsync();

        // 重新计算委外状态
        await UpdateOutsourceStatusByWeightAsync(outsource);
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);

        return new OutsourceRecoveryDto
        {
            Id = entity.Id,
            SectionOutsourceId = entity.SectionOutsourceId,
            RecoveryDate = entity.RecoveryDate,
            RecoveryQuantity = entity.RecoveryQuantity,
            RecoveryWeight = entity.RecoveryWeight,
            UnprocessedQuantity = entity.UnprocessedQuantity,
            UnprocessedWeight = entity.UnprocessedWeight,
            Remark = entity.Remark,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task DeleteRecoveryAsync(int id)
    {
        var entity = await _context.OutsourceRecoveries.FindAsync(id)
            ?? throw new BusinessException("委外回收记录不存在");

        var outsourceId = entity.SectionOutsourceId;
        _context.OutsourceRecoveries.Remove(entity);
        await _context.SaveChangesAsync();

        // 重新计算委外状态
        var outsource = await _context.SectionOutsources.FindAsync(outsourceId);
        if (outsource != null)
        {
            await UpdateOutsourceStatusByWeightAsync(outsource);
            await _productionRecordService.RefreshBatchTrackingFieldsAsync(outsource.ProductionBatchId);
        }

        _logger.LogInformation("删除委外回收 (Id={Id})", id);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Include(s => s.OutsourceRecoveries)
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的委外数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var data = items.Select(s => new Dictionary<string, object>
        {
            ["ProductionBatchNo"] = s.ProductionBatch.ProductionBatchNo,
            ["WorkOrderNo"] = s.ProductionBatch.WorkOrderNo ?? "",
            ["SalesOrderNo"] = s.ProductionBatch.SalesOrderNo ?? "",
            ["ProcessName"] = ProcessDisplayText(s.ProcessName, processNameMap),
            ["ManufacturingSpec"] = s.ManufacturingSpec ?? "",
            ["SectionName"] = SectionDisplayText(s.SectionName, sectionNameMap),
            ["SequenceNumber"] = s.SequenceNumber,
            ["OutsourceVendor"] = s.OutsourceVendor,
            ["IsInternal"] = s.IsInternal ? "是" : "否",
            ["SendOutDate"] = s.SendOutDate.ToString("yyyy-MM-dd"),
            ["SendQuantity"] = (object)(s.SendQuantity ?? (object?)DBNull.Value)!,
            ["SendWeight"] = (object)(s.SendWeight ?? (object?)DBNull.Value)!,
            ["PricingUnit"] = s.PricingUnit.HasValue ? EnumHelper.GetDisplayName(s.PricingUnit.Value) : "",
            ["UnitPrice"] = (object)(s.UnitPrice ?? (object?)DBNull.Value)!,
            ["TotalAmount"] = (object)(s.TotalAmount ?? (object?)DBNull.Value)!,
            ["Status"] = EnumHelper.GetDisplayName(s.Status),
            ["TagNo"] = s.TagNo ?? "",
            ["PlantGrade"] = s.PlantGrade ?? "",
            ["OutsourceSpec"] = s.OutsourceSpec ?? "",
            ["ExpectedReturnDate"] = s.ExpectedReturnDate?.ToString("yyyy-MM-dd") ?? "",
            ["IsUrgent"] = s.IsUrgent ? "是" : "否",
            ["Remark"] = s.Remark ?? "",
            ["ProductStatus"] = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, s.ProductStatus) ?? "在制",
            ["TotalRecoveredQuantity"] = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity) ?? 0,
            ["TotalRecoveredWeight"] = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight) ?? 0,
            ["TotalUnprocessedQuantity"] = s.OutsourceRecoveries.Sum(r => r.UnprocessedQuantity) ?? 0,
            ["TotalUnprocessedWeight"] = s.OutsourceRecoveries.Sum(r => r.UnprocessedWeight) ?? 0,
            ["ActualRecoveryDate"] = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate)?.ToString("yyyy-MM-dd") ?? "",
            ["RecoveryRemark"] = s.OutsourceRecoveries
                .OrderByDescending(r => r.RecoveryDate)
                .Select(r => r.Remark)
                .FirstOrDefault() ?? "",
            ["DataSource"] = s.DataSource ?? "",
            ["UpdatedTime"] = s.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("工段委外列表", data, columns);
    }

    public async Task<byte[]> PrintRecoveryBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await _context.OutsourceRecoveries
            .AsNoTracking()
            .Include(r => r.SectionOutsource)
                .ThenInclude(s => s.ProductionBatch)
            .Where(r => ids.Contains(r.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的回收数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var data = items.Select(r => new Dictionary<string, object>
        {
            ["RecoveryDate"] = r.RecoveryDate.ToString("yyyy-MM-dd"),
            ["ProductionBatchNo"] = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
            ["OutsourceVendor"] = r.SectionOutsource.OutsourceVendor,
            ["ProcessName"] = ProcessDisplayText(r.SectionOutsource.ProcessName, processNameMap),
            ["SectionName"] = SectionDisplayText(r.SectionOutsource.SectionName, sectionNameMap),
            ["ManufacturingSpec"] = r.SectionOutsource.ManufacturingSpec ?? "",
            ["OutsourceSpec"] = r.SectionOutsource.OutsourceSpec ?? "",
            ["SendQuantity"] = r.SectionOutsource.SendQuantity ?? 0,
            ["SendWeight"] = r.SectionOutsource.SendWeight ?? 0,
            ["TagNo"] = r.SectionOutsource.TagNo ?? "",
            ["PlantGrade"] = r.SectionOutsource.PlantGrade ?? "",
            ["RecoveryQuantity"] = r.RecoveryQuantity ?? 0,
            ["RecoveryWeight"] = r.RecoveryWeight ?? 0,
            ["UnprocessedQuantity"] = r.UnprocessedQuantity ?? 0,
            ["UnprocessedWeight"] = r.UnprocessedWeight ?? 0,
            ["Remark"] = r.Remark ?? "",
            ["DataSource"] = r.DataSource ?? "",
            ["UpdatedTime"] = r.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("委外回收列表", data, columns);
    }

    /// <summary>工段 Key/中文 → 打印显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>生产模式 Key/中文 → 打印显示中文（配置表优先，ProcessKeys 兜底）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    // IMemoryCache 由构造函数注入，用于 GetFilterContexts 缓存

    public async Task<Dictionary<string, List<string>>> GetOutsourceRecoveryFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SectionOutsourceRecoveryFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var results = await _context.OutsourceRecoveries
                .AsNoTracking()
                .Include(r => r.SectionOutsource)
                    .ThenInclude(s => s.ProductionBatch)
                .Select(r => new
                {
                    r.RecoveryDate,
                    r.UpdatedTime,
                    ProductionBatchNo = r.SectionOutsource.ProductionBatch.ProductionBatchNo,
                    r.SectionOutsource.OutsourceVendor,
                    r.SectionOutsource.ProcessName,
                    r.SectionOutsource.SectionName,
                    ManufacturingSpec = r.SectionOutsource.ManufacturingSpec,
                    OutsourceSpec = r.SectionOutsource.OutsourceSpec,
                    r.SectionOutsource.TagNo,
                    r.SectionOutsource.PlantGrade,
                    r.Remark,
                    r.DataSource
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceVendor"] = results.Select(x => x.OutsourceVendor).Distinct().OrderBy(x => x).ToList(),
                ["ProcessName"] = results.Select(x => x.ProcessName).Distinct().OrderBy(x => x).ToList(),
                ["SectionName"] = results.Select(x => x.SectionName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Where(x => x.ManufacturingSpec != null).Select(x => x.ManufacturingSpec!).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceSpec"] = results.Where(x => x.OutsourceSpec != null).Select(x => x.OutsourceSpec!).Distinct().OrderBy(x => x).ToList()!,
                ["TagNo"] = results.Where(x => x.TagNo != null).Select(x => x.TagNo!).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Where(x => x.PlantGrade != null).Select(x => x.PlantGrade!).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList()!,
                ["RecoveryDate"] = results.Select(x => x.RecoveryDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = results.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["DataSource"] = results.Where(x => x.DataSource != null).Select(x => x.DataSource!).Distinct().OrderBy(x => x).ToList()!,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// 获取工段委外发出筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SectionOutsourceFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var query = _context.SectionOutsources
                .AsNoTracking()
                .Include(s => s.ProductionBatch)
                .Include(s => s.OutsourceRecoveries);

            // 注意：枚举列（Status）不在此处返回，
            // 由前端 EnumOptions fallback 直接提供带中文 Display 的选项，避免映射丢失。
            var results = await query.Select(s => new
            {
                s.ProductionBatch.ProductionBatchNo,
                s.ProductionBatch.WorkOrderNo,
                s.ProductionBatch.SalesOrderNo,
                s.ProcessName,
                s.ManufacturingSpec,
                s.SectionName,
                s.OutsourceVendor,
                s.TagNo,
                s.PlantGrade,
                s.OutsourceSpec,
                s.ProductStatus,
                s.Remark,
                s.SendOutDate,
                s.ExpectedReturnDate,
                s.DataSource,
                ActualRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate),
                RecoveryRemark = s.OutsourceRecoveries
                    .Where(r => r.Remark != null)
                    .Select(r => r.Remark)
                    .FirstOrDefault()
            }).ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SalesOrderNo"] = results.Select(x => x.SalesOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProcessName"] = results.Select(x => x.ProcessName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Select(x => x.ManufacturingSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SectionName"] = results.Select(x => x.SectionName).Distinct().OrderBy(x => x).ToList(),
                ["OutsourceVendor"] = results.Select(x => x.OutsourceVendor).Distinct().OrderBy(x => x).ToList(),
                ["TagNo"] = results.Select(x => x.TagNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["OutsourceSpec"] = results.Select(x => x.OutsourceSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProductStatus"] = results.Where(x => x.ProductStatus != null).Select(x => x.ProductStatus!).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Select(x => x.Remark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SendOutDate"] = results.Select(x => x.SendOutDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["DataSource"] = results.Select(x => x.DataSource).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ExpectedReturnDate"] = results.Where(x => x.ExpectedReturnDate.HasValue)
                    .Select(x => x.ExpectedReturnDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ActualRecoveryDate"] = results.Where(x => x.ActualRecoveryDate.HasValue)
                    .Select(x => x.ActualRecoveryDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["RecoveryRemark"] = results
                    .Select(x => x.RecoveryRemark)
                    .Where(x => x != null)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList()!,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 辅助方法 ==========

    private static SectionOutsourceDto ToDto(SectionOutsource entity, string batchNo)
    {
        return new SectionOutsourceDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProductionBatchNo = batchNo,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            OutsourceVendor = entity.OutsourceVendor,
            SendOutDate = entity.SendOutDate,
            SendQuantity = entity.SendQuantity,
            SendWeight = entity.SendWeight,
            PricingUnit = entity.PricingUnit,
            UnitPrice = entity.UnitPrice,
            TotalAmount = entity.TotalAmount,
            IsInternal = entity.IsInternal,
            Status = entity.Status,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            OutsourceSpec = entity.OutsourceSpec,
            ExpectedReturnDate = entity.ExpectedReturnDate,
            IsUrgent = entity.IsUrgent,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            ProductStatus = entity.ProductStatus,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>
    /// 批量按重量判定状态：单次查询全部合计 + 单次 SaveChangesAsync
    /// </summary>
    private async Task BatchUpdateOutsourceStatusByWeightAsync(List<SectionOutsource> outsources)
    {
        if (outsources.Count == 0) return;

        var ids = outsources.Select(o => o.Id).ToList();
        var totalsDict = await _context.OutsourceRecoveries
            .Where(r => ids.Contains(r.SectionOutsourceId))
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                TotalWeight = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .ToDictionaryAsync(g => g.SectionOutsourceId, g => g.TotalWeight);

        var outsourceRecoveryRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.95m);
        var anyChange = false;
        foreach (var outsource in outsources)
        {
            // 厂内虚拟发外同样跑状态机：未回收保持「略」，回收达阈值 →「已回收」
            var totalRecoveredWeight = totalsDict.GetValueOrDefault(outsource.Id, 0m);
            var sendWeight = outsource.SendWeight ?? 0m;
            var threshold = sendWeight * outsourceRecoveryRatio;

            // 发出重量必须 > 0 才可判定完成（否则阈值退化为 0 → 恒真）
            var isCompleted = sendWeight > 0 && totalRecoveredWeight >= threshold;

            if (isCompleted && outsource.Status != SectionOutsourceStatus.Recovered)
            {
                outsource.Status = SectionOutsourceStatus.Recovered;
                anyChange = true;
                _logger.LogInformation("工段委外 (Id={Id}) 批量回收完成，状态→已回收", outsource.Id);
            }
            else if (!isCompleted
                && outsource.Status != SectionOutsourceStatus.Virtual
                && outsource.Status != SectionOutsourceStatus.PendingRecovery)
            {
                outsource.Status = SectionOutsourceStatus.PendingRecovery;
                anyChange = true;
            }
        }

        if (anyChange)
            await _context.SaveChangesAsync();
    }

    /// <summary>
    /// 回收记录业务校验（单条创建 / 批量创建 / 更新三路径共用，杜绝口径漂移）。
    /// existingWeight 由调用方提供「不含本次」的已回收重量合计（正常 + 非正常）；
    /// 批量路径用它累计本次提交内同一委外记录的多行，避免逐行查库。
    /// overRatio = 累计回收相对发出重量的超额上限（SubcontractOverRatio，默认 105%）：
    /// 表面带油与磅差会让回收重量略高于发出重量，故上限按发出重量放大，而非严格等于发出重量。
    /// </summary>
    private static void ValidateRecovery(
        SectionOutsource outsource,
        DateTime recoveryDate,
        decimal? recoveryWeight,
        decimal? unprocessedWeight,
        decimal existingWeight,
        decimal overRatio,
        string rowPrefix,
        ICollection<string> errors)
    {
        if (recoveryDate == default)
            errors.Add($"{rowPrefix}回收日期不能为空");

        // 结清判据（OutsourceRecoveryRatio 默认 95%）依赖回收重量；厂内虚拟发外允许登记回收，仅作进度证据
        if (!recoveryWeight.HasValue || recoveryWeight.Value <= 0)
            errors.Add($"{rowPrefix}回收重量必填且必须大于 0");

        if (unprocessedWeight.HasValue && unprocessedWeight.Value < 0)
            errors.Add($"{rowPrefix}非正常回收重量不能为负数");

        // 回收日期不能早于发出日期
        if (recoveryDate != default && recoveryDate.Date < outsource.SendOutDate.Date)
            errors.Add($"{rowPrefix}回收日期({recoveryDate:yyyy-MM-dd})不能早于发出日期({outsource.SendOutDate:yyyy-MM-dd})");

        // 累计回收总重量（正常 + 非正常，含本次）不能大于发出重量 × 超额上限（默认 105%）
        if (recoveryWeight.HasValue && outsource.SendWeight.HasValue && outsource.SendWeight.Value > 0)
        {
            var totalWeight = existingWeight + recoveryWeight.Value + (unprocessedWeight ?? 0m);
            var maxWeight = outsource.SendWeight.Value * overRatio;
            if (totalWeight > maxWeight)
                errors.Add($"{rowPrefix}回收总重量({totalWeight})不能大于发出重量({outsource.SendWeight})的 {overRatio:P0} 上限({maxWeight:0.#})");
        }
    }

    /// <summary>
    /// 按重量判定：正常回收重量 + 非正常回收重量 >= 发出重量 × OutsourceRecoveryRatio（默认 0.95）时标记为"已回收"
    /// </summary>
    private async Task UpdateOutsourceStatusByWeightAsync(SectionOutsource outsource)
    {
        var totals = await _context.OutsourceRecoveries
            .Where(r => r.SectionOutsourceId == outsource.Id)
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                TotalWeight = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .FirstOrDefaultAsync();

        var outsourceRecoveryRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.95m);
        var totalRecoveredWeight = totals?.TotalWeight ?? 0m;
        var sendWeight = outsource.SendWeight ?? 0m;
        var threshold = sendWeight * outsourceRecoveryRatio;

        // 发出重量必须 > 0 才可判定完成（否则阈值退化为 0 → 恒真）
        var isCompleted = sendWeight > 0 && totalRecoveredWeight >= threshold;

        if (isCompleted && outsource.Status != SectionOutsourceStatus.Recovered)
        {
            outsource.Status = SectionOutsourceStatus.Recovered;
            _context.SectionOutsources.Update(outsource);
            await _context.SaveChangesAsync();
            _logger.LogInformation("工段委外 (Id={Id}) 回收完成，状态→已回收", outsource.Id);
        }
        else if (!isCompleted
            && outsource.Status != SectionOutsourceStatus.Virtual
            && outsource.Status != SectionOutsourceStatus.PendingRecovery)
        {
            // 厂内虚拟发外未回收保持「略」，不降级为「待回收」
            outsource.Status = SectionOutsourceStatus.PendingRecovery;
            _context.SectionOutsources.Update(outsource);
            await _context.SaveChangesAsync();
        }
    }

    // ========== 委外单位档案解析（厂内判定 = 档案 IsWorkshop）==========

    /// <summary>全量加载委外单位档案（小表，供解析厂内/计价）</summary>
    private async Task<List<OutsourceVendorProfile>> LoadVendorProfilesAsync()
        => await _context.OutsourceVendorProfiles
            .AsNoTracking()
            .ToListAsync();

    /// <summary>
    /// 去油/酸洗：特殊工段，一个工段步骤有「本厂入缸出缸」与「委外发出回收」两种执行形态，二选一。
    /// </summary>
    private static bool IsPicklingSectionName(string? sectionName)
        => sectionName == SectionKeys.Degrease || sectionName == SectionKeys.Pickle;

    /// <summary>按 (单位名 × 工段) 解析档案（大小写不敏感）；未命中返回 null</summary>
    private static OutsourceVendorProfile? ResolveProfile(
        List<OutsourceVendorProfile> profiles, string vendorName, string sectionName)
        => profiles.FirstOrDefault(p =>
            string.Equals(p.VendorName, vendorName.Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.SectionName, sectionName, StringComparison.OrdinalIgnoreCase));

    // ========== 按批次查询待回收记录 ==========

    public async Task<List<SectionOutsourceDto>> GetPendingByBatchAsync(string batchNo, string sectionName)
    {
        return await _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.ProductionBatch)
            .Where(s => s.ProductionBatch.ProductionBatchNo == batchNo
                && s.Status != SectionOutsourceStatus.Recovered
                && s.SectionName == sectionName)
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                PricingUnit = s.PricingUnit,
                UnitPrice = s.UnitPrice,
                TotalAmount = s.TotalAmount,
                IsInternal = s.IsInternal,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                DataSource = s.DataSource,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                ProductStatus = s.ProductStatus,
            })
            .ToListAsync();
    }

    // ========== 月度委外数据汇总 + 厂内单位 ==========

    /// <summary>
    /// 月度委外数据汇总（不含厂内单位）：发/回/退按 (委外单位 × 工段) 按月聚合本年 1月~12月；
    /// 每行另加「现在产」= 当前未回收（回收+退回未达发出×OutsourceRecoveryRatio，默认 0.95）的非厂内发出记录发出重量，与发出年度无关的实时存量。
    /// 工段归行按生产记录「月度生产量数据」表全工段样式（ProductionSummaryHelper.ResolveAllSectionTabName）；
    /// 行 =（委外单位 × 工段）组合 + 合计行，整行全 0（12 月发/回/退全 0 且现在产 0）隐藏；
    /// 排序 = 单位总重量（发+回+退）降序分组，组内按工段规范序（同单位相邻，供前端合并单元格）。
    /// </summary>
    public async Task<List<SectionOutsourceMonthlyRowDto>> GetMonthlyOutsourceAsync()
    {
        var year = DateTime.Today.Year;
        var start = new DateTime(year, 1, 1);
        var end = start.AddYears(1);

        // ===== 1. 加载 [本年1月1日, 次年1月1日) 窗口内发出（非厂内） =====
        var outsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => !s.IsInternal && s.SendOutDate >= start && s.SendOutDate < end)
            .Select(s => new { s.OutsourceVendor, s.ProcessName, s.SectionName, s.SendOutDate, s.SendWeight })
            .ToListAsync();

        // ===== 2. 加载窗口内回收（经导航拿单位/工段/生产模式，排除厂内） =====
        var recoveries = await _context.OutsourceRecoveries
            .AsNoTracking()
            .Where(o => !o.SectionOutsource.IsInternal && o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.SectionOutsource.OutsourceVendor,
                o.SectionOutsource.ProcessName,
                o.SectionOutsource.SectionName,
                o.RecoveryDate,
                o.RecoveryWeight,
                o.UnprocessedWeight
            })
            .ToListAsync();

        // ===== 3. 按 (委外单位, 工段Tab) 归行聚合，月份索引 = date.Month - 1 =====
        var rows = new Dictionary<string, SectionOutsourceMonthlyRowDto>(StringComparer.OrdinalIgnoreCase);
        var monthValues = () => Enumerable.Range(0, 12).Select(_ => new SectionOutsourceMonthValueDto()).ToList();

        void Accumulate(string vendor, string tab, DateTime date, decimal send, decimal recover, decimal unprocessed)
        {
            var key = vendor + "|" + tab;
            if (!rows.TryGetValue(key, out var row))
            {
                row = new SectionOutsourceMonthlyRowDto
                {
                    OutsourceVendor = vendor,
                    SectionName = tab,
                    Months = monthValues()
                };
                rows[key] = row;
            }
            var m = row.Months[date.Month - 1];
            m.Send += send;
            m.Recover += recover;
            m.Unprocessed += unprocessed;
        }

        void AccumulateNowInProduction(string vendor, string tab, decimal weight)
        {
            var key = vendor + "|" + tab;
            if (!rows.TryGetValue(key, out var row))
            {
                row = new SectionOutsourceMonthlyRowDto
                {
                    OutsourceVendor = vendor,
                    SectionName = tab,
                    Months = monthValues()
                };
                rows[key] = row;
            }
            row.NowInProduction += weight;
        }

        foreach (var o in outsources)
        {
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(o.ProcessName, o.SectionName);
            if (tab == null) continue;   // 无对应工段行丢弃（同生产记录月度表）
            Accumulate(o.OutsourceVendor, tab, o.SendOutDate, o.SendWeight ?? 0m, 0m, 0m);
        }

        foreach (var o in recoveries)
        {
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(o.ProcessName, o.SectionName);
            if (tab == null) continue;
            Accumulate(o.OutsourceVendor, tab, o.RecoveryDate, 0m, o.RecoveryWeight ?? 0m, o.UnprocessedWeight ?? 0m);
        }

        // ===== 3.5 「现在产」= 当前未回收的非厂内发出记录发出重量（回收+退回未达发出×OutsourceRecoveryRatio），与发出年度无关 =====
        var nowOutsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => !s.IsInternal && s.SendWeight.HasValue && s.SendWeight.Value > 0)
            .Select(s => new { s.Id, s.OutsourceVendor, s.ProcessName, s.SectionName, s.SendWeight })
            .ToListAsync();
        var nowRecoveryTotals = (await _context.OutsourceRecoveries
            .AsNoTracking()
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                Total = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .ToListAsync())
            .ToDictionary(x => x.SectionOutsourceId, x => x.Total);
        var recoveryRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.95m);
        foreach (var o in nowOutsources)
        {
            var recovered = nowRecoveryTotals.GetValueOrDefault(o.Id, 0m);
            if (o.SendWeight.HasValue && recovered >= o.SendWeight.Value * recoveryRatio) continue;   // 已回收完不计入
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(o.ProcessName, o.SectionName);
            if (tab == null) continue;
            AccumulateNowInProduction(o.OutsourceVendor, tab, o.SendWeight ?? 0m);
        }

        // ===== 4. 合计列 + 整行全 0 隐藏 =====
        var result = new List<SectionOutsourceMonthlyRowDto>();
        foreach (var row in rows.Values)
        {
            row.TotalSend = row.Months.Sum(m => m.Send);
            row.TotalRecover = row.Months.Sum(m => m.Recover);
            row.TotalUnprocessed = row.Months.Sum(m => m.Unprocessed);
            if (row.TotalSend <= 0 && row.TotalRecover <= 0 && row.TotalUnprocessed <= 0 && row.NowInProduction <= 0) continue;
            result.Add(row);
        }

        // ===== 5. 排序：单位总重量降序分组，组内工段规范序（同单位相邻） =====
        result = result
            .GroupBy(r => r.OutsourceVendor, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(r => r.TotalSend + r.TotalRecover + r.TotalUnprocessed))
            .SelectMany(g => g.OrderBy(r => ProductionSummaryHelper.SectionTabIndex(r.SectionName)))
            .ToList();

        // ===== 6. 末尾「合计」行（各月发/回/退合计 + 三 Total 合计） =====
        var totalRow = new SectionOutsourceMonthlyRowDto
        {
            OutsourceVendor = "合计",
            SectionName = "合计",
            Months = Enumerable.Range(0, 12).Select(i => new SectionOutsourceMonthValueDto
            {
                Send = result.Sum(r => r.Months[i].Send),
                Recover = result.Sum(r => r.Months[i].Recover),
                Unprocessed = result.Sum(r => r.Months[i].Unprocessed)
            }).ToList()
        };
        totalRow.TotalSend = result.Sum(r => r.TotalSend);
        totalRow.TotalRecover = result.Sum(r => r.TotalRecover);
        totalRow.TotalUnprocessed = result.Sum(r => r.TotalUnprocessed);
        totalRow.NowInProduction = result.Sum(r => r.NowInProduction);
        result.Add(totalRow);

        return result;
    }

    /// <summary>
    /// 获取厂内单位集合（IsInternal=true 的委外单位，用于「实时委外在产」/「月度委外数据」过滤厂内行）
    /// </summary>
    public async Task<List<string>> GetInternalVendorsAsync()
    {
        return await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => s.IsInternal)
            .Select(s => s.OutsourceVendor)
            .Distinct()
            .OrderBy(v => v)
            .ToListAsync();
    }
}
