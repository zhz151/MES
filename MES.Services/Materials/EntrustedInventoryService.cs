using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Materials;

/// <summary>
/// 对外加工库台账服务：独立台账表（<see cref="EntrustedInventoryBatch"/>），
/// <see cref="EntrustedInventoryStage"/> 区分来料区/成品区，出库记录落 <see cref="EntrustedOutboundRecord"/>。
/// 来料/成品绑对外加工单（OrderNo + Sequence）对账；成品交付回写对外加工单状态。
/// </summary>
public class EntrustedInventoryService : IEntrustedInventoryService
{
    private readonly AppDbContext _context;
    private readonly IProductionRecordService _productionRecordService;
    private readonly INumberingRuleConfigService? _numberingRuleService;

    public EntrustedInventoryService(AppDbContext context, IProductionRecordService productionRecordService,
        INumberingRuleConfigService? numberingRuleService = null)
    {
        _context = context;
        _productionRecordService = productionRecordService;
        _numberingRuleService = numberingRuleService;
    }

    // ==================== 查询 ====================

    public async Task<PagedResult<EntrustedInventoryDto>> GetPagedAsync(EntrustedInventoryQueryParams query)
    {
        var queryable = _context.EntrustedInventoryBatches.AsNoTracking().AsQueryable();

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.EntrustedBatchNo.Contains(kw) ||
                s.OrderNo.Contains(kw) ||
                (s.CustomerName != null && s.CustomerName.Contains(kw)) ||
                (s.StandardGrade != null && s.StandardGrade.Contains(kw)) ||
                (s.PlantGrade != null && s.PlantGrade.Contains(kw)) ||
                s.Specification.Contains(kw) ||
                (s.ProcessingBatchNo != null && s.ProcessingBatchNo.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)));
        }

        if (!string.IsNullOrEmpty(query.Stage) && Enum.TryParse<EntrustedInventoryStage>(query.Stage, out var parsedStage))
        {
            queryable = queryable.Where(s => s.Stage == parsedStage);
        }

        if (query.CustomerId.HasValue && query.CustomerId.Value > 0)
        {
            var customerId = query.CustomerId.Value;
            queryable = queryable.Where(s => s.CustomerId == customerId);
        }

        if (!string.IsNullOrEmpty(query.OrderNo))
        {
            var orderNo = query.OrderNo;
            queryable = queryable.Where(s => s.OrderNo == orderNo);
        }

        if (!string.IsNullOrEmpty(query.ProcessingBatchNo))
        {
            var batchNo = query.ProcessingBatchNo;
            queryable = queryable.Where(s => s.ProcessingBatchNo == batchNo);
        }

        if (query.HasRemaining == true)
        {
            queryable = queryable.Where(s => s.RemainingQuantity > 0 || s.RemainingWeight > 0m);
        }

        if (query.InboundDateFrom.HasValue)
        {
            var from = query.InboundDateFrom.Value.Date;
            queryable = queryable.Where(s => s.InboundDate >= from);
        }
        if (query.InboundDateTo.HasValue)
        {
            var to = query.InboundDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.InboundDate < to);
        }

        // 加工单号列：FullOrderNo 是 DTO 计算属性（OrderNo-Sequence），ApplyFilters 按属性名反射
        // 找不到该属性会静默跳过。此处先翻译为 OrderNo + Sequence 谓词，再从筛选集中剔除。
        var activeFilters = query.Filters;
        if (activeFilters is { Count: > 0 })
        {
            var fullOrderValues = activeFilters
                .Where(f => string.Equals(f.Field, "FullOrderNo", StringComparison.OrdinalIgnoreCase))
                .SelectMany(f => f.Values ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();
            if (fullOrderValues.Count > 0)
            {
                queryable = queryable.Where(BuildFullOrderNoFilter(fullOrderValues));
                activeFilters = activeFilters
                    .Where(f => !string.Equals(f.Field, "FullOrderNo", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
        }

        queryable = queryable.ApplyFilters(activeFilters);

        if (string.IsNullOrEmpty(query.SortBy) || string.Equals(query.SortBy, "CreatedTime", StringComparison.OrdinalIgnoreCase))
        {
            queryable = query.IsDescending
                ? queryable.OrderByDescending(s => s.InboundDate).ThenByDescending(s => s.Id)
                : queryable.OrderBy(s => s.InboundDate).ThenBy(s => s.Id);
        }
        else
        {
            queryable = queryable.ApplySort(query.SortBy, query.IsDescending);
        }

        var totalCount = await queryable.CountAsync();
        var entities = await queryable.Skip(query.Skip).Take(query.PageSize).ToListAsync();

        return new PagedResult<EntrustedInventoryDto>
        {
            Items = entities.Select(ToDto).ToList(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 构造「加工单号」列筛选表达式。FullOrderNo 为 DTO 计算属性（{OrderNo}-{Sequence:D2}），
    /// 反射式 ApplyFilters 无法识别，故翻译为实体谓词：
    /// 完整「单号-项次」→ OrderNo==前缀 且 Sequence==项次；非完整 → OrderNo 包含匹配。
    /// 所有条件共享同一 ParameterExpression，用 OrElse 组合（EF 可翻译）。
    /// </summary>
    private static Expression<Func<EntrustedInventoryBatch, bool>> BuildFullOrderNoFilter(List<string> values)
    {
        var p = Expression.Parameter(typeof(EntrustedInventoryBatch), "s");
        var orderNoProp = Expression.Property(p, nameof(EntrustedInventoryBatch.OrderNo));
        var seqProp = Expression.Property(p, nameof(EntrustedInventoryBatch.Sequence));

        Expression? body = null;
        foreach (var raw in values)
        {
            var v = raw.Trim();
            if (v.Length == 0) continue;

            var dash = v.LastIndexOf('-');
            Expression cond;
            if (dash > 0 && int.TryParse(v[(dash + 1)..], out var seq))
            {
                var orderNo = v[..dash];
                cond = Expression.AndAlso(
                    Expression.Equal(orderNoProp, Expression.Constant(orderNo)),
                    Expression.Equal(seqProp, Expression.Constant(seq)));
            }
            else
            {
                var contains = Expression.Call(
                    orderNoProp,
                    typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!,
                    Expression.Constant(v));
                cond = contains;
            }

            body = body == null ? cond : Expression.OrElse(body, cond);
        }

        body ??= Expression.Constant(false);
        return Expression.Lambda<Func<EntrustedInventoryBatch, bool>>(body, p);
    }

    public async Task<List<AvailableEntrustedRawIssueDto>> GetAvailableRawIssuesAsync(string? orderNo = null, int? sequence = null)
    {
        // 两段式：候选 = 来料区「对外料投产」出库记录，且尚未被任何生产批次投料明细引用（整笔一对一）
        var queryable = from r in _context.EntrustedOutboundRecords.AsNoTracking()
                        join b in _context.EntrustedInventoryBatches.AsNoTracking() on r.EntrustedInventoryBatchId equals b.Id
                        where r.OutboundType == EntrustedOutboundType.RawIssue
                              && b.Stage == EntrustedInventoryStage.Raw
                              && !_context.ProductionBatchInventories.Any(p => p.EntrustedOutboundRecordId == r.Id)
                        select new { r, b };

        if (!string.IsNullOrWhiteSpace(orderNo))
        {
            var no = orderNo;
            queryable = queryable.Where(x => x.b.OrderNo == no);
        }
        if (sequence.HasValue && sequence.Value > 0)
        {
            var seq = sequence.Value;
            queryable = queryable.Where(x => x.b.Sequence == seq);
        }

        var rows = await queryable
            .OrderBy(x => x.r.OutboundDate).ThenBy(x => x.r.Id)
            .Select(x => new
            {
                OutboundRecordId = x.r.Id,
                EntrustedInventoryBatchId = x.b.Id,
                x.r.OutboundDate,
                x.r.OutboundQuantity,
                x.r.OutboundWeight,
                x.b.EntrustedBatchNo,
                x.b.OrderNo,
                x.b.Sequence,
                x.b.CustomerName,
                x.b.MaterialForm,
                x.b.PlantGrade,
                x.b.Specification
            })
            .ToListAsync();

        return rows.Select(x => new AvailableEntrustedRawIssueDto
        {
            OutboundRecordId = x.OutboundRecordId,
            EntrustedInventoryBatchId = x.EntrustedInventoryBatchId,
            EntrustedBatchNo = x.EntrustedBatchNo,
            FullOrderNo = $"{x.OrderNo}-{x.Sequence:D2}",
            CustomerName = x.CustomerName,
            MaterialForm = x.MaterialForm,
            PlantGrade = x.PlantGrade,
            Specification = x.Specification,
            OutboundDate = x.OutboundDate,
            OutboundQuantity = x.OutboundQuantity,
            OutboundWeight = x.OutboundWeight
        }).ToList();
    }

    public async Task<PagedResult<EntrustedOutboundRecordDto>> GetOutboundPagedAsync(EntrustedOutboundQueryParams query)
    {
        var joined = from r in _context.EntrustedOutboundRecords.AsNoTracking()
                     join b in _context.EntrustedInventoryBatches.AsNoTracking() on r.EntrustedInventoryBatchId equals b.Id
                     select new { r, b };

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            joined = joined.Where(x =>
                x.b.EntrustedBatchNo.Contains(kw) ||
                x.b.OrderNo.Contains(kw) ||
                (x.b.ProcessingBatchNo != null && x.b.ProcessingBatchNo.Contains(kw)) ||
                (x.r.OperatorName != null && x.r.OperatorName.Contains(kw)) ||
                (x.r.Remark != null && x.r.Remark.Contains(kw)));
        }

        if (!string.IsNullOrEmpty(query.Stage) && Enum.TryParse<EntrustedInventoryStage>(query.Stage, out var parsedStage))
            joined = joined.Where(x => x.b.Stage == parsedStage);

        if (!string.IsNullOrEmpty(query.OutboundType) && Enum.TryParse<EntrustedOutboundType>(query.OutboundType, out var parsedType))
            joined = joined.Where(x => x.r.OutboundType == parsedType);

        if (!string.IsNullOrEmpty(query.OrderNo))
        {
            var orderNo = query.OrderNo;
            joined = joined.Where(x => x.b.OrderNo == orderNo);
        }

        if (query.OutboundDateFrom.HasValue)
        {
            var from = query.OutboundDateFrom.Value.Date;
            joined = joined.Where(x => x.r.OutboundDate >= from);
        }
        if (query.OutboundDateTo.HasValue)
        {
            var to = query.OutboundDateTo.Value.Date.AddDays(1);
            joined = joined.Where(x => x.r.OutboundDate < to);
        }

        // 每列独立筛选（仅支持实体映射列；加工单号为 DTO 计算列，走关键字搜索）
        if (query.Filters is { Count: > 0 })
        {
            foreach (var f in query.Filters)
            {
                if (f.Values is not { Count: > 0 }) continue;
                var vals = f.Values;
                switch (f.Field)
                {
                    case "EntrustedBatchNo":
                        joined = joined.Where(x => vals.Contains(x.b.EntrustedBatchNo));
                        break;
                    case "ProcessingBatchNo":
                        joined = joined.Where(x => x.b.ProcessingBatchNo != null && vals.Contains(x.b.ProcessingBatchNo));
                        break;
                    case "CustomerName":
                        joined = joined.Where(x => x.b.CustomerName != null && vals.Contains(x.b.CustomerName));
                        break;
                    case "StandardGrade":
                        joined = joined.Where(x => x.b.StandardGrade != null && vals.Contains(x.b.StandardGrade));
                        break;
                    case "Specification":
                        joined = joined.Where(x => vals.Contains(x.b.Specification));
                        break;
                    case "InboundType":
                        var inTypes = vals
                            .Select(v => Enum.TryParse<EntrustedInboundType>(v, true, out var t) ? (EntrustedInboundType?)t : null)
                            .Where(t => t.HasValue).Select(t => t!.Value).ToList();
                        if (inTypes.Count > 0)
                            joined = joined.Where(x => x.b.InboundType.HasValue && inTypes.Contains(x.b.InboundType.Value));
                        break;
                    case "MaterialForm":
                        var forms = vals
                            .Select(v => Enum.TryParse<MaterialForm>(v, true, out var t) ? (MaterialForm?)t : null)
                            .Where(t => t.HasValue).Select(t => t!.Value).ToList();
                        if (forms.Count > 0)
                            joined = joined.Where(x => forms.Contains(x.b.MaterialForm));
                        break;
                    case "ManufacturingStatus":
                        var states = vals
                            .Select(v => Enum.TryParse<DeliveryState>(v, true, out var t) ? (DeliveryState?)t : null)
                            .Where(t => t.HasValue).Select(t => t!.Value).ToList();
                        if (states.Count > 0)
                            joined = joined.Where(x => x.b.ManufacturingStatus.HasValue && states.Contains(x.b.ManufacturingStatus.Value));
                        break;
                    case "OutboundType":
                        var types = vals
                            .Select(v => Enum.TryParse<EntrustedOutboundType>(v, true, out var t) ? (EntrustedOutboundType?)t : null)
                            .Where(t => t.HasValue).Select(t => t!.Value).ToList();
                        if (types.Count > 0)
                            joined = joined.Where(x => types.Contains(x.r.OutboundType));
                        break;
                    case "OperatorName":
                        joined = joined.Where(x => x.r.OperatorName != null && vals.Contains(x.r.OperatorName));
                        break;
                    case "Remark":
                        joined = joined.Where(x => x.r.Remark != null && vals.Contains(x.r.Remark));
                        break;
                    case "CreatedBy":
                        joined = joined.Where(x => x.r.CreatedBy != null && vals.Contains(x.r.CreatedBy));
                        break;
                }
            }
        }

        joined = query.SortBy?.ToLower() switch
        {
            "entrustedbatchno" => query.IsDescending ? joined.OrderByDescending(x => x.b.EntrustedBatchNo) : joined.OrderBy(x => x.b.EntrustedBatchNo),
            "fullorderno" => query.IsDescending ? joined.OrderByDescending(x => x.b.OrderNo).ThenByDescending(x => x.b.Sequence) : joined.OrderBy(x => x.b.OrderNo).ThenBy(x => x.b.Sequence),
            "customername" => query.IsDescending ? joined.OrderByDescending(x => x.b.CustomerName ?? "") : joined.OrderBy(x => x.b.CustomerName ?? ""),
            "inboundtype" => query.IsDescending ? joined.OrderByDescending(x => x.b.InboundType) : joined.OrderBy(x => x.b.InboundType),
            "materialform" => query.IsDescending ? joined.OrderByDescending(x => x.b.MaterialForm) : joined.OrderBy(x => x.b.MaterialForm),
            "standardgrade" => query.IsDescending ? joined.OrderByDescending(x => x.b.StandardGrade ?? "") : joined.OrderBy(x => x.b.StandardGrade ?? ""),
            "specification" => query.IsDescending ? joined.OrderByDescending(x => x.b.Specification) : joined.OrderBy(x => x.b.Specification),
            "manufacturingstatus" => query.IsDescending ? joined.OrderByDescending(x => x.b.ManufacturingStatus) : joined.OrderBy(x => x.b.ManufacturingStatus),
            "processingbatchno" => query.IsDescending ? joined.OrderByDescending(x => x.b.ProcessingBatchNo ?? "") : joined.OrderBy(x => x.b.ProcessingBatchNo ?? ""),
            "outboundtype" => query.IsDescending ? joined.OrderByDescending(x => x.r.OutboundType) : joined.OrderBy(x => x.r.OutboundType),
            "outboundquantity" => query.IsDescending ? joined.OrderByDescending(x => x.r.OutboundQuantity) : joined.OrderBy(x => x.r.OutboundQuantity),
            "outboundweight" => query.IsDescending ? joined.OrderByDescending(x => x.r.OutboundWeight) : joined.OrderBy(x => x.r.OutboundWeight),
            "outbounddate" => query.IsDescending ? joined.OrderByDescending(x => x.r.OutboundDate) : joined.OrderBy(x => x.r.OutboundDate),
            "operatorname" => query.IsDescending ? joined.OrderByDescending(x => x.r.OperatorName ?? "") : joined.OrderBy(x => x.r.OperatorName ?? ""),
            "remark" => query.IsDescending ? joined.OrderByDescending(x => x.r.Remark ?? "") : joined.OrderBy(x => x.r.Remark ?? ""),
            "createdby" => query.IsDescending ? joined.OrderByDescending(x => x.r.CreatedBy ?? "") : joined.OrderBy(x => x.r.CreatedBy ?? ""),
            "createdtime" => query.IsDescending ? joined.OrderByDescending(x => x.r.CreatedTime) : joined.OrderBy(x => x.r.CreatedTime),
            _ => query.IsDescending ? joined.OrderByDescending(x => x.r.OutboundDate).ThenByDescending(x => x.r.Id) : joined.OrderBy(x => x.r.OutboundDate).ThenBy(x => x.r.Id),
        };

        var totalCount = await joined.CountAsync();
        var rows = await joined
            .Skip(query.Skip).Take(query.PageSize)
            .ToListAsync();

        return new PagedResult<EntrustedOutboundRecordDto>
        {
            Items = rows.Select(x => new EntrustedOutboundRecordDto
            {
                Id = x.r.Id,
                EntrustedInventoryBatchId = x.r.EntrustedInventoryBatchId,
                EntrustedBatchNo = x.b.EntrustedBatchNo,
                Stage = x.b.Stage,
                FullOrderNo = $"{x.b.OrderNo}-{x.b.Sequence:D2}",
                CustomerName = x.b.CustomerName,
                InboundType = x.b.InboundType,
                MaterialForm = x.b.MaterialForm,
                StandardGrade = x.b.StandardGrade,
                Specification = x.b.Specification,
                ManufacturingStatus = x.b.ManufacturingStatus,
                ProcessingBatchNo = x.b.ProcessingBatchNo,
                OutboundType = x.r.OutboundType,
                OrderNo = x.b.OrderNo,
                OutboundQuantity = x.r.OutboundQuantity,
                OutboundWeight = x.r.OutboundWeight,
                OutboundDate = x.r.OutboundDate,
                OperatorName = x.r.OperatorName,
                Remark = x.r.Remark,
                CreatedBy = x.r.CreatedBy,
                CreatedTime = x.r.CreatedTime
            }).ToList(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    // ==================== 按加工单号查找 ====================

    public async Task<EntrustedOrderLineDto?> LookupOrderLineAsync(string fullOrderNo)
    {
        if (string.IsNullOrWhiteSpace(fullOrderNo)) return null;
        var text = fullOrderNo.Trim();
        var dash = text.LastIndexOf('-');
        if (dash <= 0 || dash >= text.Length - 1) return null;
        var orderNo = text[..dash].Trim();
        if (!int.TryParse(text[(dash + 1)..].Trim(), out var sequence)) return null;

        var line = await _context.EntrustedProcessingOrders.AsNoTracking()
            .FirstOrDefaultAsync(s => s.OrderNo == orderNo && s.Sequence == sequence);
        if (line == null) return null;

        return new EntrustedOrderLineDto
        {
            OrderNo = line.OrderNo,
            Sequence = line.Sequence,
            CustomerId = line.CustomerId,
            CustomerName = line.CustomerName,
            IncomingMaterialForm = line.IncomingMaterialForm,
            IncomingStandardGrade = line.IncomingStandardGrade,
            IncomingPlantGrade = line.IncomingPlantGrade,
            IncomingSpecification = line.IncomingSpecification,
            IncomingManufacturingStatus = line.IncomingManufacturingStatus,
            IncomingManufacturingStatusAppendix = line.IncomingManufacturingStatusAppendix,
            DeliveryMaterialForm = line.DeliveryMaterialForm,
            DeliverySpecification = line.DeliverySpecification,
            DeliveryManufacturingStatus = line.DeliveryManufacturingStatus,
            DeliveryManufacturingStatusAppendix = line.DeliveryManufacturingStatusAppendix
        };
    }

    // ==================== 按生产批号查找 ====================

    public async Task<EntrustedProductionBatchDto?> LookupProductionBatchAsync(string productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo)) return null;
        var batchNo = productionBatchNo.Trim();

        var batch = await _context.ProductionBatches.AsNoTracking()
            .Include(b => b.ProcessGroups)
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);
        if (batch == null) return null;

        var hasWarehouseSection = batch.ProcessGroups != null
            && batch.ProcessGroups.Any(pg => pg.Warehouse.HasValue);

        // 「普通入库」日期：成品区台账已有入库日期优先；否则取批次当前执行到「普通入库」工段时的执行日期。
        var existingInboundDate = await _context.EntrustedInventoryBatches.AsNoTracking()
            .Where(s => s.Stage == EntrustedInventoryStage.Finished && s.ProcessingBatchNo == batchNo)
            .OrderByDescending(s => s.InboundDate)
            .Select(s => (DateTime?)s.InboundDate)
            .FirstOrDefaultAsync();

        DateTime? inboundDate = existingInboundDate;
        if (!inboundDate.HasValue && batch.CurrentSectionName == SectionKeys.Warehouse)
            inboundDate = batch.CurrentExecDate;

        return new EntrustedProductionBatchDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessingOrderNo = batch.ProcessingOrderNo,
            CustomerShortName = batch.CustomerShortName,
            HasWarehouseSection = hasWarehouseSection,
            InboundDate = inboundDate
        };
    }

    // ==================== 对外原料进库 ====================

    public async Task<EntrustedInventoryDto> CreateRawInboundAsync(CreateEntrustedRawInboundRequest request)
    {
        var results = await CreateRawInboundBatchAsync(new List<CreateEntrustedRawInboundRequest> { request });
        return results[0];
    }

    public async Task<List<EntrustedInventoryDto>> CreateRawInboundBatchAsync(List<CreateEntrustedRawInboundRequest> requests)
    {
        if (requests == null || requests.Count == 0) throw new BusinessException("请至少填写一条来料进库记录");
        for (var i = 0; i < requests.Count; i++)
        {
            var r = requests[i];
            if (string.IsNullOrWhiteSpace(r.OrderNo)) throw new BusinessException($"第 {i + 1} 行：请填写加工单号");
            if (r.InitialQuantity < 0) throw new BusinessException($"第 {i + 1} 行：来料支数不能为负数");
            if (r.InitialWeight <= 0m) throw new BusinessException($"第 {i + 1} 行：来料重量必须大于 0");
        }

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var (prefix, maxSeq, seqDigits) = await GetBatchNoSeedAsync();
            var lineCache = new Dictionary<string, EntrustedProcessingOrder>(StringComparer.OrdinalIgnoreCase);
            var entities = new List<EntrustedInventoryBatch>();

            foreach (var r in requests)
            {
                var key = $"{r.OrderNo}|{r.Sequence}";
                if (!lineCache.TryGetValue(key, out var line))
                {
                    line = await LoadOrderLineAsync(r.OrderNo, r.Sequence);
                    lineCache[key] = line;
                }

                var standardGrade = string.IsNullOrWhiteSpace(r.StandardGrade)
                    ? line.IncomingStandardGrade?.Trim()
                    : r.StandardGrade.Trim();
                if (string.IsNullOrWhiteSpace(standardGrade)) throw new BusinessException("标准牌号不能为空");
                var plantGrade = string.IsNullOrWhiteSpace(r.PlantGrade)
                    ? await ResolvePlantGradeAsync(standardGrade, line.IncomingPlantGrade)
                    : r.PlantGrade.Trim();
                var specification = string.IsNullOrWhiteSpace(r.Specification) ? line.IncomingSpecification : r.Specification;
                if (string.IsNullOrWhiteSpace(specification)) throw new BusinessException("来料规格不能为空");

                var entity = new EntrustedInventoryBatch
                {
                    EntrustedBatchNo = DocumentNumberHelper.FormatSequence(prefix, ++maxSeq, seqDigits),
                    Stage = EntrustedInventoryStage.Raw,
                    InboundType = EntrustedInboundType.Incoming,
                    CustomerId = line.CustomerId,
                    CustomerName = line.CustomerName,
                    OrderNo = line.OrderNo,
                    Sequence = line.Sequence,
                    ProcessingBatchNo = null,
                    MaterialForm = r.MaterialForm ?? line.IncomingMaterialForm,
                    StandardGrade = standardGrade,
                    PlantGrade = plantGrade,
                    Specification = specification,
                    ManufacturingStatus = r.ManufacturingStatus ?? line.IncomingManufacturingStatus,
                    ManufacturingStatusAppendix = r.ManufacturingStatusAppendix ?? line.IncomingManufacturingStatusAppendix,
                    InitialQuantity = r.InitialQuantity,
                    InitialWeight = r.InitialWeight,
                    RemainingQuantity = r.InitialQuantity,
                    RemainingWeight = r.InitialWeight,
                    InboundDate = r.InboundDate == default ? DateTime.Now : r.InboundDate,
                    Remark = r.Remark
                };
                _context.EntrustedInventoryBatches.Add(entity);
                entities.Add(entity);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return entities.Select(ToDto).ToList();
        }
    }

    // ==================== 对外加工库成品入库 ====================

    public async Task<EntrustedInventoryDto> CreateFinishedInboundAsync(CreateEntrustedFinishedInboundRequest request)
    {
        var results = await CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest> { request });
        return results[0];
    }

    public async Task<List<EntrustedInventoryDto>> CreateFinishedInboundBatchAsync(List<CreateEntrustedFinishedInboundRequest> requests)
    {
        if (requests == null || requests.Count == 0) throw new BusinessException("请至少填写一条成品入库记录");
        for (var i = 0; i < requests.Count; i++)
        {
            var r = requests[i];
            if (string.IsNullOrWhiteSpace(r.OrderNo)) throw new BusinessException($"第 {i + 1} 行：请填写加工单号");
            if (r.InitialQuantity < 0) throw new BusinessException($"第 {i + 1} 行：入库支数不能为负数");
            if (r.InitialWeight <= 0m) throw new BusinessException($"第 {i + 1} 行：入库重量必须大于 0");
            var inboundType = r.InboundType ?? EntrustedInboundType.Production;
            if (inboundType != EntrustedInboundType.Production && inboundType != EntrustedInboundType.UnprocessedTransfer)
                throw new BusinessException($"第 {i + 1} 行：成品入库仅支持「本厂产检」或「未加工转入」类型");
        }

        // 对外加工库成品入库必须对应「对外加工批次」（有加工单号）；
        // 生产批号若命中普通批次则拦截（2026-11-29 用户拍板：明确拦截，避免串链）
        await EnsureEntrustedProcessingBatchesAsync(requests.Select(r => r.ProcessingBatchNo));

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var (prefix, maxSeq, seqDigits) = await GetBatchNoSeedAsync();
            var lineCache = new Dictionary<string, EntrustedProcessingOrder>(StringComparer.OrdinalIgnoreCase);
            var entities = new List<EntrustedInventoryBatch>();

            foreach (var r in requests)
            {
                var key = $"{r.OrderNo}|{r.Sequence}";
                if (!lineCache.TryGetValue(key, out var line))
                {
                    line = await LoadOrderLineAsync(r.OrderNo, r.Sequence);
                    lineCache[key] = line;
                }

                var standardGrade = string.IsNullOrWhiteSpace(r.StandardGrade)
                    ? line.IncomingStandardGrade?.Trim()
                    : r.StandardGrade.Trim();
                if (string.IsNullOrWhiteSpace(standardGrade)) throw new BusinessException("标准牌号不能为空");
                var plantGrade = string.IsNullOrWhiteSpace(r.PlantGrade)
                    ? await ResolvePlantGradeAsync(standardGrade, line.IncomingPlantGrade)
                    : r.PlantGrade.Trim();
                var specification = string.IsNullOrWhiteSpace(r.Specification)
                    ? (line.DeliverySpecification ?? line.IncomingSpecification)
                    : r.Specification;
                if (string.IsNullOrWhiteSpace(specification)) throw new BusinessException("规格不能为空");

                var entity = new EntrustedInventoryBatch
                {
                    EntrustedBatchNo = DocumentNumberHelper.FormatSequence(prefix, ++maxSeq, seqDigits),
                    Stage = EntrustedInventoryStage.Finished,
                    InboundType = r.InboundType ?? EntrustedInboundType.Production,
                    CustomerId = line.CustomerId,
                    CustomerName = line.CustomerName,
                    OrderNo = line.OrderNo,
                    Sequence = line.Sequence,
                    ProcessingBatchNo = string.IsNullOrWhiteSpace(r.ProcessingBatchNo) ? null : r.ProcessingBatchNo.Trim(),
                    PackagingNo = string.IsNullOrWhiteSpace(r.PackagingNo) ? null : r.PackagingNo.Trim(),
                    MaterialForm = r.MaterialForm ?? line.DeliveryMaterialForm ?? line.IncomingMaterialForm,
                    StandardGrade = standardGrade,
                    PlantGrade = plantGrade,
                    Specification = specification,
                    ManufacturingStatus = r.ManufacturingStatus ?? line.DeliveryManufacturingStatus ?? line.IncomingManufacturingStatus,
                    ManufacturingStatusAppendix = r.ManufacturingStatusAppendix ?? line.DeliveryManufacturingStatusAppendix,
                    InitialQuantity = r.InitialQuantity,
                    InitialWeight = r.InitialWeight,
                    RemainingQuantity = r.InitialQuantity,
                    RemainingWeight = r.InitialWeight,
                    InboundDate = r.InboundDate == default ? DateTime.Now : r.InboundDate,
                    Remark = r.Remark
                };
                _context.EntrustedInventoryBatches.Add(entity);
                entities.Add(entity);
            }

            // ====== 与生产批次联动：成品入库即代表该批次「普通入库」完成 ======
            await MarkFinishedInboundBatchesCompletedAsync(entities);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return entities.Select(ToDto).ToList();
        }
    }

    // ==================== 对外成品交付出库 ====================

    public async Task<EntrustedInventoryDto> CreateFinishedDeliveryAsync(CreateEntrustedDeliveryRequest request)
    {
        if (request.EntrustedInventoryBatchId <= 0) throw new BusinessException("请选择成品区台账批次");
        if (request.OutboundQuantity < 0) throw new BusinessException("出库支数不能为负数");
        if (request.OutboundWeight <= 0m) throw new BusinessException("出库重量必须大于 0");
        var outboundType = request.OutboundType ?? EntrustedOutboundType.FinishedDeliver;
        if (outboundType != EntrustedOutboundType.FinishedDeliver
            && outboundType != EntrustedOutboundType.RemainderMaterialOut
            && outboundType != EntrustedOutboundType.RawReturn)
            throw new BusinessException("成品区出库仅支持「交付加工品」「余次料出库」或「未加工退货」类型");

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var batch = await _context.EntrustedInventoryBatches
                .FirstOrDefaultAsync(s => s.Id == request.EntrustedInventoryBatchId);
            if (batch == null) throw new BusinessException("对外加工库台账批次不存在");
            if (batch.Stage != EntrustedInventoryStage.Finished)
                throw new BusinessException("仅成品区批次可出库");

            if (batch.RemainingQuantity < request.OutboundQuantity)
                throw new BusinessException($"出库支数超过结余（结余 {batch.RemainingQuantity}）");
            if (batch.RemainingWeight < request.OutboundWeight)
                throw new BusinessException($"出库重量超过结余（结余 {batch.RemainingWeight:G29} kg）");

            batch.RemainingQuantity -= request.OutboundQuantity;
            batch.RemainingWeight -= request.OutboundWeight;

            _context.EntrustedOutboundRecords.Add(new EntrustedOutboundRecord
            {
                EntrustedInventoryBatchId = batch.Id,
                OutboundType = outboundType,
                OrderNo = batch.OrderNo,
                OutboundQuantity = request.OutboundQuantity,
                OutboundWeight = request.OutboundWeight,
                OutboundDate = request.OutboundDate == default ? DateTime.Now : request.OutboundDate,
                OperatorName = request.OperatorName,
                Remark = request.Remark
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return ToDto(batch);
        }
    }

    // ==================== 对外原料生产出库（库存列表批量出库，自行保存） ====================

    public async Task<EntrustedInventoryDto> CreateRawIssueAsync(CreateEntrustedRawIssueRequest request)
    {
        if (request.EntrustedInventoryBatchId <= 0) throw new BusinessException("请选择来料区台账批次");
        if (request.OutboundQuantity < 0) throw new BusinessException("出库支数不能为负数");
        if (request.OutboundWeight <= 0m) throw new BusinessException("出库重量必须大于 0");
        var outboundType = request.OutboundType ?? EntrustedOutboundType.RawIssue;
        if (outboundType != EntrustedOutboundType.RawIssue && outboundType != EntrustedOutboundType.UnprocessedTransferOut)
            throw new BusinessException("来料区出库仅支持「对外料投产」或「未加工转库」类型");

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var batch = await _context.EntrustedInventoryBatches
                .FirstOrDefaultAsync(s => s.Id == request.EntrustedInventoryBatchId);
            if (batch == null) throw new BusinessException("对外加工库台账批次不存在");
            if (batch.Stage != EntrustedInventoryStage.Raw)
                throw new BusinessException("仅来料区批次可生产出库");

            if (batch.RemainingQuantity < request.OutboundQuantity)
                throw new BusinessException($"出库支数超过结余（结余 {batch.RemainingQuantity}）");
            if (batch.RemainingWeight < request.OutboundWeight)
                throw new BusinessException($"出库重量超过结余（结余 {batch.RemainingWeight:G29} kg）");

            batch.RemainingQuantity -= request.OutboundQuantity;
            batch.RemainingWeight -= request.OutboundWeight;

            _context.EntrustedOutboundRecords.Add(new EntrustedOutboundRecord
            {
                EntrustedInventoryBatchId = batch.Id,
                OutboundType = outboundType,
                OrderNo = batch.OrderNo,
                OutboundQuantity = request.OutboundQuantity,
                OutboundWeight = request.OutboundWeight,
                OutboundDate = request.OutboundDate == default ? DateTime.Now : request.OutboundDate,
                OperatorName = request.OperatorName,
                Remark = request.Remark
            });

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return ToDto(batch);
        }
    }

    // ==================== 台账批次更正 / 删除 ====================

    public async Task<EntrustedInventoryDto> UpdateBatchAsync(int id, UpdateEntrustedBatchRequest request)
    {
        if (id <= 0) throw new BusinessException("台账批次不存在");
        if (request.InitialQuantity <= 0) throw new BusinessException("入库支数必须大于 0");
        if (request.InitialWeight <= 0m) throw new BusinessException("入库重量必须大于 0");

        var entity = await _context.EntrustedInventoryBatches.FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("台账批次不存在");

        // 更正前记录原关联生产批号：改生产批号/规格/日期可能使旧批次失去完成依据（成品区才涉及）
        var oldBatchNo = entity.Stage == EntrustedInventoryStage.Finished ? entity.ProcessingBatchNo : null;

        // 已出库/已领用量 = 原入库量 − 原剩余量（RawIssue 与 FinishedDeliver 均已同步扣减剩余量）
        var consumedQty = entity.InitialQuantity - entity.RemainingQuantity;
        var consumedWeight = entity.InitialWeight - entity.RemainingWeight;
        if (consumedQty < 0) consumedQty = 0;
        if (consumedWeight < 0m) consumedWeight = 0m;

        if (request.InitialQuantity < consumedQty)
            throw new BusinessException($"入库支数不能小于已出库支数（{consumedQty}）");
        if (request.InitialWeight < consumedWeight)
            throw new BusinessException($"入库重量不能小于已出库重量（{consumedWeight:G29} kg）");

        entity.MaterialForm = request.MaterialForm;
        entity.StandardGrade = request.StandardGrade;
        entity.PlantGrade = request.PlantGrade;
        entity.Specification = request.Specification ?? string.Empty;
        entity.ManufacturingStatus = request.ManufacturingStatus;
        entity.ManufacturingStatusAppendix = request.ManufacturingStatusAppendix;
        entity.ProcessingBatchNo = string.IsNullOrWhiteSpace(request.ProcessingBatchNo) ? null : request.ProcessingBatchNo.Trim();
        // 包装编号仅成品区有意义；来料区一并清空
        entity.PackagingNo = entity.Stage == EntrustedInventoryStage.Finished && !string.IsNullOrWhiteSpace(request.PackagingNo)
            ? request.PackagingNo.Trim()
            : null;
        entity.InitialQuantity = request.InitialQuantity;
        entity.InitialWeight = request.InitialWeight;
        entity.RemainingQuantity = request.InitialQuantity - consumedQty;
        entity.RemainingWeight = request.InitialWeight - consumedWeight;
        entity.InboundDate = request.InboundDate == default ? entity.InboundDate : request.InboundDate;
        entity.Remark = request.Remark;

        await _context.SaveChangesAsync();

        // 更正成品入库可能改变关联生产批次的完成依据（改生产批号=旧/新批次都要重判；改规格/日期同理）
        var newBatchNo = entity.Stage == EntrustedInventoryStage.Finished ? entity.ProcessingBatchNo : null;
        var recomputeNos = new[] { oldBatchNo, newBatchNo }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var no in recomputeNos)
            await RecomputeEntrustedBatchCompletionAsync(no);

        return ToDto(entity);
    }

    public async Task DeleteBatchAsync(int id)
    {
        if (id <= 0) throw new BusinessException("台账批次不存在");
        var entity = await _context.EntrustedInventoryBatches
            .Include(s => s.OutboundRecords)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("台账批次不存在");
        if (entity.OutboundRecords.Count > 0)
            throw new BusinessException("该台账已有出库记录，不能删除；如需更正请修改入库量");

        // 成品区入库是关联生产批次「完成」的触发来源，删除后须重判批次状态（来料区入库不涉及）
        var finishedBatchNo = entity.Stage == EntrustedInventoryStage.Finished ? entity.ProcessingBatchNo : null;
        _context.EntrustedInventoryBatches.Remove(entity);
        await _context.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(finishedBatchNo))
            await RecomputeEntrustedBatchCompletionAsync(finishedBatchNo);
    }

    // ==================== 出库记录更正 / 删除 ====================

    public async Task UpdateOutboundAsync(int id, UpdateEntrustedOutboundRequest request)
    {
        if (id <= 0) throw new BusinessException("出库记录不存在");
        if (request.OutboundQuantity < 0) throw new BusinessException("出库支数不能为负数");
        if (request.OutboundWeight <= 0m) throw new BusinessException("出库重量必须大于 0");

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var record = await _context.EntrustedOutboundRecords.FirstOrDefaultAsync(r => r.Id == id);
            if (record == null) throw new BusinessException("出库记录不存在");
            var batch = await _context.EntrustedInventoryBatches.FirstOrDefaultAsync(b => b.Id == record.EntrustedInventoryBatchId);
            if (batch == null) throw new BusinessException("出库记录关联的台账批次不存在");

            var qtyChanged = request.OutboundQuantity != record.OutboundQuantity;
            var weightChanged = request.OutboundWeight != record.OutboundWeight;

            // 已投料领用的原料出库被生产批次整笔引用，改量会破坏投料消耗一致性 → 仅允许改日期/备注
            if ((qtyChanged || weightChanged)
                && await _context.ProductionBatchInventories.AnyAsync(p => p.EntrustedOutboundRecordId == record.Id))
                throw new BusinessException("该出库记录已被生产批次投料引用，不能修改出库支数/重量（可改日期、备注）");

            // 按「新量 − 原量」反向回补结余：新剩余 = 当前剩余 + 原出库 − 新出库
            if (qtyChanged)
            {
                var newRemainingQty = batch.RemainingQuantity + record.OutboundQuantity - request.OutboundQuantity;
                if (newRemainingQty < 0)
                    throw new BusinessException($"出库支数超过台账结余（可用 {batch.RemainingQuantity + record.OutboundQuantity}）");
                batch.RemainingQuantity = newRemainingQty;
            }
            if (weightChanged)
            {
                var newRemainingWeight = batch.RemainingWeight + record.OutboundWeight - request.OutboundWeight;
                if (newRemainingWeight < 0m)
                    throw new BusinessException($"出库重量超过台账结余（可用 {(batch.RemainingWeight + record.OutboundWeight):G29} kg）");
                batch.RemainingWeight = newRemainingWeight;
            }

            record.OutboundQuantity = request.OutboundQuantity;
            record.OutboundWeight = request.OutboundWeight;
            record.OutboundDate = request.OutboundDate == default ? record.OutboundDate : request.OutboundDate;
            record.OperatorName = string.IsNullOrWhiteSpace(request.OperatorName) ? null : request.OperatorName!.Trim();
            record.Remark = request.Remark;

            await _context.SaveChangesAsync();

            await transaction.CommitAsync();
        }
    }

    public async Task DeleteOutboundAsync(int id)
    {
        if (id <= 0) throw new BusinessException("出库记录不存在");

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var record = await _context.EntrustedOutboundRecords.FirstOrDefaultAsync(r => r.Id == id);
            if (record == null) throw new BusinessException("出库记录不存在");
            var batch = await _context.EntrustedInventoryBatches.FirstOrDefaultAsync(b => b.Id == record.EntrustedInventoryBatchId);
            if (batch == null) throw new BusinessException("出库记录关联的台账批次不存在");

            // 已被生产批次投料整笔引用的原料出库记录不可删除（否则投料明细指向悬空）
            if (await _context.ProductionBatchInventories.AnyAsync(p => p.EntrustedOutboundRecordId == record.Id))
                throw new BusinessException("该出库记录已被生产批次投料引用，不能删除");

            // 归还结余
            batch.RemainingQuantity += record.OutboundQuantity;
            batch.RemainingWeight += record.OutboundWeight;

            _context.EntrustedOutboundRecords.Remove(record);
            await _context.SaveChangesAsync();

            await transaction.CommitAsync();
        }
    }

    // ==================== 打印 ====================

    public async Task<byte[]> PrintStockSelectedAsync(InventoryPrintSelectedRequest request)
    {
        var entities = await _context.EntrustedInventoryBatches
            .AsNoTracking()
            .Where(b => request.Ids.Contains(b.Id))
            .ToListAsync();

        var items = entities.Select(ToDto).ToList();
        return TablePrintHelper.GeneratePdf("对外加工库-库存", items, request.Columns);
    }

    public async Task<byte[]> PrintInboundSelectedAsync(InventoryPrintSelectedRequest request)
    {
        var entities = await _context.EntrustedInventoryBatches
            .AsNoTracking()
            .Where(b => request.Ids.Contains(b.Id))
            .ToListAsync();

        var items = entities.Select(ToDto).ToList();
        return TablePrintHelper.GeneratePdf("对外加工库-入库", items, request.Columns);
    }

    public async Task<byte[]> PrintOutboundSelectedAsync(OutboundPrintSelectedRequest request)
    {
        var rows = await (from r in _context.EntrustedOutboundRecords.AsNoTracking()
                          join b in _context.EntrustedInventoryBatches.AsNoTracking() on r.EntrustedInventoryBatchId equals b.Id
                          where request.Ids.Contains(r.Id)
                          select new { r, b }).ToListAsync();

        var items = rows.Select(x => new EntrustedOutboundRecordDto
        {
            Id = x.r.Id,
            EntrustedInventoryBatchId = x.r.EntrustedInventoryBatchId,
            EntrustedBatchNo = x.b.EntrustedBatchNo,
            Stage = x.b.Stage,
            FullOrderNo = $"{x.b.OrderNo}-{x.b.Sequence:D2}",
            CustomerName = x.b.CustomerName,
            InboundType = x.b.InboundType,
            MaterialForm = x.b.MaterialForm,
            StandardGrade = x.b.StandardGrade,
            Specification = x.b.Specification,
            ManufacturingStatus = x.b.ManufacturingStatus,
            ProcessingBatchNo = x.b.ProcessingBatchNo,
            OutboundType = x.r.OutboundType,
            OrderNo = x.b.OrderNo,
            OutboundQuantity = x.r.OutboundQuantity,
            OutboundWeight = x.r.OutboundWeight,
            OutboundDate = x.r.OutboundDate,
            OperatorName = x.r.OperatorName,
            Remark = x.r.Remark,
            CreatedBy = x.r.CreatedBy,
            CreatedTime = x.r.CreatedTime
        }).ToList();

        return TablePrintHelper.GeneratePdf("对外加工库-出库", items, request.Columns);
    }

    // ==================== 内部：辅助 ====================

    /// <summary>按标准牌号反查工厂牌号；对照表无命中则回退给定缺省值。</summary>
    private async Task<string?> ResolvePlantGradeAsync(string standardGrade, string? fallback)
    {
        var plantGrade = await _context.StandardGradeMappings.AsNoTracking()
            .Where(m => m.StandardGrade == standardGrade)
            .Select(m => m.PlantGrade)
            .FirstOrDefaultAsync();
        return string.IsNullOrWhiteSpace(plantGrade) ? fallback : plantGrade.Trim();
    }

    /// <summary>
    /// 校验成品入库引用的生产批号若命中生产批次，必须是「对外加工批次」（<c>ProcessingOrderNo</c> 非空）；
    /// 命中普通批次则拦截。生产批号不存在（如「其它」来源手填批号）时不作判定，保持原允许行为。
    /// </summary>
    private async Task EnsureEntrustedProcessingBatchesAsync(IEnumerable<string?> processingBatchNos)
    {
        var nos = processingBatchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (nos.Count == 0) return;

        var rows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => nos.Contains(b.ProductionBatchNo))
            .Select(b => new { b.ProductionBatchNo, b.ProcessingOrderNo })
            .ToListAsync();
        var offenders = rows
            .Where(b => string.IsNullOrWhiteSpace(b.ProcessingOrderNo))
            .Select(b => b.ProductionBatchNo)
            .ToList();
        if (offenders.Count > 0)
            throw new BusinessException(
                $"生产批号 {string.Join("、", offenders)} 不是对外加工批次，成品入库请走「普通入库」，不能录对外加工库台账");
    }

    private async Task MarkFinishedInboundBatchesCompletedAsync(List<EntrustedInventoryBatch> entities)
    {
        var inboundDates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var inboundsByBatch = new Dictionary<string, List<string?>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var e in entities)
        {
            if (string.IsNullOrWhiteSpace(e.ProcessingBatchNo)) continue;
            var no = e.ProcessingBatchNo.Trim();
            if (!inboundDates.TryGetValue(no, out var d) || e.InboundDate > d)
                inboundDates[no] = e.InboundDate;
            if (!inboundsByBatch.TryGetValue(no, out var list))
            {
                list = new();
                inboundsByBatch[no] = list;
            }
            list.Add(e.Specification);
        }
        if (inboundDates.Count == 0) return;

        var batchNos = inboundDates.Keys.ToList();
        var batches = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .Where(b => batchNos.Contains(b.ProductionBatchNo))
            .ToListAsync();

        foreach (var batch in batches)
        {
            // 仅含「普通入库」工段的批次由成品入库置完成；否则允许照常入库、不动批次状态
            if (batch.ProcessGroups == null || !batch.ProcessGroups.Any(pg => pg.Warehouse.HasValue))
                continue;
            // 仅对外加工批次（有加工单号）由本台账置完成；普通批次误录对外加工库台账时不改批次状态
            if (!WarehouseCompletionHelper.IsEntrustedProcessing(batch))
                continue;
            if (!inboundDates.TryGetValue(batch.ProductionBatchNo, out var inboundDate))
                continue;
            if (!inboundsByBatch.TryGetValue(batch.ProductionBatchNo, out var inbounds) || inbounds.Count == 0)
                continue;

            // 进度工位号（需加载生产记录 / 工段委外 / 检验记录，与读模型完成判定同口径）
            var progressGlobalMap = batch.ProcessGroups.BuildGlobalSectionSequenceMap();
            var records = await _context.ProductionRecords
                .Where(r => r.ProductionBatchId == batch.Id)
                .Select(r => new { r.ProcessGroupId, r.SectionName })
                .ToListAsync();
            var outsources = await _context.SectionOutsources
                .Where(s => s.ProductionBatchId == batch.Id)
                .Select(s => new { s.EndProcessGroupId, s.EndSectionName })
                .ToListAsync();
            var inspections = await _context.QualityInspectionRecords
                .Where(p => p.ProductionBatchId == batch.Id)
                .Select(p => new { p.ProcessGroupId, p.SectionName })
                .ToListAsync();
            var progressSeq = WarehouseCompletionHelper.ComputeProgressSeq(
                progressGlobalMap,
                records.Select(r => (r.ProcessGroupId, (string?)r.SectionName)),
                outsources.Select(s => (s.EndProcessGroupId, (string?)s.EndSectionName)),
                inspections.Select(p => (p.ProcessGroupId, (string?)p.SectionName)));

            if (!WarehouseCompletionHelper.IsWarehouseInboundCompletesBatch(batch, progressSeq, inbounds))
                continue;

            ApplyEntrustedCompleted(batch, inboundDate);
        }
    }

    /// <summary>
    /// 将对外加工批次置「完成」并落「普通入库」完成态（当前工段=入库、执行日=入库日、无下一工段、剩余工量 0）。
    /// 创建成品入库与删除后重判共用，避免口径漂移。
    /// </summary>
    private static void ApplyEntrustedCompleted(ProductionBatch batch, DateTime inboundDate)
    {
        batch.Status = BatchStatus.Completed;
        batch.CurrentSectionName = SectionKeys.Warehouse;
        batch.CurrentExecDate = inboundDate;
        batch.NextSectionName = "-";
        batch.NextProcess = null;
        batch.CorrespondingSpec = null;
        batch.CurrentGroupName = null;
        batch.CurrentEquipmentName = null;
        batch.CurrentSpec = null;
        batch.CurrentOutsource = null;
        batch.CurrentSectionCompleted = null;
        batch.RemainingWorkDays = 0;
    }

    /// <summary>
    /// 删除/更正成品入库后重判关联对外加工批次完成状态（对外加工批次完成仅由本台账驱动，
    /// 通用重算对它 <c>hasWarehouse</c> 恒 false，不会自动完成/回退）。
    /// <para>
    /// 仍有「规格匹配 + 进度收尾」的剩余成品入库 → 保持完成并刷新完成日期（被删行可能正是最晚一条）；
    /// 否则委托 <see cref="IProductionRecordService.RefreshBatchTrackingFieldsAsync"/> 回退到在产/成检。
    /// 仅对「对外加工 + 含普通入库工段」的批次生效，其余批次由通用链路负责，不在此触碰。
    /// </para>
    /// </summary>
    private async Task RecomputeEntrustedBatchCompletionAsync(string? productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo)) return;
        var no = productionBatchNo.Trim();

        var batch = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == no);
        if (batch == null) return;
        if (!WarehouseCompletionHelper.HasWarehouseSection(batch)) return;
        if (!WarehouseCompletionHelper.IsEntrustedProcessing(batch)) return;

        var inbounds = await _context.EntrustedInventoryBatches.AsNoTracking()
            .Where(s => s.Stage == EntrustedInventoryStage.Finished && s.ProcessingBatchNo == no)
            .Select(s => new { s.Specification, s.InboundDate })
            .ToListAsync();

        if (inbounds.Count > 0)
        {
            var progressGlobalMap = batch.ProcessGroups!.BuildGlobalSectionSequenceMap();
            var records = await _context.ProductionRecords
                .Where(r => r.ProductionBatchId == batch.Id)
                .Select(r => new { r.ProcessGroupId, r.SectionName })
                .ToListAsync();
            var outsources = await _context.SectionOutsources
                .Where(s => s.ProductionBatchId == batch.Id)
                .Select(s => new { s.EndProcessGroupId, s.EndSectionName })
                .ToListAsync();
            var inspections = await _context.QualityInspectionRecords
                .Where(p => p.ProductionBatchId == batch.Id)
                .Select(p => new { p.ProcessGroupId, p.SectionName })
                .ToListAsync();
            var progressSeq = WarehouseCompletionHelper.ComputeProgressSeq(
                progressGlobalMap,
                records.Select(r => (r.ProcessGroupId, (string?)r.SectionName)),
                outsources.Select(s => (s.EndProcessGroupId, (string?)s.EndSectionName)),
                inspections.Select(p => (p.ProcessGroupId, (string?)p.SectionName)));

            if (WarehouseCompletionHelper.IsWarehouseInboundCompletesBatch(batch, progressSeq, inbounds.Select(i => i.Specification)))
            {
                var latestMatch = inbounds
                    .Where(i => SpecificationComparer.AreEquivalent(i.Specification, batch.Specification) == true)
                    .Max(i => i.InboundDate);
                ApplyEntrustedCompleted(batch, latestMatch);
                await _context.SaveChangesAsync();
                return;
            }
        }

        // 不再满足：交给通用重算退回在产/成检并重算当前工段（对外加工批次 hasWarehouse 恒 false，不会误判完成）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);
    }

    private async Task<EntrustedProcessingOrder> LoadOrderLineAsync(string orderNo, int sequence)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) throw new BusinessException("请选择对外加工单");
        var line = await _context.EntrustedProcessingOrders.AsNoTracking()
            .FirstOrDefaultAsync(s => s.OrderNo == orderNo && s.Sequence == sequence);
        if (line == null) throw new BusinessException("对外加工单不存在");
        return line;
    }

    /// <summary>取当天台账编号前缀与已用最大流水号（批量入库时在内存中自增，避免逐条查库）。</summary>
    private async Task<(string Prefix, int MaxSeq, int SeqDigits)> GetBatchNoSeedAsync()
    {
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.EntrustedInventory);
        var prefix = rule.BuildPrefix(DateTime.Now);
        var seqDigits = rule.SeqDigits;
        var existingNos = await _context.EntrustedInventoryBatches
            .Where(s => s.EntrustedBatchNo.StartsWith(prefix) && s.EntrustedBatchNo.Length == prefix.Length + seqDigits)
            .Select(s => s.EntrustedBatchNo)
            .ToListAsync();

        int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

        return (prefix, maxSeq, seqDigits);
    }

    private static EntrustedInventoryDto ToDto(EntrustedInventoryBatch entity) => new()
    {
        Id = entity.Id,
        EntrustedBatchNo = entity.EntrustedBatchNo,
        Stage = entity.Stage,
        InboundType = entity.InboundType,
        CustomerId = entity.CustomerId,
        CustomerName = entity.CustomerName ?? "",
        OrderNo = entity.OrderNo,
        Sequence = entity.Sequence,
        ProcessingBatchNo = entity.ProcessingBatchNo,
        PackagingNo = entity.PackagingNo,
        MaterialForm = entity.MaterialForm,
        StandardGrade = entity.StandardGrade,
        PlantGrade = entity.PlantGrade,
        Specification = entity.Specification,
        ManufacturingStatus = entity.ManufacturingStatus,
        ManufacturingStatusAppendix = entity.ManufacturingStatusAppendix,
        InitialQuantity = entity.InitialQuantity,
        InitialWeight = entity.InitialWeight,
        RemainingQuantity = entity.RemainingQuantity,
        RemainingWeight = entity.RemainingWeight,
        InboundDate = entity.InboundDate,
        Remark = entity.Remark,
        CreatedBy = entity.CreatedBy,
        CreatedTime = entity.CreatedTime,
        UpdatedBy = entity.UpdatedBy,
        UpdatedTime = entity.UpdatedTime
    };
}
