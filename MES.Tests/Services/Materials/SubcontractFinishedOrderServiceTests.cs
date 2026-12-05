using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Materials;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Services.Materials;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 委外制成品单服务测试：单号生成、校验、完成判定、回收聚合、CRUD 拒绝条件。
/// </summary>
public class SubcontractFinishedOrderServiceTests : TestBase
{
    private static SubcontractFinishedOrderService CreateService(AppDbContext ctx) => new(ctx);

    private async Task<SupplierProfile> SeedSupplierAsync(AppDbContext ctx, string name = "委外单位甲")
    {
        var entity = new SupplierProfile
        {
            SupplierCode = $"S{Guid.NewGuid():N}"[..10],
            SupplierFullName = $"{name}全称",
            SupplierName = name,
            IsActive = true,
        };
        ctx.SupplierProfiles.Add(entity);
        await ctx.SaveChangesAsync();
        return entity;
    }

    private static SubcontractFinishedOrder NewOrder(int supplierId, string orderNo,
        SubcontractOrderStatus status = SubcontractOrderStatus.Sent,
        decimal requiredRate = 96.5m, decimal outWeight = 1000m,
        DateTime? orderDate = null) => new()
    {
        OrderNo = orderNo,
        SupplierId = supplierId,
        SupplierName = "委外单位甲",
        OrderDate = orderDate ?? DateTime.Today,
        OutMaterialForm = MaterialForm.SemiFinished,
        OutSpecification = "Φ108×6",
        OutQuantity = 100,
        OutWeight = outWeight,
        TargetQuantity = 100,
        TargetWeight = outWeight,
        RequiredRecoveryRate = requiredRate,
        Status = status,
    };

    private static CreateSubcontractFinishedOrderRequest NewCreateRequest(int supplierId) => new()
    {
        SupplierId = supplierId,
        OrderDate = DateTime.Today,
        OutMaterialForm = MaterialForm.SemiFinished,
        OutPlantGrade = "304",
        OutSpecification = "Φ108×6",
        OutQuantity = 100,
        OutWeight = 1000m,
        TargetSpecification = "Φ89×5",
        TargetQuantity = 100,
        TargetWeight = 1000m,
        RequiredRecoveryRate = 96.5m,
        RequireRecoveryDate = DateTime.Today.AddDays(7),
    };

    private static async Task<OutboundRecord> SeedOutboundAsync(AppDbContext ctx, string orderNo, int qty, decimal weight)
    {
        var record = new OutboundRecord
        {
            OutboundType = OutboundType.SubcontractManufacturingOut,
            SourceOrderNo = orderNo,
            OutboundQuantity = qty,
            OutboundWeight = weight,
            OutboundDate = DateTime.Today,
        };
        ctx.OutboundRecords.Add(record);
        await ctx.SaveChangesAsync();
        return record;
    }

    private static async Task<InventoryBatch> SeedInboundBatchAsync(AppDbContext ctx, int warehouseId, string orderNo, int qty, decimal weight)
    {
        var batch = new InventoryBatch
        {
            InventoryBatchNo = $"IN{Guid.NewGuid():N}"[..12],
            WarehouseId = warehouseId,
            PlantGrade = "304",
            Specification = "Φ108×6",
            InboundSource = "SubcontractManufacturing",
            SourceName = "委外单位甲",
            InboundDate = DateTime.Today,
            InitialQuantity = qty,
            InitialWeight = weight,
            RemainingQuantity = qty,
            RemainingWeight = weight,
            MaterialForm = MaterialForm.SemiFinished,
            SourceOrderNo = orderNo,
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    // ========== 单号生成 ==========

    [Fact]
    public async Task CreateAsync_生成WZ单号_按当日最大序号递增()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var prefix = $"WZ{DateTime.Now:yyMMdd}";
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, $"{prefix}001"));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var dto = await service.CreateAsync(NewCreateRequest(supplier.Id));

        dto.OrderNo.Should().Be($"{prefix}002");
        dto.Status.Should().Be(SubcontractOrderStatus.Sent);
        dto.SupplierName.Should().Be("委外单位甲");
    }

    [Fact]
    public async Task CreateAsync_供应商不存在_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);

        var act = () => service.CreateAsync(NewCreateRequest(999));

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Theory]
    [InlineData("", 1000, 96.5)]
    [InlineData("Φ108×6", 0, 96.5)]
    [InlineData("Φ108×6", 1000, 0)]
    [InlineData("Φ108×6", 1000, 100.1)]
    public async Task CreateAsync_参数非法_抛业务异常(string spec, int weight, decimal rate)
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var service = CreateService(ctx);
        var request = NewCreateRequest(supplier.Id);
        request.OutSpecification = spec;
        request.OutWeight = weight;
        request.RequiredRecoveryRate = rate;

        var act = () => service.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ========== 完成判定 ==========

    [Fact]
    public async Task SyncRecoveryAsync_净回收重量达到要求回收率_判定完成()
    {
        using var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101001", requiredRate: 96.5m));
        await ctx.SaveChangesAsync();

        // 实发 1000kg × 96.5% = 965kg，回收 965kg 恰好达标
        await SeedOutboundAsync(ctx, "WZ260101001", 100, 1000m);
        await SeedInboundBatchAsync(ctx, wh.Id, "WZ260101001", 95, 965m);

        var service = CreateService(ctx);
        await service.SyncRecoveryAsync("WZ260101001");

        var entity = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        entity.Status.Should().Be(SubcontractOrderStatus.Completed);

        // 已回收量不落库，由查询期按入库批聚合
        var dto = await service.GetByIdAsync(entity.Id);
        dto.InQuantity.Should().Be(95);
        dto.InWeight.Should().Be(965m);
    }

    [Fact]
    public async Task SyncRecoveryAsync_回收重量不足_判定部分回收()
    {
        using var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101002", requiredRate: 96.5m));
        await ctx.SaveChangesAsync();

        await SeedOutboundAsync(ctx, "WZ260101002", 100, 1000m);
        await SeedInboundBatchAsync(ctx, wh.Id, "WZ260101002", 50, 500m);

        var service = CreateService(ctx);
        await service.SyncRecoveryAsync("WZ260101002");

        var entity = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        entity.Status.Should().Be(SubcontractOrderStatus.PartialReturned);
    }

    [Fact]
    public async Task SyncRecoveryAsync_无实发出库_保持已发出()
    {
        using var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101003"));
        await ctx.SaveChangesAsync();

        // 只有回收、没有实发出库 → 无法判定完成
        await SeedInboundBatchAsync(ctx, wh.Id, "WZ260101003", 10, 100m);

        var service = CreateService(ctx);
        await service.SyncRecoveryAsync("WZ260101003");

        var entity = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        entity.Status.Should().Be(SubcontractOrderStatus.Sent);
    }

    [Fact]
    public async Task SyncRecoveryAsync_单号不存在_静默返回()
    {
        using var ctx = CreateDbContext();
        var service = CreateService(ctx);

        var act = () => service.SyncRecoveryAsync("WZ260101999");

        await act.Should().NotThrowAsync();
    }

    // ========== 实发现算 ==========

    [Fact]
    public async Task GetByIdAsync_按出库记录现算实发支数与重量()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101004");
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        await SeedOutboundAsync(ctx, "WZ260101004", 40, 400m);
        await SeedOutboundAsync(ctx, "WZ260101004", 60, 600m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.ActualOutQuantity.Should().Be(100);
        dto.ActualOutWeight.Should().Be(1000m);
    }

    // ========== 计价（总价按实发量现算） ==========

    [Fact]
    public async Task TotalAmount_元每Kg_按实发重量计算()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101017");
        entity.PricingUnit = PricingUnit.PerKg;
        entity.UnitPrice = 12.3456m;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();
        await SeedOutboundAsync(ctx, "WZ260101017", 100, 1000m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.TotalAmount.Should().Be(12345.6m);
    }

    [Fact]
    public async Task TotalAmount_元每支_按实发支数计算()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101018");
        entity.PricingUnit = PricingUnit.PerPiece;
        entity.UnitPrice = 1.5m;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();
        await SeedOutboundAsync(ctx, "WZ260101018", 100, 1000m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.TotalAmount.Should().Be(150m);
    }

    [Fact]
    public async Task TotalAmount_元每米_无米数恒为空()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101019");
        entity.PricingUnit = PricingUnit.PerMeter;
        entity.UnitPrice = 8m;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();
        await SeedOutboundAsync(ctx, "WZ260101019", 100, 1000m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.TotalAmount.Should().BeNull();
    }

    [Fact]
    public async Task TotalAmount_未填单价_为空()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101020");
        entity.PricingUnit = PricingUnit.PerKg;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();
        await SeedOutboundAsync(ctx, "WZ260101020", 100, 1000m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.TotalAmount.Should().BeNull();
    }

    // ========== 更新/删除拒绝条件 ==========

    [Fact]
    public async Task UpdateAsync_已完成单_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101005", SubcontractOrderStatus.Completed);
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var act = () => service.UpdateAsync(entity.Id, new UpdateSubcontractFinishedOrderRequest
        {
            SupplierId = supplier.Id,
            OutMaterialForm = MaterialForm.SemiFinished,
            OutPlantGrade = "304",
            OutSpecification = "Φ108×6",
            OutQuantity = 100,
            OutWeight = 1000m,
            TargetSpecification = "Φ89×5",
            TargetQuantity = 100,
            TargetWeight = 1000m,
            RequiredRecoveryRate = 96.5m,
            RequireRecoveryDate = DateTime.Today.AddDays(7),
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task DeleteAsync_已完成单_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101006", SubcontractOrderStatus.Completed);
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var act = () => service.DeleteAsync(entity.Id);

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task DeleteAsync_已有出入库记录引用_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101007");
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();
        await SeedOutboundAsync(ctx, "WZ260101007", 10, 100m);

        var service = CreateService(ctx);
        var act = () => service.DeleteAsync(entity.Id);

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task DeleteAsync_无引用_删除成功()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101008");
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        await service.DeleteAsync(entity.Id);

        (await ctx.SubcontractFinishedOrders.AsNoTracking().CountAsync()).Should().Be(0);
    }

    // ========== 查询 ==========

    [Fact]
    public async Task GetPagedAsync_关键字与日期筛选生效()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101009",
            orderDate: new DateTime(2026, 1, 1)));
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260201001",
            orderDate: new DateTime(2026, 2, 1)));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var result = await service.GetPagedAsync(new SubcontractFinishedOrderQueryParams
        {
            Keyword = "2602",
            DateFrom = new DateTime(2026, 2, 1),
            DateTo = new DateTime(2026, 2, 28),
            PageSize = 20,
        });

        result.TotalCount.Should().Be(1);
        result.Items.Single().OrderNo.Should().Be("WZ260201001");
    }

    [Fact]
    public async Task GetPagedAsync_状态筛选_按英文枚举名()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101010", SubcontractOrderStatus.Completed));
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101011", SubcontractOrderStatus.Sent));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var result = await service.GetPagedAsync(new SubcontractFinishedOrderQueryParams
        {
            Status = nameof(SubcontractOrderStatus.Completed),
            PageSize = 20,
        });

        result.TotalCount.Should().Be(1);
        result.Items.Single().OrderNo.Should().Be("WZ260101010");
    }

    // ========== 补充字段（关联工单/制造状态/回收目标/强制完成） ==========

    [Fact]
    public async Task CreateAsync_补充字段正确落库并回读()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var request = NewCreateRequest(supplier.Id);
        request.WorkOrderNo = "D26Z7109001:1";
        request.OutManufacturingStatus = DeliveryState.Bright;
        request.OutManufacturingStatusAppendix = "U型管";
        request.TargetSpecification = "Φ89×5";
        request.TargetManufacturingStatus = DeliveryState.Hard;
        request.TargetManufacturingStatusAppendix = "盘管";

        var service = CreateService(ctx);
        var dto = await service.CreateAsync(request);

        dto.WorkOrderNo.Should().Be("D26Z7109001:1");
        dto.OutManufacturingStatus.Should().Be(DeliveryState.Bright);
        dto.OutManufacturingStatusAppendix.Should().Be("U型管");
        dto.TargetSpecification.Should().Be("Φ89×5");
        dto.TargetManufacturingStatus.Should().Be(DeliveryState.Hard);
        dto.TargetManufacturingStatusAppendix.Should().Be("盘管");
        dto.IsForceCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task SyncRecoveryAsync_强制完成_无需回收即判定完成()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101013");
        entity.IsForceCompleted = true;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        await service.SyncRecoveryAsync("WZ260101013");

        var saved = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        saved.Status.Should().Be(SubcontractOrderStatus.Completed);
    }

    [Fact]
    public async Task UpdateAsync_强制完成单_允许取消强制完成并回退状态()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101014", SubcontractOrderStatus.Completed);
        entity.IsForceCompleted = true;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var dto = await service.UpdateAsync(entity.Id, new UpdateSubcontractFinishedOrderRequest
        {
            SupplierId = supplier.Id,
            OutMaterialForm = MaterialForm.SemiFinished,
            OutPlantGrade = "304",
            OutSpecification = "Φ108×6",
            OutQuantity = 100,
            OutWeight = 1000m,
            TargetSpecification = "Φ89×5",
            TargetQuantity = 100,
            TargetWeight = 1000m,
            RequiredRecoveryRate = 96.5m,
            RequireRecoveryDate = DateTime.Today.AddDays(7),
            IsForceCompleted = false,
        });

        dto.IsForceCompleted.Should().BeFalse();
        var saved = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        // 无实发出库/回收，取消强制后回退为「已发出」
        saved.Status.Should().Be(SubcontractOrderStatus.Sent);
    }

    [Fact]
    public async Task GetPagedAsync_关键字命中关联工单号()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var hit = NewOrder(supplier.Id, "WZ260101015");
        hit.WorkOrderNo = "D26Z7109001:1";
        var miss = NewOrder(supplier.Id, "WZ260101016");
        miss.WorkOrderNo = "D26Z7999999:9";
        ctx.SubcontractFinishedOrders.AddRange(hit, miss);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);
        var result = await service.GetPagedAsync(new SubcontractFinishedOrderQueryParams
        {
            Keyword = "D26Z7109",
            PageSize = 20,
        });

        result.TotalCount.Should().Be(1);
        result.Items.Single().OrderNo.Should().Be("WZ260101015");
    }

    [Fact]
    public async Task GetPagedAsync_关联工单_回填所属订单号供进度树链接()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var order = NewOrder(supplier.Id, "WZ260101023");
        order.WorkOrderNo = "D26Z0001:1";
        ctx.SubcontractFinishedOrders.Add(order);
        await SeedWorkOrderAsync(ctx, "D26Z0001:1", "Φ108×6");

        var service = CreateService(ctx);
        var dto = (await service.GetPagedAsync(new SubcontractFinishedOrderQueryParams { PageSize = 20 }))
            .Items.Should().ContainSingle().Subject;

        dto.SalesOrderNo.Should().Be("SO-D26Z0001:1");
    }

    [Fact]
    public async Task ExistsByOrderNoAsync_命中与空值()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101012"));
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx);

        (await service.ExistsByOrderNoAsync("WZ260101012")).Should().BeTrue();
        (await service.ExistsByOrderNoAsync("WZ260101999")).Should().BeFalse();
        (await service.ExistsByOrderNoAsync("")).Should().BeFalse();
    }

    // ========== 目标支数/重量必填 + 回收两档 ==========

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(100, 0)]
    public async Task CreateAsync_目标支数或目标重量非法_抛业务异常(int targetQty, int targetWeight)
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        var service = CreateService(ctx);
        var request = NewCreateRequest(supplier.Id);
        request.TargetQuantity = targetQty;
        request.TargetWeight = targetWeight;

        var act = () => service.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task GetByIdAsync_回收批按仓库拆两档_目标品与非目标品()
    {
        using var ctx = CreateDbContext();
        var targetWh = await SeedWarehouseAsync(ctx, "外来成品待检区", WarehouseCodes.ExternalFinished);
        var normalWh = await SeedWarehouseAsync(ctx, "测试仓库", "WH001");
        var supplier = await SeedSupplierAsync(ctx);
        var entity = NewOrder(supplier.Id, "WZ260101021");
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        // 目标品：外来成品待检区；非目标品：普通仓库
        await SeedInboundBatchAsync(ctx, targetWh.Id, "WZ260101021", 60, 600m);
        await SeedInboundBatchAsync(ctx, normalWh.Id, "WZ260101021", 35, 365m);

        var service = CreateService(ctx);
        var dto = await service.GetByIdAsync(entity.Id);

        dto.TargetInQuantity.Should().Be(60);
        dto.TargetInWeight.Should().Be(600m);
        dto.NonTargetInQuantity.Should().Be(35);
        dto.NonTargetInWeight.Should().Be(365m);
        dto.InQuantity.Should().Be(95);
        dto.InWeight.Should().Be(965m);
    }

    [Fact]
    public async Task SyncRecoveryAsync_两档合计达到回收率_判定完成()
    {
        using var ctx = CreateDbContext();
        var targetWh = await SeedWarehouseAsync(ctx, "外来成品待检区", WarehouseCodes.ExternalFinished);
        var normalWh = await SeedWarehouseAsync(ctx, "测试仓库", "WH001");
        var supplier = await SeedSupplierAsync(ctx);
        ctx.SubcontractFinishedOrders.Add(NewOrder(supplier.Id, "WZ260101022", requiredRate: 96.5m));
        await ctx.SaveChangesAsync();

        // 实发 1000kg × 96.5% = 965kg；两档合计 600 + 365 = 965kg 恰好达标
        await SeedOutboundAsync(ctx, "WZ260101022", 100, 1000m);
        await SeedInboundBatchAsync(ctx, targetWh.Id, "WZ260101022", 60, 600m);
        await SeedInboundBatchAsync(ctx, normalWh.Id, "WZ260101022", 35, 365m);

        var service = CreateService(ctx);
        await service.SyncRecoveryAsync("WZ260101022");

        var entity = await ctx.SubcontractFinishedOrders.AsNoTracking().SingleAsync();
        entity.Status.Should().Be(SubcontractOrderStatus.Completed);
    }

    // ========== 目标形态 / 委外制成类（纯计算，不落库） ==========

    private static async Task<MES.Data.Entities.WorkOrder.WorkOrder> SeedWorkOrderAsync(
        AppDbContext ctx, string workOrderNo, string specification)
    {
        var wo = new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = $"SO-{workOrderNo}",
            OrderItemIds = "1",
            RowVersion = new byte[8],
            SignDate = DateTime.Today,
            Salesman = "测试",
            DeliveryDate = DateTime.Today.AddMonths(1),
            StandardCode = "GB-TEST",
            PlantGrade = "304",
            Specification = specification,
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();
        return wo;
    }

    [Fact]
    public async Task GetByIdAsync_目标规格等于工单规格_目标形态成品()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        await SeedWorkOrderAsync(ctx, "D26Z0001:1", "Φ108×6");

        var entity = NewOrder(supplier.Id, "WZ260101031");
        entity.WorkOrderNo = "D26Z0001:1";
        entity.TargetSpecification = "108*6";   // 符号不同、数值序列相同
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.TargetForm.Should().Be("成品");
    }

    [Fact]
    public async Task GetByIdAsync_目标规格不等于工单规格_目标形态半成品()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        await SeedWorkOrderAsync(ctx, "D26Z0001:2", "Φ108×6");

        var entity = NewOrder(supplier.Id, "WZ260101032");
        entity.WorkOrderNo = "D26Z0001:2";
        entity.TargetSpecification = "Φ89×5";
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.TargetForm.Should().Be("半成品");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(WorkOrderNoSentinel.NotWorkOrder)]
    [InlineData("D26Z9999:9")]   // 工单不存在
    public async Task GetByIdAsync_无有效工单_目标形态短横线(string? workOrderNo)
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);

        var entity = NewOrder(supplier.Id, "WZ260101033");
        entity.WorkOrderNo = workOrderNo;
        entity.TargetSpecification = "Φ108×6";
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.TargetForm.Should().Be("-");
    }

    [Fact]
    public async Task GetByIdAsync_工单规格为空_目标形态短横线()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);
        await SeedWorkOrderAsync(ctx, "D26Z0001:3", "");

        var entity = NewOrder(supplier.Id, "WZ260101034");
        entity.WorkOrderNo = "D26Z0001:3";
        entity.TargetSpecification = "Φ108×6";
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.TargetForm.Should().Be("-");
    }

    [Fact]
    public async Task GetByIdAsync_目标规格等于发出规格_委外制成类检验侧()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);

        var entity = NewOrder(supplier.Id, "WZ260101035");
        entity.OutSpecification = "Φ108×6";
        entity.TargetSpecification = "108×6";
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.MadeCategory.Should().Be("检验侧");
    }

    [Fact]
    public async Task GetByIdAsync_目标规格不等于发出规格_委外制成类生产侧()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);

        var entity = NewOrder(supplier.Id, "WZ260101036");
        entity.OutSpecification = "Φ108×6";
        entity.TargetSpecification = "Φ89×5";
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.MadeCategory.Should().Be("生产侧");
    }

    [Fact]
    public async Task GetByIdAsync_目标规格为空_委外制成类短横线()
    {
        using var ctx = CreateDbContext();
        var supplier = await SeedSupplierAsync(ctx);

        var entity = NewOrder(supplier.Id, "WZ260101037");
        entity.TargetSpecification = null;
        ctx.SubcontractFinishedOrders.Add(entity);
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetByIdAsync(entity.Id);

        dto.MadeCategory.Should().Be("-");
    }
}
