using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Services.Order;
using MES.Tests.Tests;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.Warehouse;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Shared;
using MES.Core.Constants;
using WorkOrderEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using WorkOrderExecutionSummaryEntity = MES.Data.Entities.WorkOrder.WorkOrderExecutionSummary;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using OrderListSummaryEntity = MES.Data.Entities.Order.OrderListSummary;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services;

/// <summary>
/// 订单服务测试：CRUD、状态流转、项次管理、理论重量计算
/// </summary>
public class OrderServiceTests : TestBase
{
    static OrderServiceTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private OrderService CreateService(AppDbContext ctx, INotificationService? notificationMock = null,
        Mock<IWorkOrderExecutionService>? woExecMock = null,
        Mock<IWorkOrderListSummaryRefreshService>? listSummaryMock = null,
        INumberingRuleConfigService? numberingRuleService = null)
    {
        var loggerMock = new Mock<ILogger<OrderService>>();
        notificationMock ??= Mock.Of<INotificationService>();
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        woExecMock ??= new Mock<IWorkOrderExecutionService>();
        listSummaryMock ??= new Mock<IWorkOrderListSummaryRefreshService>();

        // 真实 ServiceProvider 供 OrderService 经 scope 解析执行读模型服务
        var services = new ServiceCollection();
        services.AddSingleton(woExecMock.Object);
        services.AddSingleton(listSummaryMock.Object);
        var scopeFactory = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

        return new OrderService(ctx, loggerMock.Object, notificationMock, configMock.Object,
            new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()),
            workOrderService: null, listSummaryService: listSummaryMock.Object, scopeFactory: scopeFactory,
            numberingRuleService: numberingRuleService);
    }

    [Fact]
    public async Task CreateAsync_连续创建_订单号按规则递增()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        var first = await svc.CreateAsync(request);
        var second = await svc.CreateAsync(request);

        // 规则：前缀 A + yyMM + 3 位流水（如 A2612001），流水逐单递增
        first.OrderNumber.Should().MatchRegex(@"^A\d{4}001$");
        second.OrderNumber.Should().Be($"{first.OrderNumber[..^3]}002");
    }

    [Fact]
    public async Task CreateAsync_客户不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSalesOrderRequest
        {
            SignDate = DateTime.Today,
            CustomerId = 999,
            Items = new List<CreateOrderItemRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 219m,
                    WallThickness = 8m,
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

        await act.Should().ThrowAsync<BusinessException>().WithMessage("客户不存在");
    }

    [Fact]
    public async Task CreateAsync_成功创建订单_包含项次()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);

        var result = await svc.CreateAsync(request);

        result.Should().NotBeNull();
        result.OrderNumber.Should().MatchRegex(@"^A\d{4}001$");
        result.Status.Should().Be(SalesOrderStatus.Pending);

        // 验证项次
        var detail = await svc.GetByIdAsync(result.Id);
        detail.Items.Should().HaveCount(1);
        detail.Items[0].Sequence.Should().Be(1);
        detail.Items[0].Specification.Should().Be("219*8");
    }

    [Fact]
    public async Task CreateAsync_项次冗余订单号_与订单头一致()
    {
        // 回归：OrderItem.OrderNumber 是数据工具「订单号|项次号」复合键的实体侧来源，
        // 界面建单漏写会让导入匹配不到既有行 → 静默新增重复项次（2026-11-04 真库实证 3 行 NULL）
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var item = await ctx.OrderItems.AsNoTracking().SingleAsync(oi => oi.SalesOrderId == order.Id);
        item.OrderNumber.Should().Be(order.OrderNumber);
    }

    // ========== 状态流转 ==========

    [Fact]
    public async Task UpdateAsync_Pending转Confirmed_成功()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var updated = await svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        updated.Status.Should().Be(SalesOrderStatus.Confirmed);
    }

    [Fact]
    public async Task UpdateAsync_订单头客户变更_刷新执行读模型与用料总览()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);

        var woExecMock = new Mock<IWorkOrderExecutionService>();
        var listSummaryMock = new Mock<IWorkOrderListSummaryRefreshService>();
        var svc = CreateService(ctx, woExecMock: woExecMock, listSummaryMock: listSummaryMock);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        await SeedWorkOrderForFinishedAsync(ctx, order.OrderNumber, "WO-ORD-001");

        await svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            CustomerShortName = "新客户",
            RowVersion = new byte[8]
        });

        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-ORD-001"))), Times.Once);
        listSummaryMock.Verify(x => x.RefreshBySalesOrderAsync(order.OrderNumber), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_Confirmed转Pending_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        await svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        var act = () => svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Pending,
            RowVersion = new byte[8]
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不允许从*已确认*变更为*待处理*");
    }

    // ========== 删除 ==========

    [Fact]
    public async Task DeleteAsync_成功删除_物理删除订单和项次()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        await svc.DeleteAsync(order.Id);

        // 查询应抛出不存在
        var act = () => svc.GetByIdAsync(order.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("订单不存在");
    }

    // ========== 项次管理 ==========

    // ========== 理论重量计算 ==========

    [Fact]
    public async Task CreateAsync_定尺模式_理论重量正确计算()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);

        var result = await svc.CreateAsync(request);
        var detail = await svc.GetByIdAsync(result.Id);

        // 219*8 无缝管，密度7.85，长度6m*10支=60m
        // 有效壁厚 = 8 - 0.5*0.5 + 0.5*0.5 = 8
        // 有效外径 = 219 - 0.5*0.5 + 0.5*0.5 = 219
        // 重量 = 7.85 * 3.1416 * 8 * (219-8) * 60 / 1000
        // = 7.85 * 3.1416 * 8 * 211 * 60 / 1000
        // = 7.85 * 3.1416 * 8 * 211 * 0.06
        var expectedWeight = 7.85m * 3.1416m * 8m * (219m - 8m) * 60m / 1000m;

        // Service 层使用 Math.Round(weight, 1)，需匹配精度
        detail.Items[0].TheoreticalWeight.Should().Be(Math.Round(expectedWeight, 1, MidpointRounding.AwayFromZero));
        detail.Items[0].Specification.Should().Be("219*8");
    }

    // ========== 圆棒（只登记不生产）：无壁厚、不理算、规格只取外径 ==========

    [Fact]
    public async Task CreateAsync_圆棒_免壁厚校验_理算重量为0_规格只取外径()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.Items[0].PipeManufacturingType = PipeManufacturingType.RoundBar;
        request.Items[0].WallThickness = 0m;
        request.Items[0].WallThicknessNegative = 0m;
        request.Items[0].WallThicknessPositive = 0m;

        var result = await svc.CreateAsync(request);
        var detail = await svc.GetByIdAsync(result.Id);

        detail.Items[0].WallThickness.Should().Be(0m);
        detail.Items[0].TheoreticalWeight.Should().Be(0m);
        detail.Items[0].Specification.Should().Be("219");
    }

    [Fact]
    public async Task CreateAsync_圆棒定尺_跳过合同重量与理算重量比对()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.Items[0].PipeManufacturingType = PipeManufacturingType.RoundBar;
        request.Items[0].WallThickness = 0m;
        // 合同重量远低于 94% 阈值：非圆棒必抛「低于理算重量」，圆棒应直接放行
        request.Items[0].ContractWeight = 10m;

        var act = () => svc.CreateAsync(request);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CreateAsync_非圆棒_壁厚为0_抛壁厚必须大于0()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.Items[0].WallThickness = 0m;

        var act = () => svc.CreateAsync(request);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("壁厚必须大于0");
    }

    [Fact]
    public async Task CreateAsync_非圆棒定尺_合同重量超差_抛低于理算重量()
    {
        // 正控：证明「合同重量 vs 理算重量」比对对非圆棒仍然生效
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.Items[0].ContractWeight = 10m;

        var act = () => svc.CreateAsync(request);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*低于理算重量*");
    }

    [Fact]
    public async Task SaveAllAsync_新增圆棒项次_免壁厚校验_理算重量为0_规格只取外径()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var rowVersion = (await svc.GetByIdAsync(order.Id)).RowVersion;

        await svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = rowVersion,
            NewItems = new List<OrderItemSaveRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.RoundBar,
                    OuterDiameter = 273m,
                    WallThickness = 0m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 5,
                    ContractWeight = 2000m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        var detail = await svc.GetByIdAsync(order.Id);
        var roundBar = detail.Items.Single(i => i.Sequence == 2);
        roundBar.WallThickness.Should().Be(0m);
        roundBar.TheoreticalWeight.Should().Be(0m);
        roundBar.Specification.Should().Be("273");
    }

    [Fact]
    public async Task SaveAllAsync_改为圆棒_免壁厚校验_理算重量为0_规格只取外径()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var detail0 = await svc.GetByIdAsync(order.Id);

        await svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = detail0.RowVersion,
            UpdatedItems = new List<OrderItemSaveRequest>
            {
                new()
                {
                    Id = detail0.Items[0].Id,
                    Sequence = detail0.Items[0].Sequence,
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.RoundBar,
                    OuterDiameter = 219m,
                    WallThickness = 0m,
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

        var detail = await svc.GetByIdAsync(order.Id);
        detail.Items[0].TheoreticalWeight.Should().Be(0m);
        detail.Items[0].Specification.Should().Be("219");
    }

    [Fact]
    public async Task SaveAllAsync_新增项次_冗余订单号与订单头一致()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var rowVersion = (await svc.GetByIdAsync(order.Id)).RowVersion;

        await svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = rowVersion,
            NewItems = new List<OrderItemSaveRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 273m,
                    WallThickness = 8m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 5,
                    ContractWeight = 1600m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        var items = await ctx.OrderItems.AsNoTracking()
            .Where(oi => oi.SalesOrderId == order.Id).ToListAsync();
        items.Should().HaveCount(2);
        items.Should().OnlyContain(oi => oi.OrderNumber == order.OrderNumber);
    }

    [Fact]
    public async Task SaveAllAsync_订单号变更_拒绝编辑改号()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var detail0 = await svc.GetByIdAsync(order.Id);

        var act = () => svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = detail0.RowVersion,
            OrderNumber = "ORD-RENAMED-001"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("订单号仅允许在新建时录入，编辑时不可修改");

        var after = await ctx.SalesOrders.AsNoTracking().SingleAsync(so => so.Id == order.Id);
        after.OrderNumber.Should().Be(order.OrderNumber);
    }

    [Fact]
    public async Task UpdateAsync_订单号变更_拒绝编辑改号()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var act = () => svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            OrderNumber = "ORD-RENAMED-002",
            RowVersion = new byte[8]
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("订单号仅允许在新建时录入，编辑时不可修改");

        var after = await ctx.SalesOrders.AsNoTracking().SingleAsync(so => so.Id == order.Id);
        after.OrderNumber.Should().Be(order.OrderNumber);
    }

    [Fact]
    public async Task UpdateAsync_传入与库内一致订单号_允许保存()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var updated = await svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            OrderNumber = order.OrderNumber,
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        updated.OrderNumber.Should().Be(order.OrderNumber);
        updated.Status.Should().Be(SalesOrderStatus.Confirmed);
    }

    // ========== 新建手工录号（编号规则「编辑」档） ==========

    private static async Task EnableSalesOrderEditableAsync(AppDbContext ctx)
    {
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        await numberingSvc.SaveAsync(new MES.Core.DTOs.Configuration.NumberingRuleConfigSaveRequest
        {
            RuleKey = NumberingRuleKeys.SalesOrder,
            Prefix = "A",
            DateFormat = "yyMM",
            SeqDigits = 3,
            EditMode = NumberingEditMode.Editable,
        });
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_手工订单号生效且项次冗余同步()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        await EnableSalesOrderEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.OrderNumber = "  补账-2026#001  ";
        var created = await svc.CreateAsync(request);

        created.OrderNumber.Should().Be("补账-2026#001");
        var item = await ctx.OrderItems.AsNoTracking().SingleAsync(oi => oi.SalesOrderId == created.Id);
        item.OrderNumber.Should().Be("补账-2026#001");
    }

    [Fact]
    public async Task CreateAsync_编号方式为只读_手工订单号被拒()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.OrderNumber = "MANUAL-001";

        var act = () => svc.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*只读*");
        (await ctx.SalesOrders.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_手工订单号重复被拒()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        await EnableSalesOrderEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var first = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        first.OrderNumber = "MANUAL-DUP";
        await svc.CreateAsync(first);

        var second = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        second.OrderNumber = "MANUAL-DUP";
        var act = () => svc.CreateAsync(second);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_留空仍按规则自动生成()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        await EnableSalesOrderEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var request = CreateSampleOrderRequest(cust.Id, gm.StandardGrade);
        request.OrderNumber = "   ";
        var created = await svc.CreateAsync(request);

        created.OrderNumber.Should().MatchRegex(@"^A\d{4}001$");
    }

    [Fact]
    public async Task SaveAllAsync_非圆棒壁厚为0_抛壁厚必须大于0()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var rowVersion = (await svc.GetByIdAsync(order.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = rowVersion,
            NewItems = new List<OrderItemSaveRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 273m,
                    WallThickness = 0m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 5,
                    ContractWeight = 2000m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("壁厚必须大于0");
    }

    // ========== 辅助方法 ==========

    [Fact]
    public async Task GetPagedAsync_状态筛选_正确过滤()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        await svc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });
        // UpdateAsync 内部通过 RefreshByOrderIdAsync 已自动创建 OrderListSummary，无需手动添加

        // 只查待处理
        var pendingResult = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 10
        }, orderStatus: "Pending");

        pendingResult.Items.Should().BeEmpty();

        // 只查已确认
        var confirmedResult = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 10
        }, orderStatus: "Confirmed");

        confirmedResult.Items.Should().HaveCount(1);
        confirmedResult.Items[0].Status.Should().Be(SalesOrderStatus.Confirmed);
    }

    // ========== GetIdByOrderNumberAsync ==========

    [Fact]
    public async Task GetIdByOrderNumberAsync_存在_返回Id()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var id = await svc.GetIdByOrderNumberAsync(order.OrderNumber);

        id.Should().Be(order.Id);
    }

    [Fact]
    public async Task GetIdByOrderNumberAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var id = await svc.GetIdByOrderNumberAsync("NONEXISTENT");

        id.Should().BeNull();
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetByIdAsync(999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("订单不存在");
    }

    // ========== DeleteItemAsync ==========

    [Fact]
    public async Task DeleteItemAsync_成功删除项次()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var itemId = (await svc.GetByIdAsync(order.Id)).Items[0].Id;

        await svc.DeleteItemAsync(order.Id, itemId);

        var detail = await svc.GetByIdAsync(order.Id);
        detail.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteItemAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var act = () => svc.DeleteItemAsync(order.Id, 999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== SaveAllAsync ==========

    [Fact]
    public async Task SaveAllAsync_添加新项次_成功()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var rowVersion = (await svc.GetByIdAsync(order.Id)).RowVersion;

        var result = await svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = rowVersion,
            NewItems = new List<OrderItemSaveRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 273m,
                    WallThickness = 10m,
                    OuterDiameterNegative = 0.5m,
                    OuterDiameterPositive = 0.5m,
                    WallThicknessNegative = 0.5m,
                    WallThicknessPositive = 0.5m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 5,
                    ContractWeight = 2000m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        result.Should().NotBeNull();
        result.RowVersion.Should().NotBeNull();

        var detail = await svc.GetByIdAsync(order.Id);
        detail.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveAllAsync_删除所有项次_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));
        var detail = await svc.GetByIdAsync(order.Id);
        var itemId = detail.Items[0].Id;
        var rowVersion = detail.RowVersion;

        var act = () => svc.SaveAllAsync(order.Id, new SaveAllOrderRequest
        {
            RowVersion = rowVersion,
            DeletedItemIds = new List<int> { itemId }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*至少需要包含一个项次*");
    }

    // ========== 辅助方法 ==========

    private CreateSalesOrderRequest CreateSampleOrderRequest(int customerId, string standardGrade)
    {
        return new CreateSalesOrderRequest
        {
            SignDate = DateTime.Today,
            CustomerId = customerId,
            Items = new List<CreateOrderItemRequest>
            {
                new()
                {
                    StandardNo = "TEST-STD-NO",
                    StandardGrade = standardGrade,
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
        };
    }

    /// <summary>
    /// 种子一个工单（直接构造实体，仅用于成品聚合测试）
    /// </summary>
    private async Task<WorkOrderEntity> SeedWorkOrderForFinishedAsync(AppDbContext ctx,
        string salesOrderNo, string workOrderNo)
    {
        var wo = new WorkOrderEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = "1",
            SignDate = DateTime.Today,
            Salesman = "测试业务员",
            DeliveryDate = DateTime.Today.AddMonths(1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "TEST-STD-NO",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            TotalQuantity = 10,
            TotalMeters = 0m,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            Status = WorkOrderStatus.Pending
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();
        return wo;
    }

    /// <summary>
    /// 种子一个成品库存批次
    /// </summary>
    private readonly Dictionary<string, int> _warehouseIdByCode = new();

    /// <summary>
    /// 幂等种子仓库并返回其 Id（内存库按 Code 复用）。
    /// </summary>
    private async Task<int> EnsureWarehouseAsync(AppDbContext ctx, string code, string name, int sortOrder)
    {
        if (_warehouseIdByCode.TryGetValue(code, out var cached)) return cached;
        var wh = await ctx.Warehouses.FirstOrDefaultAsync(w => w.Code == code);
        if (wh == null)
        {
            wh = new Warehouse { Code = code, Name = name, SortOrder = sortOrder };
            ctx.Warehouses.Add(wh);
            await ctx.SaveChangesAsync();
        }
        _warehouseIdByCode[code] = wh.Id;
        return wh.Id;
    }

    private async Task<InventoryBatch> SeedFinishedInventoryBatchAsync(AppDbContext ctx,
        string workOrderNo, MaterialForm materialForm, QualityStatus qualityStatus,
        decimal initialWeight, decimal remainingWeight,
        string manufacturingStatus = "SolutionAnnealedAndPickled",
        int? warehouseId = null, string? manufacturingStatusAppendix = null)
    {
        // 默认落「订单成品区」（FG）；显式传入其它仓库用于验证仓库口径过滤
        var resolvedWarehouseId = warehouseId ?? await EnsureWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区", 1);
        var batch = new InventoryBatch
        {
            InventoryBatchNo = $"FG-{Guid.NewGuid():N}"[..20],
            WarehouseId = resolvedWarehouseId,
            MaterialForm = materialForm,
            QualityStatus = qualityStatus,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = "Production",
            SourceName = "生产入库",
            InboundDate = DateTime.Today,
            LengthStatus = "Fixed",
            InitialQuantity = (int)(initialWeight / 100m),
            InitialWeight = initialWeight,
            UnitWeight = 100m,
            RemainingQuantity = (int)(remainingWeight / 100m),
            RemainingWeight = remainingWeight,
            WorkOrderNo = workOrderNo,
            ManufacturingStatus = manufacturingStatus,
            ManufacturingStatusAppendix = manufacturingStatusAppendix
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    /// <summary>
    /// 种子一个出库记录
    /// </summary>
    private async Task SeedOutboundRecordAsync(AppDbContext ctx, int inventoryBatchId,
        OutboundType outboundType, decimal outboundWeight)
    {
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = inventoryBatchId,
            InventoryBatchNo = $"FG-OUT-{Guid.NewGuid():N}"[..16],
            OutboundType = outboundType,
            WorkOrderNo = "WO-FG",
            OutboundQuantity = (int)(outboundWeight / 100m),
            OutboundWeight = outboundWeight,
            OutboundDate = DateTime.Today,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>
    /// 种子一个工单执行状况摘要（成品聚合测试指定 ScheduleStage）
    /// </summary>
    private async Task SeedExecutionSummaryAsync(AppDbContext ctx, int workOrderId,
        string workOrderNo, string salesOrderNo, int scheduleStage,
        decimal warehousingTotalWeight = 0m,
        string salesman = "测试业务员", string customerShortName = "测试客户",
        DateTime? signDate = null, DateTime? deliveryDate = null,
        decimal totalWeight = 0m, string? urgencyLevel = null,
        DateTime? estimatedProcessCompletionDate = null, DateTime? warehousingEndDate = null)
    {
        ctx.Set<WorkOrderExecutionSummaryEntity>().Add(new WorkOrderExecutionSummaryEntity
        {
            WorkOrderId = workOrderId,
            WorkOrderNo = workOrderNo,
            Salesman = salesman,
            CustomerShortName = customerShortName,
            SignDate = signDate ?? DateTime.Today,
            DeliveryDate = deliveryDate ?? DateTime.Today.AddMonths(1),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            SalesOrderNo = salesOrderNo,
            MaterialName = "无缝管",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed.ToString(),
            TotalWeight = totalWeight,
            ScheduleStage = scheduleStage,
            UrgencyLevel = urgencyLevel,
            EstimatedProcessCompletionDate = estimatedProcessCompletionDate,
            WarehousingEndDate = warehousingEndDate,
            // 订单汇总「成品入库量」直接取工单执行读模型的有效入库汇总（2026-11-26 口径）
            WarehousingTotalWeight = warehousingTotalWeight
        });
        await ctx.SaveChangesAsync();
    }

    // ========== 成品数据聚合（业务完结/入库/出库/库存） ==========

    [Fact]
    public async Task RefreshByOrderIdAsync_聚合成品入库出库库存()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var wo = await SeedWorkOrderForFinishedAsync(ctx, order.OrderNumber, "WO-FG-001");
        // 订单成品：FG 仓库 + 成品 + 合格 + 制造状态/制态附录与工单交货一致 → 计入
        var batch1 = await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.Finished, QualityStatus.Qualified, 1000m, 400m);
        // 临界成品：制造状态与工单交货状态不一致 → 不计入（2026-11-25 用户拍板）
        var batch2 = await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.Finished, QualityStatus.Qualified, 2000m, 0m,
            manufacturingStatus: DeliveryState.Bright.ToString());
        // 备料成品区（FG_STOCK）的同订单合格成品 → 非 FG 仓库，不计入
        var stockWhId = await EnsureWarehouseAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区", 2);
        await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.Finished, QualityStatus.Qualified, 3000m, 3000m,
            warehouseId: stockWhId);
        // 外来成品待检区（EXTERNAL_FG）的同订单合格成品 → 非 FG 仓库，不计入
        var externalWhId = await EnsureWarehouseAsync(ctx, WarehouseCodes.ExternalFinished, "外来成品待检区", 3);
        await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.Finished, QualityStatus.Qualified, 4000m, 4000m,
            warehouseId: externalWhId);
        // 在制半成品批次不计入成品
        await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.SemiFinished, QualityStatus.Qualified, 5000m, 5000m);
        // 其他订单的工单成品批次不计入
        await SeedWorkOrderForFinishedAsync(ctx, "OTHER-ORDER", "WO-FG-002");
        await SeedFinishedInventoryBatchAsync(ctx, "WO-FG-002", MaterialForm.Finished, QualityStatus.Qualified, 8000m, 8000m);

        // 仅 batch1 的销售出库 600kg 计入；batch2（临界）虽有销售出库 500kg 也不计入
        await SeedOutboundRecordAsync(ctx, batch1.Id, OutboundType.SalesOut, 600m);
        await SeedOutboundRecordAsync(ctx, batch2.Id, OutboundType.SalesOut, 500m);
        // 执行关注=生产执行(3)，业务完结为否；有效入库 1000（仅 FG 订单成品，非正规销售出库已取消）
        await SeedExecutionSummaryAsync(ctx, wo.Id, wo.WorkOrderNo, order.OrderNumber, 3, 1000m);

        await svc.RefreshByOrderIdAsync(order.Id);

        var summary = await ctx.Set<OrderListSummaryEntity>().FirstAsync(s => s.OrderId == order.Id);
        summary.FinishedInboundWeight.Should().Be(1000m);
        summary.FinishedOutboundWeight.Should().Be(600m);
        summary.FinishedStockWeight.Should().Be(400m);
        summary.BusinessCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshByOrderIdAsync_工单完成且库存清零_业务完结()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var wo = await SeedWorkOrderForFinishedAsync(ctx, order.OrderNumber, "WO-FG-003");
        await SeedFinishedInventoryBatchAsync(ctx, wo.WorkOrderNo, MaterialForm.Finished, QualityStatus.Qualified, 1000m, 0m);
        await SeedExecutionSummaryAsync(ctx, wo.Id, wo.WorkOrderNo, order.OrderNumber, 1, 1000m);

        await svc.RefreshByOrderIdAsync(order.Id);

        var summary = await ctx.Set<OrderListSummaryEntity>().FirstAsync(s => s.OrderId == order.Id);
        summary.FinishedInboundWeight.Should().Be(1000m);
        summary.FinishedStockWeight.Should().Be(0m);
        summary.BusinessCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task RefreshByOrderIdAsync_无成品入库_业务完结为否()
    {
        var ctx = CreateDbContext();
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);
        var svc = CreateService(ctx);

        var order = await svc.CreateAsync(CreateSampleOrderRequest(cust.Id, gm.StandardGrade));

        var wo = await SeedWorkOrderForFinishedAsync(ctx, order.OrderNumber, "WO-FG-004");
        await SeedExecutionSummaryAsync(ctx, wo.Id, wo.WorkOrderNo, order.OrderNumber, 1);

        await svc.RefreshByOrderIdAsync(order.Id);

        var summary = await ctx.Set<OrderListSummaryEntity>().FirstAsync(s => s.OrderId == order.Id);
        summary.FinishedInboundWeight.Should().Be(0m);
        summary.FinishedStockWeight.Should().Be(0m);
        summary.BusinessCompleted.Should().BeFalse();
    }

    // ========== 筛选上下文 ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummaryEntity>().AddRange(
            new OrderListSummaryEntity
            {
                OrderNumber = "SO001",
                SignDate = DateTime.Today.AddDays(-1),
                CustomerShortName = "客户A",
                Salesman = "张三",
                Status = SalesOrderStatus.Confirmed,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            },
            new OrderListSummaryEntity
            {
                OrderNumber = "SO002",
                SignDate = DateTime.Today,
                CustomerShortName = "客户B",
                Salesman = "李四",
                Status = SalesOrderStatus.Confirmed,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            }
        );
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetFilterContextsAsync();

        result.Should().ContainKeys("OrderNumber", "SignDate", "Salesman", "CustomerShortName");
        result["OrderNumber"].Should().BeEquivalentTo(new[] { "SO001", "SO002" }, options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_各字段返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result.Should().ContainKeys("OrderNumber", "SignDate", "Salesman", "CustomerShortName", "DeliveryStart", "DeliveryEnd", "LastChangeDate");
        foreach (var kvp in result)
            kvp.Value.Should().BeEmpty($"字段 {kvp.Key} 应返回空列表");
    }

    // ========== 订单接单·出库及现负荷汇总 ==========

    /// <param name="orderId">订单 Id</param>
    /// <param name="orderNo">订单号</param>
    /// <param name="signDate">签订日期</param>
    /// <param name="status">销售订单状态</param>
    /// <param name="weight">订单总合同重量（kg）</param>
    /// <param name="scheduleStage">执行关注档位</param>
    /// <param name="stock">成品库存重量（kg）</param>
    /// <param name="inbound">成品入库重量（kg）——⚠️ 库存单数口径要求 &gt;0（「已入成品库」），见 OrderInOutSummaryDto.CompletedOrderCount</param>
    /// <param name="estimatedCompletion">预计完成日期</param>
    /// <param name="urgency">紧急性英文 Key</param>
    private static OrderListSummaryEntity SeedSummary(int orderId, string orderNo, DateTime signDate, SalesOrderStatus status, int weight = 0, int? scheduleStage = null, decimal stock = 0m, decimal inbound = 0m, DateTime? estimatedCompletion = null, string? urgency = null)
        => new()
        {
            OrderId = orderId,
            OrderNumber = orderNo,
            SignDate = signDate,
            CustomerShortName = "客户A",
            Salesman = "张三",
            Status = status,
            TotalContractWeight = weight,
            ScheduleStage = scheduleStage,
            UrgencyLevel = urgency,
            FinishedInboundWeight = inbound,
            FinishedStockWeight = stock,
            EstimatedCompletionDate = estimatedCompletion,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        };

    /// <summary>
    /// 种子含成品入库/出库/库存重量的读模型行（金额折算测试用，kg）
    /// </summary>
    private static OrderListSummaryEntity SeedSummaryFull(int orderId, string orderNo, DateTime signDate, SalesOrderStatus status,
        int contractWeight = 0, int? scheduleStage = null, decimal inbound = 0m, decimal outbound = 0m, decimal stock = 0m)
        => new()
        {
            OrderId = orderId,
            OrderNumber = orderNo,
            SignDate = signDate,
            CustomerShortName = "客户A",
            Salesman = "张三",
            Status = status,
            TotalContractWeight = contractWeight,
            ScheduleStage = scheduleStage,
            FinishedInboundWeight = inbound,
            FinishedOutboundWeight = outbound,
            FinishedStockWeight = stock,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        };

    /// <summary>
    /// 种子订单项次（金额池 = ContractWeight 合同重量 kg × TotalPrice 元）
    /// </summary>
    private static OrderItem SeedOrderItem(int salesOrderId, SettlementMethod method, decimal contractWeight, decimal totalPrice)
        => new()
        {
            SalesOrderId = salesOrderId,
            OrderNumber = $"SO-{salesOrderId}",
            Sequence = 1,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SettlementMethod = method,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            StandardGrade = "Q345B",
            PlantGrade = "Q345B",
            Specification = "219*8",
            Density = 7.85m,
            OuterDiameter = 219m,
            WallThickness = 8m,
            ContractWeight = contractWeight,
            TheoreticalWeight = contractWeight,
            TotalPrice = totalPrice,
            LengthStatus = LengthStatus.Fixed,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        };

    [Fact]
    public async Task GetOrderInOutSummaryAsync_接单量按签订月份汇总_排除取消订单()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 15), SalesOrderStatus.Confirmed, weight: 1000),
            SeedSummary(2, "SO-02", new DateTime(year, 5, 10), SalesOrderStatus.Confirmed, weight: 2000),
            SeedSummary(3, "SO-03", new DateTime(year, 3, 5), SalesOrderStatus.Cancelled, weight: 500),
            SeedSummary(4, "SO-04", new DateTime(year - 1, 12, 20), SalesOrderStatus.Confirmed, weight: 3000));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        result.OrderWeightByMonth[0].Should().Be(1000m);    // 1月
        result.OrderWeightByMonth[4].Should().Be(2000m);    // 5月
        result.OrderWeightByMonth[2].Should().Be(0m);       // 3月 取消订单不计
        result.OrderWeightByMonth.Sum().Should().Be(3000m); // 上年12月签订不在本年范围

        // 接单单数：按签订月份计订单数，取消订单与上年签订不计
        result.OrderCountByMonth[0].Should().Be(1);         // 1月 SO-01
        result.OrderCountByMonth[4].Should().Be(1);         // 5月 SO-02
        result.OrderCountByMonth[2].Should().Be(0);         // 3月 取消订单不计
        result.OrderCountByMonth.Sum().Should().Be(2);
        result.OrderCountYear.Should().Be(2);               // 每单仅一个签订日，年度值=各月之和
    }

    [Fact]
    public async Task GetOrderInOutSummaryAsync_出库量按出库月份汇总_仅订单成品销售出库()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().Add(
            SeedSummary(1, "SO-OUT", new DateTime(year, 1, 1), SalesOrderStatus.Confirmed, weight: 10000));
        await ctx.SaveChangesAsync();

        var wo = await SeedWorkOrderForFinishedAsync(ctx, "SO-OUT", "WO-OUT");
        await SeedExecutionSummaryAsync(ctx, wo.Id, "WO-OUT", "SO-OUT", 3);
        var finished = await SeedFinishedInventoryBatchAsync(ctx, "WO-OUT", MaterialForm.Finished, QualityStatus.Qualified, 10000m, 10000m);
        var nonFinished = await SeedFinishedInventoryBatchAsync(ctx, "WO-OUT", MaterialForm.RoughTube, QualityStatus.Qualified, 10000m, 10000m);
        ctx.OutboundRecords.AddRange(
            new OutboundRecord
            {
                InventoryBatchId = finished.Id,
                InventoryBatchNo = finished.InventoryBatchNo,
                OutboundType = OutboundType.SalesOut,
                OutboundDate = new DateTime(year, 2, 10),
                OutboundQuantity = 1,
                OutboundWeight = 100m,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            },
            new OutboundRecord
            {
                InventoryBatchId = finished.Id,
                InventoryBatchNo = finished.InventoryBatchNo,
                OutboundType = OutboundType.SalesOut,
                OutboundDate = new DateTime(year, 8, 20),
                OutboundQuantity = 2,
                OutboundWeight = 250m,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            },
            new OutboundRecord
            {
                InventoryBatchId = nonFinished.Id,
                InventoryBatchNo = nonFinished.InventoryBatchNo,
                OutboundType = OutboundType.SalesOut,
                OutboundDate = new DateTime(year, 3, 15),
                OutboundQuantity = 1,
                OutboundWeight = 999m,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        result.OutboundWeightByMonth[1].Should().Be(100m);   // 2月
        result.OutboundWeightByMonth[7].Should().Be(250m);   // 8月
        result.OutboundWeightByMonth[2].Should().Be(0m);     // 3月 非成品批次不计
        result.OutboundWeightByMonth.Sum().Should().Be(350m);
        result.OutboundWorkOrderCountByMonth[1].Should().Be(1);   // 2月 WO-OUT
        result.OutboundWorkOrderCountByMonth[7].Should().Be(1);   // 8月 WO-OUT
        result.OutboundWorkOrderCountYear.Should().Be(1);
    }

    [Fact]
    public async Task GetOrderInOutSummaryAsync_库存按工单关注分档_所有年份_并算周转总量()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 2, 1), SalesOrderStatus.Confirmed, weight: 8000, scheduleStage: 1, stock: 300m, inbound: 300m),      // 完工工单：库存 300
            SeedSummary(2, "SO-02", new DateTime(year, 3, 1), SalesOrderStatus.Confirmed, weight: 6000, scheduleStage: 3, stock: 500m, inbound: 500m),      // 未完工工单：已入成品库
            SeedSummary(3, "SO-03", new DateTime(year, 4, 1), SalesOrderStatus.Confirmed, weight: 2000, scheduleStage: null, stock: 200m, inbound: 200m),   // 未完工（未排产）
            SeedSummary(4, "SO-04", new DateTime(year - 1, 11, 1), SalesOrderStatus.Confirmed, weight: 3000, scheduleStage: 3, stock: 100m, inbound: 100m), // 上年未完工：全年份计入
            SeedSummary(5, "SO-05", new DateTime(year, 5, 1), SalesOrderStatus.Cancelled, weight: 999, scheduleStage: 3, stock: 999m, inbound: 999m),       // 已取消：不计入
            // 未完工工单但从未入成品库（warehousing=0）：不计「成品库存(工单未完工)」工单数，但仍占「订单负荷量」单数
            SeedSummary(6, "SO-06", new DateTime(year, 6, 1), SalesOrderStatus.Confirmed, weight: 4000, scheduleStage: 3),
            // 工单完成但从未入成品库：不计「成品库存(工单完工)」工单数
            SeedSummary(7, "SO-07", new DateTime(year, 7, 1), SalesOrderStatus.Confirmed, weight: 5000, scheduleStage: 1));
        await ctx.SaveChangesAsync();

        // 工单执行读模型：ScheduleStage==1 → 工单完工；WarehousingTotalWeight>0 → 计工单数
        var wo01 = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-01");
        await SeedExecutionSummaryAsync(ctx, wo01.Id, "WO-01", "SO-01", 1, warehousingTotalWeight: 300m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-01", MaterialForm.Finished, QualityStatus.Qualified, 300m, 300m);
        var wo02 = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-02");
        await SeedExecutionSummaryAsync(ctx, wo02.Id, "WO-02", "SO-02", 3, warehousingTotalWeight: 500m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-02", MaterialForm.Finished, QualityStatus.Qualified, 500m, 500m);
        var wo03 = await SeedWorkOrderForFinishedAsync(ctx, "SO-03", "WO-03");
        await SeedExecutionSummaryAsync(ctx, wo03.Id, "WO-03", "SO-03", 2, warehousingTotalWeight: 200m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-03", MaterialForm.Finished, QualityStatus.Qualified, 200m, 200m);
        var wo04 = await SeedWorkOrderForFinishedAsync(ctx, "SO-04", "WO-04");
        await SeedExecutionSummaryAsync(ctx, wo04.Id, "WO-04", "SO-04", 3, warehousingTotalWeight: 100m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-04", MaterialForm.Finished, QualityStatus.Qualified, 100m, 100m);
        // 已取消订单（SO-05）的工单与成品批：整单排除
        var wo05 = await SeedWorkOrderForFinishedAsync(ctx, "SO-05", "WO-05");
        await SeedExecutionSummaryAsync(ctx, wo05.Id, "WO-05", "SO-05", 1, warehousingTotalWeight: 999m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-05", MaterialForm.Finished, QualityStatus.Qualified, 999m, 999m);
        // 未完工但从未入成品库（warehousing=0）
        var wo06 = await SeedWorkOrderForFinishedAsync(ctx, "SO-06", "WO-06");
        await SeedExecutionSummaryAsync(ctx, wo06.Id, "WO-06", "SO-06", 3);
        // 工单完成但从未入成品库（warehousing=0）
        var wo07 = await SeedWorkOrderForFinishedAsync(ctx, "SO-07", "WO-07");
        await SeedExecutionSummaryAsync(ctx, wo07.Id, "WO-07", "SO-07", 1);

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        result.FinishedStockCompleted.Should().Be(300m);      // 完工工单库存仅 WO-01
        result.FinishedStockUncompleted.Should().Be(800m);    // 500 + 200 + 100（含上年，全年份口径）
        // 周转总量 = 未完工订单合同重量(6000+2000+3000+4000) − 未完工库存(800)
        result.TurnoverTotal.Should().Be(14200m);
        // 库存工单数：只计有效入库>0 的工单——完工档 1 单（WO-01，WO-07 无入库不计）；
        // 未完工档 3 单（WO-02/03/04，含上年；已取消 SO-05 不计、无入库 WO-06 不计）
        result.CompletedWorkOrderCount.Should().Be(1);
        result.UncompletedWorkOrderCount.Should().Be(3);
        // 负荷量单数：全部未完工订单（含尚无成品入库的 SO-06）
        result.TurnoverOrderCount.Should().Be(4);
    }

    [Fact]
    public async Task GetOrderInOutSummaryAsync_出库工单数按工单号逐月去重_年度取并集()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 1000),
            SeedSummary(2, "SO-02", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 2000));
        await ctx.SaveChangesAsync();

        // 两个订单的工单各有成品批；WO-101 跨 2 月与 8 月各出一次（年度去重后仍为 1 工单）
        var wo101 = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-101");
        var wo102 = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-102");
        await SeedExecutionSummaryAsync(ctx, wo101.Id, "WO-101", "SO-01", 3);
        await SeedExecutionSummaryAsync(ctx, wo102.Id, "WO-102", "SO-02", 3);
        var b1 = await SeedFinishedInventoryBatchAsync(ctx, "WO-101", MaterialForm.Finished, QualityStatus.Qualified, 10000m, 10000m);
        var b2 = await SeedFinishedInventoryBatchAsync(ctx, "WO-102", MaterialForm.Finished, QualityStatus.Qualified, 10000m, 10000m);
        // 未挂工单号的成品批：不属订单成品（无法判定成品归属）→ 重量与工单均不计
        var b3 = new InventoryBatch
        {
            InventoryBatchNo = "CK-FG-103",
            WarehouseId = await EnsureWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区", 1),
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = "成检入库",
            SourceName = "测试",
            WorkOrderNo = null,
            InboundDate = new DateTime(year, 1, 1),
            InitialQuantity = 100,
            InitialWeight = 10000m,
            UnitWeight = 100m,
            RemainingQuantity = 100,
            RemainingWeight = 10000m
        };
        ctx.InventoryBatches.Add(b3);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.AddRange(
            NewSalesOut(b1, new DateTime(year, 2, 10), 100m),
            NewSalesOut(b1, new DateTime(year, 8, 20), 250m),
            NewSalesOut(b2, new DateTime(year, 2, 25), 300m),
            NewSalesOut(b3, new DateTime(year, 3, 5), 400m));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        result.OutboundWorkOrderCountByMonth[1].Should().Be(2);   // 2月：WO-101 + WO-102
        result.OutboundWorkOrderCountByMonth[7].Should().Be(1);   // 8月：WO-101（跨月复用，月内去重）
        result.OutboundWorkOrderCountByMonth[2].Should().Be(0);   // 3月：未挂工单批次不计
        result.OutboundWeightByMonth[2].Should().Be(0m);          // 未挂工单批次重量亦不计
        result.OutboundWorkOrderCountByMonth.Sum().Should().Be(3);
        // ⚠️ 年度值 = 本年去重工单数（WO-101/WO-102），不等于各月之和 3
        result.OutboundWorkOrderCountYear.Should().Be(2);
    }

    private static OutboundRecord NewSalesOut(InventoryBatch batch, DateTime outboundDate, decimal weight)
        => new()
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.SalesOut,
            OutboundDate = outboundDate,
            OutboundQuantity = 1,
            OutboundWeight = weight,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        };

    [Fact]
    public async Task GetOrderInOutSummaryAsync_金额按结算池折算_接单额库存额负荷额()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            // 完工订单（执行关注=1）：上年签订不计接单额；1000kg 池 @5000 元 → 库存额 5000
            SeedSummaryFull(1, "SO-01", new DateTime(year - 1, 12, 1), SalesOrderStatus.Confirmed,
                contractWeight: 1000, scheduleStage: 1, inbound: 1000, stock: 1000),
            // 未完工订单（执行关注=3）：本年1月签订；入库 600/库存 600 → 库存额 3000、在制 2000
            SeedSummaryFull(2, "SO-02", new DateTime(year, 1, 5), SalesOrderStatus.Confirmed,
                contractWeight: 1000, scheduleStage: 3, inbound: 600, stock: 600),
            // 未完工订单（执行关注=null）：本年3月签订；无成品（全部在制）→ 库存额 0、全单计入负荷
            SeedSummaryFull(3, "SO-03", new DateTime(year, 3, 8), SalesOrderStatus.Confirmed,
                contractWeight: 2000, scheduleStage: null),
            // 已取消：全不计
            SeedSummaryFull(4, "SO-04", new DateTime(year, 5, 1), SalesOrderStatus.Cancelled,
                contractWeight: 999, scheduleStage: 3, inbound: 999, stock: 999));
        ctx.OrderItems.AddRange(
            SeedOrderItem(1, SettlementMethod.Weighing, 1000m, 5000m),
            SeedOrderItem(2, SettlementMethod.Weighing, 1000m, 5000m),
            SeedOrderItem(3, SettlementMethod.Weighing, 2000m, 8000m),
            SeedOrderItem(4, SettlementMethod.Weighing, 999m, 99999m));
        await ctx.SaveChangesAsync();

        // 工单级库存来源（订单成品批）：SO-01 完工工单 1000kg、SO-02 未完工工单 600kg
        var wo1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-1");
        var wo2 = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-2");
        await SeedExecutionSummaryAsync(ctx, wo1.Id, "WO-1", "SO-01", 1, warehousingTotalWeight: 1000m);
        await SeedExecutionSummaryAsync(ctx, wo2.Id, "WO-2", "SO-02", 3, warehousingTotalWeight: 600m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-1", MaterialForm.Finished, QualityStatus.Qualified, 1000m, 1000m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-2", MaterialForm.Finished, QualityStatus.Qualified, 600m, 600m);

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        // 接单额按签订月（上年/取消不计）
        result.OrderAmountByMonth[0].Should().Be(5000m);   // 1月 SO-02
        result.OrderAmountByMonth[2].Should().Be(8000m);   // 3月 SO-03
        result.OrderAmountByMonth.Sum().Should().Be(13000m);
        // 库存金额：完工/未完工分档（结算分治：发货=0 全库存）
        result.FinishedStockCompletedAmount.Should().Be(5000m);       // SO-01 库存1000kg×5
        result.FinishedStockUncompletedAmount.Should().Be(3000m);     // SO-02 库存600kg×5；SO-03 无库存
        // 负荷额 = 未完工订单项次总价合计(5000+8000) − 未完工库存额(3000)
        result.TurnoverAmount.Should().Be(10000m);
        // 重量口径不变（回归）
        result.FinishedStockCompleted.Should().Be(1000m);
        result.FinishedStockUncompleted.Should().Be(600m);
        result.TurnoverTotal.Should().Be(2400m);
    }

    [Fact]
    public async Task GetOrderInOutSummaryAsync_出库金额按订单分摊到出库月份()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().Add(SeedSummaryFull(1, "SO-OUT", new DateTime(year, 1, 10),
            SalesOrderStatus.Confirmed, contractWeight: 1000, scheduleStage: 3,
            inbound: 1000, outbound: 700, stock: 300));
        ctx.OrderItems.Add(SeedOrderItem(1, SettlementMethod.Weighing, 1000m, 5000m));
        // 订单成品批次（经工单号反查订单号）本年销售出库 2月500kg / 8月200kg
        await SeedWorkOrderForFinishedAsync(ctx, "SO-OUT", "WO-FG-OUT");
        var batch = await SeedFinishedInventoryBatchAsync(ctx, "WO-FG-OUT", MaterialForm.Finished, QualityStatus.Qualified,
            1000m, 300m);
        ctx.OutboundRecords.AddRange(
            new OutboundRecord
            {
                InventoryBatchId = batch.Id,
                InventoryBatchNo = batch.InventoryBatchNo,
                OutboundType = OutboundType.SalesOut,
                OutboundDate = new DateTime(year, 2, 10),
                OutboundQuantity = 5,
                OutboundWeight = 500m,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            },
            new OutboundRecord
            {
                InventoryBatchId = batch.Id,
                InventoryBatchNo = batch.InventoryBatchNo,
                OutboundType = OutboundType.SalesOut,
                OutboundDate = new DateTime(year, 8, 20),
                OutboundQuantity = 2,
                OutboundWeight = 200m,
                CreatedTime = DateTimeOffset.Now,
                UpdatedTime = DateTimeOffset.Now
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOrderInOutSummaryAsync(year);

        // 出库量不变
        result.OutboundWeightByMonth[1].Should().Be(500m);   // 2月
        result.OutboundWeightByMonth[7].Should().Be(200m);   // 8月
        // 出库额 = 发货额 3500（过磅实称 700kg×5 元/kg）按出库月重量分摊
        result.OutboundAmountByMonth[1].Should().Be(2500m);  // 500/700×3500
        result.OutboundAmountByMonth[7].Should().Be(1000m);  // 200/700×3500
    }

    // ========== 订单交期预估（GetDeliveryEstimateAsync，2026-08-23） ==========

    private static OrderListSummaryEntity SeedDeliverySummary(int orderId, string orderNo, int weight, int? scheduleStage, DateTime? deliveryEnd, DateTime? estimated, bool hasDelayPenalty = false)
        => new()
        {
            OrderId = orderId,
            OrderNumber = orderNo,
            SignDate = DateTime.Today.AddDays(-30),
            CustomerShortName = "客户A",
            Salesman = "张三",
            Status = SalesOrderStatus.Confirmed,
            TotalContractWeight = weight,
            ScheduleStage = scheduleStage,
            DeliveryEnd = deliveryEnd,
            EstimatedCompletionDate = estimated,
            HasDelayPenalty = hasDelayPenalty,
            CreatedTime = DateTimeOffset.Now,
            UpdatedTime = DateTimeOffset.Now
        };

    [Fact]
    public async Task GetDeliveryEstimateAsync_延期非延期按桶归集_单数按订单号()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            // 订单A：延期（预计完成 today+10 > 交期 today+3），延期罚款=是（急中急）
            SeedDeliverySummary(1, "SO-01", 1000, 3, today.AddDays(3), today.AddDays(10), hasDelayPenalty: true),
            // 订单B：非延期（预计完成 today+3 <= 交期 today+10）
            SeedDeliverySummary(2, "SO-02", 2000, 3, today.AddDays(10), today.AddDays(3)),
            // 订单C：延期（预计完成 today+5 > 交期 today-1，交期已过 → 桶0）
            SeedDeliverySummary(3, "SO-03", 3000, 2, today.AddDays(-1), today.AddDays(5)),
            // 排除：未排产 / 无预计完成 / 已取消
            SeedDeliverySummary(4, "SO-04", 999, null, today.AddDays(3), today.AddDays(10)),
            SeedDeliverySummary(5, "SO-05", 999, 3, today.AddDays(3), null),
            new OrderListSummaryEntity
            {
                OrderId = 6, OrderNumber = "SO-06", SignDate = today.AddDays(-30), CustomerShortName = "客户A", Salesman = "张三",
                Status = SalesOrderStatus.Cancelled, TotalContractWeight = 999, ScheduleStage = 3,
                DeliveryEnd = today.AddDays(3), EstimatedCompletionDate = today.AddDays(10),
                CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now
            });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetDeliveryEstimateAsync();

        result.Tables.Should().HaveCount(2);
        result.Tables[0].Name.Should().Be("订单(整单)完成预估");
        result.Tables[0].BucketLabels[0].Should().Be($"≤{today:yy/M/d}");
        result.Tables[0].BucketLabels[1].Should().Be($"{today.AddDays(1):yy/M/d}-{today.AddDays(7):yy/M/d}");
        result.Tables[0].BucketLabels[3].Should().Be($"{today.AddDays(16):yy/M/d}-{today.AddDays(22):yy/M/d}");
        result.Tables[0].BucketLabels[6].Should().Be($"≥{today.AddDays(46):yy/M/d}");
        result.Tables[1].Name.Should().Be("风险-已延期订单(整单)");
        result.Tables[1].BucketLabels.Should().BeEquivalentTo(result.Tables[0].BucketLabels);

        // 表1 订单完成预估：延期按预计完成、非延期按交期
        // 桶1（今日+7）：订单C（预计完成 today+5）→ 1单/3.0吨
        result.Tables[0].Buckets[1].Count.Should().Be(1);
        result.Tables[0].Buckets[1].Weight.Should().Be(3.0m);
        // 桶2（今日+15）：订单A（预计完成 today+10）+ 订单B（交期 today+10）→ 2单/3.0吨
        result.Tables[0].Buckets[2].Count.Should().Be(2);
        result.Tables[0].Buckets[2].Weight.Should().Be(3.0m);
        // 其余桶为空
        result.Tables[0].Buckets.Sum(b => b.Count).Should().Be(3);
        result.Tables[0].Buckets[0].Count.Should().Be(0);
        result.Tables[0].Buckets[3].Count.Should().Be(0);
        result.Tables[0].Buckets[4].Count.Should().Be(0);
        result.Tables[0].Buckets[5].Count.Should().Be(0);
        result.Tables[0].Buckets[6].Count.Should().Be(0);

        // 表2 延期交货订单预估：延期订单按交期
        // 桶0（交期截止-今日）：订单C（交期 today-1）→ 1单/3.0吨
        result.Tables[1].Buckets[0].Count.Should().Be(1);
        result.Tables[1].Buckets[0].Weight.Should().Be(3.0m);
        // 桶1（今日+7）：订单A（交期 today+3）→ 1单/1.0吨
        result.Tables[1].Buckets[1].Count.Should().Be(1);
        result.Tables[1].Buckets[1].Weight.Should().Be(1.0m);
        result.Tables[1].Buckets.Sum(b => b.Count).Should().Be(2);
    }

    [Fact]
    public async Task GetDeliveryEstimateAsync_桶金额为项次总价合计_延期罚款不再参与()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            // A：延期（预计 today+10 > 交期 today+3）→ 完成预估桶2、延期表桶1；项次总价 3000
            SeedDeliverySummary(1, "SO-01", 1000, 3, today.AddDays(3), today.AddDays(10)),
            // B：非延期（预计 today+3 <= 交期 today+10）→ 完成预估按交期桶2；项次总价 7000
            SeedDeliverySummary(2, "SO-02", 2000, 3, today.AddDays(10), today.AddDays(3)),
            // C：延期（预计 today+5 > 交期 today-1，交期已过）→ 完成预估桶1、延期表桶0；项次总价 1000
            SeedDeliverySummary(3, "SO-03", 3000, 2, today.AddDays(-1), today.AddDays(5)),
            // 未排产：两表均不计；项次总价不应入桶
            SeedDeliverySummary(4, "SO-04", 999, null, today.AddDays(3), today.AddDays(10)));
        ctx.OrderItems.AddRange(
            SeedOrderItem(1, SettlementMethod.Weighing, 1000m, 3000m),
            SeedOrderItem(2, SettlementMethod.Weighing, 2000m, 7000m),
            SeedOrderItem(3, SettlementMethod.Weighing, 3000m, 1000m),
            SeedOrderItem(4, SettlementMethod.Weighing, 999m, 99999m));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetDeliveryEstimateAsync();

        // 表1 完成预估：桶1=仅C(1000)；桶2=A+B(3000+7000=10000)
        result.Tables[0].Buckets[1].Count.Should().Be(1);
        result.Tables[0].Buckets[1].Amount.Should().Be(1000m);
        result.Tables[0].Buckets[2].Count.Should().Be(2);
        result.Tables[0].Buckets[2].Amount.Should().Be(10000m);
        // 表2 延期：桶0=仅C(1000)；桶1=仅A(3000)
        result.Tables[1].Buckets[0].Count.Should().Be(1);
        result.Tables[1].Buckets[0].Amount.Should().Be(1000m);
        result.Tables[1].Buckets[1].Count.Should().Be(1);
        result.Tables[1].Buckets[1].Amount.Should().Be(3000m);
    }

    [Fact]
    public async Task GetDeliveryEstimateAsync_远日量桶_及无数据返回空表()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            // 订单G：非延期（预计完成 = 交期 = today+100）→ 表1 按交期归桶6（>45日）
            SeedDeliverySummary(1, "SO-01", 4000, 3, today.AddDays(100), today.AddDays(100)),
            // 订单H：延期（预计完成 today+100 > 交期 today+80）→ 表2 按交期归桶6、表1 按预计完成归桶6
            SeedDeliverySummary(2, "SO-02", 5000, 4, today.AddDays(80), today.AddDays(100)));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetDeliveryEstimateAsync();

        result.Tables[0].Buckets[6].Count.Should().Be(2);      // 完成预估：G+H
        result.Tables[0].Buckets[6].Weight.Should().Be(9.0m);
        result.Tables[1].Buckets[6].Count.Should().Be(1);      // 延期预估：仅 H（G 非延期不计）
        result.Tables[1].Buckets[6].Weight.Should().Be(5.0m);
    }

    [Fact]
    public async Task GetDeliveryEstimateAsync_全部未排产_两表全空()
    {
        var ctx = CreateDbContext();
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedDeliverySummary(1, "SO-01", 1000, null, DateTime.Today.AddDays(3), DateTime.Today.AddDays(10)),
            // scheduleStage=1（工单完成）也不纳入延期统计（与现负荷 ScheduleStage>=2 口径一致）
            SeedDeliverySummary(2, "SO-02", 2000, 1, DateTime.Today.AddDays(3), DateTime.Today.AddDays(10)));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetDeliveryEstimateAsync();

        result.Tables.Should().HaveCount(2);
        result.Tables[0].Buckets.Sum(b => b.Count).Should().Be(0);
        result.Tables[1].Buckets.Sum(b => b.Count).Should().Be(0);
    }

    [Fact]
    public async Task GetDeliveryEstimateAsync_桶边界结构化与标签一致()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedDeliverySummary(1, "SO-01", 1000, 3, today.AddDays(3), today.AddDays(10)));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetDeliveryEstimateAsync();

        // 桶0：无下界、上界=今日；桶1：+1~+7（默认配置 bucket1=7）；桶6：+46 起（bucket5=45）、无上界
        result.Tables[0].Id.Should().Be("complete");
        result.Tables[1].Id.Should().Be("delay");
        result.Tables[0].Buckets[0].DateFrom.Should().BeNull();
        result.Tables[0].Buckets[0].DateTo.Should().Be(today);
        result.Tables[0].Buckets[1].DateFrom.Should().Be(today.AddDays(1));
        result.Tables[0].Buckets[1].DateTo.Should().Be(today.AddDays(7));
        result.Tables[0].Buckets[2].DateFrom.Should().Be(today.AddDays(8));
        result.Tables[0].Buckets[2].DateTo.Should().Be(today.AddDays(15));
        result.Tables[0].Buckets[6].DateFrom.Should().Be(today.AddDays(46));
        result.Tables[0].Buckets[6].DateTo.Should().BeNull();
        // 两表桶边界一致
        for (var i = 0; i < 7; i++)
        {
            result.Tables[1].Buckets[i].DateFrom.Should().Be(result.Tables[0].Buckets[i].DateFrom);
            result.Tables[1].Buckets[i].DateTo.Should().Be(result.Tables[0].Buckets[i].DateTo);
        }
    }

    // ========== 业务总况单元格下钻（GetInOutCellOrdersAsync，2026-09-16） ==========
    // ⚠️ 核心护栏：每一格的下钻单数必须与 GetOrderInOutSummaryAsync 同格统计数严格相等（口径漂移检测）

    [Fact]
    public async Task GetInOutCellOrdersAsync_接单量按月与年度_单数与汇总同格一致()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 15), SalesOrderStatus.Confirmed, weight: 1000,
                        scheduleStage: 3, urgency: UrgencyLevelKeys.AUrgent,
                        estimatedCompletion: new DateTime(year, 2, 3)),
            SeedSummary(2, "SO-02", new DateTime(year, 1, 20), SalesOrderStatus.Confirmed, weight: 2000),
            SeedSummary(3, "SO-03", new DateTime(year, 5, 10), SalesOrderStatus.Confirmed, weight: 3000),
            SeedSummary(4, "SO-04", new DateTime(year, 3, 5), SalesOrderStatus.Cancelled, weight: 500),
            SeedSummary(5, "SO-05", new DateTime(year - 1, 12, 20), SalesOrderStatus.Confirmed, weight: 4000));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var summary = await svc.GetOrderInOutSummaryAsync(year);

        for (var m = 1; m <= 12; m++)
        {
            var rows = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Sign, year, m);
            rows.Should().HaveCount(summary.OrderCountByMonth[m - 1], $"{m} 月下钻单数应与汇总同格一致");
        }

        // 年度格：按签订日期升序（SO-01/SO-02 1月 → SO-03 5月）
        var yearRows = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Sign, year, 0);
        yearRows.Should().HaveCount(summary.OrderCountYear);
        yearRows.Select(r => r.OrderNumber).Should().BeEquivalentTo(new[] { "SO-01", "SO-02", "SO-03" });
        yearRows[0].SignDate.Should().BeBefore(yearRows[^1].SignDate!.Value);

        // 1 月两单：按签订日期升序（SO-01 1/15 → SO-02 1/20）
        var jan = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Sign, year, 1);
        jan.Select(r => r.OrderNumber).Should().ContainInOrder("SO-01", "SO-02");
        jan[0].Salesman.Should().Be("张三");
        jan[0].CustomerShortName.Should().Be("客户A");
        jan[0].TotalContractWeight.Should().Be(1000);   // SO-01 在前
        // 2026-09-17 追加：弹窗最后一列「预计完成」需带出该字段（无值订单为 null，前端显示「-」）
        jan[0].EstimatedCompletionDate.Should().Be(new DateTime(year, 2, 3));
        jan[1].EstimatedCompletionDate.Should().BeNull();

        // 2026-09-17 追加：「预计完成」前两列「执行关注」「紧急性」（同订单列表页出口/同字段）
        jan[0].ScheduleStage.Should().Be(3);
        jan[0].ScheduleStageText.Should().Be("生产执行");
        jan[0].UrgencyLevel.Should().Be(UrgencyLevelKeys.AUrgent);   // 送原始英文 Key，中文由前端字典出口解析
        // 无值订单：未排产 → 「未排产」，紧急性为 null → 前端显示「-」
        jan[1].ScheduleStage.Should().BeNull();
        jan[1].ScheduleStageText.Should().Be("未排产");
        jan[1].UrgencyLevel.Should().BeNull();
    }

    [Fact]
    public async Task GetInOutCellWorkOrdersAsync_出库量_按涉及工单去重_年度取并集()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 1000),
            SeedSummary(2, "SO-02", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 2000));
        await ctx.SaveChangesAsync();

        // 订单归属经工单号反查
        var woA = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-A");
        var woC = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-C");
        await SeedExecutionSummaryAsync(ctx, woA.Id, "WO-A", "SO-01", 3);
        await SeedExecutionSummaryAsync(ctx, woC.Id, "WO-C", "SO-02", 3);
        var batchA = await SeedFinishedInventoryBatchAsync(ctx, "WO-A", MaterialForm.Finished, QualityStatus.Qualified, 1000m, 0m);
        // 非成品批次（荒管）：不属订单成品 → 不列出任何工单
        var nonFinished = await SeedFinishedInventoryBatchAsync(ctx, "WO-C", MaterialForm.RoughTube, QualityStatus.Qualified, 1000m, 0m);
        // 未挂工单号的成品批次：不属订单成品 → 不列出任何工单
        var orphan = new InventoryBatch
        {
            InventoryBatchNo = "CK-FG-ORPHAN",
            WarehouseId = await EnsureWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区", 1),
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = "成检入库",
            SourceName = "测试",
            WorkOrderNo = null,
            InboundDate = new DateTime(year, 1, 1),
            InitialQuantity = 10,
            InitialWeight = 1000m,
            UnitWeight = 100m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m
        };
        ctx.InventoryBatches.Add(orphan);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = batchA.Id, InventoryBatchNo = batchA.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 2, 10), OutboundQuantity = 1, OutboundWeight = 100m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now },
            new OutboundRecord { InventoryBatchId = batchA.Id, InventoryBatchNo = batchA.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 8, 20), OutboundQuantity = 1, OutboundWeight = 150m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now },
            new OutboundRecord { InventoryBatchId = orphan.Id, InventoryBatchNo = orphan.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 2, 15), OutboundQuantity = 1, OutboundWeight = 300m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now },
            new OutboundRecord { InventoryBatchId = nonFinished.Id, InventoryBatchNo = nonFinished.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 2, 15), OutboundQuantity = 1, OutboundWeight = 400m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var summary = await svc.GetOrderInOutSummaryAsync(year);

        for (var m = 1; m <= 12; m++)
        {
            var rows = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, m);
            rows.Should().HaveCount(summary.OutboundWorkOrderCountByMonth[m - 1], $"{m} 月出库下钻工单数应与汇总同格一致");
        }

        // 2 月：WO-A（未挂工单号/非成品批次不计）
        (await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 2))
            .Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-A");
        // 8 月：WO-A 跨月再次出库 → 仍是 1 工单
        (await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 8))
            .Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-A");
        // 年度：去重后 1 工单（不等于各月之和 2）
        var yearRows = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 0);
        yearRows.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-A");
        yearRows.Should().HaveCount(summary.OutboundWorkOrderCountYear);
    }

    [Fact]
    public async Task GetInOutCellOrdersAsync_成品库存与负荷_分档与汇总同集合()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-C1", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 1000, scheduleStage: 1, stock: 100m, inbound: 100m),
            SeedSummary(2, "SO-U1", new DateTime(year, 1, 11), SalesOrderStatus.Confirmed, weight: 2000, scheduleStage: 3, stock: 200m, inbound: 200m),
            // ScheduleStage 为空（未排产）：C# 的 null != 1 为真 → 归「未完工」，SQL 的 <> 遇 NULL 会漏行（回归点）
            SeedSummary(3, "SO-U2", new DateTime(year, 1, 12), SalesOrderStatus.Confirmed, weight: 3000, stock: 300m, inbound: 300m),
            SeedSummary(4, "SO-X", new DateTime(year, 1, 13), SalesOrderStatus.Cancelled, weight: 9000, scheduleStage: 1, stock: 900m, inbound: 900m),
            // 未完工但从未入成品库：不入「成品库存(工单未完工)」，但入「订单负荷量」
            SeedSummary(5, "SO-U3", new DateTime(year, 1, 14), SalesOrderStatus.Confirmed, weight: 4000, scheduleStage: 2),
            // 完工但从未入成品库：不入「成品库存(工单完工)」
            SeedSummary(6, "SO-C2", new DateTime(year, 1, 15), SalesOrderStatus.Confirmed, weight: 5000, scheduleStage: 1));
        await ctx.SaveChangesAsync();

        // 工单执行读模型 + 订单成品批（工单级库存口径）
        var woC1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-C1", "WO-C1");
        await SeedExecutionSummaryAsync(ctx, woC1.Id, "WO-C1", "SO-C1", 1, warehousingTotalWeight: 100m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-C1", MaterialForm.Finished, QualityStatus.Qualified, 100m, 100m);
        var woU1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-U1", "WO-U1");
        await SeedExecutionSummaryAsync(ctx, woU1.Id, "WO-U1", "SO-U1", 3, warehousingTotalWeight: 200m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-U1", MaterialForm.Finished, QualityStatus.Qualified, 200m, 200m);
        var woU2 = await SeedWorkOrderForFinishedAsync(ctx, "SO-U2", "WO-U2");
        await SeedExecutionSummaryAsync(ctx, woU2.Id, "WO-U2", "SO-U2", 2, warehousingTotalWeight: 300m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-U2", MaterialForm.Finished, QualityStatus.Qualified, 300m, 300m);
        var woU3 = await SeedWorkOrderForFinishedAsync(ctx, "SO-U3", "WO-U3");
        await SeedExecutionSummaryAsync(ctx, woU3.Id, "WO-U3", "SO-U3", 2);
        var woC2 = await SeedWorkOrderForFinishedAsync(ctx, "SO-C2", "WO-C2");
        await SeedExecutionSummaryAsync(ctx, woC2.Id, "WO-C2", "SO-C2", 1);
        // 已取消订单的工单：整单排除
        var woX = await SeedWorkOrderForFinishedAsync(ctx, "SO-X", "WO-X");
        await SeedExecutionSummaryAsync(ctx, woX.Id, "WO-X", "SO-X", 1, warehousingTotalWeight: 900m);
        await SeedFinishedInventoryBatchAsync(ctx, "WO-X", MaterialForm.Finished, QualityStatus.Qualified, 900m, 900m);

        var svc = CreateService(ctx);
        var summary = await svc.GetOrderInOutSummaryAsync(year);

        // 成品库存两档：工单级口径
        var completed = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.StockCompleted, year);
        completed.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-C1");
        completed.Should().HaveCount(summary.CompletedWorkOrderCount);

        var uncompleted = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.StockUncompleted, year);
        uncompleted.Select(r => r.WorkOrderNo).Should().BeEquivalentTo(new[] { "WO-U1", "WO-U2" });
        uncompleted.Should().HaveCount(summary.UncompletedWorkOrderCount);

        // 订单负荷量(实时)：仍为订单级——全部未完工订单（含尚无成品入库的 SO-U3），单数与汇总 TurnoverOrderCount 同源
        var load = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Load, year);
        load.Select(r => r.OrderNumber).Should().BeEquivalentTo(new[] { "SO-U1", "SO-U2", "SO-U3" });
        load.Should().HaveCount(summary.TurnoverOrderCount);
    }

    [Fact]
    public async Task GetInOutCellOrdersAsync_负荷量按交期截止升序_卡A按签订日期升序()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            // 卡 B（负荷量）：交期截止升序，空交期列末；同交期按订单号序
            SeedDeliverySummary(1, "SO-L1", 1000, 3, today.AddDays(30), today.AddDays(31)),
            SeedDeliverySummary(2, "SO-L2", 2000, 2, today.AddDays(5), today.AddDays(6)),
            SeedDeliverySummary(3, "SO-L3", 3000, 2, null, today.AddDays(7)),
            SeedDeliverySummary(4, "SO-L4", 4000, 3, today.AddDays(5), today.AddDays(6)),
            // 卡 A（接单量）：签订日期升序（scheduleStage=1 使其不入上一条负荷量集合）
            SeedSummary(11, "SO-A2", new DateTime(today.Year, 2, 5), SalesOrderStatus.Confirmed, weight: 100, scheduleStage: 1),
            SeedSummary(12, "SO-A1", new DateTime(today.Year, 1, 5), SalesOrderStatus.Confirmed, weight: 100, scheduleStage: 1));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 卡 B：按交期截止升序（today+5 两单按订单号 → today+30 → 空值列末）
        var load = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Load, 0);
        load.Select(r => r.OrderNumber)
            .Should().ContainInOrder("SO-L2", "SO-L4", "SO-L1", "SO-L3");

        // 卡 A：按签订日期升序（today-10 → today-1）
        var sign = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Sign, today.Year, 0);
        sign.Select(r => r.OrderNumber).Should().ContainInOrder("SO-A1", "SO-A2");
    }

    [Fact]
    public async Task GetInOutCellOrdersAsync_交期桶_与预估小表同格一致()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedDeliverySummary(1, "SO-01", 1000, 3, today.AddDays(3), today.AddDays(10)),
            SeedDeliverySummary(2, "SO-02", 2000, 3, today.AddDays(10), today.AddDays(3)),
            SeedDeliverySummary(3, "SO-03", 3000, 2, today.AddDays(-1), today.AddDays(5)),
            SeedDeliverySummary(4, "SO-04", 999, null, today.AddDays(3), today.AddDays(10)),
            SeedDeliverySummary(5, "SO-05", 999, 3, today.AddDays(3), null));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var estimate = await svc.GetDeliveryEstimateAsync();

        foreach (var table in estimate.Tables)
        {
            for (var i = 0; i < table.Buckets.Count; i++)
            {
                var bucket = table.Buckets[i];
                var rows = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Estimate, 0, 0, table.Id, bucket.DateFrom, bucket.DateTo);
                rows.Should().HaveCount(bucket.Count, $"{table.Id} 桶 {i} 下钻单数应与小表一致");
            }
        }

        // 表2 桶0（交期 ≤ 今日的延期单）：仅 SO-03
        var delayBucket0 = estimate.Tables[1].Buckets[0];
        var rows0 = await svc.GetInOutCellOrdersAsync(OrderCellMetrics.Estimate, 0, 0, "delay", delayBucket0.DateFrom, delayBucket0.DateTo);
        rows0.Should().ContainSingle().Which.OrderNumber.Should().Be("SO-03");
    }

    [Fact]
    public async Task GetInOutCellOrdersAsync_未知口径_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetInOutCellOrdersAsync("not-a-metric", 2026);
        await act.Should().ThrowAsync<BusinessException>();

        // 出库量 / 成品库存两档已改工单级口径 → 订单清单接口拒绝
        foreach (var metric in new[] { OrderCellMetrics.Outbound, OrderCellMetrics.StockCompleted, OrderCellMetrics.StockUncompleted })
        {
            var orderAct = () => svc.GetInOutCellOrdersAsync(metric, 2026);
            await orderAct.Should().ThrowAsync<BusinessException>();
        }

        // 非工单级口径 → 工单清单接口拒绝
        foreach (var metric in new[] { OrderCellMetrics.Sign, OrderCellMetrics.Load, OrderCellMetrics.Estimate })
        {
            var woAct = () => svc.GetInOutCellWorkOrdersAsync(metric, 2026);
            await woAct.Should().ThrowAsync<BusinessException>();
        }
    }

    [Fact]
    public async Task GetOrderInOutSummaryAsync_出库工单号优先取记录工单号_回退批次归属工单()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 1000),
            SeedSummary(2, "SO-02", new DateTime(year, 1, 10), SalesOrderStatus.Confirmed, weight: 2000));
        await ctx.SaveChangesAsync();

        var woA = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-A");
        var woB = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-B");
        await SeedExecutionSummaryAsync(ctx, woA.Id, "WO-A", "SO-01", 3);
        await SeedExecutionSummaryAsync(ctx, woB.Id, "WO-B", "SO-02", 3);
        var batchA = await SeedFinishedInventoryBatchAsync(ctx, "WO-A", MaterialForm.Finished, QualityStatus.Qualified, 1000m, 300m);
        ctx.OutboundRecords.AddRange(
            // 出库记录工单号=WO-B（优先于批次归属的 WO-A）
            new OutboundRecord { InventoryBatchId = batchA.Id, InventoryBatchNo = batchA.InventoryBatchNo, WorkOrderNo = "WO-B", OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 2, 10), OutboundQuantity = 1, OutboundWeight = 100m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now },
            // 无工单号 → 回退批次归属工单 WO-A
            new OutboundRecord { InventoryBatchId = batchA.Id, InventoryBatchNo = batchA.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 3, 10), OutboundQuantity = 1, OutboundWeight = 50m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now },
            // 工单号不存在于在读订单工单 → 回退批次归属工单 WO-A
            new OutboundRecord { InventoryBatchId = batchA.Id, InventoryBatchNo = batchA.InventoryBatchNo, WorkOrderNo = "WO-UNKNOWN", OutboundType = OutboundType.SalesOut, OutboundDate = new DateTime(year, 4, 10), OutboundQuantity = 1, OutboundWeight = 60m, CreatedTime = DateTimeOffset.Now, UpdatedTime = DateTimeOffset.Now });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var summary = await svc.GetOrderInOutSummaryAsync(year);

        summary.OutboundWorkOrderCountByMonth[1].Should().Be(1);   // 2月：WO-B
        summary.OutboundWorkOrderCountByMonth[2].Should().Be(1);   // 3月：WO-A
        summary.OutboundWorkOrderCountByMonth[3].Should().Be(1);   // 4月：WO-A
        summary.OutboundWeightByMonth.Sum().Should().Be(210m);
        summary.OutboundWorkOrderCountYear.Should().Be(2);         // WO-A + WO-B

        var feb = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 2);
        feb.Should().ContainSingle();
        feb[0].WorkOrderNo.Should().Be("WO-B");
        feb[0].SalesOrderNo.Should().Be("SO-02");

        var mar = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 3);
        mar.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-A");
        mar[0].SalesOrderNo.Should().Be("SO-01");

        var apr = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.Outbound, year, 4);
        apr.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-A");
    }

    [Fact]
    public async Task GetInOutCellWorkOrdersAsync_字段投影与排序_签订日期升序同日期按工单号()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Set<OrderListSummaryEntity>().AddRange(
            SeedSummary(1, "SO-01", new DateTime(year, 1, 1), SalesOrderStatus.Confirmed, weight: 1000),
            SeedSummary(2, "SO-02", new DateTime(year, 1, 1), SalesOrderStatus.Confirmed, weight: 2000));
        await ctx.SaveChangesAsync();

        var woZ1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-Z1");
        var woA1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-A1");
        var woM1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-01", "WO-M1");
        var woU1 = await SeedWorkOrderForFinishedAsync(ctx, "SO-02", "WO-U1");
        await SeedExecutionSummaryAsync(ctx, woZ1.Id, "WO-Z1", "SO-01", 1, warehousingTotalWeight: 1200m,
            salesman: "业务员甲", customerShortName: "客户甲",
            signDate: new DateTime(year, 1, 10), deliveryDate: new DateTime(year, 3, 1),
            totalWeight: 1200m, urgencyLevel: UrgencyLevelKeys.AUrgent,
            estimatedProcessCompletionDate: new DateTime(year, 5, 1),
            warehousingEndDate: new DateTime(year, 5, 20));
        await SeedExecutionSummaryAsync(ctx, woA1.Id, "WO-A1", "SO-02", 1, warehousingTotalWeight: 2300m,
            salesman: "业务员乙", customerShortName: "客户乙",
            signDate: new DateTime(year, 1, 10), deliveryDate: new DateTime(year, 3, 15),
            totalWeight: 2300m, urgencyLevel: UrgencyLevelKeys.CSlow,
            warehousingEndDate: new DateTime(year, 6, 15));
        await SeedExecutionSummaryAsync(ctx, woM1.Id, "WO-M1", "SO-01", 1, warehousingTotalWeight: 500m,
            signDate: new DateTime(year, 2, 5), totalWeight: 500m,
            warehousingEndDate: new DateTime(year, 7, 1));
        await SeedExecutionSummaryAsync(ctx, woU1.Id, "WO-U1", "SO-02", 3, warehousingTotalWeight: 400m,
            signDate: new DateTime(year, 3, 1), totalWeight: 400m,
            estimatedProcessCompletionDate: new DateTime(year, 8, 8),
            warehousingEndDate: new DateTime(year, 9, 9));

        var svc = CreateService(ctx);

        // 工单完工：按签订日期升序，同日期按工单号序（WO-A1 → WO-Z1 → WO-M1）
        var completed = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.StockCompleted, year);
        completed.Select(r => r.WorkOrderNo).Should().ContainInOrder("WO-A1", "WO-Z1", "WO-M1");

        var z1 = completed.Single(r => r.WorkOrderNo == "WO-Z1");
        z1.WorkOrderId.Should().Be(woZ1.Id);
        z1.SalesOrderNo.Should().Be("SO-01");
        z1.SignDate.Should().Be(new DateTime(year, 1, 10));
        z1.Salesman.Should().Be("业务员甲");
        z1.CustomerShortName.Should().Be("客户甲");
        z1.DeliveryDate.Should().Be(new DateTime(year, 3, 1));
        z1.TotalWeight.Should().Be(1200m);
        z1.ScheduleStage.Should().Be(1);
        z1.ScheduleStageText.Should().Be("工单完成");
        z1.UrgencyLevel.Should().Be(UrgencyLevelKeys.AUrgent);
        // 工单完成 → 预计完成取有效入库截止日 WarehousingEndDate
        z1.EstimatedCompletionDate.Should().Be(new DateTime(year, 5, 20));

        // 工单未完工 → 预计完成取工艺预计完成日 EstimatedProcessCompletionDate
        var uncompleted = await svc.GetInOutCellWorkOrdersAsync(OrderCellMetrics.StockUncompleted, year);
        uncompleted.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-U1");
        uncompleted[0].ScheduleStageText.Should().Be("生产执行");
        uncompleted[0].EstimatedCompletionDate.Should().Be(new DateTime(year, 8, 8));
    }

    [Fact]
    public async Task PrintOrderListAsync_生成列表PDF()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var items = new List<Dictionary<string, object>>
        {
            new() { ["ordernumber"] = "SO001", ["customershortname"] = "客户A", ["TotalContractWeight"] = 123.45m },
            new() { ["ordernumber"] = "SO002", ["customershortname"] = "客户B", ["TotalContractWeight"] = 200m }
        };
        var columns = new List<PrintColumnDef>
        {
            new() { Key = "ordernumber", Label = "订单号" },
            new() { Key = "customershortname", Label = "客户简称" },
            new() { Key = "TotalContractWeight", Label = "订单总重量" }
        };

        var bytes = await svc.PrintOrderListAsync("订单", items, columns);

        bytes.Should().NotBeNullOrEmpty();
        // PDF 魔数 %PDF
        System.Text.Encoding.ASCII.GetString(bytes.Take(4).ToArray()).Should().Be("%PDF");
    }

    // ========== 读模型全量刷新 ==========

    /// <summary>
    /// 回归：RemoveRange 后必须先 SaveChanges 再逐个重建。
    /// 否则被跟踪为 Deleted 的读模型行会在 RefreshByOrderIdAsync 的 existing 查询中命中，
    /// 使一个订单走入「更新已删除实体」路径，最终整行丢失。
    /// </summary>
    [Fact]
    public async Task RefreshAllAsync_全量重建_每个订单的读模型行都不丢失()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var orders = new List<SalesOrder>();
        for (var i = 1; i <= 2; i++)
        {
            orders.Add(new SalesOrder
            {
                OrderNumber = $"SO-{i:00}",
                SignDate = new DateTime(2026, 1, i),
                Status = SalesOrderStatus.Confirmed,
                CustomerShortName = "客户A",
                Salesman = "张三"
            });
        }
        ctx.SalesOrders.AddRange(orders);
        await ctx.SaveChangesAsync();

        foreach (var order in orders)
        {
            ctx.OrderItems.Add(new OrderItem
            {
                SalesOrderId = order.Id,
                OrderNumber = order.OrderNumber,
                Sequence = 1,
                DeliveryDate = new DateTime(2026, 6, 1),
                SettlementMethod = SettlementMethod.Theoretical,
                PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                LengthStatus = LengthStatus.Fixed,
                StandardGrade = "304",
                PlantGrade = "304",
                Specification = "219*8",
                OuterDiameter = 219m,
                WallThickness = 8m,
                ContractWeight = 1000m,
                TheoreticalWeight = 1000m,
                TotalPrice = 5m
            });
        }
        // 预置一条读模型行，使其中一个订单走「已存在 → 更新」分支
        ctx.Set<OrderListSummaryEntity>().Add(
            SeedSummary(orders[0].Id, orders[0].OrderNumber, orders[0].SignDate, SalesOrderStatus.Confirmed, weight: 1));
        await ctx.SaveChangesAsync();

        await svc.RefreshAllAsync();

        var rows = await ctx.Set<OrderListSummaryEntity>().AsNoTracking().ToListAsync();
        rows.Should().HaveCount(2);
        rows.Select(r => r.OrderId).Should().BeEquivalentTo(new[] { orders[0].Id, orders[1].Id });
        rows.Should().OnlyContain(r => r.TotalContractWeight == 1000 && r.ItemCount == 1);
    }
}
