using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 成品包装服务测试（一条记录 = 一包）：附加批次合并、定尺族子表驱动支数米数与校验、
/// 批量创建行号前缀、更新时子表整体替换、生产批号带出（定尺长度→项次候选）。
/// </summary>
public class FinishedPackagingServiceTests : TestBase
{
    private static FinishedPackagingService CreateService(AppDbContext ctx)
        => CreateService(ctx, CreateStorageMock().Object);

    private static FinishedPackagingService CreateService(AppDbContext ctx, IAttachmentStorage storage)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()), storage, Mock.Of<IProductionRecordService>());

    private static FinishedPackagingService CreateService(AppDbContext ctx, IOperationLogService operationLogService)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()), CreateStorageMock().Object,
            Mock.Of<IProductionRecordService>(), operationLogService: operationLogService);

    private static FinishedPackagingService CreateService(
        AppDbContext ctx, IProductionRecordService productionRecordService)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()), CreateStorageMock().Object, productionRecordService);

    private static FinishedPackagingService CreateService(AppDbContext ctx, INumberingRuleConfigService numberingRuleService)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()), CreateStorageMock().Object,
            Mock.Of<IProductionRecordService>(), numberingRuleService: numberingRuleService);

    private static FinishedPackagingService CreateService(AppDbContext ctx, IConfigParameterService configService)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()), CreateStorageMock().Object,
            Mock.Of<IProductionRecordService>(), configService: configService);

    private static IConfigParameterService CreateConfigService(Dictionary<string, decimal> map)
    {
        var mock = new Mock<IConfigParameterService>();
        mock.Setup(s => s.GetConfigMapAsync(It.IsAny<string>())).ReturnsAsync(map);
        return mock.Object;
    }

    private static void SeedPackagingRule(AppDbContext ctx, string prefix, int seqDigits)
    {
        ctx.NumberingRuleConfigs.Add(new MES.Data.Entities.Configuration.NumberingRuleConfig
        {
            RuleKey = NumberingRuleKeys.Packaging,
            DisplayName = "成品包装编号",
            Prefix = prefix,
            DateFormat = "yyMMdd",
            PrefixDateSeparator = "",
            SeqSeparator = "-",
            SeqDigits = seqDigits,
            DisplayOrder = 13,
        });
        ctx.SaveChanges();
    }

    /// <summary>附件存储 mock：上限 5MB、落盘返回固定文件名</summary>
    private static Mock<IAttachmentStorage> CreateStorageMock()
    {
        var storage = new Mock<IAttachmentStorage>();
        storage.SetupGet(s => s.MaxFileSizeBytes).Returns(5 * 1024 * 1024);
        storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored.png");
        return storage;
    }

    private static UpdateFinishedPackagingRequest NewRequest(string batchNo = "PB-1",
        string? lengthStatus = null, string? additionalBatchNos = null, int? quantity = null)
        => new()
        {
            PackagingDate = new DateTime(2026, 11, 15),
            Shift = ShiftType.DayShift,
            Operator = "张三",
            ProductionBatchNo = batchNo,
            HeatNo = "H-001",
            AdditionalBatchNos = additionalBatchNos,
            Quantity = quantity,
            Weight = 1200m,
            PackageRemark = "测试包装",
            LengthStatus = lengthStatus,
            Meters = 30m,
            TheoreticalWeight = 1180m
        };

    private static CreateFinishedPackagingCutLineRequest CutLine(decimal length, int quantity)
        => new() { Length = length, Quantity = quantity };

    // ========== CreateAsync：附加批次合并 ==========

    [Fact]
    public async Task CreateAsync_非定尺_附加批次剔除主批号且忽略大小写去重()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest("PB-1", additionalBatchNos: "PB-1；pb-2；PB-1;PB-2, PB-3");

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.AdditionalBatchNos.Should().Be("pb-2；PB-3");
        dto.Quantity.Should().BeNull();
        dto.CutLines.Should().BeEmpty();
        dto.CutLineCount.Should().Be(0);
    }

    [Fact]
    public async Task CreateAsync_非定尺_无附加批次时为空()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-9", LengthStatus.NonFixed);

        var dto = await CreateService(ctx).CreateAsync(NewRequest("PB-9"));

        dto.AdditionalBatchNos.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_附加批次仅填主批号_存空()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-9", LengthStatus.NonFixed);

        var dto = await CreateService(ctx).CreateAsync(NewRequest("PB-9", additionalBatchNos: "pb-9"));

        dto.AdditionalBatchNos.Should().BeNull();
    }

    // ========== CreateAsync：入库向（一包一去向） ==========

    [Fact]
    public async Task CreateAsync_备料批次_强制备料库且不关联工单订单与标准()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, manufacturingItem: OrderMatch.Stock);
        // 工单侧有意给标准牌号 / 产品标准：备料库去向必须一律丢弃
        ctx.WorkOrders.Add(new WorkOrder
        {
            WorkOrderNo = "WO-DEFAULT",
            SalesOrderNo = "SO-DEFAULT",
            OrderItemIds = "1",
            Salesman = "张三",
            StandardGrade = "标准牌号A",
            StandardCode = "GB/T 14976",
            PlantGrade = "工厂牌号B",
            Specification = "219×8"
        });
        await ctx.SaveChangesAsync();

        // 请求刻意传「成品库」：制造物品=备料 → 一律强制备料库
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedGoods;

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedStock);
        dto.WorkOrderNo.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_备料批次_主表快照不落工单订单号()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed, manufacturingItem: OrderMatch.Stock,
            workOrderNo: "WO-STOCK", salesOrderNo: "SO-STOCK");
        var request = NewRequest("PB-1", lengthStatus: LengthStatus.Fixed.ToString(), quantity: 3);
        request.CutLines.Add(CutLine(6000, 3));

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedStock);
        // 备料成品不属于某个工单：主表快照恒为空
        dto.WorkOrderNo.Should().BeNull();
        dto.CutLines.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAsync_成品库_归属工单落生产批次工单()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, workOrderNo: "WO-REAL");
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedGoods;

        var dto = await CreateService(ctx).CreateAsync(request);

        // 成品库归属工单恒等于生产批次工单，不采信请求值（禁止借料）
        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedGoods);
        dto.WorkOrderNo.Should().Be("WO-REAL");
    }

    [Fact]
    public async Task CreateAsync_对外加工批次_强制对外库且不落工单与附加批次()
    {
        var ctx = CreateDbContext();
        // 对外加工批次：加工单号非空（WorkOrderNo 为「非工单」哨兵）
        await SeedBatchAsync(ctx, "PB-JG", LengthStatus.NonFixed,
            workOrderNo: WorkOrderNoSentinel.NotWorkOrder, processingOrderNo: "JG26112701-01");
        var request = NewRequest("PB-JG", additionalBatchNos: "PB-OTHER");
        // 请求刻意传「成品库」：对外加工批次一律强制对外库
        request.PackagingDestination = PackagingDestination.FinishedGoods;

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.EntrustedFinished);
        // 对外库归属工单恒为空（同备料库口径），附加批次也丢弃
        dto.WorkOrderNo.Should().BeNull();
        dto.AdditionalBatchNos.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_对外加工批次_带定尺明细抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-JG", LengthStatus.Fixed,
            workOrderNo: WorkOrderNoSentinel.NotWorkOrder, processingOrderNo: "JG26112701-01");
        var request = NewRequest("PB-JG", lengthStatus: LengthStatus.Fixed.ToString(), quantity: 3);
        request.CutLines.Add(CutLine(6000, 3));

        var act = () => CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*对外库*整包*");
    }

    [Fact]
    public async Task GetBatchFillAsync_对外加工批次_去向为对外库且无定尺长度候选()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-JG", LengthStatus.Fixed,
            workOrderNo: WorkOrderNoSentinel.NotWorkOrder, processingOrderNo: "JG26112701-01");

        var dto = (await CreateService(ctx).GetBatchFillAsync("PB-JG"))!;

        dto.PackagingDestination.Should().Be(PackagingDestination.EntrustedFinished);
        dto.WorkOrderNo.Should().BeNull();
        dto.LengthOptions.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_批次无正式工单_请求成品库也强制备料库()
    {
        var ctx = CreateDbContext();
        // 哨兵「非工单」= 未关联正式工单 → 只能作为多余料入备料库
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, workOrderNo: WorkOrderNoSentinel.NotWorkOrder);
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedGoods;

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedStock);
        dto.WorkOrderNo.Should().BeNull();
    }

    // ========== CreateAsync：落库快照字段（工厂牌号/名义规格/实际规格/制造状态/制态附录） ==========

    [Fact]
    public async Task CreateAsync_备料库_快照字段可手改()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, manufacturingItem: OrderMatch.Stock);
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedStock;
        request.PlantGrade = "手改牌号C";
        request.Specification = "168×6";
        request.ManufacturingStatus = DeliveryState.Bright.ToString();
        request.ManufacturingStatusAppendix = "手改制态附录C";
        request.ActualSpecification = "170×6.5";

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedStock);
        dto.PlantGrade.Should().Be("手改牌号C");
        dto.Specification.Should().Be("168×6");
        dto.ManufacturingStatus.Should().Be(DeliveryState.Bright.ToString());
        dto.ManufacturingStatusAppendix.Should().Be("手改制态附录C");
        dto.ActualSpecification.Should().Be("170×6.5");
    }

    [Fact]
    public async Task CreateAsync_备料库_快照字段留空回落批次()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, manufacturingItem: OrderMatch.Stock,
            plantGrade: "批次牌号B");
        // 请求的 4 个快照字段全部留空
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedStock;

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PlantGrade.Should().Be("批次牌号B");
        dto.Specification.Should().Be("219×8");
        dto.ManufacturingStatus.Should().Be(DeliveryState.SolutionAnnealedAndPickled.ToString());
        dto.ManufacturingStatusAppendix.Should().Be("制态附录B");
    }

    [Fact]
    public async Task CreateAsync_成品库_忽略请求快照字段按批次覆写()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, plantGrade: "批次牌号B", workOrderNo: "WO-1");
        var request = NewRequest("PB-1");
        request.PackagingDestination = PackagingDestination.FinishedGoods;
        request.PlantGrade = "请求牌号X";
        request.Specification = "999×99";
        request.ManufacturingStatus = DeliveryState.Bright.ToString();
        request.ManufacturingStatusAppendix = "请求附录X";

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PackagingDestination.Should().Be(PackagingDestination.FinishedGoods);
        dto.PlantGrade.Should().Be("批次牌号B");
        dto.Specification.Should().Be("219×8");
        dto.ManufacturingStatus.Should().Be(DeliveryState.SolutionAnnealedAndPickled.ToString());
        dto.ManufacturingStatusAppendix.Should().Be("制态附录B");
    }

    [Fact]
    public async Task CreateAsync_实际规格_两种去向均可录入()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed, manufacturingItem: OrderMatch.Stock, workOrderNo: "WO-1");
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed, workOrderNo: "WO-2");
        var svc = CreateService(ctx);

        var stockReq = NewRequest("PB-1");
        stockReq.PackagingDestination = PackagingDestination.FinishedStock;
        stockReq.ActualSpecification = "实际规格-备料";
        var stockDto = await svc.CreateAsync(stockReq);

        var fgReq = NewRequest("PB-2");
        fgReq.PackagingDestination = PackagingDestination.FinishedGoods;
        fgReq.ActualSpecification = "实际规格-成品";
        var fgDto = await svc.CreateAsync(fgReq);

        stockDto.ActualSpecification.Should().Be("实际规格-备料");
        fgDto.ActualSpecification.Should().Be("实际规格-成品");
    }

    // ========== CreateAsync：定尺族校验 ==========

    [Fact]
    public async Task CreateAsync_非定尺带定尺明细_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest(lengthStatus: LengthStatus.NonFixed.ToString());
        request.CutLines.Add(CutLine(6000, 3));

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*非定尺不允许填写定尺明细*");
    }

    [Fact]
    public async Task CreateAsync_定尺族无明细_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed);
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*定尺族必须填写定尺明细*");
    }

    [Fact]
    public async Task CreateAsync_定尺族_明细支数合计与整包支数不一致_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.MultiFixed);
        var request = NewRequest(lengthStatus: LengthStatus.MultiFixed.ToString(), quantity: 20);
        request.CutLines.Add(CutLine(6000, 10));
        request.CutLines.Add(CutLine(3000, 5));

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*定尺明细支数合计(15)与整包支数(20)不一致*");
    }

    [Fact]
    public async Task CreateAsync_定尺族_明细支数非正_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed);
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());
        request.CutLines.Add(CutLine(6000, 0));

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*第1行定尺明细：支数必须大于 0*");
    }

    [Fact]
    public async Task CreateAsync_定尺族_长度不在工单集合_抛业务异常()
    {
        // 2026-12-07：有真实工单时，明细长度必须命中该工单的定尺长度集合（6000 不在集合内）
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed, workOrderNo: "WO-1",
            workOrderFixedLengths: new[] { 6500m });
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());
        request.CutLines.Add(CutLine(6000, 10));

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不符合工单*的定尺长度*");
    }

    [Fact]
    public async Task CreateAsync_定尺族_工单无定尺长度明细_抛业务异常()
    {
        // 2026-12-07：有真实工单但该工单无定尺长度行 → 不允许填写定尺长度
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed, workOrderNo: "WO-1",
            workOrderFixedLengths: Array.Empty<decimal>());
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());
        request.CutLines.Add(CutLine(6000, 10));

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*无定尺长度明细*");
    }

    // ========== CreateAsync：定尺族支数/米数由子表驱动 ==========

    [Fact]
    public async Task CreateAsync_定尺族_子表驱动支数与米数并落库明细()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.MultiFixed);
        var request = NewRequest(lengthStatus: LengthStatus.MultiFixed.ToString());
        request.CutLines.Add(CutLine(6000, 10));
        request.CutLines.Add(CutLine(3000, 5));

        var dto = await CreateService(ctx).CreateAsync(request);

        // 支数 = 10 + 5；米数 = (6000×10 + 3000×5) / 1000 = 75
        dto.Quantity.Should().Be(15);
        dto.Meters.Should().Be(75m);
        dto.CutLines.Should().HaveCount(2);
        dto.CutLines.Select(c => c.SequenceNumber).Should().Equal(1, 2);
        dto.CutLines.Should().OnlyContain(c => c.PackagingNo == dto.PackagingNo);

        // 重量按米数占比分摊包重(1200)：60/75×1200 = 960，末行补差 = 1200 − 960 = 240
        dto.CutLines[0].Weight.Should().Be(960m);
        dto.CutLines[1].Weight.Should().Be(240m);
        dto.CutLines.Sum(c => c.Weight).Should().Be(dto.Weight);

        var row = await ctx.FinishedPackagingRecords.Include(r => r.CutLines).SingleAsync();
        row.CutLines.Should().HaveCount(2);
        row.Quantity.Should().Be(15);
        row.CutLines.Sum(c => c.Weight).Should().Be(1200m);
    }

    [Fact]
    public async Task CreateAsync_定尺族_明细重量保留1位小数且末行补足差额()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.MultiFixed);
        var request = NewRequest(lengthStatus: LengthStatus.MultiFixed.ToString());
        request.Weight = 100m;
        request.CutLines.Add(CutLine(6000, 1));
        request.CutLines.Add(CutLine(6000, 1));
        request.CutLines.Add(CutLine(6000, 1));

        var dto = await CreateService(ctx).CreateAsync(request);

        // 三行等米数：100/3 = 33.333… → 33.3、33.3，末行补差 100 − 66.6 = 33.4
        dto.CutLines.Select(c => c.Weight).Should().Equal(33.3m, 33.3m, 33.4m);
        dto.CutLines.Sum(c => c.Weight).Should().Be(100m);
    }

    [Fact]
    public async Task CreateAsync_定尺族_主表落工单号快照()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed, salesOrderNo: "SO-1", workOrderNo: "WO-1");
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());
        request.CutLines.Add(CutLine(6000, 2));

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.WorkOrderNo.Should().Be("WO-1");
        var line = dto.CutLines.Should().ContainSingle().Subject;
        line.Length.Should().Be(6000);
        line.Quantity.Should().Be(2);
    }

    // ========== 包装编号 ==========

    [Fact]
    public async Task CreateAsync_包装编号_按包装日期当日递增且子表同编号()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.Fixed);
        await SeedBatchAsync(ctx, "PB-3", LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var r1 = NewRequest("PB-1");
        r1.PackagingDate = new DateTime(2026, 11, 15);
        var d1 = await svc.CreateAsync(r1);

        var r2 = NewRequest("PB-2", lengthStatus: LengthStatus.Fixed.ToString());
        r2.PackagingDate = new DateTime(2026, 11, 15);
        r2.CutLines.Add(CutLine(6000, 2));
        var d2 = await svc.CreateAsync(r2);

        var r3 = NewRequest("PB-3");
        r3.PackagingDate = new DateTime(2026, 11, 16);
        var d3 = await svc.CreateAsync(r3);

        d1.PackagingNo.Should().Be("P261115-001");
        d2.PackagingNo.Should().Be("P261115-002");
        d3.PackagingNo.Should().Be("P261116-001");
        d2.CutLines.Single().PackagingNo.Should().Be("P261115-002");
    }

    [Fact]
    public async Task CreateAsync_包装编号前缀与位数读配置表()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);
        SeedPackagingRule(ctx, "B", 4);
        var svc = CreateService(ctx, new MES.Services.Configuration.NumberingRuleConfigService(ctx));

        var d1 = await svc.CreateAsync(NewRequest("PB-1"));
        var d2 = await svc.CreateAsync(NewRequest("PB-2"));

        d1.PackagingNo.Should().Be("B261115-0001");
        d2.PackagingNo.Should().Be("B261115-0002");
    }

    [Fact]
    public async Task CreateAsync_包装编号配置非法值_回退默认前缀与3位()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        SeedPackagingRule(ctx, "!", 0); // 非字母数字前缀 → 回退 'P'；非正位数 → 回退 3 位
        var svc = CreateService(ctx, new MES.Services.Configuration.NumberingRuleConfigService(ctx));

        var dto = await svc.CreateAsync(NewRequest("PB-1"));

        dto.PackagingNo.Should().Be("P261115-001");
    }

    [Fact]
    public async Task UpdateAsync_包装编号保持不变()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(NewRequest("PB-1"));

        var update = NewRequest("PB-1");
        update.PackagingDate = new DateTime(2026, 12, 1);
        var dto = await svc.UpdateAsync(created.Id, update);

        dto.PackagingNo.Should().Be(created.PackagingNo);
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_行非法_异常带行号前缀()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-A", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-B", LengthStatus.Fixed);
        var ok = NewRequest("PB-A");
        var bad = NewRequest("PB-B", lengthStatus: LengthStatus.Fixed.ToString()); // 定尺族无明细

        var act = async () => await CreateService(ctx).BatchCreateAsync(new List<CreateFinishedPackagingRequest> { ok, bad });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("第2行：定尺族必须填写定尺明细");
    }

    [Fact]
    public async Task BatchCreateAsync_同一天多条_包装编号依次递增()
    {
        var ctx = CreateDbContext();

        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);

        var list = await CreateService(ctx).BatchCreateAsync(new List<CreateFinishedPackagingRequest>
        {
            NewRequest("PB-1"),
            NewRequest("PB-2")
        });

        list.Select(x => x.PackagingNo).Should().Equal("P261115-001", "P261115-002");
    }

    [Fact]
    public async Task BatchCreateAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();

        var list = await CreateService(ctx).BatchCreateAsync(new List<CreateFinishedPackagingRequest>());

        list.Should().BeEmpty();
    }

    // ========== UpdateAsync：子表整体替换 ==========

    [Fact]
    public async Task UpdateAsync_定尺族_旧明细删除新明细重算()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchAsync(ctx, "PB-1", LengthStatus.Fixed);
        var created = await svc.CreateAsync(BuildFixedRequest(6000, 10));
        created.CutLines.Should().HaveCount(1);

        var update = BuildFixedRequest(3000, 4);
        var dto = await svc.UpdateAsync(created.Id, update);

        dto.Id.Should().Be(created.Id);
        dto.Quantity.Should().Be(4);
        dto.Meters.Should().Be(12m);
        dto.CutLines.Should().ContainSingle().Which.Length.Should().Be(3000m);
        ctx.FinishedPackagingCutLines.Count().Should().Be(1);
    }

    private static UpdateFinishedPackagingRequest BuildFixedRequest(decimal length, int quantity)
    {
        var request = NewRequest(lengthStatus: LengthStatus.Fixed.ToString());
        request.CutLines.Add(CutLine(length, quantity));
        return request;
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛业务异常()
    {
        var ctx = CreateDbContext();

        var act = async () => await CreateService(ctx).UpdateAsync(99999, new UpdateFinishedPackagingRequest());

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*成品包装记录不存在*");
    }

    // ========== GetAllAsync：关键字 / 日期范围 ==========

    [Fact]
    public async Task GetAllAsync_关键字命中附加批次与备注()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);
        var r1 = NewRequest("PB-1", additionalBatchNos: "PB-X1", quantity: null);
        r1.PackageRemark = "木箱包装";
        await svc.CreateAsync(r1);
        await svc.CreateAsync(NewRequest("PB-2"));

        var byAdditional = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "PB-X1" });
        byAdditional.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("PB-1");

        var byRemark = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "木箱" });
        byRemark.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("PB-1");
    }

    [Fact]
    public async Task GetAllAsync_日期范围_闭区间()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-3", LengthStatus.NonFixed);
        var r1 = NewRequest("PB-1");
        r1.PackagingDate = new DateTime(2026, 11, 1);
        var r2 = NewRequest("PB-2");
        r2.PackagingDate = new DateTime(2026, 11, 15);
        var r3 = NewRequest("PB-3");
        r3.PackagingDate = new DateTime(2026, 12, 1);
        await svc.CreateAsync(r1);
        await svc.CreateAsync(r2);
        await svc.CreateAsync(r3);

        var page = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            PackagingDateFrom = new DateTime(2026, 11, 1),
            PackagingDateTo = new DateTime(2026, 11, 15)
        });

        page.TotalCount.Should().Be(2);
        page.Items.Select(i => i.ProductionBatchNo).Should().BeEquivalentTo("PB-1", "PB-2");
    }

    // ========== GetBatchFillAsync ==========

    [Fact]
    public async Task GetBatchFillAsync_批次不存在_返回Null()
    {
        var ctx = CreateDbContext();

        var dto = await CreateService(ctx).GetBatchFillAsync("NOPE");

        dto.Should().BeNull();
    }

    [Fact]
    public async Task GetBatchFillAsync_定尺族_只取本工单定尺长度()
    {
        var ctx = CreateDbContext();
        // 工单定尺行只有 6000；订单侧虽有 3000，但候选必须只按工单集合（2026-12-07）
        await SeedBatchAsync(ctx, "PB-F", LengthStatus.Fixed, salesOrderNo: "SO-F", workOrderNo: "WO-F",
            workOrderFixedLengths: new[] { 6000m });
        ctx.OrderItems.AddRange(
            NewOrderItem("SO-F", 1, LengthStatus.Fixed, 6000m, 10, density: 7.85m),
            NewOrderItem("SO-F", 2, LengthStatus.Fixed, 6000m, 5, density: 7.85m),
            NewOrderItem("SO-F", 3, LengthStatus.Fixed, 3000m, 8, density: 7.85m),
            NewOrderItem("SO-F", 4, LengthStatus.NonFixed, null, 3, density: 7.85m));
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetBatchFillAsync("PB-F");

        dto.Should().NotBeNull();
        // 制造状态/制态附录只取主生产批次（不再回退工单交态附录）
        dto.ManufacturingStatus.Should().Be(DeliveryState.SolutionAnnealedAndPickled.ToString());
        dto.ManufacturingStatusAppendix.Should().Be("制态附录B");
        // 工单 OrderItemIds="1" → 只取项次 1 的 6000；项次 2/3 与非定尺项次均不出现
        dto.LengthOptions.Should().ContainSingle();
        dto.LengthOptions.Single().Length.Should().Be(6000m);
        dto.OuterDiameter.Should().Be(219m);
        dto.WallThickness.Should().Be(8m);
        dto.Density.Should().Be(7.85m);
    }

    [Fact]
    public async Task GetBatchFillAsync_非定尺_不产生长度候选()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-N", LengthStatus.NonFixed, salesOrderNo: "SO-N", workOrderNo: "WO-N");
        ctx.OrderItems.Add(NewOrderItem("SO-N", 1, LengthStatus.NonFixed, null, 3, density: 7.85m));
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).GetBatchFillAsync("PB-N");

        dto.Should().NotBeNull();
        dto!.LengthOptions.Should().BeEmpty();
    }

    // ========== GetBatchOptionsAsync ==========

    [Fact]
    public async Task GetBatchOptionsAsync_同工单_只列成检与已完成且成检在前()
    {
        var ctx = CreateDbContext();
        ctx.ProductionBatches.AddRange(
            NewBatch("PB-A", "WO-1", BatchStatus.Completed),
            NewBatch("PB-B", "WO-1", BatchStatus.InProgress),
            NewBatch("PB-C", "WO-1", BatchStatus.InFinalInspection),
            NewBatch("PB-D", "WO-1", BatchStatus.None),
            NewBatch("PB-E", "WO-1", BatchStatus.Suspended),
            NewBatch("PB-F", "WO-1", BatchStatus.Completed),
            NewBatch("PB-G", "WO-2", BatchStatus.Completed));
        await ctx.SaveChangesAsync();

        var options = await CreateService(ctx).GetBatchOptionsAsync("WO-1", "PB-A");

        // 主批号排除；在产/未产/暂停不显示；成检在前，其余按批号
        options.Select(o => o.ProductionBatchNo).Should().Equal("PB-C", "PB-F");
        options.Select(o => o.Status).Should().Equal(BatchStatus.InFinalInspection, BatchStatus.Completed);
    }

    [Fact]
    public async Task GetBatchOptionsAsync_工单号为空_返回空()
    {
        var ctx = CreateDbContext();
        ctx.ProductionBatches.Add(NewBatch("PB-A", "WO-1", BatchStatus.InProgress));
        await ctx.SaveChangesAsync();

        var options = await CreateService(ctx).GetBatchOptionsAsync("", null);

        options.Should().BeEmpty();
    }

    // ========== GetAllCutLinesAsync：全库平铺 ==========

    [Fact]
    public async Task GetAllCutLinesAsync_跨记录平铺且按包装日期倒序()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchAsync(ctx, "PB-OLD", LengthStatus.Fixed);
        await SeedBatchAsync(ctx, "PB-NEW", LengthStatus.MultiFixed);

        var older = BuildFixedRequest(6000, 2);
        older.PackagingDate = new DateTime(2026, 11, 1);
        older.ProductionBatchNo = "PB-OLD";
        await svc.CreateAsync(older);

        var newer = NewRequest("PB-NEW", lengthStatus: LengthStatus.MultiFixed.ToString());
        newer.PackagingDate = new DateTime(2026, 11, 10);
        newer.CutLines.Add(CutLine(6000, 1));
        newer.CutLines.Add(CutLine(3000, 1));
        await svc.CreateAsync(newer);

        var rows = await svc.GetAllCutLinesAsync();

        rows.Should().HaveCount(3);
        rows.Select(r => r.ProductionBatchNo).Should().Equal("PB-NEW", "PB-NEW", "PB-OLD");
        rows.First().ProductionBatchNo.Should().Be("PB-NEW");
        rows.Select(r => r.PackagingDate).First().Should().Be(new DateTime(2026, 11, 10));
    }

    // ========== 列表投影计数 ==========

    [Fact]
    public async Task GetAllAsync_投影定尺明细条数与照片张数()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchAsync(ctx, "PB-D", LengthStatus.MultiFixed);
        var request = NewRequest("PB-D", lengthStatus: LengthStatus.MultiFixed.ToString());
        request.CutLines.Add(CutLine(6000, 1));
        request.CutLines.Add(CutLine(3000, 2));
        var created = await svc.CreateAsync(request);

        ctx.FinishedPackagingAttachments.AddRange(
            new FinishedPackagingAttachment
            {
                FinishedPackagingRecordId = created.Id,
                FileName = "a.png",
                StoredName = "a-stored.png",
                ContentType = "image/png",
                SizeBytes = 10,
                SortOrder = 0
            },
            new FinishedPackagingAttachment
            {
                FinishedPackagingRecordId = created.Id,
                FileName = "b.png",
                StoredName = "b-stored.png",
                ContentType = "image/png",
                SizeBytes = 10,
                SortOrder = 1
            });
        await ctx.SaveChangesAsync();

        var page = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var item = page.Items.Single();
        item.CutLineCount.Should().Be(2);
        item.AttachmentCount.Should().Be(2);
        item.CutLines.Should().BeEmpty(); // 列表投影不带宽明细
    }

    // ========== 照片附件 ==========

    [Fact]
    public async Task AddAttachmentAsync_达到上限4张_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchAsync(ctx, "PB-P", LengthStatus.NonFixed);
        var created = await svc.CreateAsync(NewRequest("PB-P"));

        for (var i = 0; i < 4; i++)
            await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), $"p{i}.png", "image/png");

        var act = async () => await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), "p5.png", "image/png");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*照片数量已达上限*");
        (await svc.GetAttachmentsAsync(created.Id)).Should().HaveCount(4);
    }

    [Fact]
    public async Task AddAttachmentAsync_张数上限读配置表()
    {
        var ctx = CreateDbContext();
        var cfg = CreateConfigService(new Dictionary<string, decimal>
        {
            [QualityThresholdKeys.PhotoMaxPerRecordKey] = 2m
        });
        var svc = CreateService(ctx, cfg);
        await SeedBatchAsync(ctx, "PB-P", LengthStatus.NonFixed);
        var created = await svc.CreateAsync(NewRequest("PB-P"));

        await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), "p0.png", "image/png");
        await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), "p1.png", "image/png");
        var act = async () => await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), "p2.png", "image/png");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限（2 张）*");
    }

    [Fact]
    public async Task AddAttachmentAsync_记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();

        var act = async () => await CreateService(ctx)
            .AddAttachmentAsync(99999, new MemoryStream(new byte[4]), "p.png", "image/png");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*成品包装记录不存在*");
    }

    [Fact]
    public async Task DeleteAttachmentAsync_删除后列表归零()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchAsync(ctx, "PB-P", LengthStatus.NonFixed);
        var created = await svc.CreateAsync(NewRequest("PB-P"));
        var uploaded = await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[4]), "p.png", "image/png");

        await svc.DeleteAttachmentAsync(created.Id, uploaded.Id);

        (await svc.GetAttachmentsAsync(created.Id)).Should().BeEmpty();
    }

    // ========== 炉号校验 ==========

    [Fact]
    public async Task CreateAsync_炉号为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest("PB-1");
        request.HeatNo = null;

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*炉号不能为空*");
    }

    [Fact]
    public async Task CreateAsync_炉号不在炉号登记_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest("PB-1");
        request.HeatNo = "H-NOPE";

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*炉号「H-NOPE」在「炉号登记」中不存在*");
    }

    [Fact]
    public async Task CreateAsync_炉号关联工厂牌号不一致_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = new DateTime(2026, 11, 1),
            RawMaterialUnit = "测试单位",
            RawMaterialType = MaterialForm.RoundBar,
            RegisteredGrade = "别的牌号",
            RelatedPlantGrade = "别的牌号",
            FurnaceNumber = "H-002"
        });
        await ctx.SaveChangesAsync();
        var request = NewRequest("PB-1");
        request.HeatNo = "H-002";

        var act = async () => await CreateService(ctx).CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不一致*");
    }

    [Fact]
    public async Task CreateAsync_ForceSubmit_跳过炉号校验()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest("PB-1");
        request.HeatNo = "H-NOPE";
        request.ForceSubmit = true;

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.HeatNo.Should().Be("H-NOPE");
        dto.ProductionBatchNo.Should().Be("PB-1");
    }

    [Fact]
    public async Task ValidateHeatNosAsync_逐行返回问题()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);

        var issues = await CreateService(ctx).ValidateHeatNosAsync(new FinishedPackagingHeatNoCheckRequest
        {
            Rows = new List<FinishedPackagingHeatNoCheckItem>
            {
                new() { RowNo = 1, HeatNo = null, ProductionBatchNo = "PB-1" },
                new() { RowNo = 2, HeatNo = "H-NOPE", ProductionBatchNo = "PB-1" },
                new() { RowNo = 3, HeatNo = "H-001", ProductionBatchNo = "PB-1" }
            }
        });

        issues.Select(i => i.RowNo).Should().Equal(1, 2);
        issues[0].Issue.Should().Contain("不能为空");
        issues[1].Issue.Should().Contain("不存在");
    }

    // ========== 服务端强制覆写 / 主批号不可改 ==========

    [Fact]
    public async Task CreateAsync_批次派生字段_服务端覆写请求值()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var request = NewRequest("PB-1");
        request.PlantGrade = "乱填牌号";
        request.ManufacturingStatus = DeliveryState.Bright.ToString();
        request.LengthStatus = LengthStatus.Fixed.ToString();

        var dto = await CreateService(ctx).CreateAsync(request);

        dto.PlantGrade.Should().Be("工厂牌号B");
        dto.WorkOrderNo.Should().Be("WO-DEFAULT");
        dto.ManufacturingStatus.Should().Be(DeliveryState.SolutionAnnealedAndPickled.ToString());
        dto.LengthStatus.Should().Be(LengthStatus.NonFixed.ToString());
        dto.CutLines.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateAsync_请求中的主批号被忽略()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-9", LengthStatus.NonFixed);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(NewRequest("PB-1"));

        var dto = await svc.UpdateAsync(created.Id, NewRequest("PB-9"));

        dto.ProductionBatchNo.Should().Be("PB-1");
    }

    [Fact]
    public async Task PrintBatchAsync_未选中_抛业务异常()
    {
        var ctx = CreateDbContext();

        var act = async () => await CreateService(ctx).PrintBatchAsync(Array.Empty<int>(), new List<PrintColumnDef>());

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*请先选择*");
    }

    // ========== 种子 ==========

    // ========== 批次跟踪联动（2026-11-15） ==========
    // 成品包装是批次「包装入库」工段的数据源：写入/修改/删除后必须刷新受影响批次。

    [Fact]
    public async Task CreateAsync_写入后按主批与附加批次刷新批次跟踪()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);

        var expectedIds = await ctx.ProductionBatches
            .Where(b => b.ProductionBatchNo == "PB-1" || b.ProductionBatchNo == "PB-2")
            .Select(b => b.Id)
            .ToListAsync();

        ICollection<int>? refreshed = null;
        var recordSvc = new Mock<IProductionRecordService>();
        recordSvc.Setup(s => s.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .Callback<ICollection<int>>(ids => refreshed = ids.ToList())
            .Returns(Task.CompletedTask);

        var svc = CreateService(ctx, recordSvc.Object);
        await svc.CreateAsync(NewRequest("PB-1", additionalBatchNos: "PB-2"));

        refreshed.Should().NotBeNull();
        refreshed!.Should().BeEquivalentTo(expectedIds);
    }

    [Fact]
    public async Task UpdateAsync_附加批次变更_新旧附加批次一并刷新()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-2", LengthStatus.NonFixed);
        await SeedBatchAsync(ctx, "PB-3", LengthStatus.NonFixed);

        var allIds = await ctx.ProductionBatches.Select(b => b.Id).ToListAsync();

        var captured = new List<ICollection<int>>();
        var recordSvc = new Mock<IProductionRecordService>();
        recordSvc.Setup(s => s.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .Callback<ICollection<int>>(ids => captured.Add(ids.ToList()))
            .Returns(Task.CompletedTask);

        var svc = CreateService(ctx, recordSvc.Object);
        var created = await svc.CreateAsync(NewRequest("PB-1", additionalBatchNos: "PB-2"));
        captured.Clear();

        await svc.UpdateAsync(created.Id, NewRequest("PB-1", additionalBatchNos: "PB-3"));

        captured.Should().HaveCount(1);
        captured[0].Should().BeEquivalentTo(allIds); // 主批 PB-1 + 旧附加 PB-2 + 新附加 PB-3
    }

    [Fact]
    public async Task DeleteAsync_删除后刷新原批次跟踪()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var batchId = await ctx.ProductionBatches
            .Where(b => b.ProductionBatchNo == "PB-1")
            .Select(b => b.Id)
            .SingleAsync();

        var captured = new List<ICollection<int>>();
        var recordSvc = new Mock<IProductionRecordService>();
        recordSvc.Setup(s => s.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()))
            .Callback<ICollection<int>>(ids => captured.Add(ids.ToList()))
            .Returns(Task.CompletedTask);

        var svc = CreateService(ctx, recordSvc.Object);
        var created = await svc.CreateAsync(NewRequest("PB-1"));
        captured.Clear();

        await svc.DeleteAsync(created.Id);

        captured.Should().HaveCount(1);
        captured[0].Should().ContainSingle().Which.Should().Be(batchId);
    }

    /// <summary>最小可落库的生产批次（附加批次候选测试用）</summary>
    private static ProductionBatch NewBatch(string batchNo, string workOrderNo, BatchStatus status)
        => new()
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-1",
            Salesman = "张三",
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe.ToString(),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "工厂牌号B",
            Specification = "219×8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            SourceHeatNo = "H-001",
            TotalMeters = 30m,
            TotalWeight = 1200m,
            ProductionRatio = 1,
            Status = status
        };

    /// <summary>
    /// 种子主生产批次（新建/更新路径的快照来源）+ 对应的「炉号登记」（H-001，关联工厂牌号与批次一致，
    /// 默认请求的炉号 H-001 才能通过校验）。
    /// </summary>
    private static async Task SeedBatchAsync(AppDbContext ctx, string batchNo, LengthStatus lengthStatus,
        string? salesOrderNo = null, string? workOrderNo = null, string plantGrade = "工厂牌号B",
        OrderMatch manufacturingItem = OrderMatch.Order, string? processingOrderNo = null,
        decimal[]? workOrderFixedLengths = null, decimal? minLength = null, decimal? maxLength = null)
    {
        // 生产批次的工单号/订单号在模型上是必填（非空字符串）
        ctx.ProductionBatches.Add(new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = workOrderNo ?? "WO-DEFAULT",
            SalesOrderNo = salesOrderNo ?? "SO-DEFAULT",
            ProcessingOrderNo = processingOrderNo,
            Salesman = "张三",
            ManufacturingItem = manufacturingItem,
            MaterialName = PipeManufacturingType.SeamlessPipe.ToString(),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            ManufacturingStatusAppendix = "制态附录B",
            PlantGrade = plantGrade,
            Specification = "219×8",
            LengthStatus = lengthStatus.ToString(),
            MinLength = minLength,
            MaxLength = maxLength,
            TechnicalRequirements = RequirementType.Normal.ToString(),
            SourceHeatNo = "H-001",
            TotalMeters = 30m,
            TotalWeight = 1200m,
            ProductionRatio = 1
        });

        // 归属工单（2026-11-19 借料模型：订单号 / 标准牌号 / 产品标准实时取归属工单）
        var woNo = workOrderNo ?? "WO-DEFAULT";
        if (!await ctx.WorkOrders.AnyAsync(w => w.WorkOrderNo == woNo))
        {
            ctx.WorkOrders.Add(new MES.Data.Entities.WorkOrder.WorkOrder
            {
                WorkOrderNo = woNo,
                SalesOrderNo = salesOrderNo ?? "SO-DEFAULT",
                OrderItemIds = "1",
                Status = WorkOrderStatus.Confirmed,
                RowVersion = new byte[8],
                SignDate = DateTime.Today,
                DeliveryDate = DateTime.Today.AddMonths(1),
                Salesman = "张三",
                PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                SettlementMethod = SettlementMethod.Theoretical,
                StandardGrade = "标准牌号A",
                StandardCode = "GB/T 14976",
                DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                PlantGrade = plantGrade,
                Specification = "219×8",
                LengthStatus = lengthStatus,
                TotalQuantity = 10,
                TotalMeters = 30m,
                TotalWeight = 1200m,
                TotalItemCount = 1
            });
        }

        // 定尺族工单：种下工单定尺长度行（默认 6000 / 3000，测试可按需指定），供成品包装/入库硬校验
        if (lengthStatus == LengthStatus.Fixed || lengthStatus == LengthStatus.MultiFixed)
        {
            var lengths = workOrderFixedLengths ?? new[] { 6000m, 3000m };
            var woId = await ctx.WorkOrders.Where(w => w.WorkOrderNo == woNo).Select(w => w.Id).FirstOrDefaultAsync();
            foreach (var len in lengths.Distinct())
            {
                if (!await ctx.FixedLengthWorkOrders.AnyAsync(f => f.WorkOrderNo == woNo && f.Length == len))
                {
                    ctx.FixedLengthWorkOrders.Add(new FixedLengthWorkOrder
                    {
                        WorkOrderId = woId,
                        WorkOrderNo = woNo,
                        SalesOrderNo = salesOrderNo ?? "SO-DEFAULT",
                        Length = len,
                        PlannedQuantity = 1
                    });
                }
            }
        }

        if (!await ctx.FurnaceRegistrations.AnyAsync(f => f.FurnaceNumber == "H-001"))
        {
            ctx.FurnaceRegistrations.Add(new FurnaceRegistration
            {
                IncomingDate = new DateTime(2026, 11, 1),
                RawMaterialUnit = "测试单位",
                RawMaterialType = MaterialForm.RoundBar,
                RegisteredGrade = plantGrade,
                RelatedPlantGrade = plantGrade,
                FurnaceNumber = "H-001"
            });
        }

        await ctx.SaveChangesAsync();
    }

    // ========== MinLength / MaxLength 快照（2026-12-27，范围尺入库校验依据） ==========

    [Fact]
    public async Task CreateAsync_范围尺_MinMax从主生产批次快照带出()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-RANGE", LengthStatus.Range, minLength: 7000m, maxLength: 9000m);

        var dto = await CreateService(ctx).CreateAsync(NewRequest("PB-RANGE"));

        dto.LengthStatus.Should().Be(nameof(LengthStatus.Range));
        dto.MinLength.Should().Be(7000m);
        dto.MaxLength.Should().Be(9000m);
    }

    [Fact]
    public async Task GetBatchFillAsync_范围尺_带出MinMax()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-RANGE", LengthStatus.Range, minLength: 7000m, maxLength: 9000m);

        var fill = await CreateService(ctx).GetBatchFillAsync("PB-RANGE");

        fill.Should().NotBeNull();
        fill!.MinLength.Should().Be(7000m);
        fill.MaxLength.Should().Be(9000m);
    }

    // ========== 操作日志（仅变更/删除） ==========

    [Fact]
    public async Task CreateAsync_不写操作日志()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.CreateAsync(NewRequest("PB-1"));

        logMock.Verify(x => x.AddLogAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_字段变化_写变更日志()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);
        var created = await svc.CreateAsync(NewRequest("PB-1"));

        var update = NewRequest("PB-1");
        update.PackagingDate = new DateTime(2026, 12, 1);
        update.Weight = 1300m;
        await svc.UpdateAsync(created.Id, update);

        logMock.Verify(x => x.AddLogAsync("FinishedPackaging", created.Id, "变更",
            It.Is<string?>(d => d != null && d.Contains($"包装编号={created.PackagingNo}") && d.Contains("包装日期：") && d.Contains("重量：1200 → 1300")),
            created.PackagingNo), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_写删除日志()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "PB-1", LengthStatus.NonFixed);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);
        var created = await svc.CreateAsync(NewRequest("PB-1"));

        await svc.DeleteAsync(created.Id);

        logMock.Verify(x => x.AddLogAsync("FinishedPackaging", created.Id, "删除",
            It.Is<string?>(d => d != null && d.Contains($"包装编号={created.PackagingNo}") && d.Contains("生产批号=PB-1") && d.Contains("包装人=张三")),
            created.PackagingNo), Times.Once);
    }

    private static OrderItem NewOrderItem(string orderNo, int sequence, LengthStatus lengthStatus,
        decimal? maxLength, int quantity, decimal density)
        => new()
        {
            OrderNumber = orderNo,
            Sequence = sequence,
            PlantGrade = "工厂牌号B",
            StandardGrade = "标准牌号A",
            Specification = "219×8",
            LengthStatus = lengthStatus,
            MaxLength = maxLength,
            Quantity = quantity,
            Density = density,
            OuterDiameter = 219m,
            WallThickness = 8m
        };
}
