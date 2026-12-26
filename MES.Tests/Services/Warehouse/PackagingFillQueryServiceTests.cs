using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using MES.Services.Warehouse;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 仓储侧成品包装候选查询：按目标仓库过滤入库向（一包一库）。
/// </summary>
public class PackagingFillQueryServiceTests : TestBase
{
    private static async Task SeedAsync(AppDbContext ctx)
    {
        ctx.FinishedPackagingRecords.AddRange(
            new FinishedPackagingRecord
            {
                PackagingNo = "P260101-001",
                PackagingDate = new DateTime(2026, 1, 1),
                ProductionBatchNo = "PB-1",
                PackagingDestination = PackagingDestination.FinishedGoods,
                Weight = 1000m
            },
            new FinishedPackagingRecord
            {
                PackagingNo = "P260101-002",
                PackagingDate = new DateTime(2026, 1, 1),
                ProductionBatchNo = "PB-2",
                PackagingDestination = PackagingDestination.FinishedStock,
                Weight = 900m
            });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetOptionsAsync_订单成品区_只返回成品库去向()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx);

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        options.Select(o => o.PackagingNo).Should().BeEquivalentTo("P260101-001");
    }

    [Fact]
    public async Task GetOptionsAsync_备料成品区_只返回备料库去向()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx);

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedStock);

        options.Select(o => o.PackagingNo).Should().BeEquivalentTo("P260101-002");
    }

    [Fact]
    public async Task GetOptionsAsync_非成品库_不按去向过滤()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx);

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.Raw);

        options.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetOptionsAsync_范围尺包装_带出MinMax长度()
    {
        var ctx = CreateDbContext();
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261227-001",
            PackagingDate = new DateTime(2026, 12, 27),
            ProductionBatchNo = "PB-RANGE",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Quantity = 10,
            Weight = 500m,
            LengthStatus = "Range",
            MinLength = 7000m,
            MaxLength = 9000m
        });
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        var opt = options.Single(o => o.PackagingNo == "P261227-001");
        opt.LengthStatus.Should().Be("Range");
        opt.MinLength.Should().Be(7000m);
        opt.MaxLength.Should().Be(9000m);
    }

    // ========== 明细 / 已入库 / 剩余量（2026-11-19） ==========

    private static InventoryBatch NewInboundBatch(string packagingNo, int quantity, decimal weight,
        decimal? length = null) => new()
        {
            InventoryBatchNo = $"CK-{packagingNo}-{quantity}-{weight}",
            WarehouseId = 1,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceName = "测试",
            PackagingNo = packagingNo,
            MinLength = length,
            MaxLength = length,
            InitialQuantity = quantity,
            InitialWeight = weight
        };

    [Fact]
    public async Task GetOptionsAsync_定尺包装_带出明细并按长度计算剩余量()
    {
        var ctx = CreateDbContext();
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261102-001",
            PackagingDate = new DateTime(2026, 11, 2),
            ProductionBatchNo = "PB-FIX",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Quantity = 5,
            Weight = 500m,
            LengthStatus = "Fixed",
            CutLines = new List<FinishedPackagingCutLine>
            {
                new() { SequenceNumber = 1, Length = 6000m, Quantity = 3, Weight = 300m },
                new() { SequenceNumber = 2, Length = 9000m, Quantity = 2, Weight = 200m }
            }
        });
        // 6000mm 已入 1 支 / 100kg
        ctx.InventoryBatches.Add(NewInboundBatch("P261102-001", 1, 100m, 6000m));
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        var opt = options.Single(o => o.PackagingNo == "P261102-001");
        opt.CutLines.Should().HaveCount(2);

        var line6 = opt.CutLines.Single(l => l.Length == 6000m);
        line6.Quantity.Should().Be(3);
        line6.InboundQuantity.Should().Be(1);
        line6.InboundWeight.Should().Be(100m);
        line6.RemainingQuantity.Should().Be(2);
        line6.RemainingWeight.Should().Be(200m);

        var line9 = opt.CutLines.Single(l => l.Length == 9000m);
        line9.InboundQuantity.Should().Be(0);
        line9.RemainingQuantity.Should().Be(2);

        opt.RemainingQuantity.Should().Be(4);
        opt.RemainingWeight.Should().Be(400m);
    }

    [Fact]
    public async Task GetOptionsAsync_整包入完的包装_不再返回()
    {
        var ctx = CreateDbContext();
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261103-001",
            PackagingDate = new DateTime(2026, 11, 3),
            ProductionBatchNo = "PB-DONE",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Quantity = 2,
            Weight = 200m
        });
        ctx.InventoryBatches.Add(NewInboundBatch("P261103-001", 2, 200m));
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        options.Should().BeEmpty();
    }

    // ========== 来料单位 / 生产类型 / 工单号快照（2026-11-19） ==========

    [Fact]
    public async Task GetOptionsAsync_带出生产批次来料单位与生产类型_工单号读归属工单()
    {
        var ctx = CreateDbContext();
        ctx.ProductionBatches.Add(new ProductionBatch
        {
            ProductionBatchNo = "PB-SNAP",
            SourceName = "来料单位A",
            ProductionType = ProductionType.InProcess.ToString(),
            WorkOrderNo = "WO-生产工单",
            SalesOrderNo = "SO-批次最新值",
            // 其余必填列（本用例不关心取值）
            Salesman = "-",
            MaterialName = "-",
            SettlementMethod = "-",
            StandardCode = "-",
            DeliveryState = "-",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "-",
            TechnicalRequirements = "-"
        });
        // 归属工单（借料目标工单）：工单号取它，而非生产批次的工单号
        ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "WO-归属工单",
            SalesOrderNo = "SO-归属工单",
            OrderItemIds = "1",
            Status = MES.Core.Enums.WorkOrderStatus.Confirmed,
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            Salesman = "-",
            PipeManufacturingType = MES.Core.Enums.PipeManufacturingType.SeamlessPipe,
            SettlementMethod = MES.Core.Enums.SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            DeliveryState = MES.Core.Enums.DeliveryState.SolutionAnnealedAndPickled,
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = MES.Core.Enums.LengthStatus.Fixed,
            TotalQuantity = 10,
            TotalMeters = 60,
            TotalWeight = 500m,
            TotalItemCount = 1
        });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261105-001",
            PackagingDate = new DateTime(2026, 11, 5),
            ProductionBatchNo = "PB-SNAP",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Weight = 500m,
            // 归属工单（借料时与生产工单不同）
            WorkOrderNo = "WO-归属工单"
        });
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        var opt = options.Single(o => o.PackagingNo == "P261105-001");
        opt.SourceName.Should().Be("来料单位A");
        opt.ProductionType.Should().Be(ProductionType.InProcess.ToString());
        opt.WorkOrderNo.Should().Be("WO-归属工单");
    }

    [Fact]
    public async Task GetOptionsAsync_对外库_只返回对外去向往且按台账汇总已入库()
    {
        var ctx = CreateDbContext();
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261120-001",
            PackagingDate = new DateTime(2026, 11, 20),
            ProductionBatchNo = "PB-JG",
            PackagingDestination = PackagingDestination.EntrustedFinished,
            Quantity = 10,
            Weight = 1000m
        });
        // 对外加工成品台账：整包入 4 支 / 400kg
        ctx.EntrustedInventoryBatches.Add(new EntrustedInventoryBatch
        {
            EntrustedBatchNo = "DW-0001",
            Stage = EntrustedInventoryStage.Finished,
            OrderNo = "JG26112001",
            Sequence = 1,
            CustomerId = 1,
            PackagingNo = "P261120-001",
            MaterialForm = MaterialForm.Finished,
            Specification = "Φ89×5",
            InitialQuantity = 4,
            InitialWeight = 400m,
            RemainingQuantity = 4,
            RemainingWeight = 400m,
            InboundDate = new DateTime(2026, 11, 20)
        });
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(destination: PackagingDestination.EntrustedFinished);

        var opt = options.Single();
        opt.PackagingNo.Should().Be("P261120-001");
        opt.CutLines.Should().BeEmpty();
        opt.InboundQuantity.Should().Be(4);
        opt.InboundWeight.Should().Be(400m);
        opt.RemainingQuantity.Should().Be(6);
        opt.RemainingWeight.Should().Be(600m);
    }

    [Fact]
    public async Task GetOptionsAsync_非定尺包装部分入库_返回剩余量()
    {
        var ctx = CreateDbContext();
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261104-001",
            PackagingDate = new DateTime(2026, 11, 4),
            ProductionBatchNo = "PB-LOOSE",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Quantity = 10,
            Weight = 1000m
        });
        ctx.InventoryBatches.Add(NewInboundBatch("P261104-001", 4, 400m));
        await ctx.SaveChangesAsync();

        var options = await new PackagingFillQueryService(ctx)
            .GetOptionsAsync(warehouseCode: WarehouseCodes.FinishedGoods);

        var opt = options.Single(o => o.PackagingNo == "P261104-001");
        opt.CutLines.Should().BeEmpty();
        opt.InboundQuantity.Should().Be(4);
        opt.InboundWeight.Should().Be(400m);
        opt.RemainingQuantity.Should().Be(6);
        opt.RemainingWeight.Should().Be(600m);
    }
}
