using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Materials;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.StandardRegister;
using MES.Services.Materials;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 对外加工列表服务测试：标准牌号必填、按标准牌号映射推导工厂牌号、DTO 回带。
/// </summary>
public class EntrustedProcessingServiceTests : TestBase
{
    private static EntrustedProcessingService CreateService(AppDbContext ctx, Dictionary<string, decimal>? configMap = null)
    {
        var mock = new Mock<IConfigParameterService>();
        mock.Setup(c => c.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(configMap ?? new Dictionary<string, decimal>());
        return new(ctx, mock.Object);
    }

    private static async Task<CustomerProfile> SeedProcessingCustomerAsync(AppDbContext ctx, string name = "客户甲")
    {
        var c = new CustomerProfile
        {
            CustomerCode = $"C{Guid.NewGuid():N}"[..10],
            CustomerUnit = name,
            CustomerShortName = name,
            Salesman = "业务员",
            BusinessType = CustomerBusinessType.Processing,
            Status = CustomerStatus.Active
        };
        ctx.CustomerProfiles.Add(c);
        await ctx.SaveChangesAsync();
        return c;
    }

    private static CreateEntrustedProcessingItemRequest BuildItem(string? standardGrade = "S30408", string? plantGrade = null) => new()
    {
        IncomingMaterialForm = MaterialForm.SemiFinished,
        IncomingStandardGrade = standardGrade,
        IncomingPlantGrade = plantGrade,
        IncomingSpecification = "Φ89×5",
        IncomingQuantity = 100,
        IncomingWeight = 1000m,
        DeliveryMaterialForm = MaterialForm.Finished,
        DeliverySpecification = "Φ89×5",
        RequiredDeliveryRate = 98m,
        PricingUnit = PricingUnit.PerKg,
        UnitPrice = 10m
    };

    [Fact]
    public async Task CreateBatchAsync_按标准牌号映射推导工厂牌号()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "S30408",
            PlantGrade = "304",
            Density = 7.93m
        });
        await ctx.SaveChangesAsync();
        var service = CreateService(ctx);

        var result = await service.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
        {
            CustomerId = customer.Id,
            RegisterDate = DateTime.Today,
            Items = new List<CreateEntrustedProcessingItemRequest> { BuildItem("S30408") }
        });

        result.Should().ContainSingle();
        result[0].IncomingStandardGrade.Should().Be("S30408");
        result[0].IncomingPlantGrade.Should().Be("304");
        result[0].Status.Should().Be(EntrustedProcessingStatus.Registered);
    }

    [Fact]
    public async Task CreateBatchAsync_标准牌号为空_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        var service = CreateService(ctx);

        var act = () => service.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
        {
            CustomerId = customer.Id,
            RegisterDate = DateTime.Today,
            Items = new List<CreateEntrustedProcessingItemRequest> { BuildItem(null) }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*标准牌号*");
    }

    [Fact]
    public async Task CreateBatchAsync_对照表无命中_回退录入工厂牌号()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        var service = CreateService(ctx);

        var result = await service.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
        {
            CustomerId = customer.Id,
            RegisterDate = DateTime.Today,
            Items = new List<CreateEntrustedProcessingItemRequest> { BuildItem("X-GRADE", "手工牌号") }
        });

        result[0].IncomingStandardGrade.Should().Be("X-GRADE");
        result[0].IncomingPlantGrade.Should().Be("手工牌号");
    }

    // ========== 派生字段（实收/加工品/余次料/实时入库率/状态） ==========

    private static EntrustedProcessingQueryParams BuildQuery() => new() { PageIndex = 1, PageSize = 100 };

    /// <summary>新建一条已登记单据，返回加工单号（用于后续挂台账批次）。</summary>
    private static async Task<string> SeedOrderNoAsync(AppDbContext ctx, EntrustedProcessingService service)
    {
        var customer = await SeedProcessingCustomerAsync(ctx);
        var created = await service.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
        {
            CustomerId = customer.Id,
            RegisterDate = DateTime.Today,
            Items = new List<CreateEntrustedProcessingItemRequest> { BuildItem("S30408") }
        });
        return created[0].OrderNo;
    }

    private static EntrustedInventoryBatch BuildLedgerBatch(
        string orderNo, EntrustedInventoryStage stage, MaterialForm form,
        DeliveryState? mfgStatus, int qty, decimal wt) => new()
    {
        EntrustedBatchNo = $"T{Guid.NewGuid():N}"[..13],
        Stage = stage,
        CustomerId = 1,
        OrderNo = orderNo,
        Sequence = 1,
        MaterialForm = form,
        StandardGrade = "S30408",
        Specification = "Φ89×5",
        ManufacturingStatus = mfgStatus,
        InitialQuantity = qty,
        InitialWeight = wt,
        RemainingQuantity = qty,
        RemainingWeight = wt,
        InboundDate = DateTime.Today
    };

    [Fact]
    public async Task GetPagedAsync_未加工退货不扣减实收来料_成品按四要素拆加工品与余次料()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        // 交付要求：制造状态=固溶矫直（形态=成品、规格=Φ89×5 由 BuildItem 设定；附录=空=通配）
        var entity = await ctx.EntrustedProcessingOrders.FirstAsync(o => o.OrderNo == orderNo);
        entity.DeliveryManufacturingStatus = DeliveryState.SolidSolutionStraightening;
        await ctx.SaveChangesAsync();

        // 来料台账：入库 100 支/1100kg
        var raw = BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1100m);
        ctx.EntrustedInventoryBatches.Add(raw);
        await ctx.SaveChangesAsync();

        // 出库：来料 10 支/100kg 未加工退货 → 不扣减实收来料（实收仍 100 支/1100kg），单记未加工退货累计
        ctx.EntrustedOutboundRecords.Add(new EntrustedOutboundRecord
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundType = EntrustedOutboundType.RawReturn,
            OrderNo = orderNo,
            OutboundQuantity = 10,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        // 成品：加工品（制造状态=固溶矫直 与交付一致）90 支/900kg；
        // 余次料（制造状态=光亮 不匹配交付；形态=成品 也不匹配来料=半成品）10 支/110kg
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, DeliveryState.SolidSolutionStraightening, 90, 900m));
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, DeliveryState.Bright, 10, 110m));
        await ctx.SaveChangesAsync();

        var result = await service.GetPagedAsync(BuildQuery());
        var dto = result.Items.Single();

        dto.ReceivedIncomingQuantity.Should().Be(100);
        dto.ReceivedIncomingWeight.Should().Be(1100m);
        dto.TargetFinishedQuantity.Should().Be(90);
        dto.TargetFinishedWeight.Should().Be(900m);
        dto.NonTargetFinishedQuantity.Should().Be(10);
        dto.NonTargetFinishedWeight.Should().Be(110m);
        dto.PendingReturnQuantity.Should().Be(0);
        dto.UnprocessedReturnQuantity.Should().Be(10);
        dto.UnprocessedReturnWeight.Should().Be(100m);
        // (900 + 110) / 1100 × 100 = 91.818… → 91.8
        dto.RealtimeInboundRate.Should().Be(91.8m);
        // 91.8 < 98 → 加工中
        dto.Status.Should().Be(EntrustedProcessingStatus.Processing);
    }

    [Fact]
    public async Task GetPagedAsync_无实收来料但有成品入库_判完成存疑()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        // 无来料入库（实收=0），但直接成品入库 100 支/1000kg → 数据异常，判「完成存疑」而非「已登记」
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 1000m));
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.ReceivedIncomingWeight.Should().Be(0m);
        dto.RealtimeInboundRate.Should().BeNull();
        dto.TargetFinishedWeight.Should().Be(1000m);
        dto.Status.Should().Be(EntrustedProcessingStatus.CompletionDoubt);
    }

    [Fact]
    public async Task GetPagedAsync_实时入库率超105_判完成存疑()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        // 成品 1100kg → 实时入库率 110% > 105%
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 1100m));
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.RealtimeInboundRate.Should().Be(110.0m);
        dto.Status.Should().Be(EntrustedProcessingStatus.CompletionDoubt);
    }

    [Fact]
    public async Task GetPagedAsync_完成存疑阈值取自配置表()
    {
        using var ctx = CreateDbContext();
        // 配置阈值上调到 110%：入库率 108% 不再判存疑（108 ≤ 110 且 ≥ 98 → 已完成）
        var configMap = new Dictionary<string, decimal> { ["InboundOverRatePercent"] = 110m };
        var service = CreateService(ctx, configMap);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 1080m));
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.RealtimeInboundRate.Should().Be(108.0m);
        dto.Status.Should().Be(EntrustedProcessingStatus.Completed);
    }

    [Fact]
    public async Task GetPagedAsync_交付要求要素为空_视为通配全计入加工品()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var customer = await SeedProcessingCustomerAsync(ctx);

        // 交付四要素全空：形态/规格/制造状态/附录都为空=不约束
        var item = BuildItem("S30408");
        item.DeliveryMaterialForm = null;
        item.DeliverySpecification = null;
        item.DeliveryManufacturingStatus = null;
        item.DeliveryManufacturingStatusAppendix = null;
        var created = await service.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
        {
            CustomerId = customer.Id,
            RegisterDate = DateTime.Today,
            Items = new List<CreateEntrustedProcessingItemRequest> { item }
        });
        var orderNo = created[0].OrderNo;

        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        // 成品制造状态=光亮，但交付要求为空=通配，应计入加工品而非余次料
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, DeliveryState.Bright, 100, 1000m));
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.TargetFinishedQuantity.Should().Be(100);
        dto.TargetFinishedWeight.Should().Be(1000m);
        dto.NonTargetFinishedQuantity.Should().Be(0);
        dto.NonTargetFinishedWeight.Should().Be(0m);
    }

    [Fact]
    public async Task GetPagedAsync_实时入库率低于要求交付率_判加工中()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        // 成品 900kg → 实时入库率 90% < 要求交付率 98%
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 900m));
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.RealtimeInboundRate.Should().Be(90.0m);
        dto.Status.Should().Be(EntrustedProcessingStatus.Processing);
    }

    [Fact]
    public async Task GetPagedAsync_强制完成_优先判已完成()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);
        var orderNo = await SeedOrderNoAsync(ctx, service);

        // 即使入库率 50%（本应加工中），强制完成仍判已完成
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderNo, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 500m));
        var entity = await ctx.EntrustedProcessingOrders.FirstAsync(o => o.OrderNo == orderNo);
        entity.IsForceCompleted = true;
        await ctx.SaveChangesAsync();

        var dto = (await service.GetPagedAsync(BuildQuery())).Items.Single();

        dto.IsForceCompleted.Should().BeTrue();
        dto.Status.Should().Be(EntrustedProcessingStatus.Completed);
    }

    [Fact]
    public async Task GetPagedAsync_状态筛选_仅返回命中的派生档()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);

        // 单 A：无来料 → 已登记
        var orderA = await SeedOrderNoAsync(ctx, service);

        // 单 B：来料 1000kg + 成品 1000kg → 100% → 已完成
        var orderB = await SeedOrderNoAsync(ctx, service);
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderB, EntrustedInventoryStage.Raw, MaterialForm.SemiFinished, null, 100, 1000m));
        ctx.EntrustedInventoryBatches.Add(BuildLedgerBatch(orderB, EntrustedInventoryStage.Finished, MaterialForm.Finished, null, 100, 1000m));
        await ctx.SaveChangesAsync();

        var query = BuildQuery();
        query.Filters = new List<FilterDescriptor>
        {
            new() { Field = "Status", Operator = "in", Values = new List<string> { nameof(EntrustedProcessingStatus.Completed) } }
        };

        var result = await service.GetPagedAsync(query);

        result.TotalCount.Should().Be(1);
        result.Items.Single().OrderNo.Should().Be(orderB);
        result.Items.Single().Status.Should().Be(EntrustedProcessingStatus.Completed);
        _ = orderA;
    }
}
