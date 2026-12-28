using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Materials;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.StandardRegister;
using MES.Services.Materials;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 对外加工库台账服务测试：来料推导、成品交付推进状态、结余校验、原料生产出库不自动保存、回退恢复。
/// </summary>
public class EntrustedInventoryServiceTests : TestBase
{
    private static EntrustedInventoryService CreateService(AppDbContext ctx, IProductionRecordService? productionRecordService = null)
        => new(ctx, productionRecordService ?? Mock.Of<IProductionRecordService>());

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

    private static async Task<EntrustedProcessingOrder> SeedOrderLineAsync(
        AppDbContext ctx, int customerId, string customerName,
        decimal incomingWeight = 1000m, int incomingQty = 100, decimal rate = 98m,
        string orderNo = "JG26112801", int sequence = 1,
        string? standardGrade = "S30408", string? plantGrade = "304")
    {
        var line = new EntrustedProcessingOrder
        {
            OrderNo = orderNo,
            Sequence = sequence,
            CustomerId = customerId,
            CustomerName = customerName,
            RegisterDate = DateTime.Today,
            IncomingMaterialForm = MaterialForm.SemiFinished,
            IncomingStandardGrade = standardGrade,
            IncomingPlantGrade = plantGrade,
            IncomingSpecification = "Φ89×5",
            IncomingQuantity = incomingQty,
            IncomingWeight = incomingWeight,
            RequiredDeliveryRate = rate
        };
        ctx.EntrustedProcessingOrders.Add(line);
        await ctx.SaveChangesAsync();
        return line;
    }

    // ==================== 来料进库 ====================

    [Fact]
    public async Task CreateRawInbound_由加工单推导客户与缺省来料字段()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        dto.Stage.Should().Be(EntrustedInventoryStage.Raw);
        dto.CustomerId.Should().Be(customer.Id);
        dto.CustomerName.Should().Be("客户甲");
        dto.MaterialForm.Should().Be(MaterialForm.SemiFinished);
        dto.StandardGrade.Should().Be("S30408");
        dto.PlantGrade.Should().Be("304");
        dto.Specification.Should().Be("Φ89×5");
        dto.InitialQuantity.Should().Be(100);
        dto.RemainingQuantity.Should().Be(100);
        dto.InitialWeight.Should().Be(1000m);
        dto.RemainingWeight.Should().Be(1000m);
        dto.FullOrderNo.Should().Be("JG26112801-01");
        dto.EntrustedBatchNo.Should().StartWith("DW");
    }

    [Fact]
    public async Task CreateRawInbound_加工单不存在_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);

        var act = () => service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG_NOT_EXISTS",
            Sequence = 1,
            InitialQuantity = 1,
            InitialWeight = 10m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task CreateRawInbound_显式标准牌号_覆盖加工单并反查工厂牌号()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "S31603",
            PlantGrade = "316L",
            Density = 7.98m
        });
        await ctx.SaveChangesAsync();
        var service = CreateService(ctx);

        var dto = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            StandardGrade = "S31603",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        dto.StandardGrade.Should().Be("S31603");
        dto.PlantGrade.Should().Be("316L");
    }

    [Fact]
    public async Task CreateRawInbound_加工单与请求均无标准牌号_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", standardGrade: null);
        var service = CreateService(ctx);

        var act = () => service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 1,
            InitialWeight = 10m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*标准牌号*");
    }

    [Fact]
    public async Task CreateFinishedInbound_未填标准牌号_继承来料()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        dto.StandardGrade.Should().Be("S30408");
        dto.PlantGrade.Should().Be("304");
    }

    [Fact]
    public async Task CreateFinishedInbound_选定包装编号_落库且去空白回显()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            PackagingNo = "P251128-001  ",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        dto.PackagingNo.Should().Be("P251128-001");
    }

    // ==================== 成品交付推进状态 ====================

    [Fact]
    public async Task CreateFinishedDelivery_按要求交付率推进_部分交付到完成()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });
        finished.Stage.Should().Be(EntrustedInventoryStage.Finished);

        // 第一笔交付 50kg -> 部分交付
        var afterFirst = await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today
        });
        afterFirst.RemainingWeight.Should().Be(50m);

        // 第二笔交付 50kg（累计 100 >= 98）-> 完成
        await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today
        });
        var outboundCount = await ctx.EntrustedOutboundRecords.CountAsync();
        outboundCount.Should().Be(2);
        var remaining = await ctx.EntrustedInventoryBatches.Where(s => s.Id == finished.Id).Select(s => s.RemainingWeight).SingleAsync();
        remaining.Should().Be(0m);
    }

    [Fact]
    public async Task CreateFinishedDelivery_超过结余_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        var act = () => service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 1,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ==================== 原料生产出库（自行落库） ====================

    [Fact]
    public async Task CreateRawIssueAsync_自行落库_扣减结余并生成原料出库记录()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        // 服务内部自行 SaveChanges + Commit，调用方无需再保存
        await service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundQuantity = 40,
            OutboundWeight = 400m,
            OutboundDate = DateTime.Today
        });

        var batch = await ctx.EntrustedInventoryBatches.Where(s => s.Id == raw.Id).SingleAsync();
        batch.RemainingQuantity.Should().Be(60);
        batch.RemainingWeight.Should().Be(600m);

        var record = await ctx.EntrustedOutboundRecords.SingleAsync();
        record.OutboundType.Should().Be(EntrustedOutboundType.RawIssue);
        record.OutboundQuantity.Should().Be(40);
        record.OutboundWeight.Should().Be(400m);
    }

    [Fact]
    public async Task CreateRawIssueAsync_超过结余_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        var act = () => service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundQuantity = 10,
            OutboundWeight = 2000m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ==================== 台账更正 / 删除 ====================

    [Fact]
    public async Task UpdateBatch_按已出库量重算剩余_并更正字段()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        // 先交付 5 支 / 50kg，剩余 5 支 / 50kg
        await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today
        });

        // 把入库量改成 20 支 / 200kg（>= 已出库 5 / 50），剩余应重算为 15 / 150
        var updated = await service.UpdateBatchAsync(finished.Id, new UpdateEntrustedBatchRequest
        {
            MaterialForm = MaterialForm.Finished,
            StandardGrade = "S31603",
            Specification = "Φ108×6",
            ManufacturingStatus = DeliveryState.Bright,
            ProcessingBatchNo = "PB002",
            InitialQuantity = 20,
            InitialWeight = 200m,
            InboundDate = DateTime.Today
        });

        updated.InitialQuantity.Should().Be(20);
        updated.InitialWeight.Should().Be(200m);
        updated.RemainingQuantity.Should().Be(15);
        updated.RemainingWeight.Should().Be(150m);
        updated.StandardGrade.Should().Be("S31603");
        updated.Specification.Should().Be("Φ108×6");
        updated.ProcessingBatchNo.Should().Be("PB002");
        updated.ManufacturingStatus.Should().Be(DeliveryState.Bright);
    }

    [Fact]
    public async Task UpdateBatch_入库量小于已出库量_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });
        await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today
        });

        // 已出库 5 支，改成 3 支应被拒
        var act = () => service.UpdateBatchAsync(finished.Id, new UpdateEntrustedBatchRequest
        {
            MaterialForm = MaterialForm.Finished,
            ProcessingBatchNo = "PB001",
            InitialQuantity = 3,
            InitialWeight = 30m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task DeleteBatch_无出库记录_删除成功()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        await service.DeleteBatchAsync(raw.Id);

        (await ctx.EntrustedInventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteBatch_有出库记录_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });
        await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today
        });

        var act = () => service.DeleteBatchAsync(finished.Id);

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ==================== 入库类型 ====================

    [Fact]
    public async Task CreateRawInbound_入库类型固定为客户来料()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        dto.InboundType.Should().Be(EntrustedInboundType.Incoming);
    }

    [Fact]
    public async Task CreateFinishedInbound_入库类型缺省为本厂产检()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        dto.InboundType.Should().Be(EntrustedInboundType.Production);
    }

    [Fact]
    public async Task CreateFinishedInbound_可指定未加工转入类型()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var dto = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            InboundType = EntrustedInboundType.UnprocessedTransfer,
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 1,
            InitialWeight = 5m,
            InboundDate = DateTime.Today
        });

        dto.InboundType.Should().Be(EntrustedInboundType.UnprocessedTransfer);
    }

    [Fact]
    public async Task CreateFinishedInbound_指定其它类型_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var act = () => service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            InboundType = EntrustedInboundType.Other,
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 1,
            InitialWeight = 5m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*成品入库仅支持*");
    }

    [Fact]
    public async Task CreateFinishedInbound_指定客户来料_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var act = () => service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            InboundType = EntrustedInboundType.Incoming,
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 1,
            InitialWeight = 5m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*成品入库仅支持*");
    }

    // ==================== 出库类型（来料区：对外料投产 / 未加工转库） ====================

    [Fact]
    public async Task CreateRawIssueAsync_未加工转库_生成记录并扣减结余()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        await service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundType = EntrustedOutboundType.UnprocessedTransferOut,
            OutboundQuantity = 20,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });

        var batch = await ctx.EntrustedInventoryBatches.Where(s => s.Id == raw.Id).SingleAsync();
        batch.RemainingQuantity.Should().Be(80);
        batch.RemainingWeight.Should().Be(800m);

        var record = await ctx.EntrustedOutboundRecords.SingleAsync();
        record.OutboundType.Should().Be(EntrustedOutboundType.UnprocessedTransferOut);
    }

    [Fact]
    public async Task CreateRawIssueAsync_未加工退货_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        var act = () => service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundType = EntrustedOutboundType.RawReturn,
            OutboundQuantity = 1,
            OutboundWeight = 10m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*来料区出库仅支持*");
    }

    [Fact]
    public async Task CreateRawIssueAsync_指定交付加工品_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        var act = () => service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundType = EntrustedOutboundType.FinishedDeliver,
            OutboundQuantity = 1,
            OutboundWeight = 10m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*来料区出库仅支持*");
    }

    // ==================== 成品入库联动生产批次完成 ====================

    private static async Task<ProductionBatch> SeedProductionBatchAsync(
        AppDbContext ctx, string batchNo, bool hasWarehouse,
        string? processingOrderNo = "JG26112801-01")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = "非工单",
            SalesOrderNo = "SO-001",
            Salesman = "张三",
            MaterialName = "无缝管",
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "20#",
            Specification = "219×8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            TotalWeight = 1000m,
            ProductionRatio = 1,
            Status = BatchStatus.InProgress,
            ProcessingOrderNo = processingOrderNo
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();

        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batchNo,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            Warehouse = hasWarehouse ? 1 : null
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task CreateFinishedInboundBatch_批次含普通入库工段_置批次完成()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-WH", hasWarehouse: true);
        var service = CreateService(ctx);
        var inboundDate = new DateTime(2026, 11, 20);

        await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-WH",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = inboundDate
            }
        });

        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.Completed);
        reloaded.CurrentSectionName.Should().Be(SectionKeys.Warehouse);
        reloaded.CurrentExecDate.Should().Be(inboundDate);
        reloaded.NextSectionName.Should().Be("-");
        reloaded.RemainingWorkDays.Should().Be(0);
    }

    [Fact]
    public async Task CreateFinishedInboundBatch_入库规格与批次成品规格不符_不置完成()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-SPEC", hasWarehouse: true); // 批次成品规格 219×8
        var service = CreateService(ctx);

        // 次品料规格 89×5 入库：与批次成品规格不符，不得置完成
        await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-SPEC",
                MaterialForm = MaterialForm.Finished,
                Specification = "Φ89×5",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 20)
            }
        });

        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.InProgress);
        reloaded.CurrentSectionName.Should().NotBe(SectionKeys.Warehouse);
    }

    [Fact]
    public async Task CreateFinishedInboundBatch_半成品形态但规格匹配_置批次完成()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-FORM", hasWarehouse: true); // 批次成品规格 219×8
        var service = CreateService(ctx);

        // 2026-11-29：形态不作门槛，规格匹配即置完成（对外加工库成品区常录为半成品/余料形态）
        await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-FORM",
                MaterialForm = MaterialForm.SemiFinished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 20)
            }
        });

        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.Completed);
        reloaded.CurrentSectionName.Should().Be(SectionKeys.Warehouse);
    }

    [Fact]
    public async Task CreateFinishedInboundBatch_普通批次误录对外加工库台账_被拦截()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        // 无加工单号 = 普通批次：对外成品入库引用了普通生产批号 → 写入侧直接拦截（2026-11-29）
        var batch = await SeedProductionBatchAsync(ctx, "PB-NORMAL", hasWarehouse: true, processingOrderNo: null);
        var service = CreateService(ctx);

        var act = () => service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-NORMAL",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 20)
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不是对外加工批次*");
        (await ctx.EntrustedInventoryBatches.CountAsync()).Should().Be(0);
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.InProgress);
    }

    [Fact]
    public async Task CreateFinishedInboundBatch_批次无普通入库工段_允许入库且不改批次状态()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-PK", hasWarehouse: false);
        var service = CreateService(ctx);

        await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-PK",
                MaterialForm = MaterialForm.Finished,
                Specification = "Φ89×5",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = DateTime.Today
            }
        });

        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.InProgress);
    }

    [Fact]
    public async Task DeleteBatch_删除唯一成品入库_回退批次完成状态()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-DEL", hasWarehouse: true);

        // 模拟通用重算：把批次从「完成」退回「在产」（真实 RefreshBatchTrackingFieldsAsync 对本批次即此效果）
        var prMock = new Mock<IProductionRecordService>();
        prMock.Setup(s => s.RefreshBatchTrackingFieldsAsync(It.IsAny<int>()))
            .Returns<int>(async batchId =>
            {
                var b = await ctx.ProductionBatches.FirstAsync(x => x.Id == batchId);
                b.Status = BatchStatus.InProgress;
                b.CurrentSectionName = null;
                await ctx.SaveChangesAsync();
            });
        var service = CreateService(ctx, prMock.Object);

        var created = await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-DEL",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 20)
            }
        });

        (await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id))
            .Status.Should().Be(BatchStatus.Completed);

        await service.DeleteBatchAsync(created.Single().Id);

        prMock.Verify(s => s.RefreshBatchTrackingFieldsAsync(batch.Id), Times.Once);
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.InProgress);
        reloaded.CurrentSectionName.Should().NotBe(SectionKeys.Warehouse);
    }

    [Fact]
    public async Task DeleteBatch_剩余成品入库仍匹配_保持批次完成且不触发回退()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-KEEP", hasWarehouse: true);
        var prMock = new Mock<IProductionRecordService>();
        var service = CreateService(ctx, prMock.Object);

        var early = new DateTime(2026, 11, 18);
        var late = new DateTime(2026, 11, 20);
        var created = await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-KEEP",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = early
            },
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-KEEP",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = late
            }
        });

        var completed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        completed.Status.Should().Be(BatchStatus.Completed);
        completed.CurrentExecDate.Should().Be(late);

        // 删除最晚一条（仍剩 11-18 规格匹配的成品入库）：保持完成并刷新执行日期为剩余最晚匹配入库日
        await service.DeleteBatchAsync(created[1].Id);

        prMock.Verify(s => s.RefreshBatchTrackingFieldsAsync(It.IsAny<int>()), Times.Never);
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.Completed);
        reloaded.CurrentSectionName.Should().Be(SectionKeys.Warehouse);
        reloaded.CurrentExecDate.Should().Be(early);
    }

    [Fact]
    public async Task UpdateBatch_改规格致不再匹配_回退批次完成状态()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-UPD", hasWarehouse: true);

        var prMock = new Mock<IProductionRecordService>();
        prMock.Setup(s => s.RefreshBatchTrackingFieldsAsync(It.IsAny<int>()))
            .Returns<int>(async batchId =>
            {
                var b = await ctx.ProductionBatches.FirstAsync(x => x.Id == batchId);
                b.Status = BatchStatus.InProgress;
                b.CurrentSectionName = null;
                await ctx.SaveChangesAsync();
            });
        var service = CreateService(ctx, prMock.Object);

        var created = await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-UPD",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 20)
            }
        });
        (await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id))
            .Status.Should().Be(BatchStatus.Completed);

        // 改规格为 89×5：与批次成品规格不符 → 不再满足完成依据 → 回退
        await service.UpdateBatchAsync(created.Single().Id, new UpdateEntrustedBatchRequest
        {
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            ProcessingBatchNo = "PB-UPD",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = new DateTime(2026, 11, 20)
        });

        prMock.Verify(s => s.RefreshBatchTrackingFieldsAsync(batch.Id), Times.Once);
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.InProgress);
        reloaded.CurrentSectionName.Should().NotBe(SectionKeys.Warehouse);
    }

    [Fact]
    public async Task UpdateBatch_改入库日期仍匹配_保持完成并刷新执行日期()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-UPD2", hasWarehouse: true);
        var prMock = new Mock<IProductionRecordService>();
        var service = CreateService(ctx, prMock.Object);

        var created = await service.CreateFinishedInboundBatchAsync(new List<CreateEntrustedFinishedInboundRequest>
        {
            new()
            {
                OrderNo = "JG26112801",
                Sequence = 1,
                ProcessingBatchNo = "PB-UPD2",
                MaterialForm = MaterialForm.Finished,
                Specification = "219×8",
                InitialQuantity = 10,
                InitialWeight = 100m,
                InboundDate = new DateTime(2026, 11, 18)
            }
        });
        var completed = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        completed.Status.Should().Be(BatchStatus.Completed);
        completed.CurrentExecDate.Should().Be(new DateTime(2026, 11, 18));

        // 仅改入库日期（规格仍匹配）：保持完成并把执行日期刷新为新入库日
        await service.UpdateBatchAsync(created.Single().Id, new UpdateEntrustedBatchRequest
        {
            MaterialForm = MaterialForm.Finished,
            Specification = "219×8",
            ProcessingBatchNo = "PB-UPD2",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = new DateTime(2026, 11, 20)
        });

        prMock.Verify(s => s.RefreshBatchTrackingFieldsAsync(It.IsAny<int>()), Times.Never);
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.Status.Should().Be(BatchStatus.Completed);
        reloaded.CurrentSectionName.Should().Be(SectionKeys.Warehouse);
        reloaded.CurrentExecDate.Should().Be(new DateTime(2026, 11, 20));
    }

    // ==================== 出库记录更正 / 删除 ====================

    private static async Task<EntrustedInventoryDto> SeedFinishedWithDeliveryAsync(
        EntrustedInventoryService service,
        decimal deliverQty, decimal deliverWeight)
    {
        var finished = await service.CreateFinishedInboundAsync(new CreateEntrustedFinishedInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            ProcessingBatchNo = "PB001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 10,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });
        await service.CreateFinishedDeliveryAsync(new CreateEntrustedDeliveryRequest
        {
            EntrustedInventoryBatchId = finished.Id,
            OutboundQuantity = (int)deliverQty,
            OutboundWeight = deliverWeight,
            OutboundDate = DateTime.Today
        });
        return finished;
    }

    [Fact]
    public async Task UpdateOutbound_成品交付改小重量_按delta回补结余()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await SeedFinishedWithDeliveryAsync(service, deliverQty: 10, deliverWeight: 100m);
        var record = await ctx.EntrustedOutboundRecords.SingleAsync();

        // 改小到 50kg：结余 = 0 + 100 − 50 = 50
        await service.UpdateOutboundAsync(record.Id, new UpdateEntrustedOutboundRequest
        {
            OutboundQuantity = 5,
            OutboundWeight = 50m,
            OutboundDate = DateTime.Today,
            Remark = "更正"
        });

        var reloadedRecord = await ctx.EntrustedOutboundRecords.AsNoTracking().SingleAsync();
        reloadedRecord.OutboundQuantity.Should().Be(5);
        reloadedRecord.OutboundWeight.Should().Be(50m);
        reloadedRecord.Remark.Should().Be("更正");
        var remaining = await ctx.EntrustedInventoryBatches.Where(s => s.Id == finished.Id).Select(s => s.RemainingWeight).SingleAsync();
        remaining.Should().Be(50m);
    }

    [Fact]
    public async Task UpdateOutbound_超出结余_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var service = CreateService(ctx);

        await SeedFinishedWithDeliveryAsync(service, deliverQty: 5, deliverWeight: 50m);
        var record = await ctx.EntrustedOutboundRecords.SingleAsync();

        // 结余 50 + 原出库 50 = 可用 100；改到 150 超结余
        var act = () => service.UpdateOutboundAsync(record.Id, new UpdateEntrustedOutboundRequest
        {
            OutboundQuantity = 5,
            OutboundWeight = 150m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*超过台账结余*");
    }

    [Fact]
    public async Task DeleteOutbound_归还结余()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲", incomingWeight: 100m, incomingQty: 100, rate: 98m);
        var service = CreateService(ctx);

        var finished = await SeedFinishedWithDeliveryAsync(service, deliverQty: 10, deliverWeight: 100m);
        var record = await ctx.EntrustedOutboundRecords.SingleAsync();

        await service.DeleteOutboundAsync(record.Id);

        (await ctx.EntrustedOutboundRecords.CountAsync()).Should().Be(0);
        var remaining = await ctx.EntrustedInventoryBatches.Where(s => s.Id == finished.Id).Select(s => s.RemainingWeight).SingleAsync();
        remaining.Should().Be(100m);
    }

    [Fact]
    public async Task UpdateOutbound_已被生产批次投料引用_改量被拦截但可改备注()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-REF", hasWarehouse: false);
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });
        await service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundQuantity = 40,
            OutboundWeight = 400m,
            OutboundDate = DateTime.Today
        });
        var record = await ctx.EntrustedOutboundRecords.SingleAsync();

        // 生产批次整笔引用该出库记录
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = batch.Id,
            SourceType = BatchInputType.Warehouse,
            EntrustedInventoryBatchId = raw.Id,
            EntrustedOutboundRecordId = record.Id,
            InputQuantity = 40,
            InputWeight = 400m
        });
        await ctx.SaveChangesAsync();

        // 改量被拦截
        var act = () => service.UpdateOutboundAsync(record.Id, new UpdateEntrustedOutboundRequest
        {
            OutboundQuantity = 30,
            OutboundWeight = 300m,
            OutboundDate = DateTime.Today
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已被生产批次投料引用*");

        // 仅改备注（量不变）允许
        await service.UpdateOutboundAsync(record.Id, new UpdateEntrustedOutboundRequest
        {
            OutboundQuantity = 40,
            OutboundWeight = 400m,
            OutboundDate = DateTime.Today,
            Remark = "更正备注"
        });
        (await ctx.EntrustedOutboundRecords.AsNoTracking().SingleAsync()).Remark.Should().Be("更正备注");
    }

    [Fact]
    public async Task DeleteOutbound_已被生产批次投料引用_被拦截()
    {
        using var ctx = CreateDbContext();
        var customer = await SeedProcessingCustomerAsync(ctx);
        await SeedOrderLineAsync(ctx, customer.Id, "客户甲");
        var batch = await SeedProductionBatchAsync(ctx, "PB-REF", hasWarehouse: false);
        var service = CreateService(ctx);

        var raw = await service.CreateRawInboundAsync(new CreateEntrustedRawInboundRequest
        {
            OrderNo = "JG26112801",
            Sequence = 1,
            InitialQuantity = 100,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });
        await service.CreateRawIssueAsync(new CreateEntrustedRawIssueRequest
        {
            EntrustedInventoryBatchId = raw.Id,
            OutboundQuantity = 40,
            OutboundWeight = 400m,
            OutboundDate = DateTime.Today
        });
        var record = await ctx.EntrustedOutboundRecords.SingleAsync();

        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = batch.Id,
            SourceType = BatchInputType.Warehouse,
            EntrustedInventoryBatchId = raw.Id,
            EntrustedOutboundRecordId = record.Id,
            InputQuantity = 40,
            InputWeight = 400m
        });
        await ctx.SaveChangesAsync();

        var act = () => service.DeleteOutboundAsync(record.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已被生产批次投料引用*");
        (await ctx.EntrustedOutboundRecords.CountAsync()).Should().Be(1);
    }
}
