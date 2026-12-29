using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.WorkOrder;

using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

/// <summary>
/// 工单服务实现
///
/// CROSS-MODULE NOTE: 本服务因历史和性能原因，通过 DbContext 直查以下跨模块表：
///   - SalesOrders, OrderItems (Order 模块) — 订单-工单联动查询
///   - StandardRegisters (StandardRegister 模块) — 标准号引用数据读取
///   - InventoryBatches (Warehouse 模块) — 删除校验时检查入库数据
/// 这些均为只读查询，不涉及业务规则的绕过。写入跨模块数据必须通过对应的 Service 接口。
/// 详见 docs/04_开发规范.md §9.5 架构层面禁止事项
/// </summary>
public class WorkOrderService : IWorkOrderService
{
    private readonly AppDbContext _context;
    private readonly ILogger<WorkOrderService> _logger;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IOperationLogService _operationLogService;
    private readonly IMemoryCache _cache;
    private readonly IConfigParameterService? _configService;
    private readonly IBatchPlanScheduleService? _batchPlanScheduleService;
    private static readonly SemaphoreSlim _workOrderNoSemaphore = new SemaphoreSlim(1, 1);

    public WorkOrderService(AppDbContext context, ILogger<WorkOrderService> logger,
        IOperationLogService operationLogService,
        IMemoryCache cache,
        IWorkOrderListSummaryRefreshService? listSummaryService = null,
        IWorkOrderExecutionService? workOrderExecutionService = null,
        IConfigParameterService? configService = null,
        IBatchPlanScheduleService? batchPlanScheduleService = null)
    {
        _context = context;
        _logger = logger;
        _listSummaryService = listSummaryService;
        _workOrderExecutionService = workOrderExecutionService!;
        _operationLogService = operationLogService;
        _cache = cache;
        _configService = configService;
        _batchPlanScheduleService = batchPlanScheduleService;
    }

    private async Task<int> ResolveWorkOrderChangedDedupeHoursAsync()
    {
        if (_configService == null) return (int)NotificationThresholdKeys.WorkOrderChangedDedupeHoursDefault;
        var map = await _configService.GetConfigMapAsync(NotificationThresholdKeys.Category);
        return NotificationThresholdKeys.ResolveHours(map.GetValueOrDefault(NotificationThresholdKeys.WorkOrderChangedDedupeHoursKey));
    }

    private async Task TryRefreshExecutionSummaryAsync(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return;
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(new List<string> { workOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行状况刷新失败（不影响主流程）: WorkOrderNo={WorkOrderNo}", workOrderNo);
        }

        // 工单变更（计划/紧急性/关注模式等）影响重点判定 → 刷新该工单下活跃批次计划薄表（G13 + G11）
        if (_batchPlanScheduleService != null)
        {
            try { await _batchPlanScheduleService.RefreshByWorkOrderNosAsync(new[] { workOrderNo }); }
            catch (Exception ex) { _logger.LogWarning(ex, "批次计划刷新失败（不影响主流程）: WorkOrderNo={WorkOrderNo}", workOrderNo); }
        }
    }

    private async Task TryRefreshExecutionSummariesAsync(List<string> workOrderNos)
    {
        var validNos = workOrderNos.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        if (validNos.Count == 0) return;
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(validNos);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "批量刷新工单执行状况失败（不影响主流程）: Count={Count}", validNos.Count);
        }

        if (_batchPlanScheduleService != null)
        {
            try { await _batchPlanScheduleService.RefreshByWorkOrderNosAsync(validNos); }
            catch (Exception ex) { _logger.LogWarning(ex, "批次计划批量刷新失败（不影响主流程）: Count={Count}", validNos.Count); }
        }
    }

    /// <summary>
    /// 工单内容变更通知：查找引用变更工单号的批次，按工单聚合写入通知（24h 去重）
    /// </summary>
    private async Task NotifyWorkOrderChangedAsync(List<GeneratedWorkOrderDto> workOrders)
    {
        if (workOrders.Count == 0) return;

        var woNos = workOrders
            .Select(w => w.WorkOrderNo)
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct()
            .ToList();
        if (woNos.Count == 0) return;

        try
        {
            // 查找引用这些工单号的生产批次，按工单聚合计数
            var batchCounts = await _context.ProductionBatches
                .Where(b => b.WorkOrderNo != null && woNos.Contains(b.WorkOrderNo) && b.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder)
                .GroupBy(b => b.WorkOrderNo)
                .Select(g => new { WorkOrderNo = g.Key, Count = g.Count() })
                .ToListAsync();

            if (batchCounts.Count == 0) return;

            var dedupeHours = await ResolveWorkOrderChangedDedupeHoursAsync();
            var cutoff = DateTimeOffset.Now.AddHours(-dedupeHours);
            var now = DateTimeOffset.Now;
            var hasNewNotification = false;

            foreach (var item in batchCounts)
            {
                // 24 小时内同一工单号不重复发通知
                var recent = await _context.Notifications
                    .AnyAsync(n => n.NotificationType == "WorkOrderChanged"
                                   && n.Title != null
                                   && n.Title.Contains(item.WorkOrderNo!)
                                   && n.CreatedTime >= cutoff);
                if (recent) continue;

                _context.Notifications.Add(new MES.Data.Entities.WorkOrder.Notification
                {
                    NotificationType = "WorkOrderChanged",
                    Title = $"工单 {item.WorkOrderNo} 内容已变更",
                    Content = $"涉及 {item.Count} 条关联记录，请检查是否需要处理",
                    IsRead = false,
                    Receiver = string.Empty,
                    CreatedTime = now
                });
                hasNewNotification = true;
            }

            if (hasNewNotification)
                await _context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单变更通知写入失败（不影响主流程）");
        }
    }

    /// <summary>
    /// 获取已确认但无工单的订单列表（待生成工单）
    /// </summary>
    public async Task<List<WorkOrderListItemDto>> GetPendingOrdersAsync()
    {
        // CROSS-MODULE: reads Order.SalesOrders to find confirmed orders without work orders
        // 「圆棒」只登记不生产：整单全是圆棒项次时永远生成不出工单，不应长期挂在「待生成工单」横幅上
        var rawData = await _context.SalesOrders
            .Where(so => so.Status == SalesOrderStatus.Confirmed
                && !_context.WorkOrders.Any(wo => wo.SalesOrderNo == so.OrderNumber)
                && _context.OrderItems.Any(oi => oi.SalesOrderId == so.Id
                                              && oi.PipeManufacturingType != PipeManufacturingType.RoundBar))
            .OrderByDescending(so => so.SignDate)
            .Select(so => new
            {
                so.Id,
                so.OrderNumber,
                so.SignDate,
                so.CreatedTime,
                so.CreatedBy,
                so.UpdatedBy,
                so.UpdatedTime,
                so.Salesman,
                so.CustomerShortName
            })
            .ToListAsync();

        return rawData.Select(r => new WorkOrderListItemDto
        {
            Id = 0,
            WorkOrderNo = "",
            SalesOrderNo = r.OrderNumber,
            SignDate = r.SignDate,
            Salesman = r.Salesman,
            CustomerShortName = r.CustomerShortName,
            DeliveryDate = default,
            DelayPenalty = false,
            SettlementMethod = default,
            PlantGrade = "",
            PipeManufacturingType = default,
            Specification = "",
            LengthStatus = default,
            MinLength = null,
            MaxLength = null,
            TotalQuantity = 0,
            TotalWeight = 0,
            DeliveryState = default,
            TotalItemCount = 0,
            Status = WorkOrderStatus.NotGenerated,
            CreatedBy = r.CreatedBy,
            CreatedTime = r.CreatedTime,
            UpdatedBy = r.UpdatedBy,
            UpdatedTime = r.UpdatedTime
        }).ToList();
    }

    #region 工单生成

    public async Task<List<OrderItemForWorkOrderDto>> GetOrderItemsForWorkOrderAsync(string salesOrderNo)
    {
        // CROSS-MODULE: reads Order.SalesOrders + OrderItems + StandardRegister
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);
        if (salesOrder == null)
            throw new BusinessException($"订单 {salesOrderNo} 不存在");
        if (salesOrder.Status != SalesOrderStatus.Confirmed)
            throw new BusinessException($"订单 {salesOrderNo} 状态不是已确认，无法生成工单");

        // 获取该订单下所有工单（用于校验合并字段是否与已生成工单一致）
        var existingWorkOrders = await _context.WorkOrders
            .Where(wo => wo.SalesOrderNo == salesOrderNo)
            .ToListAsync();

        // 构建 项次ID -> 原工单 映射（用于后续校验合并字段是否一致）
        var itemToWorkOrder = new Dictionary<int, WoEntity>();
        foreach (var wo in existingWorkOrders)
        {
            var itemIds = wo.OrderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                             .Select(id => int.TryParse(id, out var parsed) ? parsed : -1)
                             .Where(id => id > 0);
            foreach (var itemId in itemIds)
            {
                if (!itemToWorkOrder.ContainsKey(itemId))
                {
                    itemToWorkOrder[itemId] = wo;
                }
            }
        }

        // 「圆棒」= 只登记不生产（外购车削后转售），不参与工单生成 → 生成页不列出
        var orderItems = await _context.OrderItems
            .AsNoTracking()
            .Include(oi => oi.ProductRequirement)
            .Where(oi => oi.SalesOrderId == salesOrder.Id
                      && oi.PipeManufacturingType != PipeManufacturingType.RoundBar)
            .OrderBy(oi => oi.Sequence)
            .ToListAsync();

        if (!orderItems.Any())
            throw new BusinessException($"订单 {salesOrderNo} 没有可生成工单的项次（圆棒项次只登记不生产）");

        // 单独加载 StandardRegister
        var standardNos = orderItems
            .Where(oi => !string.IsNullOrEmpty(oi.StandardNo))
            .Select(oi => oi.StandardNo)
            .Distinct()
            .ToList();
        var srDict = standardNos.Any()
            ? await _context.StandardRegisters
                .Where(sr => standardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);

        // 加载牌号映射（从 StandardGradeMapping 取最新 PlantGrade/Density）
        var gradeNames = orderItems.Select(oi => oi.StandardGrade).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        var gradeDict = gradeNames.Any()
            ? (await _context.StandardGradeMappings
                .Where(sgm => gradeNames.Contains(sgm.StandardGrade))
                .ToListAsync())
                .GroupBy(sgm => sgm.StandardGrade, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, StandardGradeMapping>();

        var groups = GroupOrderItemsByMergeFields(orderItems);
        var result = new List<OrderItemForWorkOrderDto>();

        foreach (var group in groups)
        {
            // 该合并分组的建议合项次（生成页默认值，可人工覆盖）
            var suggestedCombinedItemNos = WorkOrderIdentityHelper.FormatCombinedItemNos(group.Select(i => i.Sequence));

            foreach (var item in group)
            {
                var standardNo = item.StandardNo ?? string.Empty;
                srDict.TryGetValue(standardNo, out var sr);
                var dto = new OrderItemForWorkOrderDto
                {
                    Id = item.Id,
                    OrderNumber = salesOrder.OrderNumber,
                    Sequence = item.Sequence,
                    PipeManufacturingType = item.PipeManufacturingType,
                    DeliveryDate = item.DeliveryDate,
                    DelayPenalty = item.DelayPenalty,
                    SettlementMethod = item.SettlementMethod,
                    StandardNo = sr?.StandardNo ?? standardNo,
                    DeliveryState = item.DeliveryState,
                    DeliveryStateAppendix = item.DeliveryStateAppendix,
                    StandardGrade = item.StandardGrade,
                    PlantGrade = gradeDict.TryGetValue(item.StandardGrade, out var gm) ? gm.PlantGrade : item.PlantGrade,
                    Specification = item.Specification,
                    OuterDiameter = item.OuterDiameter,
                    WallThickness = item.WallThickness,
                    OuterDiameterNegative = item.OuterDiameterNegative,
                    OuterDiameterPositive = item.OuterDiameterPositive,
                    WallThicknessNegative = item.WallThicknessNegative,
                    WallThicknessPositive = item.WallThicknessPositive,
                    WallThicknessType = item.WallThicknessType,
                    LengthStatus = item.LengthStatus,
                    MinLength = item.MinLength,
                    MaxLength = item.MaxLength,
                    Quantity = item.Quantity,
                    Meters = item.Meters,
                    ContractWeight = item.ContractWeight,
                    TheoreticalWeight = item.TheoreticalWeight,
                    RequirementType = item.ProductRequirement?.RequirementType ?? RequirementType.Normal,
                    SuggestedCombinedItemNos = suggestedCombinedItemNos
                };

                // 尝试回填原合项次（供覆盖生成时预填使用）
                // 注意：仅当项次的合并关键字段与原工单一致时才保留 OriginalCombinedItemNos
                // 若交货期/规格等关键字段变了，视为新增项次，不自动归入原工单
                if (itemToWorkOrder.TryGetValue(item.Sequence, out var originalWo))
                {
                    bool stillMatches = item.DeliveryDate == originalWo.DeliveryDate
                        && item.DelayPenalty == originalWo.DelayPenalty
                        && item.PipeManufacturingType == originalWo.PipeManufacturingType
                        && item.SettlementMethod == originalWo.SettlementMethod
                        && item.DeliveryState == originalWo.DeliveryState
                        && item.DeliveryStateAppendix == originalWo.DeliveryStateAppendix
                        && item.StandardGrade == originalWo.StandardGrade
                        && item.PlantGrade == originalWo.PlantGrade
                        && item.Specification == originalWo.Specification
                        && item.OuterDiameterNegative == originalWo.OuterDiameterNegative
                        && item.OuterDiameterPositive == originalWo.OuterDiameterPositive
                        && item.WallThicknessNegative == originalWo.WallThicknessNegative
                        && item.WallThicknessPositive == originalWo.WallThicknessPositive
                        && item.WallThicknessType == originalWo.WallThicknessType
                        && originalWo.LengthStatus.MatchesItemLengthStatus(item.LengthStatus);

                    if (stillMatches)
                    {
                        dto.OriginalCombinedItemNos = originalWo.CombinedItemNos;
                    }
                }
                result.Add(dto);
            }
        }
        return result;
    }

    private string GetMergeKey(OrderItem item)
    {
        return $"{item.DeliveryDate:yyyy-MM-dd}|{item.DelayPenalty}|{item.PipeManufacturingType}|{item.SettlementMethod}|" +
               $"{item.StandardNo}|{item.DeliveryState}|{item.DeliveryStateAppendix}|{item.StandardGrade}|{item.PlantGrade}|{item.Specification}|" +
               $"{item.OuterDiameter}|{item.WallThickness}|" +
               $"{item.OuterDiameterNegative}|{item.OuterDiameterPositive}|" +
               $"{item.WallThicknessNegative}|{item.WallThicknessPositive}|{item.WallThicknessType}|" +
               $"{item.LengthStatus}";
    }

    private (bool IsValid, List<string> Errors) ValidateMergeFields(OrderItem item1, OrderItem item2)
    {
        var errors = new List<string>();

        if (item1.DeliveryDate != item2.DeliveryDate)
            errors.Add($"交货日期 ({item1.DeliveryDate:yyyy-MM-dd} ≠ {item2.DeliveryDate:yyyy-MM-dd})");
        if (item1.DelayPenalty != item2.DelayPenalty)
            errors.Add($"延期罚款 ({item1.DelayPenalty} ≠ {item2.DelayPenalty})");
        if (item1.SettlementMethod != item2.SettlementMethod)
            errors.Add($"结算方式 ({item1.SettlementMethod} ≠ {item2.SettlementMethod})");
        if (item1.PipeManufacturingType != item2.PipeManufacturingType)
            errors.Add($"物料名称 ({item1.PipeManufacturingType} ≠ {item2.PipeManufacturingType})");
        if (item1.StandardNo != item2.StandardNo)
            errors.Add($"标准号 ({item1.StandardNo} ≠ {item2.StandardNo})");
        if (item1.DeliveryState != item2.DeliveryState)
            errors.Add($"交货状态 ({item1.DeliveryState} ≠ {item2.DeliveryState})");
        if (item1.DeliveryStateAppendix != item2.DeliveryStateAppendix)
            errors.Add($"交态附录 ({item1.DeliveryStateAppendix} ≠ {item2.DeliveryStateAppendix})");
        if (item1.StandardGrade != item2.StandardGrade)
            errors.Add($"标准牌号 ({item1.StandardGrade} ≠ {item2.StandardGrade})");
        if (item1.OuterDiameter != item2.OuterDiameter)
            errors.Add($"外径 ({item1.OuterDiameter} ≠ {item2.OuterDiameter})");
        if (item1.WallThickness != item2.WallThickness)
            errors.Add($"壁厚 ({item1.WallThickness} ≠ {item2.WallThickness})");
        if (item1.OuterDiameterNegative != item2.OuterDiameterNegative)
            errors.Add($"外径下偏差 ({item1.OuterDiameterNegative} ≠ {item2.OuterDiameterNegative})");
        if (item1.OuterDiameterPositive != item2.OuterDiameterPositive)
            errors.Add($"外径上偏差 ({item1.OuterDiameterPositive} ≠ {item2.OuterDiameterPositive})");
        if (item1.WallThicknessNegative != item2.WallThicknessNegative)
            errors.Add($"壁厚下偏差 ({item1.WallThicknessNegative} ≠ {item2.WallThicknessNegative})");
        if (item1.WallThicknessPositive != item2.WallThicknessPositive)
            errors.Add($"壁厚上偏差 ({item1.WallThicknessPositive} ≠ {item2.WallThicknessPositive})");
        if (item1.WallThicknessType != item2.WallThicknessType)
            errors.Add($"壁厚类型 ({item1.WallThicknessType} ≠ {item2.WallThicknessType})");
        if (item1.LengthStatus != item2.LengthStatus)
            errors.Add($"长度状态 ({item1.LengthStatus} ≠ {item2.LengthStatus})");

        return (errors.Count == 0, errors);
    }

    private List<List<OrderItem>> GroupOrderItemsByMergeFields(List<OrderItem> orderItems)
    {
        var groups = new Dictionary<string, List<OrderItem>>();

        foreach (var item in orderItems)
        {
            var key = GetMergeKey(item);
            if (!groups.ContainsKey(key))
                groups[key] = new List<OrderItem>();
            groups[key].Add(item);
        }
        return groups.Values.ToList();
    }

    /// <summary>
    /// 解析合项次：请求值优先（生成页允许人工调整），为空时回退按项次序号自动推导。
    /// </summary>
    private static string ResolveCombinedItemNos(WorkOrderItemGroup group)
        => string.IsNullOrWhiteSpace(group.CombinedItemNos)
            ? WorkOrderIdentityHelper.FormatCombinedItemNos(group.OrderItemIds)
            : group.CombinedItemNos!.Trim();

    /// <summary>
    /// 工单层长度状态：组内均为定尺但各支长度不一致时归为「多种定尺」。
    /// 判据与原前端派生文本「定尺（多）」完全一致（项次为 Fixed 且组内 Min≠Max），故属于纯落库改造、零行为差异。
    /// </summary>
    private static LengthStatus ResolveWorkOrderLengthStatus(LengthStatus itemLengthStatus, decimal? minLength, decimal? maxLength)
        => itemLengthStatus == LengthStatus.Fixed
           && minLength.HasValue && maxLength.HasValue && minLength.Value != maxLength.Value
            ? LengthStatus.MultiFixed
            : itemLengthStatus;

    /// <summary>
    /// 工单号 = {订单号}:{合项次}，故同一订单内合项次必须唯一，否则会撞 UK_WorkOrder_WorkOrderNo。
    /// （旧规则工单号含主号/次号，重复项次不会撞号；改为合项次后必须前置校验给出明确提示）
    /// </summary>
    private static void ValidateUniqueCombinedItemNos(CreateWorkOrderRequest request)
    {
        if (request.WorkOrders == null || request.WorkOrders.Count == 0)
            return;

        var seenCombinedItemNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<string>();
        foreach (var group in request.WorkOrders)
        {
            var combinedItemNos = ResolveCombinedItemNos(group);
            if (!seenCombinedItemNos.Add(combinedItemNos))
                duplicates.Add(combinedItemNos);
        }

        if (duplicates.Count != 0)
            throw new BusinessException(
                $"合项次重复，无法生成工单（工单号由「订单号:合项次」构成，同一订单内必须唯一）：{string.Join("；", duplicates)}");
    }

    public async Task<List<GeneratedWorkOrderDto>> GenerateWorkOrdersAsync(CreateWorkOrderRequest request)
    {
        // 使用信号量确保同一时间只有一个工单生成操作
        await _workOrderNoSemaphore.WaitAsync();
        try
        {
            ValidateUniqueCombinedItemNos(request);

            List<GeneratedWorkOrderDto> result;
            if (request.GenerateMode == WorkOrderGenerateMode.Update)
            {
                result = await UpdateWorkOrdersAsync(request);
            }
            else
            {
                result = await GenerateWorkOrdersCoreAsync(request);
            }

            // 工单内容变更通知：查找引用这些工单号的批次，按工单聚合通知
            await NotifyWorkOrderChangedAsync(result);

            return result;
        }
        finally
        {
            _workOrderNoSemaphore.Release();
        }
    }

    /// <summary>
    /// 一键生成全部待生成工单：复用单笔「生成工单」的默认逻辑
    /// （按合并字段分组 → 默认合项次 → 首次生成），每单独立事务，失败不影响其它订单。
    /// </summary>
    public async Task<BatchGeneratePendingResultDto> GenerateAllPendingWorkOrdersAsync()
    {
        var pendingOrders = await GetPendingOrdersAsync();
        var result = new BatchGeneratePendingResultDto { TotalCount = pendingOrders.Count };

        foreach (var pending in pendingOrders)
        {
            var item = new BatchGeneratePendingItemDto { SalesOrderNo = pending.SalesOrderNo };
            try
            {
                var orderItems = await GetOrderItemsForWorkOrderAsync(pending.SalesOrderNo);
                var workOrderGroups = orderItems
                    .GroupBy(oi => oi.SuggestedCombinedItemNos ?? string.Empty, StringComparer.Ordinal)
                    .Select(g => new WorkOrderItemGroup
                    {
                        OrderItemIds = g.Select(oi => oi.Sequence).ToList(),
                        CombinedItemNos = g.Key
                    })
                    .ToList();

                var generated = await GenerateWorkOrdersAsync(new CreateWorkOrderRequest
                {
                    SalesOrderNo = pending.SalesOrderNo,
                    WorkOrders = workOrderGroups,
                    GenerateMode = WorkOrderGenerateMode.FirstTime
                });

                item.Success = true;
                item.WorkOrderNos = generated.Select(g => g.WorkOrderNo).ToList();
                result.SuccessCount++;
            }
            catch (BusinessException ex)
            {
                item.Success = false;
                item.ErrorMessage = ex.Message;
                result.FailCount++;
                _context.ChangeTracker.Clear();
            }
            catch (Exception ex)
            {
                item.Success = false;
                item.ErrorMessage = "生成失败，请稍后重试";
                result.FailCount++;
                _logger.LogError(ex, "一键生成工单失败: 订单号 {OrderNo}", pending.SalesOrderNo);
                _context.ChangeTracker.Clear();
            }
            result.Items.Add(item);
        }

        return result;
    }

    private async Task<List<GeneratedWorkOrderDto>> GenerateWorkOrdersCoreAsync(CreateWorkOrderRequest request)
    {
        // CROSS-MODULE: reads Order.SalesOrders + OrderItems + StandardRegister
        // 1. 获取订单信息
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.OrderNumber == request.SalesOrderNo);

        if (salesOrder == null)
            throw new BusinessException($"订单 {request.SalesOrderNo} 不存在");

        if (salesOrder.Status != SalesOrderStatus.Confirmed)
            throw new BusinessException($"订单 {request.SalesOrderNo} 状态不是已确认，无法生成工单");

        // 2. 获取订单项次（「圆棒」只登记不生产，不参与工单生成）
        var allOrderItems = await _context.OrderItems
            .Include(oi => oi.ProductRequirement)
            .Where(oi => oi.SalesOrderId == salesOrder.Id
                      && oi.PipeManufacturingType != PipeManufacturingType.RoundBar)
            .ToDictionaryAsync(oi => oi.Sequence, oi => oi);

        // 单独加载 StandardRegister
        var standardNos = allOrderItems.Values
            .Where(oi => !string.IsNullOrEmpty(oi.StandardNo))
            .Select(oi => oi.StandardNo)
            .Distinct()
            .ToList();
        var srDict = standardNos.Any()
            ? await _context.StandardRegisters
                .Where(sr => standardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);

        // 3. 验证项次
        foreach (var workOrderGroup in request.WorkOrders)
        {
            foreach (var itemId in workOrderGroup.OrderItemIds)
            {
                if (!allOrderItems.ContainsKey(itemId))
                    throw new BusinessException($"项次序号 {itemId} 不存在或已被删除");
            }
        }

        // 4. 验证合并规则
        var mergeFieldErrors = new List<string>();
        foreach (var workOrderGroup in request.WorkOrders)
        {
            var groupItems = workOrderGroup.OrderItemIds
                .Select(id => allOrderItems.GetValueOrDefault(id))
                .OfType<OrderItem>()
                .ToList();
            if (!groupItems.Any())
                throw new BusinessException($"工单分组（项次 {string.Join("、", workOrderGroup.OrderItemIds)}）没有有效的项次");
            if (groupItems.Count <= 1) continue;

            var firstItem = groupItems.First();
            foreach (var item in groupItems.Skip(1))
            {
                var (isValid, errors) = ValidateMergeFields(firstItem, item);
                if (!isValid)
                {
                    mergeFieldErrors.Add($"分组（项次 {string.Join("、", workOrderGroup.OrderItemIds)}）下的项次 {item.Sequence} 与项次 {firstItem.Sequence} 合并字段不一致:\n  {string.Join("\n  ", errors)}");
                }
            }
        }
        if (mergeFieldErrors.Any())
            throw new BusinessException($"工单分组合并规则验证失败:\n\n{string.Join("\n\n", mergeFieldErrors)}");

        var generatedWorkOrders = new List<GeneratedWorkOrderDto>();

        // 5. 使用事务
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 6. 物理删除现有工单及其关联计划
                var existingWorkOrders = await _context.WorkOrders
                    .Where(wo => wo.SalesOrderNo == request.SalesOrderNo)
                    .ToListAsync();

                _logger.LogInformation("订单 {OrderNo} 原有工单数量: {Count}，执行物理删除",
                    request.SalesOrderNo, existingWorkOrders.Count);

                // 先清理关联的用料计划（避免孤立记录导致采购状态显示空工单号）
                var existingIds = existingWorkOrders.Select(wo => wo.Id).ToList();
                if (existingIds.Count > 0)
                {
                    var semiPlans = await _context.PurchaseSemiPlans
                        .Where(p => existingIds.Contains(p.WorkOrderId)).ToListAsync();
                    var finishPlans = await _context.PurchaseFinishedPlans
                        .Where(p => existingIds.Contains(p.WorkOrderId)).ToListAsync();
                    var piercingPlans = await _context.RoundBarPiercingPlans
                        .Where(p => existingIds.Contains(p.WorkOrderId)).ToListAsync();
                    var fixedLengthRows = await _context.FixedLengthWorkOrders
                        .Where(p => existingIds.Contains(p.WorkOrderId)).ToListAsync();

                    if (semiPlans.Any()) _context.PurchaseSemiPlans.RemoveRange(semiPlans);
                    if (finishPlans.Any()) _context.PurchaseFinishedPlans.RemoveRange(finishPlans);
                    if (piercingPlans.Any()) _context.RoundBarPiercingPlans.RemoveRange(piercingPlans);
                    if (fixedLengthRows.Any())
                    {
                        _context.FixedLengthWorkOrders.RemoveRange(fixedLengthRows);
                        // 重下单预删旧定尺行（后续无定尺项时也要失效）→ 主动失效定尺列表缓存（2026-09-08）
                        _cache.Remove(CacheKeys.FixedLengthWorkOrderList);
                    }

                    // 清理读模型行
                    var delListRows = await _context.Set<WorkOrderListSummary>()
                        .Where(s => existingIds.Contains(s.WorkOrderId)).ToListAsync();
                    if (delListRows.Count != 0)
                        _context.Set<WorkOrderListSummary>().RemoveRange(delListRows);
                    var delExecRows = await _context.Set<WorkOrderExecutionSummary>()
                        .Where(s => existingIds.Contains(s.WorkOrderId)).ToListAsync();
                    if (delExecRows.Count != 0)
                        _context.Set<WorkOrderExecutionSummary>().RemoveRange(delExecRows);

                    await _context.SaveChangesAsync();
                }

                _context.WorkOrders.RemoveRange(existingWorkOrders);
                await _context.SaveChangesAsync();

                // 清除缓存，确保查询最新数据
                _context.ChangeTracker.Clear();

                var workOrdersToAdd = new List<WoEntity>();
                generatedWorkOrders = new List<GeneratedWorkOrderDto>();
                var newGroupItemsList = new List<List<OrderItem>>();

                foreach (var workOrderGroup in request.WorkOrders)
                {
                    var groupItems = workOrderGroup.OrderItemIds
                        .Select(id => allOrderItems.GetValueOrDefault(id))
                        .Where(item => item != null)
                        .Select(x => x!)
                        .ToList();
                    if (!groupItems.Any()) continue;

                    var firstItem = groupItems.First()!;

                    var (minLength, maxLength, totalQuantity, totalMeters, totalWeight, itemDetails, technicalRequirements) =
                        CalculateAggregates(groupItems, firstItem.LengthStatus);

                    // 工单号格式: {订单号}:{合项次}（例 D26Z22N1001:9~12）
                    var combinedItemNos = ResolveCombinedItemNos(workOrderGroup);
                    var workOrderNo = $"{request.SalesOrderNo}:{combinedItemNos}";

                    var workOrder = new WoEntity
                    {
                        WorkOrderNo = workOrderNo,
                        SalesOrderNo = request.SalesOrderNo,
                        OrderItemIds = string.Join(",", workOrderGroup.OrderItemIds.Distinct()),
                        CombinedItemNos = combinedItemNos,
                        Status = WorkOrderStatus.Confirmed,
                        SignDate = salesOrder.SignDate,
                        Salesman = salesOrder.Salesman ?? string.Empty,
                        CustomerShortName = salesOrder.CustomerShortName,
                        DeliveryDate = firstItem.DeliveryDate,
                        DelayPenalty = firstItem.DelayPenalty,
                        PipeManufacturingType = firstItem.PipeManufacturingType,
                        SettlementMethod = firstItem.SettlementMethod,
                        StandardCode = srDict.GetValueOrDefault(firstItem.StandardNo ?? string.Empty)?.StandardNo ?? firstItem.StandardNo ?? string.Empty,
                        DeliveryState = firstItem.DeliveryState,
                        DeliveryStateAppendix = firstItem.DeliveryStateAppendix,
                        StandardGrade = firstItem.StandardGrade,
                        PlantGrade = firstItem.PlantGrade,
                        Specification = firstItem.Specification,
                        OuterDiameterNegative = firstItem.OuterDiameterNegative,
                        OuterDiameterPositive = firstItem.OuterDiameterPositive,
                        WallThicknessNegative = firstItem.WallThicknessNegative,
                        WallThicknessPositive = firstItem.WallThicknessPositive,
                        WallThicknessType = firstItem.WallThicknessType,
                        LengthStatus = ResolveWorkOrderLengthStatus(firstItem.LengthStatus, minLength, maxLength),
                        MinLength = minLength,
                        MaxLength = maxLength,
                        TotalQuantity = totalQuantity,
                        TotalMeters = totalMeters,
                        TotalWeight = totalWeight,
                        TotalItemCount = groupItems.Count,
                        ItemDetails = itemDetails,
                        TechnicalRequirements = technicalRequirements
                    };

                    workOrdersToAdd.Add(workOrder);
                    newGroupItemsList.Add(groupItems);

                    generatedWorkOrders.Add(new GeneratedWorkOrderDto
                    {
                        Id = 0,
                        WorkOrderNo = workOrderNo,
                        SalesOrderNo = request.SalesOrderNo,
                        CombinedItemNos = workOrder.CombinedItemNos,
                        Status = WorkOrderStatus.Confirmed,
                        TotalQuantity = totalQuantity,
                        TotalWeight = totalWeight
                    });
                }

                await _context.WorkOrders.AddRangeAsync(workOrdersToAdd);
                await _context.SaveChangesAsync();

                for (int i = 0; i < workOrdersToAdd.Count; i++)
                {
                    generatedWorkOrders[i].Id = workOrdersToAdd[i].Id;
                }

                // 构建定尺工单（按长度聚合，从长到短）
                var builtFixedLengthRows = new List<FixedLengthWorkOrder>();
                for (int i = 0; i < workOrdersToAdd.Count; i++)
                {
                    builtFixedLengthRows.AddRange(BuildFixedLengthWorkOrders(
                        workOrdersToAdd[i].Id, workOrdersToAdd[i].WorkOrderNo,
                        workOrdersToAdd[i].SalesOrderNo, newGroupItemsList[i]));
                }
                if (builtFixedLengthRows.Any())
                {
                    _context.FixedLengthWorkOrders.AddRange(builtFixedLengthRows);
                    await _context.SaveChangesAsync();
                    // 生成定尺工单行 → 定尺联通视图数据源变化，主动失效其列表缓存（2026-09-08）
                    _cache.Remove(CacheKeys.FixedLengthWorkOrderList);
                }

                await transaction.CommitAsync();

                // 记录创建日志（事务已提交）
                foreach (var wo in workOrdersToAdd)
                    await _operationLogService.AddLogAsync("WorkOrder", wo.Id, "创建",
                        $"工单号={wo.WorkOrderNo}, 订单号={request.SalesOrderNo}, 交货日期={wo.DeliveryDate:yyyy-MM-dd}, 交货状态={EnumHelper.GetDisplayName(wo.DeliveryState)}, 规格={wo.Specification}, 长度状态={EnumHelper.GetDisplayName(wo.LengthStatus)}, 最小长度={wo.MinLength?.ToString("G29")}, 最大长度={wo.MaxLength?.ToString("G29")}, 总支数={wo.TotalQuantity}, 总重量={wo.TotalWeight:G29}kg, 项次数={wo.TotalItemCount}",
                        wo.WorkOrderNo);
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message?.Contains("UK_WorkOrder_WorkOrderNo") == true)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "生成工单时发生唯一键冲突，订单号 {OrderNo}", request.SalesOrderNo);
                throw new BusinessException("生成工单时发生工单号冲突，请稍后重试");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "生成工单失败: 订单号 {OrderNo}", request.SalesOrderNo);
                throw;
            }
        }

        // 刷新读模型（事务已提交，在 using 块之外执行）
        if (_listSummaryService != null) await _listSummaryService.RefreshBySalesOrderAsync(request.SalesOrderNo);
        foreach (var wo in generatedWorkOrders)
            await TryRefreshExecutionSummaryAsync(wo.WorkOrderNo);

        _logger.LogInformation("生成工单成功: 订单号 {OrderNo}, 生成 {Count} 个工单",
            request.SalesOrderNo, generatedWorkOrders.Count);

        return generatedWorkOrders;
    }

    /// <summary>
    /// 更新修改模式：保留现有工单号，仅增删项次并重算汇总
    /// </summary>
    private async Task<List<GeneratedWorkOrderDto>> UpdateWorkOrdersAsync(CreateWorkOrderRequest request)
    {
        // CROSS-MODULE: reads Order.SalesOrders + OrderItems + StandardRegister
        // 1. 获取订单信息
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.OrderNumber == request.SalesOrderNo);
        if (salesOrder == null)
            throw new BusinessException($"订单 {request.SalesOrderNo} 不存在");
        if (salesOrder.Status != SalesOrderStatus.Confirmed)
            throw new BusinessException($"订单 {request.SalesOrderNo} 状态不是已确认，无法修改工单");

        // 2. 获取订单项次（「圆棒」只登记不生产，不参与工单生成与「项次必须全部归入工单」校验）
        var allOrderItems = await _context.OrderItems
            .Include(oi => oi.ProductRequirement)
            .Where(oi => oi.SalesOrderId == salesOrder.Id
                      && oi.PipeManufacturingType != PipeManufacturingType.RoundBar)
            .ToDictionaryAsync(oi => oi.Sequence, oi => oi);

        var standardNos = allOrderItems.Values
            .Where(oi => !string.IsNullOrEmpty(oi.StandardNo))
            .Select(oi => oi.StandardNo).Distinct().ToList();
        var srDict = standardNos.Any()
            ? await _context.StandardRegisters
                .Where(sr => standardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);

        // 3. 验证项次
        foreach (var workOrderGroup in request.WorkOrders)
        {
            foreach (var itemId in workOrderGroup.OrderItemIds)
            {
                if (!allOrderItems.ContainsKey(itemId))
                    throw new BusinessException($"项次序号 {itemId} 不存在或已被删除");
            }
        }

        // 3b. 验证所有项次都已分配到某个工单（防止删除工单后孤儿项次被静默遗漏）
        var assignedItemIds = request.WorkOrders
            .SelectMany(wo => wo.OrderItemIds)
            .ToHashSet();
        var unassignedItems = allOrderItems.Values
            .Where(oi => !assignedItemIds.Contains(oi.Sequence))
            .ToList();
        if (unassignedItems.Count != 0)
        {
            var desc = string.Join("、", unassignedItems.Select(i => $"项次 {i.Sequence}"));
            throw new BusinessException($"以下项次未分配到任何工单，请将其合并到某个工单后提交: {desc}");
        }

        // 4. 验证合并规则
        var mergeFieldErrors = new List<string>();
        foreach (var workOrderGroup in request.WorkOrders)
        {
            var groupItems = workOrderGroup.OrderItemIds
                .Select(id => allOrderItems.GetValueOrDefault(id))
                .OfType<OrderItem>()
                .ToList();
            if (!groupItems.Any()) continue;
            if (groupItems.Count <= 1) continue;

            var firstItem = groupItems.First();
            foreach (var item in groupItems.Skip(1))
            {
                var (isValid, errors) = ValidateMergeFields(firstItem, item);
                if (!isValid)
                {
                    mergeFieldErrors.Add($"分组（项次 {string.Join("、", workOrderGroup.OrderItemIds)}）下的项次 {item.Sequence} 与项次 {firstItem.Sequence} 合并字段不一致:\n  {string.Join("\n  ", errors)}");
                }
            }
        }
        if (mergeFieldErrors.Any())
            throw new BusinessException($"工单分组合并规则验证失败:\n\n{string.Join("\n\n", mergeFieldErrors)}");

        // 5. 加载现有工单，构建 合项次 → WorkOrder 映射
        var existingWorkOrders = await _context.WorkOrders
            .Where(wo => wo.SalesOrderNo == request.SalesOrderNo)
            .ToListAsync();

        var existingByKey = new Dictionary<string, WoEntity>(StringComparer.OrdinalIgnoreCase);
        foreach (var wo in existingWorkOrders)
        {
            existingByKey.TryAdd(wo.CombinedItemNos, wo);
        }

        _logger.LogInformation("订单 {OrderNo} 更新修改: 现有工单 {ExistingCount} 个, 提交分组 {GroupCount} 个",
            request.SalesOrderNo, existingWorkOrders.Count, request.WorkOrders.Count);

        var result = new List<GeneratedWorkOrderDto>();
        var workOrdersToAdd = new List<WoEntity>();
        var rebuildFixedEntries = new List<(int WorkOrderId, string WorkOrderNo, string SalesOrderNo, List<OrderItem> Items)>();
        var newGroupItemsList = new List<List<OrderItem>>();

        // 6. 事务处理
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 7. 遍历提交的分组：匹配现有工单则更新，否则新建
                foreach (var group in request.WorkOrders)
                {
                    var groupItems = group.OrderItemIds
                        .Select(id => allOrderItems.GetValueOrDefault(id))
                        .Where(item => item != null)
                        .Select(x => x!)
                        .ToList();
                    if (!groupItems.Any()) continue;

                    var firstItem = groupItems.First()!;
                    var key = ResolveCombinedItemNos(group);

                    if (existingByKey.TryGetValue(key, out var existingWo))
                    {
                        // 7a. 匹配到现有工单 → 更新
                        matchedKeys.Add(key);

                        var oldItemIds = existingWo.OrderItemIds
                            .Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(id => int.TryParse(id, out var parsed) ? parsed : -1)
                            .Where(id => id > 0)
                            .ToHashSet();
                        var newItemIds = group.OrderItemIds.ToHashSet();

                        bool changed = !oldItemIds.SetEquals(newItemIds);

                        // 始终同步订单级字段（客户简称/业务员/签订日期等变化时也需要更新）
                        var orderLevelChanged = existingWo.Salesman != (salesOrder.Salesman ?? string.Empty)
                            || existingWo.CustomerShortName != salesOrder.CustomerShortName
                            || existingWo.SignDate != salesOrder.SignDate;
                        if (orderLevelChanged)
                        {
                            existingWo.Salesman = salesOrder.Salesman ?? string.Empty;
                            existingWo.CustomerShortName = salesOrder.CustomerShortName;
                            existingWo.SignDate = salesOrder.SignDate;
                            changed = true;
                        }

                        // 同步合并字段（工单头）：订单项次的最新值覆盖原工单快照（2026-12-24）
                        var latestStandardCode = srDict.GetValueOrDefault(firstItem.StandardNo ?? string.Empty)?.StandardNo
                                                 ?? firstItem.StandardNo ?? string.Empty;
                        if (existingWo.DeliveryDate != firstItem.DeliveryDate
                            || existingWo.DelayPenalty != firstItem.DelayPenalty
                            || existingWo.PipeManufacturingType != firstItem.PipeManufacturingType
                            || existingWo.SettlementMethod != firstItem.SettlementMethod
                            || existingWo.StandardCode != latestStandardCode
                            || existingWo.DeliveryState != firstItem.DeliveryState
                            || existingWo.DeliveryStateAppendix != firstItem.DeliveryStateAppendix
                            || existingWo.StandardGrade != firstItem.StandardGrade
                            || existingWo.PlantGrade != firstItem.PlantGrade
                            || existingWo.Specification != firstItem.Specification
                            || existingWo.OuterDiameterNegative != firstItem.OuterDiameterNegative
                            || existingWo.OuterDiameterPositive != firstItem.OuterDiameterPositive
                            || existingWo.WallThicknessNegative != firstItem.WallThicknessNegative
                            || existingWo.WallThicknessPositive != firstItem.WallThicknessPositive
                            || existingWo.WallThicknessType != firstItem.WallThicknessType)
                        {
                            existingWo.DeliveryDate = firstItem.DeliveryDate;
                            existingWo.DelayPenalty = firstItem.DelayPenalty;
                            existingWo.PipeManufacturingType = firstItem.PipeManufacturingType;
                            existingWo.SettlementMethod = firstItem.SettlementMethod;
                            existingWo.StandardCode = latestStandardCode;
                            existingWo.DeliveryState = firstItem.DeliveryState;
                            existingWo.DeliveryStateAppendix = firstItem.DeliveryStateAppendix;
                            existingWo.StandardGrade = firstItem.StandardGrade;
                            existingWo.PlantGrade = firstItem.PlantGrade;
                            existingWo.Specification = firstItem.Specification;
                            existingWo.OuterDiameterNegative = firstItem.OuterDiameterNegative;
                            existingWo.OuterDiameterPositive = firstItem.OuterDiameterPositive;
                            existingWo.WallThicknessNegative = firstItem.WallThicknessNegative;
                            existingWo.WallThicknessPositive = firstItem.WallThicknessPositive;
                            existingWo.WallThicknessType = firstItem.WallThicknessType;
                            changed = true;
                        }

                        if (changed)
                        {
                            existingWo.OrderItemIds = string.Join(",", group.OrderItemIds.Distinct());

                            _logger.LogInformation("更新修改工单: {WorkOrderNo}, 项次 {OldCount}→{NewCount}",
                                existingWo.WorkOrderNo, oldItemIds.Count, newItemIds.Count);
                        }

                        // 始终重算聚合字段（即使项次无变化，也要修复原始生成时的错误值）
                        var (minLength, maxLength, totalQuantity, totalMeters, totalWeight, itemDetails, technicalRequirements) =
                            CalculateAggregates(groupItems, firstItem.LengthStatus);

                        existingWo.LengthStatus = ResolveWorkOrderLengthStatus(firstItem.LengthStatus, minLength, maxLength);
                        existingWo.MinLength = minLength;
                        existingWo.MaxLength = maxLength;
                        existingWo.TotalQuantity = totalQuantity;
                        existingWo.TotalMeters = totalMeters;
                        existingWo.TotalWeight = totalWeight;
                        existingWo.TotalItemCount = groupItems.Count;
                        existingWo.ItemDetails = itemDetails;
                        existingWo.TechnicalRequirements = technicalRequirements;
                        existingWo.Status = WorkOrderStatus.Confirmed;

                        // 记录定尺工单重建项（更新分支，existingWo.Id 已有）
                        rebuildFixedEntries.Add((existingWo.Id, existingWo.WorkOrderNo, existingWo.SalesOrderNo, groupItems));

                        result.Add(new GeneratedWorkOrderDto
                        {
                            Id = existingWo.Id,
                            WorkOrderNo = existingWo.WorkOrderNo,
                            SalesOrderNo = request.SalesOrderNo,
                            CombinedItemNos = existingWo.CombinedItemNos,
                            Status = WorkOrderStatus.Confirmed,
                            TotalQuantity = groupItems.Sum(i => i!.LengthStatus == LengthStatus.Fixed ? (i.Quantity ?? 0) : 0),
                            TotalWeight = groupItems.Sum(i => i!.LengthStatus == LengthStatus.Fixed ? i.TheoreticalWeight : i.ContractWeight),
                            IsModified = true
                        });
                    }
                    else
                    {
                        // 7b. 未匹配到现有工单 → 新建工单
                        var (newMinLength, newMaxLength, newTotalQuantity, newTotalMeters, newTotalWeight, newItemDetails, newTechRequirements) =
                            CalculateAggregates(groupItems, firstItem.LengthStatus);

                        // 工单号格式: {订单号}:{合项次}（例 D26Z22N1001:9~12）
                        var combinedItemNos = ResolveCombinedItemNos(group);
                        var workOrderNo = $"{request.SalesOrderNo}:{combinedItemNos}";

                        var workOrder = new WoEntity
                        {
                            WorkOrderNo = workOrderNo,
                            SalesOrderNo = request.SalesOrderNo,
                            OrderItemIds = string.Join(",", group.OrderItemIds.Distinct()),
                            CombinedItemNos = combinedItemNos,
                            Status = WorkOrderStatus.Confirmed,
                            SignDate = salesOrder.SignDate,
                            Salesman = salesOrder.Salesman ?? string.Empty,
                            CustomerShortName = salesOrder.CustomerShortName,
                            DeliveryDate = firstItem.DeliveryDate,
                            DelayPenalty = firstItem.DelayPenalty,
                            PipeManufacturingType = firstItem.PipeManufacturingType,
                            SettlementMethod = firstItem.SettlementMethod,
                            StandardCode = srDict.GetValueOrDefault(firstItem.StandardNo ?? string.Empty)?.StandardNo ?? firstItem.StandardNo ?? string.Empty,
                            DeliveryState = firstItem.DeliveryState,
                            DeliveryStateAppendix = firstItem.DeliveryStateAppendix,
                            StandardGrade = firstItem.StandardGrade,
                            PlantGrade = firstItem.PlantGrade,
                            Specification = firstItem.Specification,
                            OuterDiameterNegative = firstItem.OuterDiameterNegative,
                            OuterDiameterPositive = firstItem.OuterDiameterPositive,
                            WallThicknessNegative = firstItem.WallThicknessNegative,
                            WallThicknessPositive = firstItem.WallThicknessPositive,
                            WallThicknessType = firstItem.WallThicknessType,
                            LengthStatus = ResolveWorkOrderLengthStatus(firstItem.LengthStatus, newMinLength, newMaxLength),
                            MinLength = newMinLength,
                            MaxLength = newMaxLength,
                            TotalQuantity = newTotalQuantity,
                            TotalMeters = newTotalMeters,
                            TotalWeight = newTotalWeight,
                            TotalItemCount = groupItems.Count,
                            ItemDetails = newItemDetails,
                            TechnicalRequirements = newTechRequirements
                        };

                        workOrdersToAdd.Add(workOrder);
                        newGroupItemsList.Add(groupItems);

                        _logger.LogInformation("更新修改新建工单: {WorkOrderNo}", workOrderNo);
                    }
                }

                // 8. 删除未匹配到的现有工单（项次全部移除）
                foreach (var wo in existingWorkOrders)
                {
                    var key = wo.CombinedItemNos;
                    if (!matchedKeys.Contains(key))
                    {
                        // 清理关联用料计划
                        var semiPlans = await _context.PurchaseSemiPlans
                            .Where(p => p.WorkOrderId == wo.Id).ToListAsync();
                        var finishPlans = await _context.PurchaseFinishedPlans
                            .Where(p => p.WorkOrderId == wo.Id).ToListAsync();
                        var piercingPlans = await _context.RoundBarPiercingPlans
                            .Where(p => p.WorkOrderId == wo.Id).ToListAsync();
                        var fixedLengthRows = await _context.FixedLengthWorkOrders
                            .Where(p => p.WorkOrderId == wo.Id).ToListAsync();

                        if (semiPlans.Any()) _context.PurchaseSemiPlans.RemoveRange(semiPlans);
                        if (finishPlans.Any()) _context.PurchaseFinishedPlans.RemoveRange(finishPlans);
                        if (piercingPlans.Any()) _context.RoundBarPiercingPlans.RemoveRange(piercingPlans);
                        if (fixedLengthRows.Any())
                        {
                            _context.FixedLengthWorkOrders.RemoveRange(fixedLengthRows);
                            // 更新修改删除未匹配工单 → 定尺联通视图数据源变化，主动失效其列表缓存（2026-09-08）
                            _cache.Remove(CacheKeys.FixedLengthWorkOrderList);
                        }

                        // 清理读模型行（删除工单的执行状况不会在后续增量刷新中被清除）
                        var delListSummary = await _context.Set<WorkOrderListSummary>()
                            .FirstOrDefaultAsync(s => s.WorkOrderId == wo.Id);
                        if (delListSummary != null)
                            _context.Set<WorkOrderListSummary>().Remove(delListSummary);
                        var delExecSummary = await _context.Set<WorkOrderExecutionSummary>()
                            .FirstOrDefaultAsync(s => s.WorkOrderId == wo.Id);
                        if (delExecSummary != null)
                            _context.Set<WorkOrderExecutionSummary>().Remove(delExecSummary);

                        _context.WorkOrders.Remove(wo);
                        _logger.LogInformation("更新修改删除工单（无项次）: {WorkOrderNo}", wo.WorkOrderNo);
                    }
                }

                // 9. 保存新建的工单
                if (workOrdersToAdd.Any())
                {
                    await _context.WorkOrders.AddRangeAsync(workOrdersToAdd);
                }

                await _context.SaveChangesAsync();

                // 10. 为新建的工单填充ID
                for (int i = 0; i < workOrdersToAdd.Count; i++)
                {
                    result.Add(new GeneratedWorkOrderDto
                    {
                        Id = workOrdersToAdd[i].Id,
                        WorkOrderNo = workOrdersToAdd[i].WorkOrderNo,
                        SalesOrderNo = request.SalesOrderNo,
                        CombinedItemNos = workOrdersToAdd[i].CombinedItemNos,
                        Status = WorkOrderStatus.Confirmed,
                        TotalQuantity = workOrdersToAdd[i].TotalQuantity,
                        TotalWeight = workOrdersToAdd[i].TotalWeight,
                        IsModified = true
                    });
                }

                // 10b. 重建定尺工单（更新 + 新建，先删旧行再插新行，长度从长到短）
                var fixedRebuildIds = rebuildFixedEntries.Select(e => e.WorkOrderId)
                    .Concat(workOrdersToAdd.Select(w => w.Id))
                    .Distinct()
                    .ToList();
                if (fixedRebuildIds.Count != 0)
                {
                    var oldRows = await _context.FixedLengthWorkOrders
                        .Where(f => fixedRebuildIds.Contains(f.WorkOrderId))
                        .ToListAsync();
                    if (oldRows.Any())
                    {
                        _context.FixedLengthWorkOrders.RemoveRange(oldRows);
                        await _context.SaveChangesAsync();
                    }

                    var newRows = new List<FixedLengthWorkOrder>();
                    foreach (var (wid, wno, so, items) in rebuildFixedEntries)
                        newRows.AddRange(BuildFixedLengthWorkOrders(wid, wno, so, items));
                    for (int i = 0; i < workOrdersToAdd.Count; i++)
                        newRows.AddRange(BuildFixedLengthWorkOrders(
                            workOrdersToAdd[i].Id, workOrdersToAdd[i].WorkOrderNo,
                            workOrdersToAdd[i].SalesOrderNo, newGroupItemsList[i]));

                    if (newRows.Any())
                    {
                        _context.FixedLengthWorkOrders.AddRange(newRows);
                        await _context.SaveChangesAsync();
                    }

                    // 更新修改工单 → FixedLengthWorkOrder 行删除/重建，定尺联通视图数据源变化，主动失效其列表缓存（2026-09-08）
                    _cache.Remove(CacheKeys.FixedLengthWorkOrderList);
                }

                await transaction.CommitAsync();
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "更新修改工单失败: 订单号 {OrderNo}", request.SalesOrderNo);
                throw;
            }
        }

        // 刷新读模型（事务已提交，在 using 块之外执行）
        if (_listSummaryService != null) await _listSummaryService.RefreshBySalesOrderAsync(request.SalesOrderNo);
        var woNos = result.Select(r => r.WorkOrderNo).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        if (woNos.Count != 0) await TryRefreshExecutionSummariesAsync(woNos);

        _logger.LogInformation("更新修改工单成功: 订单号 {OrderNo}, 更新 {UpdatedCount} 个, 新建 {NewCount} 个",
            request.SalesOrderNo, result.Count(r => existingByKey.ContainsKey(r.CombinedItemNos ?? "")),
            workOrdersToAdd.Count);

        return result;
    }

    private (decimal? MinLength, decimal? MaxLength, int TotalQuantity, decimal TotalMeters,
             decimal TotalWeight, string? ItemDetails, RequirementType TechnicalRequirements)
        CalculateAggregates(List<OrderItem> items, LengthStatus lengthStatus)
    {
        decimal? minLength = null;
        decimal? maxLength = null;
        int totalQuantity = 0;
        decimal totalMeters = 0;
        decimal totalWeight = 0;
        var itemDetailsBuilder = new System.Text.StringBuilder();
        bool hasSpecialRequirement = false;
        bool isFixed = lengthStatus.IsFixedFamily();

        foreach (var item in items)
        {
            if (item.MinLength.HasValue)
            {
                if (!minLength.HasValue || item.MinLength < minLength) minLength = item.MinLength;
            }
            if (item.MaxLength.HasValue)
            {
                if (!maxLength.HasValue || item.MaxLength > maxLength) maxLength = item.MaxLength;
            }

            if (item.ProductRequirement != null && item.ProductRequirement.RequirementType == RequirementType.Special)
                hasSpecialRequirement = true;

            if (isFixed)
            {
                totalQuantity += item.Quantity ?? 0;
                totalMeters += item.Meters ?? 0;
                totalWeight += item.TheoreticalWeight;
            }
            else
            {
                totalWeight += item.ContractWeight;
            }
        }

        // 明细：仅当工单项次数 > 1 时生成（单项次无需明细）；定尺族 #项次-长度mm,支数支；非定尺 #项次,合同重量Kg；
        if (items.Count > 1)
        {
            foreach (var item in items)
            {
                if (isFixed)
                {
                    if (item.Quantity.HasValue && item.Quantity > 0 && item.MaxLength.HasValue && item.MaxLength > 0)
                        itemDetailsBuilder.Append($"#{item.Sequence}-{item.MaxLength.Value.ToString("G29")}mm,{item.Quantity}支；");
                }
                else if (item.ContractWeight > 0)
                {
                    itemDetailsBuilder.Append($"#{item.Sequence},{item.ContractWeight.ToString("G29")}Kg；");
                }
            }
        }

        var technicalRequirements = hasSpecialRequirement ? RequirementType.Special : RequirementType.Normal;

        return (minLength, maxLength, totalQuantity, totalMeters, totalWeight,
                itemDetailsBuilder.Length > 0 ? itemDetailsBuilder.ToString() : null, technicalRequirements);
    }

    /// <summary>
    /// 按长度聚合构建定尺工单数据
    /// 仅取定尺项次（LengthStatus=Fixed 且 Quantity>0 且 MaxLength>0），同长度 Quantity 求和，长度从长到短排列
    /// </summary>
    private List<FixedLengthWorkOrder> BuildFixedLengthWorkOrders(
        int workOrderId, string workOrderNo, string salesOrderNo, List<OrderItem> groupItems)
    {
        return groupItems
            .Where(i => i.LengthStatus == LengthStatus.Fixed && i.Quantity.HasValue && i.Quantity > 0 && i.MaxLength.HasValue && i.MaxLength > 0)
            .GroupBy(i => i.MaxLength!.Value)
            .Select(g => new FixedLengthWorkOrder
            {
                WorkOrderId = workOrderId,
                WorkOrderNo = workOrderNo,
                SalesOrderNo = salesOrderNo,
                Length = g.Key,
                PlannedQuantity = g.Sum(i => i.Quantity!.Value)
            })
            .OrderByDescending(f => f.Length)
            .ToList();
    }

    #endregion

    #region 工单管理

    public async Task<List<WorkOrderListDto>> GetAllListAsync()
    {
        var workOrders = _context.WorkOrders.AsNoTracking();
        var items = await _context.Set<WorkOrderListSummary>()
            .AsNoTracking()
            .OrderByDescending(s => s.CreatedTime)
            .Select(s => new WorkOrderListDto
            {
                Id = s.WorkOrderId,
                WorkOrderNo = s.WorkOrderNo,
                SalesOrderNo = s.SalesOrderNo,
                CombinedItemNos = s.CombinedItemNos ?? "",
                SignDate = s.SignDate,
                Salesman = s.Salesman,
                CustomerShortName = s.CustomerShortName,
                DeliveryDate = s.DeliveryDate,
                DelayPenalty = s.DelayPenalty,
                SettlementMethod = Enum.Parse<SettlementMethod>(s.SettlementMethod),
                PlantGrade = s.PlantGrade,
                PipeManufacturingType = Enum.Parse<PipeManufacturingType>(s.MaterialName),
                Specification = s.Specification,
                LengthStatus = Enum.Parse<LengthStatus>(s.LengthStatus),
                MinLength = s.MinLength,
                MaxLength = s.MaxLength,
                TotalQuantity = s.TotalQuantity,
                TotalWeight = s.TotalWeight,
                DeliveryState = Enum.Parse<DeliveryState>(s.DeliveryState),
                // 批七十一 三字段：读模型无列，回查源 WorkOrder（Option B：关联子查询，零迁移、恒实时）
                DeliveryStateAppendix = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault(),
                StandardGrade = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault(),
                WallThicknessType = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.WallThicknessType).FirstOrDefault(),
                TotalItemCount = s.TotalItemCount,
                Status = (WorkOrderStatus)s.Status,
                CreatedTime = s.CreatedTime,
                MaterialPlanStatus = (MaterialPlanStatus)s.MaterialPlanStatus,
                MaterialPlanRate = s.MaterialPlanRate,
                LatestPlanDate = s.LatestPlanDate,
                SemiPlanTotalWeight = s.SemiPlanTotalWeight,
                SemiPlanTotalPieces = s.SemiPlanTotalPieces,
                FinishedPlanTotalWeight = s.FinishedPlanTotalWeight,
                FinishedPlanTotalPieces = s.FinishedPlanTotalPieces,
                PiercingPlanTotalWeight = s.PiercingPlanTotalWeight,
                PiercingPlanTotalPieces = s.PiercingPlanTotalPieces,
                MaxStandardCycle = s.MaxStandardCycle,
                WorkOrderMaxStandardCycle = s.WorkOrderMaxStandardCycle,
                CapacityWorkDays = s.CapacityWorkDays,
                TheoreticalCutoffDate = s.TheoreticalCutoffDate,
                MaterialPlanProportion = s.MaterialPlanProportion,
                LatestRequiredDate = s.LatestRequiredDate
            })
            .ToListAsync();

        return items;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.WorkOrderFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var items = await _context.Set<WorkOrderListSummary>()
                .AsNoTracking()
                .Select(s => new
                {
                    s.WorkOrderNo,
                    s.SalesOrderNo,
                    s.SignDate,
                    s.Salesman,
                    s.CustomerShortName,
                    s.DeliveryDate,
                    s.PlantGrade,
                    s.Specification,
                    s.LatestPlanDate,
                    s.LatestRequiredDate,
                    s.TheoreticalCutoffDate,
                    s.CombinedItemNos,
                    s.CreatedBy,
                    s.CreatedTime,
                    s.UpdatedBy,
                    s.UpdatedTime
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["WorkOrderNo"] = items.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["SalesOrderNo"] = items.Select(x => x.SalesOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["CombinedItemNos"] = items.Select(x => x.CombinedItemNos).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedBy"] = items.Select(x => x.CreatedBy).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedTime"] = items.Select(x => x.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedBy"] = items.Select(x => x.UpdatedBy).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = items.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["SignDate"] = items.Select(x => x.SignDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["Salesman"] = items.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = items.Select(x => x.CustomerShortName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DeliveryDate"] = items.Select(x => x.DeliveryDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["PlantGrade"] = items.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = items.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["LatestPlanDate"] = items.Select(x => x.LatestPlanDate?.ToString("yyyy-MM-dd")).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["LatestRequiredDate"] = items.Select(x => x.LatestRequiredDate?.ToString("yyyy-MM-dd")).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["TheoreticalCutoffDate"] = items.Select(x => x.TheoreticalCutoffDate?.ToString("yyyy-MM-dd")).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["RawMaterialLockRemark"] = _context.Set<WorkOrderExecutionSummary>()
                    .Where(e => e.RawMaterialLockRemark != null)
                    .Select(e => e.RawMaterialLockRemark!)
                    .Distinct().OrderBy(x => x).ToList(),
                ["UrgencyLevel"] = _context.Set<WorkOrderExecutionSummary>()
                    .Where(e => e.UrgencyLevel != null)
                    .Select(e => e.UrgencyLevel!)
                    .Distinct().OrderBy(x => x).ToList(),
                // 批七十一 两字符串字段（读模型无列，取源 WorkOrder DISTINCT；壁厚类型走前端枚举选项，不走此出口）
                ["StandardGrade"] = _context.WorkOrders
                    .Where(w => w.StandardGrade != null)
                    .Select(w => w.StandardGrade!)
                    .Distinct().OrderBy(x => x).ToList(),
                ["DeliveryStateAppendix"] = _context.WorkOrders
                    .Where(w => w.DeliveryStateAppendix != null)
                    .Select(w => w.DeliveryStateAppendix!)
                    .Distinct().OrderBy(x => x).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<PagedResult<WorkOrderListItemDto>> GetPagedAsync(WorkOrderQueryParams query)
    {
        return await GetPagedBasicAsync(query);
    }

    public async Task<PagedResult<WorkOrderListDto>> GetPagedWithPlansAsync(WorkOrderQueryParams query, MaterialPlanLinkFilterDto? linkFilter = null)
    {
        return await GetPagedEnrichedAsync(query, linkFilter);
    }


    #region 工单分页查询基础方法

    /// <summary>
    /// 基础分页查询：直接查 WorkOrder 表，返回精简 DTO（不含用料计划聚合数据）
    /// </summary>
    private async Task<PagedResult<WorkOrderListItemDto>> GetPagedBasicAsync(WorkOrderQueryParams query)
    {
        var workOrderQuery = _context.WorkOrders.AsNoTracking().AsQueryable();

        if (!string.IsNullOrEmpty(query.SalesOrderNo))
            workOrderQuery = workOrderQuery.Where(wo => wo.SalesOrderNo.Contains(query.SalesOrderNo));
        if (query.Status.HasValue)
            workOrderQuery = workOrderQuery.Where(wo => wo.Status == (WorkOrderStatus)query.Status.Value);
        if (!string.IsNullOrEmpty(query.Specification))
            workOrderQuery = workOrderQuery.Where(wo => wo.Specification.Contains(query.Specification));
        if (!string.IsNullOrEmpty(query.PlantGrade))
            workOrderQuery = workOrderQuery.Where(wo => wo.PlantGrade.Contains(query.PlantGrade));
        if (!string.IsNullOrEmpty(query.Salesman))
            workOrderQuery = workOrderQuery.Where(wo => wo.Salesman.Contains(query.Salesman));
        if (!string.IsNullOrEmpty(query.CustomerShortName))
            workOrderQuery = workOrderQuery.Where(wo => wo.CustomerShortName != null && wo.CustomerShortName.Contains(query.CustomerShortName));
        if (query.DeliveryDateStart.HasValue)
            workOrderQuery = workOrderQuery.Where(wo => wo.DeliveryDate >= query.DeliveryDateStart.Value);
        if (query.DeliveryDateEnd.HasValue)
            workOrderQuery = workOrderQuery.Where(wo => wo.DeliveryDate < query.DeliveryDateEnd.Value.AddDays(1));
        if (query.SignDateFrom.HasValue)
            workOrderQuery = workOrderQuery.Where(wo => wo.SignDate >= query.SignDateFrom.Value);
        if (query.SignDateTo.HasValue)
            workOrderQuery = workOrderQuery.Where(wo => wo.SignDate < query.SignDateTo.Value.AddDays(1));

        // 关键字模糊搜索：工单号/订单号/业务员/牌号/规格/最终用户/标准牌号/交态附录
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keyword = query.Keyword;
            workOrderQuery = workOrderQuery.Where(wo =>
                wo.WorkOrderNo.Contains(keyword) ||
                wo.SalesOrderNo.Contains(keyword) ||
                wo.Salesman.Contains(keyword) ||
                wo.PlantGrade.Contains(keyword) ||
                wo.Specification.Contains(keyword) ||
                (wo.CustomerShortName != null && wo.CustomerShortName.Contains(keyword)) ||
                (wo.StandardGrade != null && wo.StandardGrade.Contains(keyword)) ||
                (wo.DeliveryStateAppendix != null && wo.DeliveryStateAppendix.Contains(keyword))
            );
        }

        // ===== 应用 ExcelFilter 筛选条件（JSON 筛选器） =====
        workOrderQuery = workOrderQuery.ApplyFilters(query.Filters);

        var totalCount = await workOrderQuery.CountAsync();
        workOrderQuery = workOrderQuery.ApplySort(query.SortBy ?? "CreatedTime", query.IsDescending);

        var workOrders = await workOrderQuery
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        var items = workOrders.Select(wo => ToListItemDto(wo)).ToList();

        return new PagedResult<WorkOrderListItemDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    #endregion

    #region 用料计划三级聚合

    /// <summary>
    /// 含用料计划聚合的分页查询（从 WorkOrderListSummary 读模型查询）
    /// </summary>
    /// <summary>
    /// 「待投料量汇总」卡片点击联动筛选（备注/计划性，严格限定 ScheduleStage=2 原料锁定）。
    /// 成购矩阵联动（PurchaseOnly=true）按「包含」口径限定：成品采购计划量 &gt; 0（含单一成品采购）；
    /// 待投料矩阵联动（ExcludeSingleFinishPurchase=true）排除「单一成品采购」工单，与卡片待投料口径同步。
    /// 拆行伪键（2026-12 改版）：卡片拆行后「备注」可能是 <see cref="RawMaterialLockMatrixRows"/> 伪键。
    /// **待投料矩阵 7 行**：
    /// · 完善用料（<see cref="RawMaterialLockRemarkKeys.ImprovePlan"/>）/ 质量补料（<see cref="RawMaterialLockRemarkKeys.QualityReplenish"/>）
    ///   → 粗略补料量 &gt; 0 ⟺ 估算投料总比 &lt; 105%（<see cref="MaterialPlanExecutionExpressions.EstimatedInputRatioBelow"/>）；
    /// · 执行用料 5 阶段伪键 → 各自阶段量 &gt; 0（与矩阵格逐格同源，原料侧 = 穿孔 + 荒管，剔除成品档、不门控；
    ///   阶段⑤非计划料 = 库料未开卡 + 库料本工单使用，2026-12 起无计划工单库料出库计入）。
    /// **成购矩阵 4 行**（PurchaseOnly=true，2026-12 用户决策拆 4 阶段）：
    /// · 未购行 = 成品未购量（门控）/ 已购未至 = `FinishPendingWeight` /
    ///   已至在库 = `FinishPendingOutWeight` / 已出库未开卡 = `FinishOutSelfUnopenedWeight`（均 &gt; 0）。
    /// **成购 4 阶段与待投料 5 阶段行键互不重叠** → 各按自身口径过滤，不叠加。
    /// ⚠️ 待投料侧「未购」行取**原料侧**未购量（两档：圆棒穿孔 / 荒管，2026-09-17 修正剔除成品档），
    /// 与 <c>RawMaterialLockPlanAndExecutionService</c> 的矩阵格 / 下钻弹窗三处同源。
    /// ⚠️ 结构：执行摘要侧条件按行**逐个叠加**在公共条件 <c>execBase</c> 之上（EF 组合为同一 EXISTS 子查询内的 AND）。
    /// ⚠️ private static 以便单测反射调用 + <c>ToQueryString()</c> 验证 SQL 可翻译（无 DB 连接）。
    /// </summary>
    private static IQueryable<WorkOrderListSummary> ApplyMaterialPlanLinkFilter(
        IQueryable<WorkOrderListSummary> summaryQuery,
        IQueryable<WorkOrderExecutionSummary> execSummary,
        MaterialPlanLinkFilterDto? linkFilter)
    {
        if (linkFilter == null || (string.IsNullOrEmpty(linkFilter.Remark) && string.IsNullOrEmpty(linkFilter.Urgency)))
            return summaryQuery;

        var linkRemarkKey = string.IsNullOrEmpty(linkFilter.Remark)
            ? null
            : RawMaterialLockMatrixRows.ToRemarkKey(linkFilter.Remark);
        // 成购（外购成品）4 阶段行（2026-12 用户决策）：未购 / 已购未至 / 已至在库 / 已出库未开卡
        var isFinishUnpurchasedRow = linkFilter.Remark == RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased;
        var isFinishOrderedPendingRow = linkFilter.Remark == RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending;
        var isFinishArrivedPendingOutRow = linkFilter.Remark == RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut;
        var isFinishOutSelfUnopenedRow = linkFilter.Remark == RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened;
        // 3% 比例容差 + 200kg 绝对下限捕获为局部变量供 SQL 参数化
        // （与 DTO UnpurchasedWeight / TotalMissingWeight 的 MaterialPlanToleranceProvider.IsSignificantGap 同源）
        var linkTol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        var linkMinW = MaterialPlanToleranceProvider.GapMinWeight;

        // ① 执行摘要侧**公共条件**（行条件之前的全部限定）——「两量之和」行的 OR 析取复用它，避免重复长片段
        var execBase = execSummary.Where(e => e.ScheduleStage == 2
            && (string.IsNullOrEmpty(linkRemarkKey) || e.RawMaterialLockRemark == linkRemarkKey)
            && (string.IsNullOrEmpty(linkFilter.Urgency) || e.UrgencyLevel == linkFilter.Urgency)
            && (!linkFilter.PurchaseOnly || e.FinishPlanWeight > 0)
            && (!linkFilter.ExcludeSingleFinishPurchase || !(
                e.FinishPlanWeight > 0
                && e.PiercingPlanWeight <= 0
                && e.SemiPlanWeight <= 0)));

        // ② 行条件谓词（各写一处；EF 组合为 EXISTS 子查询内的 AND）
        //    ⚠️ 与 <c>RawMaterialLockPlanAndExecutionService</c> 的私有助手方法逐一对应（矩阵格 / 下钻 / 联动三处同源）

        // 成购阶段①未购 = 成品计划 − 成品已采购（显著门控「> 计划×3% 或 > 200kg」）> 0
        Expression<Func<WorkOrderExecutionSummary, bool>> finishUnpurchasedPred = e =>
            ((e.FinishPlanWeight - e.FinishOrderWeight > e.FinishPlanWeight * linkTol)
                || (e.FinishPlanWeight - e.FinishOrderWeight > linkMinW)
                ? e.FinishPlanWeight - e.FinishOrderWeight : 0m) > 0m;

        // ③ 执行档按行叠加：待投料侧 = 5 阶段，成购侧 = 成品 4 阶段
        var execQuery = execBase;
        if (linkFilter.Remark == RawMaterialLockRemarkKeys.ImprovePlan
            || linkFilter.Remark == RawMaterialLockRemarkKeys.QualityReplenish)
        {
            // 完善用料 / 质量补料（待投料单行）：粗略补料量 > 0 ⟺ 估算投料总比 < 105%（不门控）
            execQuery = execQuery.Where(MaterialPlanExecutionExpressions.EstimatedInputRatioBelow(
                MaterialPlanEstimateHelper.EstimatedInputUpperFactor * 100m));
        }
        else if (RawMaterialLockMatrixRows.IsExecuteStageKey(linkFilter.Remark))
        {
            // 执行用料 5 阶段：各自阶段量 > 0（原料侧 = 穿孔 + 荒管，剔除成品档；与矩阵格同源）
            var stagePred = linkFilter.Remark switch
            {
                RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased =>
                    MaterialPlanExecutionExpressions.WeightGreaterThanZero(MaterialPlanExecutionExpressions.RawPlanUnpurchasedWeight),
                RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending =>
                    MaterialPlanExecutionExpressions.WeightGreaterThanZero(MaterialPlanExecutionExpressions.RawOrderedPendingWeight),
                RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut =>
                    MaterialPlanExecutionExpressions.WeightGreaterThanZero(MaterialPlanExecutionExpressions.RawArrivedPendingOutWeight),
                RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened =>
                    MaterialPlanExecutionExpressions.WeightGreaterThanZero(MaterialPlanExecutionExpressions.RawOutSelfUnopenedWeight),
                _ => // ExecutePlan_Unplanned（非计划料 = 库料未开卡 + 库料本工单使用）
                    MaterialPlanExecutionExpressions.WeightGreaterThanZero(MaterialPlanExecutionExpressions.ExecutePlanUnplannedWeight),
            };
            execQuery = execQuery.Where(stagePred);
        }
        else if (isFinishUnpurchasedRow)
            execQuery = execQuery.Where(finishUnpurchasedPred);
        else if (isFinishOrderedPendingRow)
            execQuery = execQuery.Where(MaterialPlanExecutionExpressions.WeightGreaterThanZero(
                MaterialPlanExecutionExpressions.FinishOrderedPendingWeight));
        else if (isFinishArrivedPendingOutRow)
            execQuery = execQuery.Where(MaterialPlanExecutionExpressions.WeightGreaterThanZero(
                MaterialPlanExecutionExpressions.FinishArrivedPendingOutWeight));
        else if (isFinishOutSelfUnopenedRow)
            execQuery = execQuery.Where(MaterialPlanExecutionExpressions.WeightGreaterThanZero(
                MaterialPlanExecutionExpressions.FinishOutSelfUnopenedWeight));

        // 主查询：公共条件 + 行条件（AND）命中同一执行摘要行 → 该工单在列
        return summaryQuery.Where(s => execQuery.Any(e => e.WorkOrderId == s.WorkOrderId));
    }

    private async Task<PagedResult<WorkOrderListDto>> GetPagedEnrichedAsync(WorkOrderQueryParams query, MaterialPlanLinkFilterDto? linkFilter = null)
    {
        var summaryQuery = _context.Set<WorkOrderListSummary>().AsNoTracking().AsQueryable();
        // 批七十一 三字段（标准牌号/交态附录/壁厚类型）读模型无列，统一回查源 WorkOrder（Option B：零迁移、恒实时）
        var workOrders = _context.WorkOrders.AsNoTracking();

        // 只查询 WorkOrders 表中仍存在的工单（避免已物理删除的工单脏数据残留）
        summaryQuery = summaryQuery.Where(s => _context.WorkOrders.Any(wo => wo.Id == s.WorkOrderId));

        if (!string.IsNullOrEmpty(query.SalesOrderNo))
            summaryQuery = summaryQuery.Where(s => s.SalesOrderNo.Contains(query.SalesOrderNo));
        if (query.Status.HasValue)
            summaryQuery = summaryQuery.Where(s => s.Status == query.Status.Value);
        if (!string.IsNullOrEmpty(query.Specification))
            summaryQuery = summaryQuery.Where(s => s.Specification.Contains(query.Specification));
        if (!string.IsNullOrEmpty(query.PlantGrade))
            summaryQuery = summaryQuery.Where(s => s.PlantGrade.Contains(query.PlantGrade));
        if (!string.IsNullOrEmpty(query.Salesman))
            summaryQuery = summaryQuery.Where(s => s.Salesman.Contains(query.Salesman));
        if (!string.IsNullOrEmpty(query.CustomerShortName))
            summaryQuery = summaryQuery.Where(s => s.CustomerShortName != null && s.CustomerShortName.Contains(query.CustomerShortName));
        if (query.DeliveryDateStart.HasValue)
            summaryQuery = summaryQuery.Where(s => s.DeliveryDate >= query.DeliveryDateStart.Value);
        if (query.DeliveryDateEnd.HasValue)
            summaryQuery = summaryQuery.Where(s => s.DeliveryDate < query.DeliveryDateEnd.Value.AddDays(1));
        if (query.SignDateFrom.HasValue)
            summaryQuery = summaryQuery.Where(s => s.SignDate >= query.SignDateFrom.Value);
        if (query.SignDateTo.HasValue)
            summaryQuery = summaryQuery.Where(s => s.SignDate < query.SignDateTo.Value.AddDays(1));

        // 关键字模糊搜索：工单号/订单号/业务员/最终用户/牌号/规格/标准牌号/交态附录
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keyword = query.Keyword;
            summaryQuery = summaryQuery.Where(s =>
                s.WorkOrderNo.Contains(keyword) ||
                s.SalesOrderNo.Contains(keyword) ||
                s.Salesman.Contains(keyword) ||
                s.PlantGrade.Contains(keyword) ||
                s.Specification.Contains(keyword) ||
                (s.CustomerShortName != null && s.CustomerShortName.Contains(keyword)) ||
                (s.MaterialPlanProportion != null && s.MaterialPlanProportion.Contains(keyword)) ||
                // 批七十一 三字段中的两个字符串字段：读模型无列，回查源 WorkOrder
                workOrders.Where(w => w.Id == s.WorkOrderId && (
                    (w.StandardGrade != null && w.StandardGrade.Contains(keyword)) ||
                    (w.DeliveryStateAppendix != null && w.DeliveryStateAppendix.Contains(keyword)))).Any()
            );
        }

        // ===== 计划类型筛选（前端复选框：未勾选的计划类型需排除） =====
        if (!string.IsNullOrEmpty(query.PlanTypeFilter))
        {
            var selectedTypes = query.PlanTypeFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.ToLowerInvariant())
                .ToHashSet();

            // 未勾选的计划类型：对应重量/支数必须为 0（表示该工单不使用此计划类型）
            if (!selectedTypes.Contains("piercing"))
                summaryQuery = summaryQuery.Where(s => (s.PiercingPlanTotalWeight == null || s.PiercingPlanTotalWeight == 0) &&
                                                       (s.PiercingPlanTotalPieces == null || s.PiercingPlanTotalPieces == 0));
            if (!selectedTypes.Contains("semi"))
                summaryQuery = summaryQuery.Where(s => (s.SemiPlanTotalWeight == null || s.SemiPlanTotalWeight == 0) &&
                                                       (s.SemiPlanTotalPieces == null || s.SemiPlanTotalPieces == 0));
            if (!selectedTypes.Contains("finish"))
                summaryQuery = summaryQuery.Where(s => (s.FinishedPlanTotalWeight == null || s.FinishedPlanTotalWeight == 0) &&
                                                       (s.FinishedPlanTotalPieces == null || s.FinishedPlanTotalPieces == 0));
        }

        // ===== 应用 ExcelFilter 筛选条件 =====
        // 跨表字段分两类，均需关联子查询筛选（读模型无该列，ApplyFilters 按实体属性反射会静默跳过）：
        // ① 来自 WorkOrderExecutionSummary：主号-关注/主号-原锁类型/主号-计划性/工单投料状态
        // ② 来自 WorkOrder（批七十一 三字段）：标准牌号/交态附录/壁厚类型
        var execSummary = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var orderSummaries = _context.Set<OrderListSummary>().AsNoTracking();
        var execFilters = query.Filters?
            .Where(f => f.Field is "ScheduleStage" or "RawMaterialLockRemark" or "UrgencyLevel" or "InputStatus"
                or "EstimatedInputStatus" or "FlowStatus" or "PlanInputConsistency"
                or "StandardGrade" or "DeliveryStateAppendix" or "WallThicknessType" or "OrderScheduleStage")
            .ToList();
        var remainingFilters = query.Filters?
            .Where(f => f.Field is not ("ScheduleStage" or "RawMaterialLockRemark" or "UrgencyLevel" or "InputStatus"
                or "EstimatedInputStatus" or "FlowStatus" or "PlanInputConsistency"
                or "StandardGrade" or "DeliveryStateAppendix" or "WallThicknessType" or "OrderScheduleStage"))
            .ToList();
        if (execFilters != null)
        {
            foreach (var f in execFilters)
            {
                if (f.Operator != "in" || f.Values == null || f.Values.Count == 0) continue;
                switch (f.Field)
                {
                    case "OrderScheduleStage":
                        // 订单阶段（跨表：订单号 → OrderListSummary.ScheduleStage）；空串=未排（无订单读模型行）
                        var orderStageVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        var includeUnplannedOrder = f.Values.Any(string.IsNullOrWhiteSpace);
                        if (includeUnplannedOrder && orderStageVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                !orderSummaries.Any(o => o.OrderNumber == s.SalesOrderNo)
                                || orderSummaries.Any(o => o.OrderNumber == s.SalesOrderNo
                                    && o.ScheduleStage != null && orderStageVals.Contains(o.ScheduleStage.Value)));
                        else if (includeUnplannedOrder)
                            summaryQuery = summaryQuery.Where(s =>
                                !orderSummaries.Any(o => o.OrderNumber == s.SalesOrderNo));
                        else if (orderStageVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                orderSummaries.Any(o => o.OrderNumber == s.SalesOrderNo
                                    && o.ScheduleStage != null && orderStageVals.Contains(o.ScheduleStage.Value)));
                        break;
                    case "ScheduleStage":
                        var ssVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        if (ssVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && ssVals.Contains(e.ScheduleStage)).Any());
                        break;
                    case "RawMaterialLockRemark":
                        summaryQuery = summaryQuery.Where(s =>
                            execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && f.Values.Contains(e.RawMaterialLockRemark ?? "")).Any());
                        break;
                    case "UrgencyLevel":
                        summaryQuery = summaryQuery.Where(s =>
                            execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && f.Values.Contains(e.UrgencyLevel ?? "")).Any());
                        break;
                    case "InputStatus":
                        var inputStatusVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        if (inputStatusVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && inputStatusVals.Contains(e.InputStatus)).Any());
                        break;
                    case "EstimatedInputStatus":
                        // 估算用料状态（工单用料页「投料执行实况」组，int 4 档，与 WorkOrderExecutionSummary.EstimatedInputStatus 同源）
                        var estimatedStatusVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        if (estimatedStatusVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && estimatedStatusVals.Contains(e.EstimatedInputStatus)).Any());
                        break;
                    case "FlowStatus":
                        // 批次料状态（工单用料页「投料执行实况」组，与 WorkOrderExecutionSummary.FlowStatus 同源）
                        var flowStatusVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        if (flowStatusVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId && flowStatusVals.Contains(e.FlowStatus)).Any());
                        break;
                    case "PlanInputConsistency":
                        // 核查-用投料（计算列）：0「-」/1「疑问」，谓词由 MaterialPlanExecutionExpressions 统一构造
                        var consistencyVals = f.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
                        if (consistencyVals.Count is 1)
                        {
                            var consistencyPredicate = MaterialPlanExecutionExpressions.PlanInputConsistencyIs(consistencyVals[0]);
                            summaryQuery = summaryQuery.Where(s =>
                                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Where(consistencyPredicate).Any());
                        }
                        break;
                    case "StandardGrade":
                        summaryQuery = summaryQuery.Where(s =>
                            workOrders.Where(w => w.Id == s.WorkOrderId && f.Values.Contains(w.StandardGrade ?? "")).Any());
                        break;
                    case "DeliveryStateAppendix":
                        summaryQuery = summaryQuery.Where(s =>
                            workOrders.Where(w => w.Id == s.WorkOrderId && f.Values.Contains(w.DeliveryStateAppendix ?? "")).Any());
                        break;
                    case "WallThicknessType":
                        var wallThicknessVals = f.Values
                            .Select(v => Enum.TryParse<WallThicknessType>(v, out var t) ? (WallThicknessType?)t : null)
                            .Where(v => v.HasValue).Select(v => v!.Value).ToList();
                        if (wallThicknessVals.Count > 0)
                            summaryQuery = summaryQuery.Where(s =>
                                workOrders.Where(w => w.Id == s.WorkOrderId && wallThicknessVals.Contains(w.WallThicknessType)).Any());
                        break;
                }
            }
        }
        // ===== 应用「待投料量汇总」卡片点击联动筛选（备注/计划性，严格限定 ScheduleStage=2 原料锁定） =====
        summaryQuery = ApplyMaterialPlanLinkFilter(summaryQuery, execSummary, linkFilter);
        // ===== 应用「错误-用料计划及其执行」卡片点击联动筛选（主号-关注档位 + 字段>0） =====
        // 点击「生产执行/成品检验/工单完成 + 理论原料未至」→ ScheduleStage=X AND TotalMissingWeight>0（3% 门槛口径）
        // 点击「生产执行/成品检验/工单完成 + 工单到料未投」→ ScheduleStage=X AND PendingInputWeight>0（Max(0, 现可投料总重−已投)）
        if (linkFilter != null && linkFilter.ScheduleStage.HasValue)
        {
            var stage = linkFilter.ScheduleStage.Value;
            // 理论原料未至「> 计划×3% 或 > 200kg」门槛（与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径；捕获局部变量供 SQL 参数化）
            var stageMissingTol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
            var stageMissingMinW = MaterialPlanToleranceProvider.GapMinWeight;
            summaryQuery = summaryQuery.Where(s =>
                execSummary.Where(e => e.WorkOrderId == s.WorkOrderId
                    && e.ScheduleStage == stage
                    && (!linkFilter.HasMissingWeight || (
                        ((e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                               
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               ))
                            > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                               ) * stageMissingTol)
                        || ((e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                               )
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               ) > stageMissingMinW)))
                    && (!linkFilter.HasPendingInputWeight || (
                        e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                           
                            - e.InputWeight > 0m))).Any());
        }
        summaryQuery = summaryQuery.ApplyFilters(remainingFilters);

        var totalCount = await summaryQuery.CountAsync();

        // ===== 排序 =====
        // 跨表字段（WorkOrderExecutionSummary）排序需关联子查询（ApplySort 反射实体属性，无法处理跨表字段）
        var sortBy = query.SortBy ?? "CreatedTime";
        // 理论缺失总料重容差（缺口 > 计划投料总重×3% 才取值）：与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径（SQL 可翻译，捕获局部变量参数化）
        var missingWeightTol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        // 200kg 绝对下限（与 3% 同为「同时满足才忽略」的忽略条件之一，详见 MaterialPlanToleranceProvider.IsSignificantGap）
        var missingWeightMinW = MaterialPlanToleranceProvider.GapMinWeight;
        if (sortBy is "ScheduleStage" or "RawMaterialLockRemark" or "UrgencyLevel" or "InputWeight" or "InputOutputRatio" or "InputStatus" or "PendingInputWeight" or "TotalMissingWeight" or "UnpurchasedWeight" or "InTransitWeight"
            or "PlanUnpurchasedWeight" or "OrderedPendingWeight" or "ArrivedPendingBatchWeight" or "DivertedPlanWeight" or "UnplannedUsedWeight" or "UnplannedPendingWeight"
            or "PendingInputTotalWeight" or "TotalBatchInputWeight" or "PlanMaterialInputWeight" or "EstimatedInputRatio" or "EstimatedInputStatus"
            or "TotalInputWeight" or "InputFlowRatio" or "NonBatchInputWeight" or "PendingFlowRatio"
            or "FlowStatus" or "FlowOutputRatio" or "NonBatchFlowRatio" or "PlanInputConsistency"
            or "StandardGrade" or "DeliveryStateAppendix" or "WallThicknessType" or "OrderScheduleStage")
        {
            switch (sortBy)
            {
                case "OrderScheduleStage":
                    // 订单阶段（跨表：订单号 → OrderListSummary.ScheduleStage）；未排（null）以 99 排最后
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => orderSummaries.Where(o => o.OrderNumber == s.SalesOrderNo).Select(o => (int?)o.ScheduleStage).FirstOrDefault() ?? 99)
                        : summaryQuery.OrderBy(s => orderSummaries.Where(o => o.OrderNumber == s.SalesOrderNo).Select(o => (int?)o.ScheduleStage).FirstOrDefault() ?? 99);
                    break;
                case "StandardGrade":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault())
                        : summaryQuery.OrderBy(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault());
                    break;
                case "DeliveryStateAppendix":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault())
                        : summaryQuery.OrderBy(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault());
                    break;
                case "WallThicknessType":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => (WallThicknessType?)w.WallThicknessType).FirstOrDefault())
                        : summaryQuery.OrderBy(s => workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => (WallThicknessType?)w.WallThicknessType).FirstOrDefault());
                    break;
                case "ScheduleStage":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.ScheduleStage).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.ScheduleStage).FirstOrDefault());
                    break;
                case "RawMaterialLockRemark":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.RawMaterialLockRemark).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.RawMaterialLockRemark).FirstOrDefault());
                    break;
                case "UrgencyLevel":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.UrgencyLevel).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.UrgencyLevel).FirstOrDefault());
                    break;
                case "InputWeight":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputWeight).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputWeight).FirstOrDefault());
                    break;
                case "InputOutputRatio":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputOutputRatio).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputOutputRatio).FirstOrDefault());
                    break;
                case "InputStatus":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.InputStatus).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.InputStatus).FirstOrDefault());
                    break;
                case "PendingInputWeight":
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                            .Select(e => (decimal?)(
                                e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               
 - e.InputWeight > 0m
                                    ? e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
 - e.InputWeight
                                    : 0m)).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                            .Select(e => (decimal?)(
                                e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               
 - e.InputWeight > 0m
                                    ? e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
 - e.InputWeight
                                    : 0m)).FirstOrDefault());
                    break;
                case "TotalMissingWeight":
                    // 理论缺失总料重：缺口 > 计划投料总重×3% 才取值，否则为 0，与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径（SQL 可翻译内联三元）
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                            .Select(e => (decimal?)(
                                (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                    > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                       
) * missingWeightTol)
                                || (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                    > missingWeightMinW)
                                ? e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                : 0m)).FirstOrDefault())
                        : summaryQuery.OrderBy(s => execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                            .Select(e => (decimal?)(
                                (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                    > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                       
) * missingWeightTol)
                                || (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                    > missingWeightMinW)
                                ? e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                                   

                                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                       
)
                                : 0m)).FirstOrDefault());
                    break;
                case "UnpurchasedWeight":
                {
                    // 未购量（kg）= 三档「计划 − 已委外/已采购」缺口之和，逐档缺口 > 该档计划量×3% 或 > 200kg 才取值
                    // 与投影段 WorkOrderListDto.UnpurchasedWeight 同口径（表达式提取为可 ToQueryString 单测的静态方法）
                    var unpurchasedSelector = BuildUnpurchasedWeightSelector(execSummary, missingWeightTol, missingWeightMinW);
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(unpurchasedSelector)
                        : summaryQuery.OrderBy(unpurchasedSelector);
                    break;
                }
                case "InTransitWeight":
                {
                    // 在途量 = max(0, 理论缺失总料重 − 未购量)（与 WorkOrderListDto.InTransitWeight 计算属性同口径）
                    // ⚠️ EF 无法翻译 Math.Max，展开为「显著总缺口 − 未购量 > 0 ? 残差 : 0」内联三元（显著 = 缺口 > 计划×3% 或 > 200kg）
                    var inTransitSelector = BuildInTransitWeightSelector(execSummary, missingWeightTol, missingWeightMinW);
                    summaryQuery = query.IsDescending
                        ? summaryQuery.OrderByDescending(inTransitSelector)
                        : summaryQuery.OrderBy(inTransitSelector);
                    break;
                }
                // ===== 投料执行实况（页面 12 列，与查询工单执行 G4 同口径；表达式来自 MaterialPlanExecutionExpressions） =====
                // ⚠️ PendingInputTotalWeight / TotalBatchInputWeight 已不在页面展示，排序分支保留供其它消费方复用。
                case "PlanUnpurchasedWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.PlanUnpurchasedWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "OrderedPendingWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.OrderedPendingWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "ArrivedPendingBatchWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.ArrivedPendingBatchWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "DivertedPlanWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.DivertedPlanWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "UnplannedUsedWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.UnplannedUsedWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "UnplannedPendingWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.UnplannedPendingWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "PendingInputTotalWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.PendingInputTotalWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "TotalBatchInputWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.TotalBatchInputWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "PlanMaterialInputWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.OutSelfUsedTotalWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "EstimatedInputRatio":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.EstimatedInputRatio);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "EstimatedInputStatus":
                {
                    var sel = BuildExecValueSelector(execSummary,
                        (Expression<Func<WorkOrderExecutionSummary, int>>)(e => e.EstimatedInputStatus));
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "FlowStatus":
                {
                    var sel = BuildExecValueSelector(execSummary,
                        (Expression<Func<WorkOrderExecutionSummary, int>>)(e => e.FlowStatus));
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "FlowOutputRatio":
                {
                    var sel = BuildExecValueSelector(execSummary,
                        (Expression<Func<WorkOrderExecutionSummary, decimal>>)(e => e.FlowOutputRatio));
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "NonBatchFlowRatio":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.NonBatchFlowRatio);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "TotalInputWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.TotalInputWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "InputFlowRatio":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.InputFlowRatio);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "NonBatchInputWeight":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.NonBatchInputWeight);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "PendingFlowRatio":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.PendingFlowRatio);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
                case "PlanInputConsistency":
                {
                    var sel = BuildExecValueSelector(execSummary, MaterialPlanExecutionExpressions.PlanInputConsistency);
                    summaryQuery = query.IsDescending ? summaryQuery.OrderByDescending(sel) : summaryQuery.OrderBy(sel);
                    break;
                }
            }
        }
        else
        {
            summaryQuery = summaryQuery.ApplySort(sortBy, query.IsDescending);
        }

        // ===== 分页 + 投影到 DTO =====
        var items = await summaryQuery
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(s => new WorkOrderListDto
            {
                Id = s.WorkOrderId,
                WorkOrderNo = s.WorkOrderNo,
                SalesOrderNo = s.SalesOrderNo,
                CombinedItemNos = s.CombinedItemNos ?? "",
                SignDate = s.SignDate,
                Salesman = s.Salesman,
                CustomerShortName = s.CustomerShortName,
                DeliveryDate = s.DeliveryDate,
                DelayPenalty = s.DelayPenalty,
                SettlementMethod = Enum.Parse<SettlementMethod>(s.SettlementMethod),
                PlantGrade = s.PlantGrade,
                PipeManufacturingType = Enum.Parse<PipeManufacturingType>(s.MaterialName),
                Specification = s.Specification,
                LengthStatus = Enum.Parse<LengthStatus>(s.LengthStatus),
                MinLength = s.MinLength,
                MaxLength = s.MaxLength,
                TotalQuantity = s.TotalQuantity,
                TotalWeight = s.TotalWeight,
                DeliveryState = Enum.Parse<DeliveryState>(s.DeliveryState),
                // 批七十一 三字段：读模型无列，回查源 WorkOrder（Option B：关联子查询，零迁移、恒实时）
                DeliveryStateAppendix = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault(),
                StandardGrade = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault(),
                WallThicknessType = workOrders.Where(w => w.Id == s.WorkOrderId).Select(w => w.WallThicknessType).FirstOrDefault(),
                TotalItemCount = s.TotalItemCount,
                Status = (WorkOrderStatus)s.Status,
                CreatedTime = s.CreatedTime,
                MaterialPlanStatus = (MaterialPlanStatus)s.MaterialPlanStatus,
                MaterialPlanRate = s.MaterialPlanRate,
                LatestPlanDate = s.LatestPlanDate,
                SemiPlanTotalWeight = s.SemiPlanTotalWeight,
                SemiPlanTotalPieces = s.SemiPlanTotalPieces,
                FinishedPlanTotalWeight = s.FinishedPlanTotalWeight,
                FinishedPlanTotalPieces = s.FinishedPlanTotalPieces,
                PiercingPlanTotalWeight = s.PiercingPlanTotalWeight,
                PiercingPlanTotalPieces = s.PiercingPlanTotalPieces,
                PiercingSubInWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.PiercingSubInWeight).FirstOrDefault(),
                SemiInWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.SemiInWeight).FirstOrDefault(),
                FinishInWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.FinishInWeight).FirstOrDefault(),
                MaxStandardCycle = s.MaxStandardCycle,
                WorkOrderMaxStandardCycle = s.WorkOrderMaxStandardCycle,
                CapacityWorkDays = s.CapacityWorkDays,
                TheoreticalCutoffDate = s.TheoreticalCutoffDate,
                MaterialPlanProportion = s.MaterialPlanProportion,
                LatestRequiredDate = s.LatestRequiredDate,
                ScheduleStage = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.ScheduleStage).FirstOrDefault(),
                OrderScheduleStage = orderSummaries.Where(o => o.OrderNumber == s.SalesOrderNo).Select(o => (int?)o.ScheduleStage).FirstOrDefault(),
                RawMaterialLockRemark = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.RawMaterialLockRemark).FirstOrDefault(),
                UrgencyLevel = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => e.UrgencyLevel).FirstOrDefault(),
                InputWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputWeight).FirstOrDefault(),
                InputOutputRatio = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.InputOutputRatio).FirstOrDefault(),
                InputStatus = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.InputStatus).FirstOrDefault(),
                FlowStatus = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (int?)e.FlowStatus).FirstOrDefault(),
                FlowOutputRatio = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.FlowOutputRatio).FirstOrDefault(),
                SubProdMadeRatio = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.SubProdMadeRatio).FirstOrDefault(),
                OrderExemptTransferRatio = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId).Select(e => (decimal?)e.OrderExemptTransferRatio).FirstOrDefault(),
                PendingInputWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                    .Select(e => (decimal?)(
                        e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                       
                            - e.InputWeight > 0m
                            ? e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               
                                - e.InputWeight
                            : 0m)).FirstOrDefault(),
                TotalMissingWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                    .Select(e => (decimal?)(
                        (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               )
                            > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                               ) * missingWeightTol)
                        || (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               )
                            > missingWeightMinW)
                        ? e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               )
                        : 0m)).FirstOrDefault(),
                // 未购量（kg）= 三档「计划 − 已委外/已采购」缺口之和，逐档缺口 > 该档计划量×3% 或 > 200kg 才取值
                // ⚠️ 本列（WorkOrderListDto，供用料列表/待投料矩阵）沿用带显著门控的口径；
                //    执行页 WorkOrderExecutionSummaryDto.UnpurchasedWeight 自 2026-11-09 起改为不门控，两者**有意不同**，勿互改。
                // （在途量由 DTO 计算属性取残差）
                UnpurchasedWeight = execSummary.Where(e => e.WorkOrderId == s.WorkOrderId)
                    .Select(e => (decimal?)(
                        ((e.PiercingPlanWeight - e.PiercingSubOutWeight > e.PiercingPlanWeight * missingWeightTol)
                            || (e.PiercingPlanWeight - e.PiercingSubOutWeight > missingWeightMinW)
                            ? e.PiercingPlanWeight - e.PiercingSubOutWeight : 0m)
                        + ((e.SemiPlanWeight - e.SemiOrderWeight > e.SemiPlanWeight * missingWeightTol)
                            || (e.SemiPlanWeight - e.SemiOrderWeight > missingWeightMinW)
                            ? e.SemiPlanWeight - e.SemiOrderWeight : 0m)
                        + ((e.FinishPlanWeight - e.FinishOrderWeight > e.FinishPlanWeight * missingWeightTol)
                            || (e.FinishPlanWeight - e.FinishOrderWeight > missingWeightMinW)
                            ? e.FinishPlanWeight - e.FinishOrderWeight : 0m))).FirstOrDefault()
            })
            .ToListAsync();

        // ===== 投料执行实况（页面 12 列）内存回填 =====
        // 与「查询工单执行」G4 同口径（共享 MaterialPlanExecutionExpressions 表达式树），
        // 页面 12 列只读展示 + 服务端排序；指标为读模型快照，不做二次业务计算。
        // ⚠️ PendingInputTotalWeight / TotalBatchInputWeight 自 2026-11-14 起已不在工单用料页展示，
        //    但字段保留供「查询工单执行」与测试口径复用（加法闭合关系仍成立），故继续回填。
        if (items.Count > 0)
        {
            var pageWorkOrderIds = items.Select(i => i.Id).ToList();
            var execRows = await execSummary
                .Where(e => pageWorkOrderIds.Contains(e.WorkOrderId))
                .ToListAsync();
            var execMap = execRows.ToDictionary(e => e.WorkOrderId);
            foreach (var item in items)
            {
                if (!execMap.TryGetValue(item.Id, out var exec)) continue;
                item.PlanUnpurchasedWeight = MaterialPlanExecutionExpressions.PlanUnpurchasedWeightFunc(exec);
                item.OrderedPendingWeight = MaterialPlanExecutionExpressions.OrderedPendingWeightFunc(exec);
                item.ArrivedPendingBatchWeight = MaterialPlanExecutionExpressions.ArrivedPendingBatchWeightFunc(exec);
                item.DivertedPlanWeight = MaterialPlanExecutionExpressions.DivertedPlanWeightFunc(exec);
                item.UnplannedUsedWeight = MaterialPlanExecutionExpressions.UnplannedUsedWeightFunc(exec);
                item.UnplannedPendingWeight = MaterialPlanExecutionExpressions.UnplannedPendingWeightFunc(exec);
                item.PendingInputTotalWeight = MaterialPlanExecutionExpressions.PendingInputTotalWeightFunc(exec);
                item.TotalBatchInputWeight = MaterialPlanExecutionExpressions.TotalBatchInputWeightFunc(exec);
                item.PlanMaterialInputWeight = MaterialPlanExecutionExpressions.PlanMaterialInputWeightFunc(exec);
                item.EstimatedInputRatio = MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(exec);
                item.EstimatedInputStatus = exec.EstimatedInputStatus;
                item.FlowStatus = exec.FlowStatus;
                item.FlowOutputRatio = exec.FlowOutputRatio;
                item.SubProdMadeRatio = exec.SubProdMadeRatio;
                item.EffectiveSubProdMadeRatio = MaterialPlanExecutionExpressions.EffectiveSubProdMadeRatioFunc(exec);
                item.OrderExemptTransferRatio = exec.OrderExemptTransferRatio;
                item.NonBatchInputWeight = MaterialPlanExecutionExpressions.NonBatchInputWeightFunc(exec);
                item.PendingFlowRatio = MaterialPlanExecutionExpressions.PendingFlowRatioFunc(exec);
                item.PlanInputConsistency = MaterialPlanExecutionExpressions.PlanInputConsistencyFunc(exec);
            }
        }

        // ===== 订单工单分布（本页涉及的订单一次分组计数回填） =====
        var orderDistributionMap = await OrderStageDistributionHelper.LoadDistributionMapAsync(_context, items.Select(i => i.SalesOrderNo));
        foreach (var item in items)
        {
            if (orderDistributionMap.TryGetValue(item.SalesOrderNo, out var dist))
                item.OrderWorkOrderDistribution = dist;
        }

        return new PagedResult<WorkOrderListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 「未购量」排序键表达式（kg）= 三档「计划 − 已委外/已采购」缺口之和，逐档缺口 &gt; 该档计划量×3% 或 &gt; 200kg 才取值。
    /// 与投影段 WorkOrderListDto.UnpurchasedWeight 同口径；容差以局部变量捕获供 EF 参数化（禁 Math/静态方法调用，否则无法翻译 SQL）。
    /// </summary>
    private static Expression<Func<WorkOrderListSummary, decimal?>> BuildUnpurchasedWeightSelector(
        IQueryable<WorkOrderExecutionSummary> execSummary, decimal missingWeightTol, decimal missingWeightMinW)
        => s => execSummary
            .Where(e => e.WorkOrderId == s.WorkOrderId)
            .Select(e => (decimal?)(
                ((e.PiercingPlanWeight - e.PiercingSubOutWeight > e.PiercingPlanWeight * missingWeightTol)
                    || (e.PiercingPlanWeight - e.PiercingSubOutWeight > missingWeightMinW)
                    ? e.PiercingPlanWeight - e.PiercingSubOutWeight : 0m)
                + ((e.SemiPlanWeight - e.SemiOrderWeight > e.SemiPlanWeight * missingWeightTol)
                    || (e.SemiPlanWeight - e.SemiOrderWeight > missingWeightMinW)
                    ? e.SemiPlanWeight - e.SemiOrderWeight : 0m)
                + ((e.FinishPlanWeight - e.FinishOrderWeight > e.FinishPlanWeight * missingWeightTol)
                    || (e.FinishPlanWeight - e.FinishOrderWeight > missingWeightMinW)
                    ? e.FinishPlanWeight - e.FinishOrderWeight : 0m)))
            .FirstOrDefault();

    /// <summary>
    /// 「在途量」排序键表达式 = <c>max(0, 理论缺失总料重 − 未购量)</c>，与 WorkOrderListDto.InTransitWeight 计算属性同口径。
    /// ⚠️ EF Core 无法翻译 <c>Math.Max</c>，故展开为「显著总缺口 − 未购量 &gt; 0 ? 残差 : 0」内联三元
    /// （显著 = 缺口 &gt; 计划投料总重×3% 或 &gt; 200kg，与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径）。
    /// </summary>
    private static Expression<Func<WorkOrderListSummary, decimal?>> BuildInTransitWeightSelector(
        IQueryable<WorkOrderExecutionSummary> execSummary, decimal missingWeightTol, decimal missingWeightMinW)
        => s => execSummary
            .Where(e => e.WorkOrderId == s.WorkOrderId)
            .Select(e => (decimal?)(
                ((e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                       

                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                       
)
                    > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                       
) * missingWeightTol)
                || (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                       

                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                       
)
                    > missingWeightMinW))
                && (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                       

                    - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                       
)
                    - (((e.PiercingPlanWeight - e.PiercingSubOutWeight > e.PiercingPlanWeight * missingWeightTol)
                            || (e.PiercingPlanWeight - e.PiercingSubOutWeight > missingWeightMinW)
                            ? e.PiercingPlanWeight - e.PiercingSubOutWeight : 0m)
                        + ((e.SemiPlanWeight - e.SemiOrderWeight > e.SemiPlanWeight * missingWeightTol)
                            || (e.SemiPlanWeight - e.SemiOrderWeight > missingWeightMinW)
                            ? e.SemiPlanWeight - e.SemiOrderWeight : 0m)
                        + ((e.FinishPlanWeight - e.FinishOrderWeight > e.FinishPlanWeight * missingWeightTol)
                            || (e.FinishPlanWeight - e.FinishOrderWeight > missingWeightMinW)
                            ? e.FinishPlanWeight - e.FinishOrderWeight : 0m))) > 0m
                    ? (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           

                        - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                           
)
                        - (((e.PiercingPlanWeight - e.PiercingSubOutWeight > e.PiercingPlanWeight * missingWeightTol)
                                || (e.PiercingPlanWeight - e.PiercingSubOutWeight > missingWeightMinW)
                                ? e.PiercingPlanWeight - e.PiercingSubOutWeight : 0m)
                            + ((e.SemiPlanWeight - e.SemiOrderWeight > e.SemiPlanWeight * missingWeightTol)
                                || (e.SemiPlanWeight - e.SemiOrderWeight > missingWeightMinW)
                                ? e.SemiPlanWeight - e.SemiOrderWeight : 0m)
                            + ((e.FinishPlanWeight - e.FinishOrderWeight > e.FinishPlanWeight * missingWeightTol)
                                || (e.FinishPlanWeight - e.FinishOrderWeight > missingWeightMinW)
                                ? e.FinishPlanWeight - e.FinishOrderWeight : 0m)))
                    : 0m))
            .FirstOrDefault();

    /// <summary>
    /// 把「执行摘要值表达式」包装成「工单摘要 → 关联执行摘要取值」关联子查询选择器（EF 可翻译）。
    /// 供工单用料页「投料执行实况」9 列排序使用；与内存回填共用同一份表达式树（口径一致）。
    /// ⚠️ 用表达式树手工构造 <c>Select(...).FirstOrDefault()</c>，禁止 <c>Expression.Invoke</c>（EF 不翻译）。
    /// </summary>
    private static Expression<Func<WorkOrderListSummary, T?>> BuildExecValueSelector<T>(
        IQueryable<WorkOrderExecutionSummary> execSummary,
        Expression<Func<WorkOrderExecutionSummary, T>> valueExpr) where T : struct
    {
        var sParam = Expression.Parameter(typeof(WorkOrderListSummary), "s");
        var eParam = Expression.Parameter(typeof(WorkOrderExecutionSummary), "e");

        var whereCall = Expression.Call(
            typeof(Queryable), nameof(Queryable.Where),
            new[] { typeof(WorkOrderExecutionSummary) },
            execSummary.Expression,
            Expression.Lambda<Func<WorkOrderExecutionSummary, bool>>(
                Expression.Equal(
                    Expression.Property(eParam, nameof(WorkOrderExecutionSummary.WorkOrderId)),
                    Expression.Property(sParam, nameof(WorkOrderListSummary.WorkOrderId))),
                eParam));

        var selectCall = Expression.Call(
            typeof(Queryable), nameof(Queryable.Select),
            new[] { typeof(WorkOrderExecutionSummary), typeof(T?) },
            whereCall,
            Expression.Lambda<Func<WorkOrderExecutionSummary, T?>>(
                Expression.Convert(valueExpr.Body, typeof(T?)),
                valueExpr.Parameters[0]));

        var firstCall = Expression.Call(
            typeof(Queryable), nameof(Queryable.FirstOrDefault),
            new[] { typeof(T?) }, selectCall);

        return Expression.Lambda<Func<WorkOrderListSummary, T?>>(firstCall, sParam);
    }

    #endregion

    #region 在途明细（工单用料列表「在途量」下钻）

    /// <summary>
    /// 在途明细 = 该工单**仍有未到货余量**的采购单 + **仍有未回收余量**的圆棒穿孔委外单。
    /// 退货量不在实体上，由退货出库(ReturnOut)反查归集（采购按单号、委外按序号），与采购/委外模块列表页同口径。
    /// </summary>
    public async Task<List<InTransitDetailDto>> GetInTransitDetailsAsync(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo))
            throw new BusinessException("工单号不能为空");

        var result = new List<InTransitDetailDto>();

        // ========== 采购单（仍有未到货余量） ==========
        var purchases = await _context.PurchaseOrders.AsNoTracking()
            .Where(p => p.SourceWorkOrderNo == workOrderNo && p.Weight > p.ReceivedWeight)
            .ToListAsync();

        if (purchases.Count > 0)
        {
            var returnMap = await LoadPurchaseReturnMapAsync(purchases.Select(p => p.OrderNo).ToList());
            foreach (var p in purchases)
            {
                var (rq, rw) = returnMap.TryGetValue(p.OrderNo, out var v) ? v : (0, 0m);
                result.Add(new InTransitDetailDto
                {
                    SourceType = InTransitSourceType.Purchase,
                    OrderNo = p.OrderNo,
                    SupplierName = p.SupplierName,
                    OrderDate = p.OrderDate,
                    MaterialCategory = p.MaterialCategory,
                    PlantGrade = p.PlantGrade,
                    Specification = p.Specification,
                    RequiredQuantity = p.Quantity,
                    RequiredWeight = p.Weight,
                    StatusKey = p.Status.ToString(),
                    DeadlineDate = p.RequiredDate,
                    ReceivedQuantity = p.ReceivedQuantity,
                    ReceivedWeight = p.ReceivedWeight,
                    ReturnQuantity = rq,
                    ReturnWeight = rw,
                });
            }
        }

        // ========== 圆棒穿孔委外单（仍有未回收余量；产出物料分类 = 荒管） ==========
        var returnItems = await _context.SubcontractReturnItems.AsNoTracking()
            .Include(ri => ri.SubcontractOrder)
            .Where(ri => ri.SourceWorkOrderNo == workOrderNo
                      && ri.MaterialCategory == MaterialForm.RoughTube
                      && ri.RequiredWeight != null
                      && ri.RequiredWeight > ri.ReturnedWeight)
            .ToListAsync();

        if (returnItems.Count > 0)
        {
            var subOrderNos = returnItems
                .Select(ri => ri.SubcontractOrder?.OrderNo)
                .Where(no => !string.IsNullOrEmpty(no))
                .Select(no => no!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var subReturnMap = await LoadSubcontractReturnMapAsync(subOrderNos);

            foreach (var ri in returnItems)
            {
                var orderNo = ri.SubcontractOrder?.OrderNo ?? ri.OrderNo ?? string.Empty;
                var (rq, rw) = subReturnMap.TryGetValue(orderNo, out var bySeq)
                    && bySeq.TryGetValue(ri.Sequence, out var seqVal) ? seqVal : (0, 0m);
                result.Add(new InTransitDetailDto
                {
                    SourceType = InTransitSourceType.Subcontract,
                    OrderNo = orderNo,
                    SupplierName = ri.SubcontractOrder?.SupplierName,
                    OrderDate = ri.SubcontractOrder?.OrderDate ?? default,
                    MaterialCategory = ri.MaterialCategory,
                    PlantGrade = ri.PlantGrade ?? ri.SubcontractOrder?.OutPlantGrade,
                    Specification = ri.ProcessSpecification,
                    RequiredQuantity = ri.RequiredQuantity,
                    RequiredWeight = ri.RequiredWeight ?? 0m,
                    StatusKey = ri.ProcessStatus,
                    DeadlineDate = ri.SubcontractOrder?.ReturnDeadline,
                    ReceivedQuantity = ri.ReturnedQuantity,
                    ReceivedWeight = ri.ReturnedWeight,
                    ReturnQuantity = rq,
                    ReturnWeight = rw,
                });
            }
        }

        // 采购优先、同来源按到货截止日升序（无截止日排末）
        return result
            .OrderBy(d => d.SourceType)
            .ThenBy(d => d.DeadlineDate ?? DateTime.MaxValue)
            .ThenBy(d => d.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 采购单退货量（支/重）反查：退货出库(ReturnOut) → 原入库号 → 库存批来源采购单号。
    /// 与 <c>PurchaseOrderService.BuildReturnSummaryAsync</c> 同口径。
    /// </summary>
    private async Task<Dictionary<string, (int Quantity, decimal Weight)>> LoadPurchaseReturnMapAsync(List<string> orderNos)
    {
        var result = new Dictionary<string, (int Quantity, decimal Weight)>(StringComparer.OrdinalIgnoreCase);
        if (orderNos.Count == 0) return result;
        foreach (var no in orderNos.Distinct(StringComparer.OrdinalIgnoreCase))
            result[no] = (0, 0m);

        var batches = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Select(b => new { b.InventoryBatchNo, b.SourceOrderNo })
            .ToListAsync();

        var batchNoToOrderNo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches.Where(b => !string.IsNullOrEmpty(b.InventoryBatchNo) && !string.IsNullOrEmpty(b.SourceOrderNo)))
            batchNoToOrderNo[b.InventoryBatchNo!] = b.SourceOrderNo!;
        if (batchNoToOrderNo.Count == 0) return result;

        foreach (var chunk in batchNoToOrderNo.Keys.Chunk(1000))
        {
            var outbounds = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ReturnOut
                         && o.ReturnSourceInventoryBatchNo != null
                         && chunk.Contains(o.ReturnSourceInventoryBatchNo))
                .Select(o => new { o.ReturnSourceInventoryBatchNo, o.OutboundQuantity, o.OutboundWeight })
                .ToListAsync();
            foreach (var o in outbounds)
            {
                if (!batchNoToOrderNo.TryGetValue(o.ReturnSourceInventoryBatchNo!, out var orderNo)) continue;
                var (q, w) = result[orderNo];
                result[orderNo] = (q + o.OutboundQuantity, w + o.OutboundWeight);
            }
        }
        return result;
    }

    /// <summary>
    /// 委外单退货量（按序号归集）：退货出库(ReturnOut) → 原入库号 → (委外单号, 序号)。
    /// 复用 <see cref="SubcontractHelper.AggregateReturnsBySequence"/>，与委外模块列表页同口径。
    /// </summary>
    private async Task<Dictionary<string, Dictionary<int, (int Quantity, decimal Weight)>>> LoadSubcontractReturnMapAsync(List<string> orderNos)
    {
        var result = new Dictionary<string, Dictionary<int, (int Quantity, decimal Weight)>>(StringComparer.OrdinalIgnoreCase);
        if (orderNos.Count == 0) return result;

        var batches = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Select(b => new { b.InventoryBatchNo, b.SourceOrderNo, b.SourceOrderSequence })
            .ToListAsync();

        var batchNos = batches.Where(b => !string.IsNullOrEmpty(b.InventoryBatchNo)).Select(b => b.InventoryBatchNo!).ToList();
        if (batchNos.Count == 0) return result;

        var outbounds = new List<OutboundRecord>();
        foreach (var chunk in batchNos.Chunk(1000))
        {
            outbounds.AddRange(await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ReturnOut
                         && o.ReturnSourceInventoryBatchNo != null
                         && chunk.Contains(o.ReturnSourceInventoryBatchNo))
                .ToListAsync());
        }

        return SubcontractHelper.AggregateReturnsBySequence(
            outbounds,
            batches.Select(b => (b.InventoryBatchNo!, b.SourceOrderNo, b.SourceOrderSequence)));
    }

    #endregion

    public async Task<WorkOrderDetailDto> GetByIdAsync(int id)
    {
        var workOrder = await _context.WorkOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == id);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        var dto = ToDetailDto(workOrder);

        // CROSS-MODULE: reads Order.SalesOrders for snapshot field patch
        // 覆盖冗余快照字段：从 SalesOrder 快照字段读取
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == workOrder.SalesOrderNo);
        if (salesOrder != null)
        {
            dto.Salesman = salesOrder.Salesman;
            dto.CustomerShortName = salesOrder.CustomerShortName;
        }

        return dto;
    }

    public async Task<WorkOrderDetailDto> GetByWorkOrderNoAsync(string workOrderNo)
    {
        var workOrder = await _context.WorkOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.WorkOrderNo == workOrderNo);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        var dto = ToDetailDto(workOrder);

        // CROSS-MODULE: reads Order.SalesOrders for snapshot field patch
        // 覆盖冗余快照字段：从 SalesOrder 快照字段读取
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == workOrder.SalesOrderNo);
        if (salesOrder != null)
        {
            dto.Salesman = salesOrder.Salesman;
            dto.CustomerShortName = salesOrder.CustomerShortName;
        }

        return dto;
    }

    public async Task<List<WorkOrderListItemDto>> GetBySalesOrderNoAsync(string salesOrderNo)
    {
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => wo.SalesOrderNo == salesOrderNo)
            .OrderBy(wo => wo.WorkOrderNo)
            .ToListAsync();

        var list = workOrders.Select(wo => ToListItemDto(wo)).ToList();

        // CROSS-MODULE: reads Order.SalesOrders for snapshot field patch
        // 覆盖冗余快照字段：从 SalesOrder 快照字段读取（与 GetByIdAsync / GetByWorkOrderNoAsync 同口径）
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);
        if (salesOrder != null)
        {
            foreach (var dto in list)
            {
                dto.Salesman = salesOrder.Salesman;
                dto.CustomerShortName = salesOrder.CustomerShortName;
            }
        }

        return list;
    }

    public async Task<UpdateWorkOrderStatusResponseDto> UpdateStatusAsync(int id, UpdateWorkOrderStatusRequest request)
    {
        var workOrder = await _context.WorkOrders
            .FirstOrDefaultAsync(wo => wo.Id == id);
        if (workOrder == null)
            throw new BusinessException("工单不存在");
        if (!CanTransitionTo(workOrder.Status, request.Status))
            throw new BusinessException($"不允许从 {GetStatusText(workOrder.Status)} 变更为 {GetStatusText(request.Status)}");

        var oldStatusText = GetStatusText(workOrder.Status);
        workOrder.Status = request.Status;
        _context.Entry(workOrder).Property(x => x.RowVersion).OriginalValue = request.RowVersion;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("工单已被其他用户修改，请刷新后重试");
        }

        // 增量更新读模型 Status（只改一个字段，无需全量刷新）
        var summaryRow = await _context.Set<WorkOrderListSummary>()
            .FirstOrDefaultAsync(s => s.WorkOrderId == id);
        if (summaryRow != null)
        {
            summaryRow.Status = (int)request.Status;
            await _context.SaveChangesAsync();
        }

        _logger.LogInformation("更新工单状态成功: 工单号 {WorkOrderNo}, 新状态 {Status}",
            workOrder.WorkOrderNo, request.Status);

        await _operationLogService.AddLogAsync("WorkOrder", id, "变更", $"工单号={workOrder.WorkOrderNo}, 状态: {oldStatusText} → {GetStatusText(request.Status)}", workOrder.WorkOrderNo);

        await TryRefreshExecutionSummaryAsync(workOrder.WorkOrderNo);

        return new UpdateWorkOrderStatusResponseDto { Id = workOrder.Id, Status = workOrder.Status };
    }

    public async Task DeleteAsync(int id)
    {
        var workOrder = await _context.WorkOrders.FindAsync(id);
        if (workOrder == null)
        {
            _logger.LogWarning("工单 {Id} 不存在（可能已被删除）", id);
            return;
        }

        // 级联删除关联的用料计划（无FK约束，需手动清理）
        var semiPlans = await _context.PurchaseSemiPlans.Where(p => p.WorkOrderId == id).ToListAsync();
        var finishPlans = await _context.PurchaseFinishedPlans.Where(p => p.WorkOrderId == id).ToListAsync();
        var piercingPlans = await _context.RoundBarPiercingPlans.Where(p => p.WorkOrderId == id).ToListAsync();
        var fixedLengthRows = await _context.FixedLengthWorkOrders.Where(p => p.WorkOrderId == id).ToListAsync();
        if (semiPlans.Any()) _context.PurchaseSemiPlans.RemoveRange(semiPlans);
        if (finishPlans.Any()) _context.PurchaseFinishedPlans.RemoveRange(finishPlans);
        if (piercingPlans.Any()) _context.RoundBarPiercingPlans.RemoveRange(piercingPlans);
        if (fixedLengthRows.Any())
        {
            _context.FixedLengthWorkOrders.RemoveRange(fixedLengthRows);
            // 删除工单连带删定尺行 → 定尺联通视图数据源变化，主动失效其列表缓存（2026-09-08）
            _cache.Remove(CacheKeys.FixedLengthWorkOrderList);
        }

        // 直接清理该工单的读模型行（双重保险，即使后续完整刷新失败也不会留下脏数据）
        var summaryRow = await _context.Set<WorkOrderListSummary>()
            .FirstOrDefaultAsync(s => s.WorkOrderId == id);
        if (summaryRow != null)
            _context.Set<WorkOrderListSummary>().Remove(summaryRow);
        var execSummaryRow = await _context.Set<WorkOrderExecutionSummary>()
            .FirstOrDefaultAsync(s => s.WorkOrderId == id);
        if (execSummaryRow != null)
            _context.Set<WorkOrderExecutionSummary>().Remove(execSummaryRow);

        // 先标记剩余工单为待修正（在删除之前做，避免中间状态异常导致脏数据）
        var remainingWorkOrders = await _context.WorkOrders
            .Where(wo => wo.SalesOrderNo == workOrder.SalesOrderNo && wo.Status == WorkOrderStatus.Confirmed)
            .ToListAsync();
        foreach (var wo in remainingWorkOrders)
        {
            wo.Status = WorkOrderStatus.Pending;
        }

        // 删除工单
        _context.WorkOrders.Remove(workOrder);
        await _context.SaveChangesAsync();

        await _operationLogService.AddLogAsync("WorkOrder", id, "删除", $"工单号={workOrder.WorkOrderNo}", workOrder.WorkOrderNo);

        _logger.LogInformation("删除工单成功: 工单号 {WorkOrderNo}, 关联订单 {OrderNo} 剩余 {Count} 个工单已标记为待修正",
            workOrder.WorkOrderNo, workOrder.SalesOrderNo, remainingWorkOrders.Count);

        // 刷新读模型（放在 finally 中确保即使标记待修正失败也能执行，或放在 SaveChanges 后无条件执行）
        try
        {
            if (_listSummaryService != null) await _listSummaryService.RefreshBySalesOrderAsync(workOrder.SalesOrderNo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "读模型刷新失败: SalesOrderNo={SalesOrderNo}", workOrder.SalesOrderNo);
        }

        // 增量刷新工单执行状况（更新同订单内剩余工单的聚合值；当前工单的摘要行已在方法前段直接移除）
        var remainingWoNos = remainingWorkOrders.Select(w => w.WorkOrderNo).ToList();
        foreach (var woNo in remainingWoNos) await TryRefreshExecutionSummaryAsync(woNo);
    }

    public async Task SoftDeleteAsync(int id)
    {
        // 工单使用物理删除，SoftDeleteAsync 直接调用 DeleteAsync
        await DeleteAsync(id);
    }

    #endregion

    #region 订单变更检测

    public async Task CheckAndUpdateWorkOrderStatusAsync(int salesOrderId)
    {
        var salesOrder = await _context.SalesOrders.AsNoTracking()
            .FirstOrDefaultAsync(so => so.Id == salesOrderId);
        await CheckAndUpdateWorkOrderStatusInternalAsync(salesOrderId);
        await _context.SaveChangesAsync();

        // 刷新读模型
        if (salesOrder != null)
        {
            if (_listSummaryService != null) await _listSummaryService.RefreshBySalesOrderAsync(salesOrder.OrderNumber);
            var woNos = await _context.WorkOrders
                .Where(wo => wo.SalesOrderNo == salesOrder.OrderNumber)
                .Select(wo => wo.WorkOrderNo)
                .ToListAsync();
            foreach (var woNo in woNos) await TryRefreshExecutionSummaryAsync(woNo);
        }
    }

    private async Task<bool> CheckAndUpdateWorkOrderStatusInternalAsync(int salesOrderId)
    {
        // CROSS-MODULE: reads Order.SalesOrders for status sync check
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.Id == salesOrderId);
        if (salesOrder == null || salesOrder.Status != SalesOrderStatus.Confirmed)
            return false;

        var workOrders = await _context.WorkOrders
            .Where(wo => wo.SalesOrderNo == salesOrder.OrderNumber)
            .ToListAsync();

        if (!workOrders.Any())
            return false;

        bool anyUpdated = false;
        foreach (var workOrder in workOrders)
        {
            if (workOrder.Status != WorkOrderStatus.Confirmed)
                continue;

            // 使用 Max(CreatedTime, UpdatedTime) 判断：若工单被"更新修改"过，UpdatedTime 会更新到最新
            // 避免更新修改后的工单再次被标记为"待修正"
            var lastSyncTime = workOrder.UpdatedTime > workOrder.CreatedTime
                ? workOrder.UpdatedTime
                : workOrder.CreatedTime;
            if (salesOrder.LastItemChangeTime.HasValue && salesOrder.LastItemChangeTime > lastSyncTime)
            {
                workOrder.Status = WorkOrderStatus.Pending;
                anyUpdated = true;
                _logger.LogInformation("工单 {WorkOrderNo}({Id}) 检测到项次变更，状态已更新为待修正",
                    workOrder.WorkOrderNo, workOrder.Id);
            }
        }

        if (anyUpdated)
        {
            await _context.SaveChangesAsync();

            // 工单状态变更后刷新用料计划总览读模型
            if (_listSummaryService != null)
                await _listSummaryService.RefreshBySalesOrderAsync(salesOrder.OrderNumber);

            // 增量刷新工单执行状况
            foreach (var wo in workOrders)
                await TryRefreshExecutionSummaryAsync(wo.WorkOrderNo);

            return true;
        }
        return false;
    }

    #endregion

    #region 订单工单项次追溯

    public async Task<OrderWorkOrderRelationDto> GetOrderWorkOrderRelationAsync(string salesOrderNo)
    {
        // CROSS-MODULE: reads Order.SalesOrders + OrderItems for order-workorder traceability
        // 1. 获取订单信息
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);

        if (salesOrder == null)
            throw new BusinessException($"订单 {salesOrderNo} 不存在");

        // 2. 获取该订单下的所有工单（状态不为已取消的工单）
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => wo.SalesOrderNo == salesOrderNo)
            .OrderBy(wo => wo.WorkOrderNo)
            .ToListAsync();

        // 3. 收集所有工单包含的项次ID
        var allOrderItemIds = new List<int>();
        foreach (var wo in workOrders)
        {
            var ids = wo.OrderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                         .Select(id => int.TryParse(id, out var parsed) ? parsed : -1)
                         .Where(id => id > 0);
            allOrderItemIds.AddRange(ids);
        }

        // 4. 批量查询订单项次（一次性加载所有相关项次，按销售订单过滤避免不同订单Sequence冲突）
        var orderItems = await _context.OrderItems
            .Where(oi => oi.SalesOrderId == salesOrder.Id && allOrderItemIds.Contains(oi.Sequence))
            .ToDictionaryAsync(oi => oi.Sequence, oi => oi);

        // 5. 构建 DTO
        var result = new OrderWorkOrderRelationDto
        {
            SalesOrderId = salesOrder.Id,
            OrderNumber = salesOrder.OrderNumber,
            SignDate = salesOrder.SignDate,
            Salesman = salesOrder.Salesman,
            CustomerShortName = salesOrder.CustomerShortName,
            WorkOrders = new List<WorkOrderRelationDto>()
        };

        foreach (var wo in workOrders)
        {
            var itemIds = wo.OrderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
                             .Select(id => int.TryParse(id, out var parsed) ? parsed : -1)
                             .Where(id => id > 0)
                             .ToList();

            var workOrderItems = new List<OrderItemBriefDto>();
            foreach (var itemId in itemIds)
            {
                if (orderItems.TryGetValue(itemId, out var item))
                {
                    workOrderItems.Add(new OrderItemBriefDto
                    {
                        Sequence = item.Sequence,
                        StandardGrade = item.StandardGrade,
                        Specification = item.Specification,
                        LengthStatus = item.LengthStatus,
                        MinLength = item.MinLength,
                        MaxLength = item.MaxLength,
                        Quantity = item.Quantity,
                        Meters = item.Meters,
                        ContractWeight = item.ContractWeight,
                        TheoreticalWeight = item.TheoreticalWeight
                    });
                }
            }

            result.WorkOrders.Add(new WorkOrderRelationDto
            {
                WorkOrderId = wo.Id,
                WorkOrderNo = wo.WorkOrderNo,
                Status = wo.Status,
                StatusText = GetStatusText(wo.Status),
                MaterialName = wo.PipeManufacturingType.ToString(),
                StandardGrade = workOrderItems.FirstOrDefault()?.StandardGrade ?? "",
                PlantGrade = wo.PlantGrade,
                Specification = wo.Specification,
                OuterDiameterNegative = wo.OuterDiameterNegative,
                OuterDiameterPositive = wo.OuterDiameterPositive,
                WallThicknessNegative = wo.WallThicknessNegative,
                WallThicknessPositive = wo.WallThicknessPositive,
                DeliveryState = wo.DeliveryState,
                LengthStatus = wo.LengthStatus,
                DeliveryDate = wo.DeliveryDate,
                TotalQuantity = wo.TotalQuantity,
                TotalWeight = wo.TotalWeight,
                OrderItems = workOrderItems
            });
        }

        return result;
    }

    public async Task<byte[]> PrintWorkOrderAsync(int id)
    {
        var entity = await _context.WorkOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == id)
            ?? throw new BusinessException("工单不存在");

        return WorkOrderPrintHelper.GeneratePdf(entity);
    }

    public async Task<byte[]> PrintWorkOrdersByOrderAsync(string salesOrderNo)
    {
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => wo.SalesOrderNo == salesOrderNo
                     )
            .OrderBy(wo => wo.WorkOrderNo)
            .ToListAsync();

        if (workOrders.Count == 0)
            throw new BusinessException($"订单 {salesOrderNo} 下没有可打印的工单");

        return WorkOrderPrintHelper.GenerateBatchPdf(salesOrderNo, workOrders);
    }

    public async Task<byte[]> PrintWorkOrdersByOrderBatchAsync(string[] salesOrderNos)
    {
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => salesOrderNos.Contains(wo.SalesOrderNo)
                     )
            .OrderBy(wo => wo.SalesOrderNo)
            .ThenBy(wo => wo.WorkOrderNo)
            .ToListAsync();

        if (workOrders.Count == 0)
            throw new BusinessException("所选订单下没有可打印的工单");

        return WorkOrderPrintHelper.GenerateMultiBatchPdf(workOrders);
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    public Task<byte[]> PrintWorkOrderListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 打印选中列表：列表显示模式（内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);
        return Task.FromResult(pdfBytes);
    }

    #endregion

    #region 辅助方法

    private static bool CanTransitionTo(WorkOrderStatus currentStatus, WorkOrderStatus targetStatus)
    {
        if (currentStatus == targetStatus) return true;
        if (currentStatus == WorkOrderStatus.NotGenerated) return targetStatus == WorkOrderStatus.Confirmed;
        if (currentStatus == WorkOrderStatus.Confirmed) return targetStatus == WorkOrderStatus.Pending;
        if (currentStatus == WorkOrderStatus.Pending) return targetStatus == WorkOrderStatus.Confirmed;
        return false;
    }

    private static string GetStatusText(WorkOrderStatus status) => EnumHelper.GetDisplayName(status);

    #endregion

    private static WorkOrderListItemDto ToListItemDto(WoEntity entity) => new()
    {
        Id = entity.Id,
        WorkOrderNo = entity.WorkOrderNo,
        SalesOrderNo = entity.SalesOrderNo,
        CombinedItemNos = entity.CombinedItemNos,
        SignDate = entity.SignDate,
        Salesman = entity.Salesman,
        CustomerShortName = entity.CustomerShortName,
        DeliveryDate = entity.DeliveryDate,
        DelayPenalty = entity.DelayPenalty,
        SettlementMethod = entity.SettlementMethod,
        StandardGrade = entity.StandardGrade,
        PlantGrade = entity.PlantGrade,
        PipeManufacturingType = entity.PipeManufacturingType,
        Specification = entity.Specification,
        LengthStatus = entity.LengthStatus,
        MinLength = entity.MinLength,
        MaxLength = entity.MaxLength,
        TotalQuantity = entity.TotalQuantity,
        TotalWeight = entity.TotalWeight,
        DeliveryState = entity.DeliveryState,
        DeliveryStateAppendix = entity.DeliveryStateAppendix,
        WallThicknessType = entity.WallThicknessType,
        TotalItemCount = entity.TotalItemCount,
        Status = entity.Status,
        CreatedBy = entity.CreatedBy,
        CreatedTime = entity.CreatedTime,
        UpdatedBy = entity.UpdatedBy,
        UpdatedTime = entity.UpdatedTime
    };

    private static WorkOrderDetailDto ToDetailDto(WoEntity entity) => new()
    {
        Id = entity.Id,
        WorkOrderNo = entity.WorkOrderNo,
        SalesOrderNo = entity.SalesOrderNo,
        OrderItemIds = entity.OrderItemIds,
        CombinedItemNos = entity.CombinedItemNos,
        Status = entity.Status,
        SignDate = entity.SignDate,
        Salesman = entity.Salesman,
        CustomerShortName = entity.CustomerShortName,
        DeliveryDate = entity.DeliveryDate,
        DelayPenalty = entity.DelayPenalty,
        PipeManufacturingType = entity.PipeManufacturingType,
        SettlementMethod = entity.SettlementMethod,
        StandardCode = entity.StandardCode,
        DeliveryState = entity.DeliveryState,
        DeliveryStateAppendix = entity.DeliveryStateAppendix,
        StandardGrade = entity.StandardGrade,
        PlantGrade = entity.PlantGrade,
        Specification = entity.Specification,
        OuterDiameterNegative = entity.OuterDiameterNegative,
        OuterDiameterPositive = entity.OuterDiameterPositive,
        WallThicknessNegative = entity.WallThicknessNegative,
        WallThicknessPositive = entity.WallThicknessPositive,
        WallThicknessType = entity.WallThicknessType,
        LengthStatus = entity.LengthStatus,
        MinLength = entity.MinLength,
        MaxLength = entity.MaxLength,
        TotalQuantity = entity.TotalQuantity,
        TotalMeters = entity.TotalMeters,
        TotalWeight = entity.TotalWeight,
        TotalItemCount = entity.TotalItemCount,
        ItemDetails = entity.ItemDetails,
        TechnicalRequirements = entity.TechnicalRequirements.ToString(),
        RowVersion = entity.RowVersion,
        CreatedTime = entity.CreatedTime,
        CreatedBy = entity.CreatedBy,
        UpdatedTime = entity.UpdatedTime,
        UpdatedBy = entity.UpdatedBy,
        UnitWeight = PipeWeightCalculator.CalculateUnitWeight(
            entity.Specification,
            entity.OuterDiameterNegative,
            entity.OuterDiameterPositive,
            entity.WallThicknessNegative,
            entity.WallThicknessPositive,
            entity.LengthStatus,
            entity.MaxLength)
    };
}
