using System.Linq.Expressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.WorkOrder;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Core.Constants;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Core.Helpers;
using MES.Services.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;
using MES.Data;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services;

/// <summary>
/// 工单服务测试：工单生成、查询、状态变更、物料聚合
/// </summary>
public class WorkOrderServiceTests : TestBase
{
    static WorkOrderServiceTests()
    {
        // QuestPDF 社区版许可（测试环境需要手动设置）
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private WorkOrderService CreateService(AppDbContext ctx)
    {
        var loggerMock = new Mock<ILogger<WorkOrderService>>();
        return new WorkOrderService(ctx, loggerMock.Object, new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()));
    }

    private async Task<(int OrderId, string OrderNo)> SeedConfirmedOrderAsync(AppDbContext ctx)
    {
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);

        var notifMock = new Mock<INotificationService>();
        var orderConfigMock = new Mock<IConfigParameterService>();
        orderConfigMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        var orderSvc = new OrderService(ctx, new Mock<ILogger<OrderService>>().Object, notifMock.Object, orderConfigMock.Object, new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()));

        var order = await orderSvc.CreateAsync(new CreateSalesOrderRequest
        {
            SignDate = DateTime.Today,
            CustomerId = cust.Id,
            Items = new List<CreateOrderItemRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 219m,
                    WallThickness = 8m,
                    OuterDiameterNegative = 0.5m,
                    OuterDiameterPositive = 0.5m,
                    WallThicknessNegative = 0.5m,
                    WallThicknessPositive = 0.5m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 10,
                    ContractWeight = 2500m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        // 变更为已确认
        await orderSvc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        return (order.Id, order.OrderNumber);
    }

    /// <summary>
    /// 种子一个已确认订单并生成工单，返回 (orderId, orderNo, workOrderIds)
    /// </summary>
    private async Task<(int OrderId, string OrderNo, List<int> WorkOrderIds)> SeedConfirmedOrderWithWorkOrdersAsync(AppDbContext ctx)
    {
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = itemIds }
            }
        });

        return (orderId, orderNo, generated.Select(g => g.Id).ToList());
    }

    // ========== 获取工单项次 ==========

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_订单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetOrderItemsForWorkOrderAsync("NONEXISTENT");
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_订单未确认_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var svc = CreateService(ctx);

        // 创建一个未确认的订单
        var salesOrder = new SalesOrder
        {
            OrderNumber = "ORD-PENDING",
            SignDate = DateTime.Today,
            Status = SalesOrderStatus.Pending
        };
        ctx.SalesOrders.Add(salesOrder);
        await ctx.SaveChangesAsync();

        var act = () => svc.GetOrderItemsForWorkOrderAsync("ORD-PENDING");
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*状态不是已确认*");
    }

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_成功返回分组项次()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var svc = CreateService(ctx);

        var items = await svc.GetOrderItemsForWorkOrderAsync(orderNo);

        items.Should().NotBeEmpty();
        items[0].OrderNumber.Should().Be(orderNo);
        items[0].SuggestedCombinedItemNos.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_圆棒项次_不列入生成页()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);
        ctx.OrderItems.Add(NewRoundBarItem(orderId));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var items = await svc.GetOrderItemsForWorkOrderAsync(orderNo);

        // 项次1（无缝管）仍在；项次2（圆棒）只登记不生产，不列出
        items.Should().NotBeEmpty();
        items.Should().OnlyContain(i => i.PipeManufacturingType != PipeManufacturingType.RoundBar);
        items.Select(i => i.SuggestedCombinedItemNos).Should().Equal("1");
    }

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_整单圆棒_提示无可生成项次()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        // 把仅有的项次改成圆棒
        var only = await ctx.OrderItems.SingleAsync(oi => oi.SalesOrderId == orderId);
        only.PipeManufacturingType = PipeManufacturingType.RoundBar;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var act = () => svc.GetOrderItemsForWorkOrderAsync(orderNo);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*只登记不生产*");
    }

    /// <summary>构造一个「圆棒」项次（只登记不生产）</summary>
    private static OrderItem NewRoundBarItem(int salesOrderId) => new()
    {
        SalesOrderId = salesOrderId,
        Sequence = 2,
        DeliveryDate = DateTime.Today.AddMonths(1),
        SettlementMethod = SettlementMethod.Theoretical,
        PipeManufacturingType = PipeManufacturingType.RoundBar,
        DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
        StandardGrade = "304",
        PlantGrade = "304",
        Specification = "50*10",
        OuterDiameter = 50m,
        WallThickness = 10m,
        LengthStatus = LengthStatus.Fixed,
        Quantity = 5,
        ContractWeight = 100m,
        TheoreticalWeight = 100m
    };

    // ========== 生成工单 ==========

    [Fact]
    public async Task GenerateWorkOrdersAsync_订单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = "NONEXISTENT",
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = new List<int> { 1 } }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task GenerateWorkOrdersAsync_成功生成工单()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        // 获取订单项次
        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);

        var result = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new()
                {
                    OrderItemIds = itemIds
                }
            }
        });

        result.Should().HaveCount(1);
        // 工单号格式: {订单号}:{合项次}（2026-10-12 起，原 {订单号}-{主号}-{次号} 已废弃）
        result[0].WorkOrderNo.Should().Be($"{orderNo}:1");
        result[0].SalesOrderNo.Should().Be(orderNo);
        result[0].Status.Should().Be(WorkOrderStatus.Confirmed);
        // 合项次按 OrderItemIds 派生（种子单项目次 → "1"）
        result[0].CombinedItemNos.Should().Be("1");
    }

    [Fact]
    public async Task GenerateAllPendingWorkOrdersAsync_按默认分组生成全部待生成工单()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var svc = CreateService(ctx);

        // 生成前应挂在「待生成工单」
        var pendingBefore = await svc.GetPendingOrdersAsync();
        pendingBefore.Should().Contain(p => p.SalesOrderNo == orderNo);

        var result = await svc.GenerateAllPendingWorkOrdersAsync();

        result.TotalCount.Should().Be(1);
        result.SuccessCount.Should().Be(1);
        result.FailCount.Should().Be(0);
        var item = result.Items.Should().ContainSingle().Subject;
        item.SalesOrderNo.Should().Be(orderNo);
        item.Success.Should().BeTrue();
        item.WorkOrderNos.Should().Equal($"{orderNo}:1");

        var stored = await ctx.WorkOrders.Where(w => w.SalesOrderNo == orderNo).ToListAsync();
        stored.Should().HaveCount(1);
        stored[0].CombinedItemNos.Should().Be("1");

        // 再跑一次：已生成工单的订单不再属于待生成，不会重复生成
        var again = await svc.GenerateAllPendingWorkOrdersAsync();
        again.TotalCount.Should().Be(0);
        again.SuccessCount.Should().Be(0);
        (await ctx.WorkOrders.CountAsync(w => w.SalesOrderNo == orderNo)).Should().Be(1);
    }

    [Fact]
    public async Task GenerateWorkOrdersAsync_请求值优先_手工指定的合项次落库()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);

        var result = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new()
                {
                    OrderItemIds = itemIds,
                    // 人工指定 → 应覆盖自动推导值（推导值为 "1"）
                    CombinedItemNos = "1~3"
                }
            }
        });

        result[0].CombinedItemNos.Should().Be("1~3");

        var stored = await ctx.WorkOrders.FirstAsync(w => w.SalesOrderNo == orderNo);
        stored.CombinedItemNos.Should().Be("1~3");
    }

    [Fact]
    public async Task GetPagedAsync_返回合项次()
    {
        // 回归：/workorders（菜单「工单生成」）走 GetPagedBasicAsync → ToListItemDto，
        // 该映射曾漏 CombinedItemNos → 合项次列恒为空（前端渲染 "-"）。
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);
        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new()
                {
                    OrderItemIds = itemIds
                }
            }
        });

        var paged = await svc.GetPagedAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 10 });

        paged.Items.Should().ContainSingle();
        paged.Items[0].CombinedItemNos.Should().Be("1");
    }

    [Fact]
    public async Task GetOrderItemsForWorkOrderAsync_已生成工单_回填原合项次()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);

        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new()
                {
                    OrderItemIds = itemIds,
                    CombinedItemNos = "1~3"
                }
            }
        });

        var dto = await svc.GetOrderItemsForWorkOrderAsync(orderNo);

        dto.Should().OnlyContain(d => d.OriginalCombinedItemNos == "1~3");
    }

    [Fact]
    public async Task GenerateWorkOrdersAsync_重新生成_物理删除旧工单()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == orderId)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var svc = CreateService(ctx);

        // 第一次生成
        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = itemIds }
            }
        });

        // 第二次生成（覆盖）
        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = itemIds }
            }
        });

        // 应该只有第二次的工单
        var workOrders = await ctx.WorkOrders
            .Where(wo => wo.SalesOrderNo == orderNo)
            .ToListAsync();

        workOrders.Should().HaveCount(1);
    }

    // ========== 工单状态变更 ==========

    [Fact]
    public async Task GenerateWorkOrdersAsync_更新修改_同步壁厚类型()
    {
        var ctx = CreateDbContext();
        var (orderId, orderNo, workOrderIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);

        // 订单项次壁厚偏差改为「仅正公差」→ 推导弹出的壁厚类型变化
        var item = await ctx.OrderItems.FirstAsync(oi => oi.SalesOrderId == orderId);
        item.WallThicknessNegative = 0m;
        item.WallThicknessPositive = 0.5m;
        item.WallThicknessType = WallThicknessTypeHelper.Compute(0m, 0.5m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            GenerateMode = WorkOrderGenerateMode.Update,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = new List<int> { item.Sequence } }
            }
        });

        var wo = await ctx.WorkOrders.AsNoTracking().FirstAsync(w => w.Id == workOrderIds[0]);
        wo.WallThicknessType.Should().Be(WallThicknessType.Positive);
    }

    [Fact]
    public async Task UpdateStatusAsync_合法流转_成功()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        var wo = generated[0];
        var dto = await svc.GetByIdAsync(wo.Id);
        dto.Status.Should().Be(WorkOrderStatus.Confirmed);

        // Confirmed -> Pending
        var updated = await svc.UpdateStatusAsync(wo.Id, new UpdateWorkOrderStatusRequest
        {
            Status = WorkOrderStatus.Pending,
            RowVersion = dto.RowVersion
        });
        updated.Status.Should().Be(WorkOrderStatus.Pending);
    }

    [Fact]
    public async Task UpdateStatusAsync_非法流转_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        // Confirmed -> Pending （合法）
        var wo = generated[0];
        var dto = await svc.GetByIdAsync(wo.Id);
        await svc.UpdateStatusAsync(wo.Id, new UpdateWorkOrderStatusRequest
        {
            Status = WorkOrderStatus.Pending,
            RowVersion = dto.RowVersion
        });

        // Pending -> Confirmed （合法）
        var dto2 = await svc.GetByIdAsync(wo.Id);
        await svc.UpdateStatusAsync(wo.Id, new UpdateWorkOrderStatusRequest
        {
            Status = WorkOrderStatus.Confirmed,
            RowVersion = dto2.RowVersion
        });

        // Confirmed -> NotGenerated （非法）
        var dto3 = await svc.GetByIdAsync(wo.Id);
        var act = () => svc.UpdateStatusAsync(wo.Id, new UpdateWorkOrderStatusRequest
        {
            Status = WorkOrderStatus.NotGenerated,
            RowVersion = dto3.RowVersion
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许*");
    }

    // ========== 工单查询 ==========

    [Fact]
    public async Task GetPagedAsync_按订单号筛选()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);

        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new WorkOrderQueryParams
        {
            SalesOrderNo = orderNo,
            PageIndex = 0,
            PageSize = 10
        });

        result.TotalCount.Should().Be(0); // 还没生成工单
    }

    // ========== 工单删除 ==========

    [Fact]
    public async Task DeleteAsync_物理删除工单()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        await svc.DeleteAsync(generated[0].Id);

        var act = () => svc.GetByIdAsync(generated[0].Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("工单不存在");
    }

    [Fact]
    public async Task DeleteAsync_级联删除圆棒穿孔计划()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        // 创建圆棒穿孔计划
        var piercing = new RoundBarPiercingPlan
        {
            WorkOrderId = generated[0].Id,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1)
        };
        ctx.RoundBarPiercingPlans.Add(piercing);
        await ctx.SaveChangesAsync();

        // 删除工单
        await svc.DeleteAsync(generated[0].Id);

        // 验证圆棒穿孔计划也被级联删除
        var remaining = await ctx.RoundBarPiercingPlans
            .Where(p => p.WorkOrderId == generated[0].Id)
            .ToListAsync();
        remaining.Should().BeEmpty();
    }

    [Fact]
    public async Task QueryAsync_物料计划聚合包含圆棒穿孔()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        var generated = await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        // 创建圆棒穿孔计划
        var piercing = new RoundBarPiercingPlan
        {
            WorkOrderId = generated[0].Id,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1)
        };
        ctx.RoundBarPiercingPlans.Add(piercing);
        await ctx.SaveChangesAsync();

        // 插入读模型数据（因为 GetPagedWithPlansAsync 现在查询 WorkOrderListSummary 表）
        var wo = await ctx.WorkOrders.FindAsync(generated[0].Id);
        var salesOrder = await ctx.SalesOrders.FirstAsync(so => so.OrderNumber == wo!.SalesOrderNo);
        var orderItem = await ctx.OrderItems.FirstAsync(oi => oi.SalesOrderId == salesOrder.Id);
        var customer = await ctx.CustomerProfiles.FirstOrDefaultAsync(c => c.CustomerUnit == salesOrder.CustomerShortName);
        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            WorkOrderId = wo!.Id,
            WorkOrderNo = wo.WorkOrderNo,
            SalesOrderNo = wo.SalesOrderNo,
            SignDate = salesOrder?.SignDate ?? DateTime.Today,
            Salesman = customer?.Salesman ?? "",
            CustomerShortName = customer?.CustomerShortName,
            DeliveryDate = orderItem.DeliveryDate,
            DelayPenalty = orderItem.DelayPenalty,
            SettlementMethod = orderItem.SettlementMethod.ToString(),
            MaterialName = orderItem.PipeManufacturingType.ToString(),
            PlantGrade = orderItem.PlantGrade ?? "",
            Specification = $"{orderItem.OuterDiameter}*{orderItem.WallThickness}",
            LengthStatus = orderItem.LengthStatus.ToString(),
            MinLength = orderItem.MinLength,
            MaxLength = orderItem.MaxLength,
            TotalQuantity = orderItem.Quantity ?? 0,
            TotalWeight = orderItem.ContractWeight,
            TotalItemCount = 1,
            TechnicalRequirements = "Normal",
            Status = (int)wo.Status,
            CreatedTime = DateTimeOffset.UtcNow,
            DeliveryState = orderItem.DeliveryState.ToString(),
            PiercingPlanTotalWeight = 3000m,
            PiercingPlanTotalPieces = 10
        });
        await ctx.SaveChangesAsync();

        // 查询列表（含用料计划数据）
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        {
            PageIndex = 1,
            PageSize = 20
        });

        result.Items.Should().Contain(i => i.Id == generated[0].Id);
        var woDto = result.Items.First(i => i.Id == generated[0].Id);
        woDto.PiercingPlanTotalWeight.Should().Be(3000m);
        woDto.PiercingPlanTotalPieces.Should().Be(10);
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_关键字匹配用料占比()
    {
        var ctx = CreateDbContext();
        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);

        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);

        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            WorkOrderId = woA!.Id,
            WorkOrderNo = woA.WorkOrderNo,
            SalesOrderNo = woA.SalesOrderNo,
            SignDate = woA.SignDate,
            Salesman = woA.Salesman,
            DeliveryDate = woA.DeliveryDate,
            SettlementMethod = woA.SettlementMethod.ToString(),
            MaterialName = woA.PipeManufacturingType.ToString(),
            PlantGrade = woA.PlantGrade,
            Specification = woA.Specification,
            LengthStatus = woA.LengthStatus.ToString(),
            MinLength = woA.MinLength,
            MaxLength = woA.MaxLength,
            TotalQuantity = woA.TotalQuantity,
            TotalWeight = woA.TotalWeight,
            TotalItemCount = 1,
            TechnicalRequirements = "Normal",
            Status = (int)woA.Status,
            CreatedTime = DateTimeOffset.UtcNow,
            DeliveryState = woA.DeliveryState.ToString(),
            MaterialPlanProportion = "穿105% 荒60% 成20% 库40%"
        });
        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            WorkOrderId = woB!.Id,
            WorkOrderNo = woB.WorkOrderNo,
            SalesOrderNo = woB.SalesOrderNo,
            SignDate = woB.SignDate,
            Salesman = woB.Salesman,
            DeliveryDate = woB.DeliveryDate,
            SettlementMethod = woB.SettlementMethod.ToString(),
            MaterialName = woB.PipeManufacturingType.ToString(),
            PlantGrade = woB.PlantGrade,
            Specification = woB.Specification,
            LengthStatus = woB.LengthStatus.ToString(),
            MinLength = woB.MinLength,
            MaxLength = woB.MaxLength,
            TotalQuantity = woB.TotalQuantity,
            TotalWeight = woB.TotalWeight,
            TotalItemCount = 1,
            TechnicalRequirements = "Normal",
            Status = (int)woB.Status,
            CreatedTime = DateTimeOffset.UtcNow,
            DeliveryState = woB.DeliveryState.ToString(),
            MaterialPlanProportion = "穿0% 荒0% 库100%"
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Keyword = "成20"
        });

        result.TotalCount.Should().Be(1);
        result.Items.Single().Id.Should().Be(woA.Id);
    }

    [Fact]
    public async Task GetOrderWorkOrderRelationAsync_成功返回关系()
    {
        var ctx = CreateDbContext();
        var (_, orderNo) = await SeedConfirmedOrderAsync(ctx);
        var items = await ctx.OrderItems.ToListAsync();

        var svc = CreateService(ctx);
        await svc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = orderNo,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = items.Select(i => i.Sequence).ToList() }
            }
        });

        var relation = await svc.GetOrderWorkOrderRelationAsync(orderNo);

        relation.Should().NotBeNull();
        relation.OrderNumber.Should().Be(orderNo);
        relation.WorkOrders.Should().HaveCount(1);
        relation.WorkOrders[0].OrderItems.Should().HaveCount(1);
    }

    // ========== 工单打印 ==========

    [Fact]
    public async Task PrintWorkOrderAsync_成功生成PDF()
    {
        var ctx = CreateDbContext();
        var (_, _, workOrderIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var svc = CreateService(ctx);

        var pdfBytes = await svc.PrintWorkOrderAsync(workOrderIds[0]);

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        // PDF 文件头固定为 %PDF
        pdfBytes[0].Should().Be((byte)'%');
        pdfBytes[1].Should().Be((byte)'P');
        pdfBytes[2].Should().Be((byte)'D');
        pdfBytes[3].Should().Be((byte)'F');
    }

    [Fact]
    public async Task PrintWorkOrderAsync_工单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintWorkOrderAsync(99999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("工单不存在");
    }

    [Fact]
    public async Task PrintWorkOrdersByOrderAsync_成功生成批量PDF()
    {
        var ctx = CreateDbContext();
        var (_, orderNo, _) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var svc = CreateService(ctx);

        var pdfBytes = await svc.PrintWorkOrdersByOrderAsync(orderNo);

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
    }

    [Fact]
    public async Task PrintWorkOrdersByOrderAsync_无工单_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintWorkOrdersByOrderAsync("NONEXISTENT-ORDER");
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*没有可打印的工单*");
    }

    [Fact]
    public async Task PrintWorkOrdersByOrderBatchAsync_选中订单批量打印()
    {
        var ctx = CreateDbContext();
        var (_, orderNoA, _) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, orderNoB, _) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var svc = CreateService(ctx);

        var pdfBytes = await svc.PrintWorkOrdersByOrderBatchAsync(new[] { orderNoA, orderNoB });

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
    }

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetPagedAsync_关键词搜索牌号_返回匹配()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);

        ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = $"WO-KW-{Guid.NewGuid():N}"[..15],
            SalesOrderNo = "SO-KWTEST",
            Status = WorkOrderStatus.Pending,
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = sr.StandardNo,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "20#",
            Specification = "219*8",
            OrderItemIds = "[1]",
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.5m,
            WallThicknessPositive = 0.5m,
            LengthStatus = LengthStatus.Fixed,
            TotalQuantity = 10,
            TotalMeters = 60,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            RowVersion = new byte[8]
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new WorkOrderQueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "20#" });

        result.Items.Should().NotBeEmpty();
        result.Items.Any(i => i.PlantGrade == "20#").Should().BeTrue();
    }

    [Fact]
    public async Task GetPagedAsync_关键词搜索规格_返回匹配()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);

        ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = $"WO-KW-{Guid.NewGuid():N}"[..15],
            SalesOrderNo = "SO-KWTEST",
            Status = WorkOrderStatus.Pending,
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = sr.StandardNo,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "20#",
            Specification = "219*8",
            OrderItemIds = "[1]",
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.5m,
            WallThicknessPositive = 0.5m,
            LengthStatus = LengthStatus.Fixed,
            TotalQuantity = 10,
            TotalMeters = 60,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            RowVersion = new byte[8]
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new WorkOrderQueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "219" });

        result.Items.Should().NotBeEmpty();
        result.Items.Any(i => i.Specification == "219*8").Should().BeTrue();
    }

    // ========== 筛选上下文 ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        ctx.Set<WorkOrderListSummary>().AddRange(
            new WorkOrderListSummary
            {
                WorkOrderNo = "WO001",
                SalesOrderNo = "SO001",
                SignDate = DateTime.Today,
                Salesman = "张三",
                DeliveryDate = DateTime.Today.AddMonths(1),
                PlantGrade = "304",
                Specification = "219*8",
                Status = (int)WorkOrderStatus.Confirmed,
                SettlementMethod = "Theoretical",
                MaterialName = "无缝管",
                DeliveryState = "SolutionAnnealedAndPickled",
                LengthStatus = "Fixed",
                TechnicalRequirements = "无",
                TotalQuantity = 10,
                TotalMeters = 60,
                TotalWeight = 2500m,
                TotalItemCount = 1,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            },
            new WorkOrderListSummary
            {
                WorkOrderNo = "WO002",
                SalesOrderNo = "SO002",
                SignDate = DateTime.Today,
                Salesman = "李四",
                DeliveryDate = DateTime.Today.AddMonths(1),
                PlantGrade = "20#",
                Specification = "273*10",
                Status = (int)WorkOrderStatus.Pending,
                SettlementMethod = "Theoretical",
                MaterialName = "无缝管",
                DeliveryState = "SolutionAnnealedAndPickled",
                LengthStatus = "Fixed",
                TechnicalRequirements = "无",
                TotalQuantity = 5,
                TotalMeters = 30,
                TotalWeight = 2000m,
                TotalItemCount = 1,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            }
        );
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result.Should().ContainKeys("WorkOrderNo", "SalesOrderNo", "SignDate", "Salesman", "PlantGrade", "Specification", "DeliveryDate");
        result["WorkOrderNo"].Should().BeEquivalentTo(new[] { "WO001", "WO002" }, options => options.WithStrictOrdering());
        result["Salesman"].Should().BeEquivalentTo(new[] { "张三", "李四" });
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_各字段返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result.Should().ContainKeys("WorkOrderNo", "SalesOrderNo", "SignDate", "Salesman", "CustomerShortName", "DeliveryDate", "PlantGrade", "Specification", "LatestPlanDate");
        foreach (var kvp in result)
            kvp.Value.Should().BeEmpty($"字段 {kvp.Key} 应返回空列表");
    }

    [Fact]
    public async Task PrintWorkOrderListAsync_生成列表PDF()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var items = new List<Dictionary<string, object>>
        {
            new() { ["WorkOrderNo"] = "WO001", ["SalesOrderNo"] = "SO001", ["TotalWeight"] = "2000" },
            new() { ["WorkOrderNo"] = "WO002", ["SalesOrderNo"] = "SO001", ["TotalWeight"] = "1500" }
        };
        var columns = new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号" },
            new() { Key = "SalesOrderNo", Label = "订单号" },
            new() { Key = "TotalWeight", Label = "总重量" }
        };

        var bytes = await svc.PrintWorkOrderListAsync("工单", items, columns);

        bytes.Should().NotBeNullOrEmpty();
        // PDF 魔数 %PDF
        System.Text.Encoding.ASCII.GetString(bytes.Take(4).ToArray()).Should().Be("%PDF");
    }

    // ==================== 错误-用料计划及其执行卡片联动（ScheduleStage + 字段>0） ====================

    [Fact]
    public async Task GetPagedWithPlansAsync_错误用料计划及执行联动_按档位与字段筛选()
    {
        var ctx = CreateDbContext();
        // 重置容差快照（防其它测试污染静态状态）
        MaterialPlanToleranceProvider.Apply(0.03m);

        // WO-A：ScheduleStage=3 生产执行，计划=200 现可=100 → 理论原料未至=100>0
        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        // WO-B：ScheduleStage=3 生产执行，计划=100 现可=100 → 无缺口（不匹配字段条件）
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        // WO-C：ScheduleStage=4 成品检验，计划=200 现可=100 → 缺口=100>0（档位不同不匹配）
        var (_, _, woIdsC) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);

        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);
        var woC = await ctx.WorkOrders.FindAsync(woIdsC[0]);
        await SeedWorkOrderListSummaryAsync(ctx, woA!);
        await SeedWorkOrderListSummaryAsync(ctx, woB!);
        await SeedWorkOrderListSummaryAsync(ctx, woC!);

        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExecSummary(woA!, s => { s.ScheduleStage = 3; s.SemiPlanWeight = 200m; s.SemiInWeight = 100m; }),
            SeedExecSummary(woB!, s => { s.ScheduleStage = 3; s.SemiPlanWeight = 100m; s.SemiInWeight = 100m; }),
            SeedExecSummary(woC!, s => { s.ScheduleStage = 4; s.SemiPlanWeight = 200m; s.SemiInWeight = 100m; }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 联动：生产执行(3) + 理论原料未至 → 仅 WO-A
        var missingResult = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { ScheduleStage = 3, HasMissingWeight = true });
        missingResult.Items.Should().HaveCount(1);
        missingResult.Items.Single().Id.Should().Be(woA!.Id);
        missingResult.Items.Single().TotalMissingWeight.Should().Be(100m);

        // 联动：生产执行(3) + 工单到料未投（现可>已投）→ WO-A（已投0）+ WO-B（已投0）均未投，WO-C 档位不符
        var pendingResult = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { ScheduleStage = 3, HasPendingInputWeight = true });
        pendingResult.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woA!.Id, woB!.Id });
    }

    // ==================== 原料未至拆两列：未购量 + 在途量（2026-09-17） ====================

    [Fact]
    public async Task GetPagedWithPlansAsync_未购量三档逐档3pct门槛与求和()
    {
        var ctx = CreateDbContext();
        MaterialPlanToleranceProvider.Apply(0.03m);

        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        // 圆棒穿孔：计划 2000 委外 1000 → 缺口 1000 > 60（2000×3%）→ 计 1000
        // 荒管采购：计划 1000 采购 1000 → 缺口 0 → 计 0
        // 成品采购：计划 1000 采购 900 → 缺口 100 > 30 → 计 100
        //   → 未购量 = 1100；原料未至 = 计划4000 − 到货(0) = 4000 → 在途量 = 4000 − 1100 = 2900
        ctx.Set<WorkOrderExecutionSummary>().Add(SeedExecSummary(wo!, s =>
        {
            s.PiercingPlanWeight = 2000m; s.PiercingSubOutWeight = 1000m;
            s.SemiPlanWeight = 1000m; s.SemiOrderWeight = 1000m;
            s.FinishPlanWeight = 1000m; s.FinishOrderWeight = 900m;
        }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.UnpurchasedWeight.Should().Be(1100m);
        item.TotalMissingWeight.Should().Be(4000m);
        item.InTransitWeight.Should().Be(2900m);
        // 拆分不变量：未购量 + 在途量 == 原「原料未至」
        (item.UnpurchasedWeight!.Value + item.InTransitWeight!.Value).Should().Be(item.TotalMissingWeight!.Value);
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_未购量小缺口按3pct门槛归零_在途量取残差()
    {
        var ctx = CreateDbContext();
        MaterialPlanToleranceProvider.Apply(0.03m);

        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        // 三档缺口均未超计划量 3%（1000×3%=30 / 缺口 30 与 20 均不 > 阈值）→ 未购量 0，全部归入在途量
        ctx.Set<WorkOrderExecutionSummary>().Add(SeedExecSummary(wo!, s =>
        {
            s.SemiPlanWeight = 1000m; s.SemiOrderWeight = 970m;    // 缺口 30 = 阈值（不 >）→ 0
            s.FinishPlanWeight = 1000m; s.FinishOrderWeight = 980m; // 缺口 20 < 阈值 → 0
            s.SemiInWeight = 700m;                                  // 到货 700
        }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.UnpurchasedWeight.Should().Be(0m);
        // 原料未至 = 计划2000 − 到货700 = 1300 → 在途量 = 1300 − 0 = 1300
        item.TotalMissingWeight.Should().Be(1300m);
        item.InTransitWeight.Should().Be(1300m);
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_200kg绝对下限_缺口在3pct容差内仍计入未购量()
    {
        // 2026-09-17 回归（D26Z2159001-X03-01）：荒管计划 104025 / 已采购 101200 → 缺口 2825。
        // 2825 ≤ 104025×3%=3120.75（比例容差内）但 > 200kg 绝对下限 → 未购量计 2825（原口径仅看比例 → 被降噪归零、整单从矩阵消失）。
        // 到货 101200 → 原料未至 = 104025 − 101200 = 2825 → 在途量 = 2825 − 2825 = 0。
        var ctx = CreateDbContext();
        MaterialPlanToleranceProvider.Apply(0.03m, 200m);

        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        ctx.Set<WorkOrderExecutionSummary>().Add(SeedExecSummary(wo!, s =>
        {
            s.SemiPlanWeight = 104025m;
            s.SemiOrderWeight = 101200m;
            s.SemiInWeight = 101200m;
        }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.UnpurchasedWeight.Should().Be(2825m);
        item.TotalMissingWeight.Should().Be(2825m);
        item.InTransitWeight.Should().Be(0m);
        (item.UnpurchasedWeight!.Value + item.InTransitWeight!.Value).Should().Be(item.TotalMissingWeight!.Value);
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_无执行摘要_未购量与在途量均为空()    {
        var ctx = CreateDbContext();
        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.UnpurchasedWeight.Should().BeNull();
        item.InTransitWeight.Should().BeNull();
    }

    // ==================== 卡片联动拆行伪键（2026-12 改版：待投料拆完善单行 + 执行 5 阶段 + 质量补料；成购拆 部分采购/已计划/未购/在途） ====================

    [Fact]
    public async Task GetPagedWithPlansAsync_卡片联动_拆行伪键()
    {
        var ctx = CreateDbContext();
        MaterialPlanToleranceProvider.Apply(0.03m);

        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsC) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsD) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsE) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);
        var woC = await ctx.WorkOrders.FindAsync(woIdsC[0]);
        var woD = await ctx.WorkOrders.FindAsync(woIdsD[0]);
        var woE = await ctx.WorkOrders.FindAsync(woIdsE[0]);
        await SeedWorkOrderListSummaryAsync(ctx, woA!);                              // 未计划
        await SeedWorkOrderListSummaryAsync(ctx, woB!);
        await SeedWorkOrderListSummaryAsync(ctx, woC!, materialPlanStatus: 2);        // 满足
        await SeedWorkOrderListSummaryAsync(ctx, woD!);                              // 未计划
        await SeedWorkOrderListSummaryAsync(ctx, woE!, materialPlanStatus: 1);        // 部分

        // WO-A（执行档）：原料侧 未购 0 / 已购未至 70 / 已至在库 0 / 已出库未开卡 0 / 非计划料 0；
        //   成购侧 未购 300（计划 300 − 已采购 0，门控通过）/ 已出库未开卡 20。
        // WO-B（执行档）：原料侧 未购 1000 / 已购未至 0 / 已至在库 80 / 已出库未开卡 90 / 非计划料 60；
        //   成购侧 未购 0（计划 500 − 已采购 500）/ 已购未至 100 / 已至在库 50。
        // WO-C / WO-D / WO-E（完善档）→ 均落「完善用料」单行（现用料计划不再拆行）；
        //   成购 4 阶段**仅统计执行用料档** → C/D/E 不计入成购矩阵。
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExecSummary(woA!, s =>
            {
                s.ScheduleStage = 2;
                s.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
                s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
                s.PiercingPlanWeight = 2000m; s.PiercingSubOutWeight = 2000m;   // 原料未购 0
                s.PiercingSubInWeight = 500m;
                s.PiercingSubPendingWeight = 70m;                               // 计划料已购未至 70
                s.FinishPlanWeight = 300m; s.FinishInWeight = 100m;             // 成品未购 300（门控通过）
                s.FinishOutSelfUnopenedWeight = 20m;                            // 成品已出库未开卡 20
            }),
            SeedExecSummary(woB!, s =>
            {
                s.ScheduleStage = 2;
                s.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ExecutePlan;
                s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
                s.PiercingPlanWeight = 1000m;                                   // 原料未购 1000
                s.PiercingPendingOutWeight = 80m;                               // 计划料已至在库 80
                s.PiercingOutSelfUnopenedWeight = 90m;                          // 计划料已出库未开卡 90
                s.InventoryOutUnopenedWeight = 60m;                             // 非计划料 60
                s.FinishPlanWeight = 500m; s.FinishOrderWeight = 500m;          // 成品未购 0
                s.FinishPendingWeight = 100m;                                   // 成品已购未至 100
                s.FinishPendingOutWeight = 50m;                                 // 成品已至在库 50
            }),
            SeedExecSummary(woC!, s =>
            {
                s.ScheduleStage = 2;
                s.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
                s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
                s.PiercingPlanWeight = 1000m; s.PiercingSubOutWeight = 900m;
            }),
            SeedExecSummary(woD!, s =>
            {
                s.ScheduleStage = 2;
                s.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
                s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
            }),
            SeedExecSummary(woE!, s =>
            {
                s.ScheduleStage = 2;
                s.RawMaterialLockRemark = RawMaterialLockRemarkKeys.ImprovePlan;
                s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent;
                s.PiercingPlanWeight = 1000m; s.PiercingSubOutWeight = 1000m;
                s.FinishPlanWeight = 600m; s.FinishOrderWeight = 200m; s.FinishInWeight = 100m;
            }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // ===== 待投料矩阵：执行用料 5 阶段（仅执行档 A/B 进入） =====

        // 计划料未购 → 仅 WO-B（穿孔计划 1000 全未委外 → 原料侧未购 1000；WO-A 2000−2000=0）
        var planUnpurchased = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, Urgency = UrgencyLevelKeys.APlusUrgent });
        planUnpurchased.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // 计划料已购未至 → 仅 WO-A（PiercingSubPending 70；WO-B 为 0）
        var planOrderedPending = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending, Urgency = UrgencyLevelKeys.APlusUrgent });
        planOrderedPending.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woA!.Id });

        // 计划料已至在库 → 仅 WO-B（PiercingPendingOut 80）
        var planArrivedPendingOut = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut, Urgency = UrgencyLevelKeys.APlusUrgent });
        planArrivedPendingOut.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // 计划料已出库未开卡 → 仅 WO-B（PiercingOutSelfUnopened 90）
        var planOutSelfUnopened = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened, Urgency = UrgencyLevelKeys.APlusUrgent });
        planOutSelfUnopened.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // 非计划料（库料未开卡）→ 仅 WO-B（InventoryOutUnopened 60）
        var unplanned = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockMatrixRows.ExecutePlanUnplanned, Urgency = UrgencyLevelKeys.APlusUrgent });
        unplanned.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // 完善用料（单行，2026-12 改版）→ 粗略补料量 > 0 ⟺ 估算投料总比 < 100%：
        //   WO-C / WO-D / WO-E 均为完善档且估算投料总比 = 0（本夹具读模型未填流转比/计划用料成品比）→ 全部命中；
        //   ⚠️ WO-A / WO-B 是执行档，行键归一后要求 RawMaterialLockRemark = ImprovePlan，不得混入
        var improve = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto { Remark = RawMaterialLockRemarkKeys.ImprovePlan });
        improve.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woC!.Id, woD!.Id, woE!.Id });

        // ===== 成购（外购成品）矩阵：执行用料档 4 阶段（PurchaseOnly；仅 A/B 计入） =====

        // ① 未购（门控）→ 仅 WO-A（成品计划 300 − 已采购 0 = 300；WO-B 500−500=0）
        var finishUnpurchased = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto
            {
                Remark = RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased,
                Urgency = UrgencyLevelKeys.APlusUrgent,
                PurchaseOnly = true,
            });
        finishUnpurchased.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woA!.Id });

        // ② 已购未至 → 仅 WO-B（FinishPendingWeight 100；WO-A 为 0）
        var finishOrderedPending = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto
            {
                Remark = RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending,
                Urgency = UrgencyLevelKeys.APlusUrgent,
                PurchaseOnly = true,
            });
        finishOrderedPending.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // ③ 已至在库 → 仅 WO-B（FinishPendingOutWeight 50）
        var finishArrivedPendingOut = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto
            {
                Remark = RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut,
                Urgency = UrgencyLevelKeys.APlusUrgent,
                PurchaseOnly = true,
            });
        finishArrivedPendingOut.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woB!.Id });

        // ④ 已出库未开卡 → 仅 WO-A（FinishOutSelfUnopenedWeight 20）
        var finishOutSelfUnopened = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 },
            new MaterialPlanLinkFilterDto
            {
                Remark = RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened,
                Urgency = UrgencyLevelKeys.APlusUrgent,
                PurchaseOnly = true,
            });
        finishOutSelfUnopened.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { woA!.Id });
    }

    [Fact]
    public void ApplyMaterialPlanLinkFilter_拆行伪键_SQL可翻译()
    {
        // 回归：拆行伪键附加条件含内联三元（Max(0, …) / 显著门控 / 估算投料总比），禁止 Math.Max —— EF Core 无法翻译；
        // 容差捕获为局部变量（EF 参数化）；ToQueryString 只编译表达式不连库。
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);

        var method = typeof(MES.Services.WorkOrder.WorkOrderService)
            .GetMethod("ApplyMaterialPlanLinkFilter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        // ① 含内联三元（SQL 须出现 CASE）的伪键/行键：
        //    原料侧 未购（Max 三元）/ 成购侧 未购（门控三元）/ 完善用料·质量补料（估算投料总比三元）
        var caseFilters = new List<MaterialPlanLinkFilterDto>
        {
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, Urgency = UrgencyLevelKeys.APlusUrgent, PurchaseOnly = true },
            new() { Remark = RawMaterialLockRemarkKeys.ImprovePlan, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockRemarkKeys.QualityReplenish, Urgency = UrgencyLevelKeys.APlusUrgent },
        };

        foreach (var filter in caseFilters)
        {
            var sql = InvokeLinkFilter(method, ctx, filter).ToQueryString();
            sql.Should().NotBeNullOrWhiteSpace();
            sql.Should().Contain("CASE", $"行键 {filter.Remark}（成购 = {filter.PurchaseOnly}）的门槛判定须为内联三元");
        }

        // ② 纯列 / 求和阶段（无门控三元：已购未至 / 已至在库 / 已出库未开卡 / 非计划料）→ 只须可翻译
        var plainFilters = new List<MaterialPlanLinkFilterDto>
        {
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanUnplanned, Urgency = UrgencyLevelKeys.APlusUrgent },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending, Urgency = UrgencyLevelKeys.APlusUrgent, PurchaseOnly = true },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut, Urgency = UrgencyLevelKeys.APlusUrgent, PurchaseOnly = true },
            new() { Remark = RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened, Urgency = UrgencyLevelKeys.APlusUrgent, PurchaseOnly = true },
        };

        foreach (var filter in plainFilters)
        {
            var sql = InvokeLinkFilter(method, ctx, filter).ToQueryString();
            sql.Should().NotBeNullOrWhiteSpace($"行键 {filter.Remark}（成购 = {filter.PurchaseOnly}）须可被 EF 翻译");
        }
    }

    /// <summary>反射调用私有静态 <c>ApplyMaterialPlanLinkFilter</c>（仅编译表达式、不连库）</summary>
    private static IQueryable<WorkOrderListSummary> InvokeLinkFilter(
        System.Reflection.MethodInfo method, AppDbContext ctx, MaterialPlanLinkFilterDto filter)
        => (IQueryable<WorkOrderListSummary>)method.Invoke(null, new object?[]
        {
            ctx.Set<WorkOrderListSummary>().AsNoTracking(),
            ctx.Set<WorkOrderExecutionSummary>().AsNoTracking(),
            filter,
        })!;

    [Fact]
    public void 原料未至两列排序_表达式SQL可翻译()
    {
        // 回归：工单用料页「未购量 / 在途量」列表排序键（2026-09-17 新增）必须能被 EF Core 翻译为 SQL。
        // ⚠️ 在途量 = max(0, 理论缺失总料重 − 未购量)，EF 无法翻译 Math.Max → 展开内联三元；
        // 容差 / 200kg 下限捕获为局部变量参数化（与投影段同口径）。ToQueryString 只编译表达式不连库。
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);

        var execSummary = ctx.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var summary = ctx.Set<WorkOrderListSummary>().AsNoTracking();
        var svcType = typeof(MES.Services.WorkOrder.WorkOrderService);

        var selectors = new List<Expression<Func<WorkOrderListSummary, decimal?>>>();
        foreach (var name in new[] { "BuildUnpurchasedWeightSelector", "BuildInTransitWeightSelector" })
        {
            var method = svcType.GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            method.Should().NotBeNull($"{name} 应存在（工单用料页排序键表达式工厂）");
            selectors.Add((Expression<Func<WorkOrderListSummary, decimal?>>)method!
                .Invoke(null, new object[] { execSummary, 0.03m, 200m })!);
        }

        foreach (var selector in selectors)
        {
            var sql = summary.OrderByDescending(selector).ToQueryString();
            sql.Should().NotBeNullOrWhiteSpace();
            sql.Should().Contain("CASE", "未购量/在途量口径均为内联三元（EF 唯一可翻译形态）");
        }
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_原料未至两列排序_与DTO显示值同序()
    {
        var ctx = CreateDbContext();
        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);
        await SeedWorkOrderListSummaryAsync(ctx, woA!);
        await SeedWorkOrderListSummaryAsync(ctx, woB!);

        // WO-A：穿孔 2000−2000（未购 0）、到货 500；成品 300−100（未购 200）、到货 100
        //   原料未至 = 2300 − 600 = 1700 → 未购 200、在途 = 1700 − 200 = 1500
        // WO-B：穿孔 1000−0（未购 1000）→ 原料未至 1000、未购 1000、在途 0
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExecSummary(woA!, s =>
            {
                s.PiercingPlanWeight = 2000m; s.PiercingSubOutWeight = 2000m; s.PiercingSubInWeight = 500m;
                s.FinishPlanWeight = 300m; s.FinishOrderWeight = 100m; s.FinishInWeight = 100m;
            }),
            SeedExecSummary(woB!, s => s.PiercingPlanWeight = 1000m));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var ascUnpurchased = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "UnpurchasedWeight", IsDescending = false });
        var descUnpurchased = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "UnpurchasedWeight", IsDescending = true });
        var ascInTransit = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "InTransitWeight", IsDescending = false });

        // 显示值口径（DTO）：排序键取值必须与列表展示的数值同源
        var rowA = ascUnpurchased.Items.Single(i => i.Id == woA!.Id);
        rowA.UnpurchasedWeight.Should().Be(200m);
        rowA.InTransitWeight.Should().Be(1500m);
        ascUnpurchased.Items.Single(i => i.Id == woB!.Id).InTransitWeight.Should().Be(0m);

        static int IndexOf(PagedResult<WorkOrderListDto> page, int id)
            => page.Items.Select((x, i) => (x.Id, i)).First(t => t.Id == id).i;

        IndexOf(ascUnpurchased, woA!.Id).Should().BeLessThan(IndexOf(ascUnpurchased, woB!.Id));
        IndexOf(descUnpurchased, woA!.Id).Should().BeGreaterThan(IndexOf(descUnpurchased, woB!.Id));
        IndexOf(ascInTransit, woB!.Id).Should().BeLessThan(IndexOf(ascInTransit, woA!.Id));
    }

    // ==================== 投料执行实况 11 列（2026-11-10：从「查询工单执行」G4 整合到工单用料「原料未至」组） ====================

    [Fact]
    public async Task GetPagedWithPlansAsync_投料执行实况_按不门控口径回填()
    {
        var ctx = CreateDbContext();
        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        // 三档计划/已下单：穿孔 2000−1000、荒管 1000−1000、成品 1000−900 → 计划未购 = 1000 + 0 + 100 = 1100（不门控）
        // 2026-12-31 起未购量 `UnpurchasedWeight` 为落库列（计划口径：Σ三档 Max0(计划 − 已购)），测试直接落值
        ctx.Set<WorkOrderExecutionSummary>().Add(SeedExecSummary(wo!, s =>
        {
            s.UnpurchasedWeight = 1100m;
            s.PiercingPlanWeight = 2000m; s.PiercingSubOutWeight = 1000m;
            s.SemiPlanWeight = 1000m; s.SemiOrderWeight = 1000m;
            s.FinishPlanWeight = 1000m; s.FinishOrderWeight = 900m;
            // 已购未到 = 50 + 60 + 70 = 180
            s.PiercingSubPendingWeight = 50m; s.SemiPendingWeight = 60m; s.FinishPendingWeight = 70m;
            // 生产领用-到料未出库 = 10 + 20 + 30 = 60（2026-11-25 起各档 = 到料批在库剩余重量）
            s.PiercingPendingOutWeight = 10m; s.SemiPendingOutWeight = 20m; s.FinishPendingOutWeight = 30m;
            // 到料出库未开卡（本工单）= 5 + 6 + 7 = 18 → 到料未至批次 = 60 + 18 = 78
            s.PiercingOutSelfUnopenedWeight = 5m; s.SemiOutSelfUnopenedWeight = 6m; s.FinishOutSelfUnopenedWeight = 7m;
            // 被挪用：未开卡 1+2+3=6、已开卡 4+5+6=15 → 21
            s.PiercingOutOtherUnopenedWeight = 1m; s.SemiOutOtherUnopenedWeight = 2m; s.FinishOutOtherUnopenedWeight = 3m;
            s.PiercingOutOtherUsedWeight = 4m; s.SemiOutOtherUsedWeight = 5m; s.FinishOutOtherUsedWeight = 6m;
            // 到料出库已开卡（本工单，= 附加-计划料已投）= 8 + 9 + 10 = 27
            s.PiercingOutSelfUsedWeight = 8m; s.SemiOutSelfUsedWeight = 9m; s.FinishOutSelfUsedWeight = 10m;
            // 计划外已投 = 库料开卡 12 + 批次拆分 13 = 25；计划外待投 = 库料未开卡 11
            s.InventoryOutUnopenedWeight = 11m; s.InventoryOutSelfUsedWeight = 12m; s.SplitInputWeight = 13m;
            // 估算投料总比（2026-11-13 新口径）：已投料 0（流转比未设）+ 未投料计划内 + 未投料计划外
            s.MaterialPlanRate = 80m;
            s.EstimatedInputStatus = 2;
            // 批次料状态/流转比（取自「实际生产总流转」组同源字段）
            s.FlowStatus = 3; s.FlowOutputRatio = 120.5m;
        }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.PlanUnpurchasedWeight.Should().Be(1100m);
        item.OrderedPendingWeight.Should().Be(180m);
        item.ArrivedPendingBatchWeight.Should().Be(78m);
        item.DivertedPlanWeight.Should().Be(21m);
        item.UnplannedUsedWeight.Should().Be(25m);
        item.UnplannedPendingWeight.Should().Be(11m);
        // 总待投料 = 计划未购 + 已购未到 + 到料未出库 + 到料出库未开卡 + 库料未开卡 = 1100+180+60+18+11
        item.PendingInputTotalWeight.Should().Be(1369m);
        // 批次已投料 = 到料出库已开卡 + 库料开卡 + 批次拆分 = 27+12+13
        item.TotalBatchInputWeight.Should().Be(52m);
        item.PlanMaterialInputWeight.Should().Be(27m);
        // 加法闭合：总量-批次已投 = 附加-计划料已投 + 附加-计划外已投
        (item.PlanMaterialInputWeight + item.UnplannedUsedWeight).Should().Be(item.TotalBatchInputWeight);
        // 加法闭合：总量-待投计划料 = 计划料-未购量 + 已购未至 + 已至未投 + 附加-计划外待投
        (item.PlanUnpurchasedWeight + item.OrderedPendingWeight + item.ArrivedPendingBatchWeight + item.UnplannedPendingWeight)
            .Should().Be(item.PendingInputTotalWeight);
        // 估算投料总比 = 已投料（工单流转比 120.5）+ 未投料计划内(R) + 未投料计划外(U)
        // 定尺族 R = 未购料成品比 + 已购未投料成品比（本夹具未填 → R = 0）
        // U = 库料未开卡 11 × 0.9 ÷ 工单总重 × 100
        var expectedRatio = 120.5m + 11m * 0.9m / item.TotalWeight * 100m;
        item.EstimatedInputRatio.Should().BeApproximately(expectedRatio, 0.0001m);
        item.EstimatedInputStatus.Should().Be(2);
        // 批次料状态 / 流转比与读模型同源
        item.FlowStatus.Should().Be(3);
        item.FlowStatusText.Should().Be("超量");
        item.FlowOutputRatio.Should().Be(120.5m);
        // 核查-用投料：待投料 1369 > 0 且流转状态=超量(3) → 疑问(1)
        item.PlanInputConsistency.Should().Be(1);
        item.PlanInputConsistencyText.Should().Be("疑问");
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_投料执行实况_无执行摘要时全为空()
    {
        var ctx = CreateDbContext();
        var (_, _, woIds) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var wo = await ctx.WorkOrders.FindAsync(woIds[0]);
        await SeedWorkOrderListSummaryAsync(ctx, wo!);

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.PlanUnpurchasedWeight.Should().BeNull();
        item.OrderedPendingWeight.Should().BeNull();
        item.ArrivedPendingBatchWeight.Should().BeNull();
        item.DivertedPlanWeight.Should().BeNull();
        item.UnplannedUsedWeight.Should().BeNull();
        item.UnplannedPendingWeight.Should().BeNull();
        item.PendingInputTotalWeight.Should().BeNull();
        item.TotalBatchInputWeight.Should().BeNull();
        item.PlanMaterialInputWeight.Should().BeNull();
        item.EstimatedInputRatio.Should().BeNull();
        item.EstimatedInputStatus.Should().BeNull();
        item.FlowStatus.Should().BeNull();
        item.FlowOutputRatio.Should().BeNull();
        item.PlanInputConsistency.Should().BeNull();
        item.FlowStatusText.Should().BeNull();
        item.PlanInputConsistencyText.Should().BeNull();
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_估算用料状态筛选_按执行摘要整数值命中()
    {
        var ctx = CreateDbContext();
        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);
        await SeedWorkOrderListSummaryAsync(ctx, woA!);
        await SeedWorkOrderListSummaryAsync(ctx, woB!);

        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExecSummary(woA!, s => s.EstimatedInputStatus = 2),
            SeedExecSummary(woB!, s => s.EstimatedInputStatus = 0));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "EstimatedInputStatus", Operator = "in", Values = new List<string> { "2" } }
            }
        });

        result.Items.Should().ContainSingle();
        result.Items.Single().Id.Should().Be(woA!.Id);
        result.Items.Single().EstimatedInputStatus.Should().Be(2);
    }

    [Fact]
    public async Task GetPagedWithPlansAsync_核查用投料筛选_命中疑问工单()
    {
        var ctx = CreateDbContext();
        var (_, _, woIdsA) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var (_, _, woIdsB) = await SeedConfirmedOrderWithWorkOrdersAsync(ctx);
        var woA = await ctx.WorkOrders.FindAsync(woIdsA[0]);
        var woB = await ctx.WorkOrders.FindAsync(woIdsB[0]);
        await SeedWorkOrderListSummaryAsync(ctx, woA!);
        await SeedWorkOrderListSummaryAsync(ctx, woB!);

        // A：待投料 > 0（库料未开卡 10）且流转状态=满足(2) → 疑问；B：流转状态=满足但待投料=0 → 正常
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExecSummary(woA!, s => { s.FlowStatus = 2; s.InventoryOutUnopenedWeight = 10m; }),
            SeedExecSummary(woB!, s => { s.FlowStatus = 2; }));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedWithPlansAsync(new WorkOrderQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "PlanInputConsistency", Operator = "in", Values = new List<string> { "1" } }
            }
        });

        result.Items.Should().ContainSingle();
        result.Items.Single().Id.Should().Be(woA!.Id);
        result.Items.Single().PlanInputConsistency.Should().Be(1);
    }

    [Fact]
    public void 投料执行实况排序_表达式SQL可翻译()
    {
        // 回归：工单用料页「投料执行实况」排序键走 BuildExecValueSelector（关联子查询 + Select/FirstOrDefault），
        // 必须能被 EF Core 翻译为 SQL；ToQueryString 只编译表达式不连库。
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);
        var execSummary = ctx.Set<WorkOrderExecutionSummary>().AsQueryable();
        var summary = ctx.Set<WorkOrderListSummary>().AsQueryable();

        var method = typeof(MES.Services.WorkOrder.WorkOrderService)
            .GetMethod("BuildExecValueSelector", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        method.Should().NotBeNull("BuildExecValueSelector 应存在（投料执行实况排序键表达式工厂）");
        var generic = method!.MakeGenericMethod(typeof(decimal));

        var expressions = new (string Name, Expression<Func<WorkOrderExecutionSummary, decimal>> Expr)[]
        {
            ("PlanUnpurchasedWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.PlanUnpurchasedWeight),
            ("OrderedPendingWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.OrderedPendingWeight),
            ("ArrivedPendingBatchWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.ArrivedPendingBatchWeight),
            ("DivertedPlanWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.DivertedPlanWeight),
            ("UnplannedUsedWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.UnplannedUsedWeight),
            ("UnplannedPendingWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.UnplannedPendingWeight),
            ("PendingInputTotalWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.PendingInputTotalWeight),
            ("TotalBatchInputWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.TotalBatchInputWeight),
            ("PlanMaterialInputWeight", MES.Services.Helpers.MaterialPlanExecutionExpressions.OutSelfUsedTotalWeight),
            ("EstimatedInputRatio", MES.Services.Helpers.MaterialPlanExecutionExpressions.EstimatedInputRatio),
        };

        foreach (var (name, expr) in expressions)
        {
            var selector = (Expression<Func<WorkOrderListSummary, decimal?>>)generic
                .Invoke(null, new object[] { execSummary, expr })!;
            var sql = summary.OrderByDescending(selector).ToQueryString();
            sql.Should().NotBeNullOrWhiteSpace($"{name} 排序须可翻译为 SQL");
            sql.Should().Contain("SELECT TOP(1)", $"{name} 取值应走关联子查询（Queryable.Select + FirstOrDefault）");
        }

        // 核查-用投料（int 计算列）：表达式含 FlowStatus/ScheduleStage/PendingInputTotalWeight 组合，同样须可翻译
        var genericInt = method!.MakeGenericMethod(typeof(int));
        var consistencySelector = (Expression<Func<WorkOrderListSummary, int?>>)genericInt
            .Invoke(null, new object[] { execSummary, MES.Services.Helpers.MaterialPlanExecutionExpressions.PlanInputConsistency })!;
        var consistencySql = summary.OrderByDescending(consistencySelector).ToQueryString();
        consistencySql.Should().NotBeNullOrWhiteSpace("PlanInputConsistency 排序须可翻译为 SQL");
        consistencySql.Should().Contain("SELECT TOP(1)");
    }

    private static WorkOrderExecutionSummary SeedExecSummary(MES.Data.Entities.WorkOrder.WorkOrder wo, Action<WorkOrderExecutionSummary> configure)
    {
        var s = new WorkOrderExecutionSummary
        {
            WorkOrderId = wo.Id,
            WorkOrderNo = wo.WorkOrderNo,
            Salesman = wo.Salesman,
            CustomerShortName = "",
            SignDate = wo.SignDate,
            DeliveryDate = wo.DeliveryDate,
            SettlementMethod = wo.SettlementMethod.ToString(),
            SalesOrderNo = wo.SalesOrderNo,
            MaterialName = wo.PipeManufacturingType.ToString(),
            DeliveryState = wo.DeliveryState.ToString(),
            PlantGrade = wo.PlantGrade,
            Specification = wo.Specification,
            LengthStatus = wo.LengthStatus.ToString(),
            TotalQuantity = wo.TotalQuantity,
            TotalWeight = wo.TotalWeight,
            TotalItemCount = wo.TotalItemCount,
            CreatedTime = DateTimeOffset.UtcNow,
        };
        configure(s);
        return s;
    }

    private static async Task SeedWorkOrderListSummaryAsync(AppDbContext ctx, MES.Data.Entities.WorkOrder.WorkOrder wo, int materialPlanStatus = 0)
    {
        ctx.Set<WorkOrderListSummary>().Add(new WorkOrderListSummary
        {
            MaterialPlanStatus = materialPlanStatus,
            WorkOrderId = wo.Id,
            WorkOrderNo = wo.WorkOrderNo,
            SalesOrderNo = wo.SalesOrderNo,
            SignDate = wo.SignDate,
            Salesman = wo.Salesman,
            DeliveryDate = wo.DeliveryDate,
            SettlementMethod = wo.SettlementMethod.ToString(),
            MaterialName = wo.PipeManufacturingType.ToString(),
            PlantGrade = wo.PlantGrade,
            Specification = wo.Specification,
            LengthStatus = wo.LengthStatus.ToString(),
            MinLength = wo.MinLength,
            MaxLength = wo.MaxLength,
            TotalQuantity = wo.TotalQuantity,
            TotalWeight = wo.TotalWeight,
            TotalItemCount = wo.TotalItemCount,
            TechnicalRequirements = "Normal",
            Status = (int)wo.Status,
            CreatedTime = DateTimeOffset.UtcNow,
            DeliveryState = wo.DeliveryState.ToString()
        });
        await ctx.SaveChangesAsync();
    }

    // ========== 在途明细（工单用料列表「在途量」下钻） ==========

    /// <summary>
    /// 只列仍有未到货/未回收余量的单据：
    /// · 采购单 —— 排除 Weight &lt;= ReceivedWeight（已到货完成）；
    /// · 委外单 —— 排除 RequiredWeight &lt;= ReturnedWeight（已回收完成）+ 排除非荒管产出（非圆棒穿孔）。
    /// 退货量由退货出库(ReturnOut) → 原仓库批 → 来源单号 反查归集。
    /// </summary>
    [Fact]
    public async Task GetInTransitDetailsAsync_只列未到货未回收单据_含退货量反查()
    {
        using var ctx = CreateDbContext();
        const string woNo = "D26Z1104003-X01-01";

        // 采购 1：未到货（Weight 1000 > ReceivedWeight 400）→ 应列出，退货 100
        ctx.PurchaseOrders.Add(new PurchaseOrder
        {
            OrderNo = "CG-IT-001", SupplierId = 1, SupplierName = "供应商甲",
            OrderDate = new DateTime(2026, 3, 1), MaterialCategory = MaterialForm.RoughTube,
            PlantGrade = "20G", Specification = "Φ89×6", Quantity = 20, Weight = 1000m,
            RequiredDate = new DateTime(2026, 3, 20), ReceivedQuantity = 8, ReceivedWeight = 400m,
            Status = PurchaseOrderStatus.Partial, SourceWorkOrderNo = woNo,
        });
        // 采购 2：已到货完成（Weight 500 <= ReceivedWeight 500）→ 不列出
        ctx.PurchaseOrders.Add(new PurchaseOrder
        {
            OrderNo = "CG-IT-002", SupplierId = 1, SupplierName = "供应商乙",
            OrderDate = new DateTime(2026, 3, 2), MaterialCategory = MaterialForm.RoughTube,
            PlantGrade = "20G", Specification = "Φ89×6", Quantity = 10, Weight = 500m,
            RequiredDate = new DateTime(2026, 3, 21), ReceivedQuantity = 10, ReceivedWeight = 500m,
            Status = PurchaseOrderStatus.Completed, SourceWorkOrderNo = woNo,
        });
        // 采购 3：来源工单不匹配 → 不列出
        ctx.PurchaseOrders.Add(new PurchaseOrder
        {
            OrderNo = "CG-IT-003", SupplierId = 1, SupplierName = "供应商丙",
            OrderDate = new DateTime(2026, 3, 3), MaterialCategory = MaterialForm.RoughTube,
            PlantGrade = "20G", Specification = "Φ89×6", Quantity = 5, Weight = 300m,
            RequiredDate = new DateTime(2026, 3, 22), ReceivedQuantity = 0, ReceivedWeight = 0m,
            Status = PurchaseOrderStatus.Open, SourceWorkOrderNo = "其它工单号",
        });

        // 委外单：圆棒穿孔（产出荒管）
        var sub = new SubcontractOrder
        {
            OrderNo = "WW-IT-001", SupplierId = 2, SupplierName = "委外厂甲",
            OrderDate = new DateTime(2026, 3, 5), ProcessType = "Piercing",
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20G", OutSpecification = "Φ100", OutQuantity = 30, OutWeight = 1800m,
            ReturnDeadline = new DateTime(2026, 3, 25),
        };
        ctx.SubcontractOrders.Add(sub);
        await ctx.SaveChangesAsync();

        // 序号 1 未回收完 → 应列出
        ctx.SubcontractReturnItems.Add(new SubcontractReturnItem
        {
            SubcontractOrderId = sub.Id, OrderNo = sub.OrderNo, Sequence = 1,
            MaterialCategory = MaterialForm.RoughTube, PlantGrade = "20G",
            ProcessSpecification = "Φ89×6", RequiredQuantity = 20, RequiredWeight = 1000m,
            ReturnedQuantity = 8, ReturnedWeight = 400m,
            ProcessStatus = SubcontractOrderStatus.PartialReturned.ToString(),
            SourceWorkOrderNo = woNo,
        });
        // 序号 2 已回收完 → 不列出
        ctx.SubcontractReturnItems.Add(new SubcontractReturnItem
        {
            SubcontractOrderId = sub.Id, OrderNo = sub.OrderNo, Sequence = 2,
            MaterialCategory = MaterialForm.RoughTube, PlantGrade = "20G",
            ProcessSpecification = "Φ89×6", RequiredQuantity = 10, RequiredWeight = 500m,
            ReturnedQuantity = 10, ReturnedWeight = 500m,
            ProcessStatus = SubcontractOrderStatus.Completed.ToString(),
            SourceWorkOrderNo = woNo,
        });
        // 非荒管产出（如成品）→ 非「圆棒穿孔」→ 不列出
        ctx.SubcontractReturnItems.Add(new SubcontractReturnItem
        {
            SubcontractOrderId = sub.Id, OrderNo = sub.OrderNo, Sequence = 3,
            MaterialCategory = MaterialForm.Finished, PlantGrade = "20G",
            ProcessSpecification = "Φ89×6", RequiredQuantity = 5, RequiredWeight = 250m,
            ReturnedQuantity = 0, ReturnedWeight = 0m,
            ProcessStatus = SubcontractOrderStatus.Sent.ToString(),
            SourceWorkOrderNo = woNo,
        });
        await ctx.SaveChangesAsync();

        // 退货出库反查：采购 CG-IT-001 的入库批 → 退货 100kg；委外 WW-IT-001 序号 1 的入库批 → 退货 50kg
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-IT-001", WarehouseId = 1, MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20G", Specification = "Φ89×6", InboundSource = "Purchase",
            SourceName = "供应商甲", InboundDate = new DateTime(2026, 3, 10),
            InitialQuantity = 20, InitialWeight = 1000m,
            SourceOrderNo = "CG-IT-001",
        });
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-IT-002", WarehouseId = 1, MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20G", Specification = "Φ89×6", InboundSource = "Subcontract",
            SourceName = "委外厂甲", InboundDate = new DateTime(2026, 3, 12),
            InitialQuantity = 20, InitialWeight = 1000m,
            SourceOrderNo = "WW-IT-001", SourceOrderSequence = 1,
        });
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = 1, InventoryBatchNo = "CK-IT-001", OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = "CK-IT-001", OutboundQuantity = 2, OutboundWeight = 100m,
            OutboundDate = new DateTime(2026, 3, 15),
        });
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = 2, InventoryBatchNo = "CK-IT-002", OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = "CK-IT-002", OutboundQuantity = 1, OutboundWeight = 50m,
            OutboundDate = new DateTime(2026, 3, 16),
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetInTransitDetailsAsync(woNo);

        result.Should().HaveCount(2);

        // 采购优先（SourceType 升序）
        var purchase = result[0];
        purchase.SourceType.Should().Be(InTransitSourceType.Purchase);
        purchase.OrderNo.Should().Be("CG-IT-001");
        purchase.SupplierName.Should().Be("供应商甲");
        purchase.MaterialCategory.Should().Be(MaterialForm.RoughTube);
        purchase.PlantGrade.Should().Be("20G");
        purchase.Specification.Should().Be("Φ89×6");
        purchase.RequiredQuantity.Should().Be(20);
        purchase.RequiredWeight.Should().Be(1000m);
        purchase.StatusKey.Should().Be(PurchaseOrderStatus.Partial.ToString());
        purchase.DeadlineDate.Should().Be(new DateTime(2026, 3, 20));
        purchase.ReceivedQuantity.Should().Be(8);
        purchase.ReceivedWeight.Should().Be(400m);
        purchase.ReturnQuantity.Should().Be(2);
        purchase.ReturnWeight.Should().Be(100m);

        var subcontract = result[1];
        subcontract.SourceType.Should().Be(InTransitSourceType.Subcontract);
        subcontract.OrderNo.Should().Be("WW-IT-001");
        subcontract.SupplierName.Should().Be("委外厂甲");
        subcontract.MaterialCategory.Should().Be(MaterialForm.RoughTube);
        subcontract.Specification.Should().Be("Φ89×6");
        subcontract.RequiredQuantity.Should().Be(20);
        subcontract.RequiredWeight.Should().Be(1000m);
        subcontract.StatusKey.Should().Be(SubcontractOrderStatus.PartialReturned.ToString());
        subcontract.DeadlineDate.Should().Be(new DateTime(2026, 3, 25));
        subcontract.ReceivedQuantity.Should().Be(8);
        subcontract.ReceivedWeight.Should().Be(400m);
        // 委外退货按序号归集：只取序号 1 的退货量（序号 2 已回收完、不在结果中）
        subcontract.ReturnQuantity.Should().Be(1);
        subcontract.ReturnWeight.Should().Be(50m);
    }

    [Fact]
    public async Task GetInTransitDetailsAsync_工单号为空_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await FluentActions.Invoking(() => svc.GetInTransitDetailsAsync("  "))
            .Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task GetInTransitDetailsAsync_无在途单据_返回空列表()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetInTransitDetailsAsync("NOT-EXIST-WO");

        result.Should().BeEmpty();
    }
}
