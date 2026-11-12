using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Services.Warehouse;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests;

/// <summary>
/// 出库写服务测试：退货出库（ReturnOut）新增/删除后须重算来源单（采购到货、委外回收）数量与状态。
/// </summary>
public class OutboundWriteServiceTests : TestBase
{
    private static OutboundWriteService CreateService(AppDbContext ctx)
    {
        var configMock = new Mock<IConfigParameterService>();
        var woExecMock = new Mock<IWorkOrderExecutionService>();
        woExecMock.Setup(x => x.RefreshByWorkOrderNosAsync(It.IsAny<List<string>>()))
            .Returns(Task.CompletedTask);

        var sync = new InventorySyncService(ctx, configMock.Object, woExecMock.Object,
            new Mock<ILogger<InventorySyncService>>().Object, new MemoryCache(new MemoryCacheOptions()));

        return new OutboundWriteService(ctx, woExecMock.Object,
            new Mock<ILogger<OutboundWriteService>>().Object, sync);
    }

    private static async Task<(PurchaseOrder Order, InventoryBatch Batch)> SeedPurchaseAndBatchAsync(AppDbContext ctx)
    {
        // 采购单到货字段刻意留 0（模拟存量/陈旧快照），只有触发同步后才会被回写，用于证明触发有效
        var order = new PurchaseOrder
        {
            OrderNo = "CG_RET001",
            SupplierId = 1,
            SupplierName = "测试供应商",
            OrderDate = DateTime.Today,
            Status = PurchaseOrderStatus.Open,
            MaterialCategory = "RoughTube",
            PlantGrade = "20#",
            Specification = "219*8",
            Quantity = 100,
            Weight = 1000m,
            RequiredDate = DateTime.Today.AddDays(30),
            ReceivedQuantity = 0,
            ReceivedWeight = 0m
        };
        ctx.PurchaseOrders.Add(order);

        var batch = new InventoryBatch
        {
            InventoryBatchNo = "INB_RET001",
            InboundSource = InboundSource.Purchase.ToString(),
            SourceName = "测试供应商",
            SourceOrderNo = order.OrderNo,
            MaterialType = "RoughTube",
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(batch);

        await ctx.SaveChangesAsync();
        return (order, batch);
    }

    [Fact]
    public async Task OutboundAsync_退货出库_触发来源单到货重算()
    {
        var ctx = CreateDbContext();
        var (order, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = batch.InventoryBatchNo,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(10);
        updated.ReceivedWeight.Should().Be(1000m);
        updated.Status.Should().Be(PurchaseOrderStatus.Partial);
    }

    [Fact]
    public async Task HardDeleteOutboundRecordAsync_退货出库_按原入库号反查来源单重算()
    {
        // 退货出库记录自身的 SourceOrderNo 为空（UI 常态），必须按「退货-原入库号」反查来源单
        var ctx = CreateDbContext();
        var (order, batch) = await SeedPurchaseAndBatchAsync(ctx);

        var record = new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = batch.InventoryBatchNo,
            SourceOrderNo = null,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        };
        ctx.OutboundRecords.Add(record);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.HardDeleteOutboundRecordAsync(record.Id);

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(10);
        updated.ReceivedWeight.Should().Be(1000m);
    }
}
