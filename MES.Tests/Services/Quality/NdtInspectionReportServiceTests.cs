using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.WorkOrder;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 无损检验报告（涡流/超声波）服务测试（2026-11-01 新增，2026-12-16 对齐检验记录字段）。
/// 覆盖：创建时检验项目/产类归一 + 非法抛业务异常、定尺校验、存储字段（炉号/工单号/工厂牌号/标准牌号/产品标准）
/// 新建留空默认带出与手填优先、筛选排序、关键词/日期范围筛选、null 补丁更新、删除、批量创建、筛选上下文去重。
/// </summary>
public class NdtInspectionReportServiceTests : TestBase
{
    private static NdtInspectionReportService CreateService(AppDbContext ctx)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()));

    private static CreateNdtInspectionReportRequest NewCreate(string type = nameof(SectionKeys.EddyCurrent),
        string batchNo = "BATCH001", string inspector = "张三",
        DateTime? date = null) => new()
    {
        ProductionBatchNo = batchNo,
        InspectionDate = date ?? new DateTime(2026, 11, 1),
        Inspector = inspector,
        InspectionType = type,
        ManufacturingSpec = "φ60×6",
        ProductStatus = ProductStatuses.InProgress,
        IsFixedLength = true,
        FixedLength = "6000mm",
        Quantity = 100,
        QualifiedQuantity = 98,
        DefectTotalQuantity = 2,
        DefectDescription = "表面裂纹",
        QualificationLevel = "Ⅱ级",
        InspectionStandard = "GB/T 7735",
        InstrumentModel = "EC-9000",
        NdtMethod = "自动涡流"
    };

    private static async Task<NdtInspectionReport> SeedAsync(AppDbContext ctx, string type, string batchNo,
        DateTime date, string inspector = "张三",
        string? furnaceNo = null, string? workOrderNo = null, string? plantGrade = null,
        string? standardGrade = null, string? productStandard = null,
        bool isFixedLength = false, string? fixedLength = null)
    {
        var e = new NdtInspectionReport
        {
            ProductionBatchNo = batchNo,
            InspectionDate = date,
            Inspector = inspector,
            InspectionType = type,
            ManufacturingSpec = "φ60×6",
            QualificationLevel = "Ⅱ级",
            FurnaceNo = furnaceNo,
            WorkOrderNo = workOrderNo,
            PlantGrade = plantGrade,
            StandardGrade = standardGrade,
            ProductStandard = productStandard,
            IsFixedLength = isFixedLength,
            FixedLength = fixedLength
        };
        ctx.NdtInspectionReports.Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    private static async Task<WorkOrder> SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo, string? standardGrade,
        string standardCode = "GB/T 14976")
    {
        var w = new WorkOrder
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-001",
            OrderItemIds = "1",
            Salesman = "张三",
            StandardCode = standardCode,
            StandardGrade = standardGrade,
            PlantGrade = "304",
            Specification = "219×8"
        };
        ctx.WorkOrders.Add(w);
        await ctx.SaveChangesAsync();
        return w;
    }

    private static async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo,
        string? sourceHeatNo = "H001", string workOrderNo = "WO-001", string plantGrade = "304",
        string standardCode = "GB/T 14976")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = plantGrade,
            Specification = "219*8",
            SourceHeatNo = sourceHeatNo,
            Status = BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-001",
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = standardCode,
            DeliveryState = "Hard",
            LengthStatus = "Fixed",
            TechnicalRequirements = "无",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.3m,
            TotalQuantity = 100,
            TotalMeters = 1000m,
            TotalWeight = 5000m,
            TotalItemCount = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private static async Task<QualityInspectionRecord> SeedInspectionRecordAsync(AppDbContext ctx,
        ProductionBatch batch, string sectionName, DateTime date, string? inspector = "刘桂芳(YG041)",
        string? manufacturingSpec = "19*2", string? productStatus = ProductStatuses.Finished,
        bool isFixedLength = true, string? fixedLength = "6000mm",
        int? quantity = 154, int? qualified = 154, int? defect = 0)
    {
        var r = new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            SectionName = sectionName,
            InspectionDate = date,
            Inspector = inspector,
            ManufacturingSpec = manufacturingSpec,
            ProductStatus = productStatus,
            IsFixedLength = isFixedLength,
            FixedLength = fixedLength,
            Quantity = quantity,
            QualifiedQuantity = qualified,
            DefectTotalQuantity = defect
        };
        ctx.QualityInspectionRecords.Add(r);
        await ctx.SaveChangesAsync();
        return r;
    }

    private static async Task SeedQuickViewAsync(AppDbContext ctx, string standardNo,
        string? eddyCurrent, string? ultrasonicTest)
    {
        ctx.SubStandardQuickViews.Add(new SubStandardQuickView
        {
            StandardNo = standardNo,
            EddyCurrent = eddyCurrent,
            UltrasonicTest = ultrasonicTest
        });
        await ctx.SaveChangesAsync();
    }

    // ========== CreateAsync / GetByIdAsync ==========

    [Fact]
    public async Task CreateAsync_新增_落库并返回Dto()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.CreateAsync(NewCreate());

        dto.Id.Should().BeGreaterThan(0);
        dto.ProductionBatchNo.Should().Be("BATCH001");
        dto.InspectionType.Should().Be(nameof(SectionKeys.EddyCurrent));
        dto.ManufacturingSpec.Should().Be("φ60×6");
        dto.ProductStatus.Should().Be(ProductStatuses.InProgress);
        dto.IsFixedLength.Should().BeTrue();
        dto.FixedLength.Should().Be("6000mm");
        dto.Quantity.Should().Be(100);
        dto.QualifiedQuantity.Should().Be(98);
        dto.DefectTotalQuantity.Should().Be(2);
        dto.DefectDescription.Should().Be("表面裂纹");
        dto.QualificationLevel.Should().Be("Ⅱ级");
        var row = await ctx.NdtInspectionReports.SingleAsync();
        row.InspectionStandard.Should().Be("GB/T 7735");
    }

    [Fact]
    public async Task CreateAsync_定尺为否_定尺长度落空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var req = NewCreate();
        req.IsFixedLength = false;
        req.FixedLength = "6000mm";
        var dto = await svc.CreateAsync(req);

        dto.IsFixedLength.Should().BeFalse();
        dto.FixedLength.Should().BeNull();
        (await ctx.NdtInspectionReports.SingleAsync()).FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_定尺为是_定尺长度为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var req = NewCreate();
        req.IsFixedLength = true;
        req.FixedLength = "  ";
        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*定尺长度不能为空*");
    }

    [Fact]
    public async Task CreateAsync_产类中文_归一为英文Key落库()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var req = NewCreate();
        req.ProductStatus = "成品";
        var dto = await svc.CreateAsync(req);

        dto.ProductStatus.Should().Be(ProductStatuses.Finished);
        (await ctx.NdtInspectionReports.SingleAsync()).ProductStatus.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public async Task CreateAsync_产类非法_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var req = NewCreate();
        req.ProductStatus = "未知产类";
        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*产类*");
    }

    [Fact]
    public async Task CreateAsync_检验项目小写_归一为枚举名落库()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 归一后必须写回请求，否则小写原样落库（与检验记录/理化检测的英文 Key 口径不一致）
        var dto = await svc.CreateAsync(NewCreate(type: "ultrasonic"));

        dto.InspectionType.Should().Be(nameof(SectionKeys.Ultrasonic));
        (await ctx.NdtInspectionReports.SingleAsync()).InspectionType.Should().Be(nameof(SectionKeys.Ultrasonic));
    }

    [Fact]
    public async Task CreateAsync_非无损类型_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(NewCreate(type: nameof(SectionKeys.Inspection)));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*检验项目*");
    }

    [Fact]
    public async Task CreateAsync_检验项目为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(NewCreate(type: ""));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*检验项目不能为空*");
    }

    [Fact]
    public async Task CreateAsync_按生产批号默认带出并存储各字段()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "BATCH001", sourceHeatNo: "H-2026-001", workOrderNo: "WO-001", plantGrade: "304");
        await SeedWorkOrderAsync(ctx, "WO-001", "SUS304");
        var svc = CreateService(ctx);

        var dto = await svc.CreateAsync(NewCreate());

        dto.FurnaceNo.Should().Be("H-2026-001");
        dto.WorkOrderNo.Should().Be("WO-001");
        dto.PlantGrade.Should().Be("304");
        dto.StandardGrade.Should().Be("SUS304");
        dto.ProductStandard.Should().Be("GB/T 14976");
        // 默认带出的值必须落库（支持后续存储修正）
        var row = await ctx.NdtInspectionReports.SingleAsync();
        row.FurnaceNo.Should().Be("H-2026-001");
        row.WorkOrderNo.Should().Be("WO-001");
        row.PlantGrade.Should().Be("304");
        row.StandardGrade.Should().Be("SUS304");
        row.ProductStandard.Should().Be("GB/T 14976");
    }

    [Fact]
    public async Task CreateAsync_手工填写字段优先_不被默认值覆盖()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx, "BATCH001", sourceHeatNo: "H-2026-001", workOrderNo: "WO-001", plantGrade: "304");
        await SeedWorkOrderAsync(ctx, "WO-001", "SUS304");
        var svc = CreateService(ctx);

        var req = NewCreate();
        req.FurnaceNo = "H-手动";
        req.WorkOrderNo = "WO-手动";
        req.PlantGrade = "316L";
        req.StandardGrade = "SUS316L";
        req.ProductStandard = "GB/T 手动";
        var dto = await svc.CreateAsync(req);

        dto.FurnaceNo.Should().Be("H-手动");
        dto.WorkOrderNo.Should().Be("WO-手动");
        dto.PlantGrade.Should().Be("316L");
        dto.StandardGrade.Should().Be("SUS316L");
        dto.ProductStandard.Should().Be("GB/T 手动");
        var row = await ctx.NdtInspectionReports.SingleAsync();
        row.FurnaceNo.Should().Be("H-手动");
        row.WorkOrderNo.Should().Be("WO-手动");
        row.StandardGrade.Should().Be("SUS316L");
        row.ProductStandard.Should().Be("GB/T 手动");
    }

    [Fact]
    public async Task CreateAsync_生产批号不存在_字段保持为空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.CreateAsync(NewCreate(batchNo: "NO-SUCH-BATCH"));

        dto.FurnaceNo.Should().BeNull();
        dto.WorkOrderNo.Should().BeNull();
        dto.PlantGrade.Should().BeNull();
        dto.StandardGrade.Should().BeNull();
        dto.ProductStandard.Should().BeNull();
        var row = await ctx.NdtInspectionReports.SingleAsync();
        row.FurnaceNo.Should().BeNull();
        row.StandardGrade.Should().BeNull();
    }

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto_不存在返回Null()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.Ultrasonic), "BATCH007", new DateTime(2026, 11, 2),
            furnaceNo: "H007", workOrderNo: "WO-007", plantGrade: "316L",
            standardGrade: "SUS316L", productStandard: "GB/T 14976");
        var svc = CreateService(ctx);

        var dto = await svc.GetByIdAsync(e.Id);
        dto.Should().NotBeNull();
        dto!.InspectionType.Should().Be(nameof(SectionKeys.Ultrasonic));
        dto.FurnaceNo.Should().Be("H007");
        dto.WorkOrderNo.Should().Be("WO-007");
        dto.PlantGrade.Should().Be("316L");
        dto.StandardGrade.Should().Be("SUS316L");
        dto.ProductStandard.Should().Be("GB/T 14976");

        (await svc.GetByIdAsync(99999)).Should().BeNull();
    }

    // ========== GetAllAsync ==========

    [Fact]
    public async Task GetAllAsync_关键字匹配批号与检验员_不匹配他行()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-A", new DateTime(2026, 11, 1), "张三");
        await SeedAsync(ctx, nameof(SectionKeys.Ultrasonic), "BATCH-B", new DateTime(2026, 11, 2), "李四");
        var svc = CreateService(ctx);

        var byBatch = await svc.GetAllAsync(new QueryParams { Keyword = "BATCH-B" });
        byBatch.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-B");

        var byInspector = await svc.GetAllAsync(new QueryParams { Keyword = "张三" });
        byInspector.Items.Should().ContainSingle().Which.Inspector.Should().Be("张三");
    }

    [Fact]
    public async Task GetAllAsync_关键字命中存储字段_炉号工单号工厂牌号标准牌号产品标准()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-A", new DateTime(2026, 11, 1),
            furnaceNo: "HEAT-999", workOrderNo: "WO-ZZ9", plantGrade: "2205",
            standardGrade: "SUS2205", productStandard: "GB/T-999");
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-B", new DateTime(2026, 11, 2));
        var svc = CreateService(ctx);

        var byHeat = await svc.GetAllAsync(new QueryParams { Keyword = "HEAT-999" });
        byHeat.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");

        var byWorkOrder = await svc.GetAllAsync(new QueryParams { Keyword = "WO-ZZ9" });
        byWorkOrder.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");

        var byGrade = await svc.GetAllAsync(new QueryParams { Keyword = "2205" });
        byGrade.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");
        byGrade.Items[0].PlantGrade.Should().Be("2205");

        var byStandardGrade = await svc.GetAllAsync(new QueryParams { Keyword = "SUS2205" });
        byStandardGrade.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");

        var byProductStandard = await svc.GetAllAsync(new QueryParams { Keyword = "GB/T-999" });
        byProductStandard.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");
    }

    [Fact]
    public async Task GetAllAsync_存储字段筛选_炉号()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-A", new DateTime(2026, 11, 1), furnaceNo: "H-A");
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-B", new DateTime(2026, 11, 2), furnaceNo: "H-B");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "FurnaceNo", Operator = "in", Values = new List<string> { "H-A" } }
            }
        });

        result.Items.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-A");
        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetAllAsync_存储字段排序_工单号()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-A", new DateTime(2026, 11, 1), workOrderNo: "WO-002");
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-B", new DateTime(2026, 11, 2), workOrderNo: "WO-001");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { SortBy = "workorderno", IsDescending = false });

        result.Items.Select(i => i.WorkOrderNo).Should().Equal("WO-001", "WO-002");
    }

    [Fact]
    public async Task GetAllAsync_日期范围_含起止当日()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B1", new DateTime(2026, 11, 1));
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B2", new DateTime(2026, 11, 5));
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B3", new DateTime(2026, 11, 9));
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            InspectionDateFrom = new DateTime(2026, 11, 1),
            InspectionDateTo = new DateTime(2026, 11, 5)
        });

        result.Items.Select(i => i.ProductionBatchNo).Should().BeEquivalentTo(new[] { "B1", "B2" });
    }

    // ========== UpdateAsync / DeleteAsync ==========

    [Fact]
    public async Task UpdateAsync_空值不覆盖_非空值更新()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH001", new DateTime(2026, 11, 1));
        var svc = CreateService(ctx);

        var dto = await svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = new DateTime(2026, 11, 3),
            Inspector = "王五",
            QualificationLevel = null // 空值保留原值
        });

        dto.InspectionDate.Should().Be(new DateTime(2026, 11, 3));
        dto.Inspector.Should().Be("王五");
        dto.QualificationLevel.Should().Be("Ⅱ级");
        dto.ManufacturingSpec.Should().Be("φ60×6");
    }

    [Fact]
    public async Task UpdateAsync_定尺由是改否_清空定尺长度()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH001", new DateTime(2026, 11, 1));
        var svc = CreateService(ctx);

        var dto = await svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = e.InspectionDate,
            IsFixedLength = true,
            FixedLength = "6000mm"
        });
        dto.IsFixedLength.Should().BeTrue();
        dto.FixedLength.Should().Be("6000mm");

        var dto2 = await svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = e.InspectionDate,
            IsFixedLength = false
        });
        dto2.IsFixedLength.Should().BeFalse();
        dto2.FixedLength.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_产类空串_清空存储值()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH001", new DateTime(2026, 11, 1));
        e.ProductStatus = ProductStatuses.RoughTube;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var dto = await svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = e.InspectionDate,
            ProductStatus = ""
        });

        dto.ProductStatus.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_校验检验项目_非法抛异常_合法归一()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH001", new DateTime(2026, 11, 1));
        var svc = CreateService(ctx);

        var bad = () => svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = e.InspectionDate,
            InspectionType = nameof(SectionKeys.HydrostaticPressure)
        });
        await bad.Should().ThrowAsync<BusinessException>();

        var dto = await svc.UpdateAsync(e.Id, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = e.InspectionDate,
            InspectionType = "ULTRASONIC"
        });
        dto.InspectionType.Should().Be(nameof(SectionKeys.Ultrasonic));
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(99999, new UpdateNdtInspectionReportRequest
        {
            InspectionDate = new DateTime(2026, 11, 1)
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeleteAsync_删除_不存在抛业务异常()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH001", new DateTime(2026, 11, 1));
        var svc = CreateService(ctx);

        await svc.DeleteAsync(e.Id);
        (await ctx.NdtInspectionReports.CountAsync()).Should().Be(0);

        var act = () => svc.DeleteAsync(e.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_空集合_返回空列表不落库()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateNdtInspectionReportRequest>());

        result.Should().BeEmpty();
        (await ctx.NdtInspectionReports.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchCreateAsync_逐行归一检验项目_小写落库为枚举名()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateNdtInspectionReportRequest>
        {
            NewCreate(type: "eddycurrent", batchNo: "B1"),
            NewCreate(type: "ULTRASONIC", batchNo: "B2")
        });

        result.Select(r => r.InspectionType).Should().Equal(
            nameof(SectionKeys.EddyCurrent), nameof(SectionKeys.Ultrasonic));
        var stored = await ctx.NdtInspectionReports.OrderBy(r => r.ProductionBatchNo).Select(r => r.InspectionType).ToListAsync();
        stored.Should().Equal(nameof(SectionKeys.EddyCurrent), nameof(SectionKeys.Ultrasonic));
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_去重排序_空值排除()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, nameof(SectionKeys.Ultrasonic), "BATCH-B", new DateTime(2026, 11, 1), "李四");
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "BATCH-A", new DateTime(2026, 11, 2), "张三");
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProductionBatchNo"].Should().Equal("BATCH-A", "BATCH-B");
        contexts["InspectionType"].Should().Equal(nameof(SectionKeys.EddyCurrent), nameof(SectionKeys.Ultrasonic));
        // 中文排序随库排序规则（拼音）变化 → 只断集合，不断顺序
        contexts["Inspector"].Should().BeEquivalentTo(new[] { "张三", "李四" });
        contexts.Should().ContainKeys("FurnaceNo", "WorkOrderNo", "PlantGrade", "StandardGrade", "ProductStandard",
            "ManufacturingSpec", "Quantity", "QualifiedQuantity", "DefectTotalQuantity");
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空键集()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKeys("ProductionBatchNo", "InspectionType", "QualificationLevel", "ManufacturingSpec");
        contexts["ProductionBatchNo"].Should().BeEmpty();
        contexts["InspectionType"].Should().BeEmpty();
        contexts["Quantity"].Should().BeEmpty();
    }

    // ========== GetPendingInspectionRecordsAsync ==========

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_仅返回涡流超声且排除已有报告_按日期倒序()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "2612-0003", "H100", "WO-NDT-1", "S30403", "GB/T 14976-2012");
        var date = new DateTime(2026, 12, 14);

        // 1) 涡流待建
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date);
        // 2) 超声待建（较新日期，应排前）
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), date.AddDays(1));
        // 3) 非涡流/超声 → 不返回
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Inspection), date);
        // 4) 涡流但同批号+项目+日期+检验员+定尺长度已有报告 → 排除
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), new DateTime(2026, 12, 10));
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "2612-0003", new DateTime(2026, 12, 10),
            inspector: "刘桂芳(YG041)", isFixedLength: true, fixedLength: "6000mm");
        // 5) 超声 12-09（同批号存在涡流报告，但类型/日期不同 → 不排除）
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), new DateTime(2026, 12, 9));

        var result = await svc.GetPendingInspectionRecordsAsync();

        // 超声 12-09、涡流 12-14、超声 12-15 共 3 条（排除涡流 12-10）
        result.Should().HaveCount(3);
        result.Select(r => r.InspectionDate).Should().BeInDescendingOrder();
        result.Select(r => r.InspectionType).Should().Contain(nameof(SectionKeys.EddyCurrent));
        result.Select(r => r.InspectionType).Should().Contain(nameof(SectionKeys.Ultrasonic));
        result.Should().NotContain(r => r.InspectionDate == new DateTime(2026, 12, 10));
        result.Should().NotContain(r => r.InspectionType == nameof(SectionKeys.Inspection));
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_按规则带出衍生字段()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedWorkOrderAsync(ctx, "WO-NDT-1", "S31603", "GB/T 14976-2012");
        // 批次 StandardCode 故意不同，验证工单优先
        var batch = await SeedBatchAsync(ctx, "2612-0006", "C2505406", "WO-NDT-1", "S31603", "BATCH-ONLY-STD");
        await SeedQuickViewAsync(ctx, "GB/T 14976-2012", "GB/T 7735-E4H", "GB/T 5777-L2、C1");
        await SeedQuickViewAsync(ctx, "BATCH-ONLY-STD", "BATCH-EDDY-L1", "BATCH-ULT-L9");

        var date = new DateTime(2026, 12, 15);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date, quantity: 190, qualified: 188, defect: 2);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), date, quantity: 100, qualified: 100, defect: 0);

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().HaveCount(2);
        var eddy = result.Single(r => r.InspectionType == nameof(SectionKeys.EddyCurrent));
        eddy.ProductionBatchNo.Should().Be("2612-0006");
        eddy.WorkOrderNo.Should().Be("WO-NDT-1");
        eddy.FurnaceNo.Should().Be("C2505406");
        eddy.PlantGrade.Should().Be("S31603");
        eddy.StandardGrade.Should().Be("S31603");
        eddy.ProductStandard.Should().Be("GB/T 14976-2012");
        eddy.QualificationLevel.Should().Be("Ⅰ");
        eddy.InspectionStandard.Should().Be("GB/T 7735");
        eddy.InspectionGrade.Should().Be("E4H");
        eddy.StandardSampleSize.Should().Be("19*2*3000mm");
        eddy.ProductStatus.Should().Be(ProductStatuses.Finished);
        eddy.IsFixedLength.Should().BeTrue();
        eddy.FixedLength.Should().Be("6000mm");
        eddy.Quantity.Should().Be(190);
        eddy.QualifiedQuantity.Should().Be(188);
        eddy.DefectTotalQuantity.Should().Be(2);
        eddy.Inspector.Should().Be("刘桂芳(YG041)");
        eddy.ManufacturingSpec.Should().Be("19*2");
        eddy.RecordId.Should().BeGreaterThan(0);

        var ultra = result.Single(r => r.InspectionType == nameof(SectionKeys.Ultrasonic));
        // 按最后一个 "-" 拆
        ultra.InspectionStandard.Should().Be("GB/T 5777");
        ultra.InspectionGrade.Should().Be("L2、C1");
        ultra.ProductStandard.Should().Be("GB/T 14976-2012");
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_产品标准工单优先_查不到回退批次且去空白归一匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 批次工单号无对应工单 → 产品标准回退批次 StandardCode
        var batch = await SeedBatchAsync(ctx, "2602-151", "C2505406", "WO-NOT-EXISTS", "S30403", "GB/T 14976-2012");
        // 工单不存在 → StandardGrade 为空；快览标准号故意无空白
        await SeedQuickViewAsync(ctx, "GB/T14976-2012", "GB/T 7735-A级", "ASTM E213");

        var date = new DateTime(2026, 12, 13);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), date);

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().HaveCount(2);
        var eddy = result.Single(r => r.InspectionType == nameof(SectionKeys.EddyCurrent));
        eddy.ProductStandard.Should().Be("GB/T 14976-2012");
        eddy.StandardGrade.Should().BeNull();
        eddy.InspectionStandard.Should().Be("GB/T 7735");
        eddy.InspectionGrade.Should().Be("A级");

        // 无 "-" → 整串为检验标准、等级留空
        var ultra = result.Single(r => r.InspectionType == nameof(SectionKeys.Ultrasonic));
        ultra.InspectionStandard.Should().Be("ASTM E213");
        ultra.InspectionGrade.Should().BeNull();
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_快览值为占位横杠_检验标准与等级留空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B001", "H1", "WO-001", "304", "GB/T 14976");
        await SeedQuickViewAsync(ctx, "GB/T 14976", "-", "-");
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), new DateTime(2026, 12, 1));
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), new DateTime(2026, 12, 1));

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().HaveCount(2);
        result.Should().OnlyContain(r => r.InspectionStandard == null && r.InspectionGrade == null);
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_同批号项目日期但检验员不同_不排除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B-INSP");
        var date = new DateTime(2026, 12, 12);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date);
        // 报告检验员与记录不同 → 不算已有报告
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B-INSP", date,
            inspector: "王五", isFixedLength: true, fixedLength: "6000mm");

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_同批号项目日期检验员但定尺长度不同_不排除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B-LEN");
        var date = new DateTime(2026, 12, 12);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Ultrasonic), date,
            isFixedLength: true, fixedLength: "6000mm");
        // 定尺长度不同 → 不算已有报告
        await SeedAsync(ctx, nameof(SectionKeys.Ultrasonic), "B-LEN", date,
            inspector: "刘桂芳(YG041)", isFixedLength: true, fixedLength: "7000mm");

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_定尺长度写法不同归一后视为相同_排除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B-NORM");
        var date = new DateTime(2026, 12, 12);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date,
            isFixedLength: true, fixedLength: "6000mm");
        // 报告侧纯数值（无 mm 后缀）→ 归一后同值 → 排除
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B-NORM", date,
            inspector: "刘桂芳(YG041)", isFixedLength: true, fixedLength: "6000");

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_非定尺忽略定尺长度_排除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B-NONFIX");
        var date = new DateTime(2026, 12, 12);
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.EddyCurrent), date,
            isFixedLength: false, fixedLength: null);
        // 报告非定尺（即便定尺长度列有历史残留值）→ 定尺长度不参与键 → 排除
        await SeedAsync(ctx, nameof(SectionKeys.EddyCurrent), "B-NONFIX", date,
            inspector: "刘桂芳(YG041)", isFixedLength: false, fixedLength: "6000mm");

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingInspectionRecordsAsync_无涡流超声记录_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await SeedBatchAsync(ctx, "B001");
        await SeedInspectionRecordAsync(ctx, batch, nameof(SectionKeys.Inspection), new DateTime(2026, 12, 1));

        var result = await svc.GetPendingInspectionRecordsAsync();

        result.Should().BeEmpty();
    }
}
