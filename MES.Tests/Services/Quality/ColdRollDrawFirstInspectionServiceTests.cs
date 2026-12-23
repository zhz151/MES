using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 轧拉首检服务测试：CRUD、字段校验、工段固定冷轧/冷拔、批次带出、附件上限、打印列护栏。
/// </summary>
public class ColdRollDrawFirstInspectionServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();
    private readonly Mock<IProcessDefinitionService> _processDefinitionService = new();
    private readonly Mock<ISectionNameDisplayService> _sectionNameDisplayService = new();
    private readonly Mock<IOperatorNameValidator> _operatorNameValidator = new();

    public ColdRollDrawFirstInspectionServiceTests()
    {
        _storage.SetupGet(s => s.MaxFileSizeBytes).Returns(5 * 1024 * 1024);
        _storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored.jpg");
        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
        _storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _processDefinitionService.Setup(s => s.GetProcessNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
        _sectionNameDisplayService.Setup(s => s.GetSectionNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
    }

    private ColdRollDrawFirstInspectionService CreateService(
        AppDbContext ctx, Mock<IOperatorNameValidator>? operatorNameValidator = null,
        IBatchPlanService? batchPlanService = null,
        IConfigParameterService? configService = null)
        => new(ctx,
            new MemoryCache(new MemoryCacheOptions()), _storage.Object,
            _processDefinitionService.Object, _sectionNameDisplayService.Object,
            (operatorNameValidator ?? _operatorNameValidator).Object,
            configService: configService,
            batchPlanService: batchPlanService);

    private async Task<ProductionBatch> SeedBatchAsync(AppDbContext ctx, string batchNo = "BATCH001")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = "219*8",
            Status = BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = "WO-001",
            SalesOrderNo = "SO-001",
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            TechnicalRequirements = "NORMAL",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1)
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private async Task<ProcessGroup> SeedProcessGroupAsync(
        AppDbContext ctx, int batchId, string processName = "60冷轧",
        string? spec = "168*6", int seq = 1, int? coldRolling = 2, int? coldDraw = null)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            ProductionBatchNo = "BATCH001",
            SequenceNumber = seq,
            ProcessName = processName,
            ManufacturingSpec = spec,
            ColdRolling = coldRolling,
            ColdDraw = coldDraw
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    private static CreateColdRollDrawFirstInspectionRequest CreateRequest()
        => new()
        {
            InspectionTime = new DateTime(2026, 12, 23, 9, 30, 0),
            Operator = "李四",
            EquipmentNo = "EQ-01",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.ColdRolling,
            InspectionQuantity = 5,
            AppearanceResult = FirstInspectionItemResult.Smooth,
            InnerHoleResult = FirstInspectionItemResult.Smooth,
            MeetsRequirement = true
        };

    // ========== GetAllAsync ==========

    [Fact]
    public async Task GetAllAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_关键字与日期区间过滤()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.AdditionalProblemDescription = "外径偏大";
        await svc.CreateAsync(req);

        var byBatch = await svc.GetAllAsync(new QueryParams { Keyword = "BATCH001" });
        var byOp = await svc.GetAllAsync(new QueryParams { Keyword = "李四" });
        var byDesc = await svc.GetAllAsync(new QueryParams { Keyword = "偏大" });
        var none = await svc.GetAllAsync(new QueryParams { Keyword = "不存在" });
        var hit = await svc.GetAllAsync(new QueryParams
        {
            ReportDateFrom = new DateTime(2026, 12, 23),
            ReportDateTo = new DateTime(2026, 12, 23)
        });
        var miss = await svc.GetAllAsync(new QueryParams
        {
            ReportDateFrom = new DateTime(2026, 12, 24),
            ReportDateTo = new DateTime(2026, 12, 25)
        });

        byBatch.TotalCount.Should().Be(1);
        byOp.TotalCount.Should().Be(1);
        byDesc.TotalCount.Should().Be(1);
        none.TotalCount.Should().Be(0);
        hit.TotalCount.Should().Be(1);
        miss.TotalCount.Should().Be(0);
    }

    // ========== CreateAsync 校验 ==========

    [Fact]
    public async Task CreateAsync_生产批号不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.ProductionBatchNo = "NOPE";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*NOPE*");
    }

    [Fact]
    public async Task CreateAsync_操作人为空白_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.Operator = "   ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("操作人不能为空");
    }

    [Fact]
    public async Task CreateAsync_首检支数不为正_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.InspectionQuantity = 0;

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("首检支数必须大于 0");
    }

    [Fact]
    public async Task CreateAsync_外表未选_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.AppearanceResult = null;

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("请选择检项-外表");
    }

    [Fact]
    public async Task CreateAsync_内孔未选_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.InnerHoleResult = null;

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("请选择检项-内孔");
    }

    [Fact]
    public async Task CreateAsync_符合要求为否且现场处理为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.MeetsRequirement = false;
        req.OnSiteAction = "  ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*现场处理不能为空*");
    }

    [Fact]
    public async Task CreateAsync_符合要求为是_现场处理清空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.MeetsRequirement = true;
        req.OnSiteAction = "不应保留";

        var dto = await svc.CreateAsync(req);

        dto.MeetsRequirement.Should().BeTrue();
        dto.OnSiteAction.Should().BeNull();
    }

    [Theory]
    [InlineData("Straighten")]
    [InlineData("Packing")]
    [InlineData("随便")]
    public async Task CreateAsync_工段非冷轧冷拔_抛业务异常(string section)
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.SectionName = section;

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("工段只能是冷轧或冷拔");
    }

    // ========== CreateAsync 正向 ==========

    [Fact]
    public async Task CreateAsync_空白工段默认冷轧_冷拔保留_序号对齐生产模式()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id, coldRolling: 2, coldDraw: 3);
        var svc = CreateService(ctx);

        var req1 = CreateRequest();
        req1.SectionName = null;
        var def = await svc.CreateAsync(req1);

        var req2 = CreateRequest();
        req2.SectionName = SectionKeys.ColdDraw;
        var draw = await svc.CreateAsync(req2);

        def.SectionName.Should().Be(SectionKeys.ColdRolling);
        def.SequenceNumber.Should().Be(2);
        draw.SectionName.Should().Be(SectionKeys.ColdDraw);
        draw.SequenceNumber.Should().Be(3);
    }

    [Fact]
    public async Task CreateAsync_冗余批次字段与默认数据来源()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.Operator = "  张三  ";
        req.OuterDiameterRange = "  60.5~61.0 ";
        req.InnerHoleResult = FirstInspectionItemResult.SpotPrint;

        var dto = await svc.CreateAsync(req);

        dto.Operator.Should().Be("张三");
        dto.WorkOrderNo.Should().Be("WO-001");
        dto.PlantGrade.Should().Be("304");
        dto.ProductionBatchId.Should().Be(batch.Id);
        dto.ProcessGroupId.Should().Be(pg.Id);
        dto.OuterDiameterRange.Should().Be("60.5~61.0");
        dto.AppearanceResult.Should().Be(FirstInspectionItemResult.Smooth);
        dto.InnerHoleResult.Should().Be(FirstInspectionItemResult.SpotPrint);
        dto.DataSource.Should().Be("MANUAL");
        dto.InspectionTime.Should().Be(new DateTime(2026, 12, 23, 9, 30, 0));
    }

    [Fact]
    public async Task CreateAsync_操作人不在启用员工表_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var validatorMock = new Mock<IOperatorNameValidator>();
        validatorMock
            .Setup(x => x.EnsureValidOrThrowAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ThrowsAsync(new BusinessException("操作人「李四」不在启用员工表中"));
        var svc = CreateService(ctx, validatorMock);

        var act = () => svc.CreateAsync(CreateRequest());

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在启用员工表*");
    }

    // ========== UpdateAsync / DeleteAsync ==========

    [Fact]
    public async Task UpdateAsync_记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = new UpdateColdRollDrawFirstInspectionRequest
        {
            InspectionTime = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            InspectionQuantity = 1,
            AppearanceResult = FirstInspectionItemResult.Smooth,
            InnerHoleResult = FirstInspectionItemResult.Smooth,
            MeetsRequirement = true
        };

        var act = () => svc.UpdateAsync(999, req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_操作人留空保留原值_工段与结果更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id, coldRolling: 2, coldDraw: 3);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var updated = await svc.UpdateAsync(created.Id, new UpdateColdRollDrawFirstInspectionRequest
        {
            InspectionTime = new DateTime(2026, 12, 24, 10, 15, 0),
            Operator = null,
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.ColdDraw,
            InspectionQuantity = 8,
            AppearanceResult = FirstInspectionItemResult.RollingBurr,
            InnerHoleResult = FirstInspectionItemResult.Smooth,
            MeetsRequirement = false,
            OnSiteAction = "停机检查"
        });

        updated.Operator.Should().Be("李四");
        updated.SectionName.Should().Be(SectionKeys.ColdDraw);
        updated.SequenceNumber.Should().Be(3);
        updated.InspectionQuantity.Should().Be(8);
        updated.AppearanceResult.Should().Be(FirstInspectionItemResult.RollingBurr);
        updated.MeetsRequirement.Should().BeFalse();
        updated.OnSiteAction.Should().Be("停机检查");
    }

    [Fact]
    public async Task DeleteAsync_记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== LookupBatchAsync ==========

    [Fact]
    public async Task LookupBatchAsync_批号不存在_返回null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("NOPE");

        result.Should().BeNull();
    }

    [Fact]
    public async Task LookupBatchAsync_返回工单号工厂牌号与生产模式选项()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id, coldRolling: 2);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.ProductionBatchId.Should().Be(batch.Id);
        result.WorkOrderNo.Should().Be("WO-001");
        result.PlantGrade.Should().Be("304");
        result.ProcessGroups.Should().HaveCount(1);
        result.ProcessGroups[0].ProcessName.Should().Be("60冷轧");
        result.ProcessGroups[0].ManufacturingSpec.Should().Be("168*6");
    }

    // ========== 附件 ==========

    [Fact]
    public async Task AddAttachmentAsync_超过上限_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var dto = await svc.CreateAsync(CreateRequest());

        for (var i = 0; i < svc.MaxAttachmentCount; i++)
        {
            using var ms = new MemoryStream(new byte[] { 1, 2, 3 });
            await svc.AddAttachmentAsync(dto.Id, ms, $"p{i}.jpg", "image/jpeg");
        }

        using var extra = new MemoryStream(new byte[] { 1, 2, 3 });
        var act = () => svc.AddAttachmentAsync(dto.Id, extra, "extra.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
    }

    // ========== 打印 ==========

    [Fact]
    public async Task PrintBatchAsync_未注册打印列_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var dto = await svc.CreateAsync(CreateRequest());

        var act = () => svc.PrintBatchAsync(new[] { dto.Id }, new List<PrintColumnDef>
        {
            new() { Key = "NotRegisteredColumn", Label = "未注册" }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*未在服务端打印投影*");
    }

    // ========== GetEquipmentBoardAsync（设备轧拉看板） ==========

    private static async Task SeedEquipmentAsync(
        AppDbContext ctx, string name, string location, string? relatedSection, string? shortName = null)
    {
        ctx.Equipment.Add(new MES.Data.Entities.Equipment.Equipment
        {
            EquipmentCode = "EQ-" + Guid.NewGuid().ToString("N")[..8],
            EquipmentName = name,
            EquipmentShortName = shortName,
            Location = location,
            RelatedSection = relatedSection,
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedInspectionAsync(
        AppDbContext ctx, string? equipmentNo, DateTime inspectionTime,
        string batchNo = "BATCH001", string? workOrderNo = "WO-001",
        string sectionName = SectionKeys.ColdRolling, string? spec = "168*6",
        string operatorName = "李四", bool meetsRequirement = true,
        string? dataSource = DataSourceKeys.Scan)
    {
        ctx.ColdRollDrawFirstInspections.Add(new MES.Data.Entities.Quality.ColdRollDrawFirstInspection
        {
            InspectionTime = inspectionTime,
            Operator = operatorName,
            EquipmentNo = equipmentNo,
            DataSource = dataSource,
            ProductionBatchId = 1,
            ProductionBatchNo = batchNo,
            WorkOrderNo = workOrderNo,
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = spec,
            SectionName = sectionName,
            SequenceNumber = 1,
            InspectionQuantity = 1,
            MeetsRequirement = meetsRequirement,
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedProductionRecordAsync(
        AppDbContext ctx, string equipmentName, DateTime createTime,
        string batchNo = "BATCH001",
        string sectionName = SectionKeys.ColdRolling, string? spec = "168*6",
        string operatorName = "李四", string? dataSource = DataSourceKeys.Scan)
    {
        var record = new MES.Data.Entities.Batch.ProductionRecord
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = spec,
            SectionName = sectionName,
            SequenceNumber = 1,
            ExecDate = createTime.Date,
            EquipmentName = equipmentName,
            Operator = operatorName,
            Quantity = 1,
            ProductionBatchNo = batchNo,
            DataSource = dataSource,
        };
        ctx.ProductionRecords.Add(record);
        await ctx.SaveChangesAsync();
        // CreatedTime 由 AppDbContext 在 Added 时回填为当前时间 → 先落库再回写历史时间，模拟扫码提交时刻
        record.CreatedTime = new DateTimeOffset(createTime);
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_仅冷轧冷拔设备_按区域车间与设备名称排序()
    {
        var ctx = CreateDbContext();
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备C", "B区", $"{SectionKeys.Degrease},{SectionKeys.ColdDraw},{SectionKeys.OilPipeCut}");
        await SeedEquipmentAsync(ctx, "无关设备", "A区", SectionKeys.Degrease);
        await SeedEquipmentAsync(ctx, "空关联设备", "A区", null);
        var svc = CreateService(ctx);

        var result = await svc.GetEquipmentBoardAsync(new DateTime(2026, 12, 23, 12, 0, 0));

        result.Select(r => r.EquipmentName).Should().Equal("设备A", "设备B", "设备C");
        result.All(r => !r.HasRecord).Should().BeTrue();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_无冷轧冷拔设备_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedEquipmentAsync(ctx, "无关设备", "A区", SectionKeys.Degrease);
        var svc = CreateService(ctx);

        var result = await svc.GetEquipmentBoardAsync(new DateTime(2026, 12, 23, 12, 0, 0));

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_窗口内取最新扫码首检_忽略未来与超窗_手工登记不取()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备C", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备D", "A区", SectionKeys.ColdRolling);

        // 设备A：窗口起点前一条、窗口内 11:30 一条、未来 13:00 一条、当前时刻 12:00 一条（最新）
        await SeedInspectionAsync(ctx, "设备A", now.AddHours(-14).AddSeconds(-1), batchNo: "BATCH-OUT");
        await SeedInspectionAsync(ctx, "设备A", now.AddMinutes(-30), batchNo: "BATCH001");
        await SeedInspectionAsync(ctx, "设备A", now.AddHours(1), batchNo: "BATCH-FUTURE");
        await SeedInspectionAsync(ctx, "设备A", now, batchNo: "BATCH-NOW", operatorName: "边界现在", meetsRequirement: false);
        // 设备B：仅窗口外
        await SeedInspectionAsync(ctx, "设备B", now.AddHours(-14).AddSeconds(-1), batchNo: "BATCH-OLD");
        // 设备C：窗口内但为手工登记（MANUAL）
        await SeedInspectionAsync(ctx, "设备C", now.AddMinutes(-5), batchNo: "BATCH-MANUAL", dataSource: DataSourceKeys.Manual);
        // 设备D：仅其它设备的记录
        await SeedInspectionAsync(ctx, "设备X", now.AddMinutes(-10), batchNo: "BATCH-OTHER");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        var a = result.Single(r => r.EquipmentName == "设备A");
        a.HasRecord.Should().BeTrue();
        a.ProductionBatchNo.Should().Be("BATCH-NOW");
        a.Operator.Should().Be("边界现在");
        a.MeetsRequirement.Should().BeFalse();
        a.ScanInspectionTime.Should().Be(now);
        a.ScanReportTime.Should().BeNull();

        result.Single(r => r.EquipmentName == "设备B").HasRecord.Should().BeFalse();
        result.Single(r => r.EquipmentName == "设备C").HasRecord.Should().BeFalse();
        result.Single(r => r.EquipmentName == "设备D").HasRecord.Should().BeFalse();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_设备名简写优先_匹配忽略大小写与首尾空格()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "冷轧一号机", "A区", SectionKeys.ColdRolling, shortName: "EQ-A");
        await SeedEquipmentAsync(ctx, "冷轧二号机", "A区", SectionKeys.ColdRolling, shortName: "EQ-B");
        await SeedInspectionAsync(ctx, " eq-a ", now.AddMinutes(-5), batchNo: "BATCH001");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        var a = result.Single(r => r.EquipmentName == "EQ-A");
        a.HasRecord.Should().BeTrue();
        a.ProductionBatchNo.Should().Be("BATCH001");
        a.ScanInspectionTime.Should().Be(now.AddMinutes(-5));
        result.Single(r => r.EquipmentName == "EQ-B").HasRecord.Should().BeFalse();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_扫码报工在窗口内即活跃_报工时取CreatedTime且无首检时首检字段为空()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备C", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备D", "A区", SectionKeys.ColdRolling);

        // 设备A：仅扫码报工（冷轧）
        await SeedProductionRecordAsync(ctx, "设备A", now.AddHours(-2), batchNo: "BATCH-RPT",
            operatorName: "王五", spec: "88*4");
        // 设备B：扫码报工但工段为去油（非冷轧/冷拔）→ 不计
        await SeedProductionRecordAsync(ctx, "设备B", now.AddMinutes(-5), batchNo: "BATCH-DEGREASE",
            sectionName: SectionKeys.Degrease);
        // 设备C：冷拔报工但为手工登记 → 不计
        await SeedProductionRecordAsync(ctx, "设备C", now.AddMinutes(-5), batchNo: "BATCH-MANUAL",
            sectionName: SectionKeys.ColdDraw, dataSource: DataSourceKeys.Manual);
        // 设备D：冷拔扫码报工在窗口内 → 活跃
        await SeedProductionRecordAsync(ctx, "设备D", now.AddMinutes(-10), batchNo: "BATCH-DRAW",
            sectionName: SectionKeys.ColdDraw, operatorName: "赵六");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        var a = result.Single(r => r.EquipmentName == "设备A");
        a.HasRecord.Should().BeTrue();
        a.ProductionBatchNo.Should().Be("BATCH-RPT");
        a.SectionName.Should().Be(SectionKeys.ColdRolling);
        a.ManufacturingSpec.Should().Be("88*4");
        a.Operator.Should().Be("王五");
        a.ScanReportTime.Should().Be(now.AddHours(-2));
        a.ScanInspectionTime.Should().BeNull();
        a.WorkOrderNo.Should().BeNull();
        a.MeetsRequirement.Should().BeNull();

        result.Single(r => r.EquipmentName == "设备B").HasRecord.Should().BeFalse();
        result.Single(r => r.EquipmentName == "设备C").HasRecord.Should().BeFalse();

        var d = result.Single(r => r.EquipmentName == "设备D");
        d.HasRecord.Should().BeTrue();
        d.ProductionBatchNo.Should().Be("BATCH-DRAW");
        d.SectionName.Should().Be(SectionKeys.ColdDraw);
        d.ScanReportTime.Should().Be(now.AddMinutes(-10));
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_首检与报工取较新一条定在产批次_两时点并存()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备C", "A区", SectionKeys.ColdRolling);

        // 设备A：首检 BATCH-OLD（3h 前）+ 报工 BATCH-NEW（1h 前）→ 在产批次取较新的 BATCH-NEW
        await SeedInspectionAsync(ctx, "设备A", now.AddHours(-3), batchNo: "BATCH-OLD");
        await SeedProductionRecordAsync(ctx, "设备A", now.AddHours(-1), batchNo: "BATCH-NEW", operatorName: "最新操作人");
        // 设备B：同批次首检（2h 前）+ 报工（30min 前）→ 两时点并存，字段来自该批次首检
        await SeedInspectionAsync(ctx, "设备B", now.AddHours(-2), batchNo: "BATCH001",
            workOrderNo: "WO-001", meetsRequirement: true);
        await SeedProductionRecordAsync(ctx, "设备B", now.AddMinutes(-30), batchNo: "BATCH001");
        // 设备C：同批次报工（3h 前）+ 首检（1h 前）→ max 取首检时间，仍在窗口内
        await SeedProductionRecordAsync(ctx, "设备C", now.AddHours(-3), batchNo: "BATCH-C");
        await SeedInspectionAsync(ctx, "设备C", now.AddHours(-1), batchNo: "BATCH-C", workOrderNo: "WO-C");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        var a = result.Single(r => r.EquipmentName == "设备A");
        a.HasRecord.Should().BeTrue();
        a.ProductionBatchNo.Should().Be("BATCH-NEW");
        a.Operator.Should().Be("最新操作人");
        a.ScanReportTime.Should().Be(now.AddHours(-1));
        a.ScanInspectionTime.Should().BeNull();
        a.WorkOrderNo.Should().BeNull();

        var b = result.Single(r => r.EquipmentName == "设备B");
        b.HasRecord.Should().BeTrue();
        b.ProductionBatchNo.Should().Be("BATCH001");
        b.WorkOrderNo.Should().Be("WO-001");
        b.MeetsRequirement.Should().BeTrue();
        b.ScanInspectionTime.Should().Be(now.AddHours(-2));
        b.ScanReportTime.Should().Be(now.AddMinutes(-30));

        var c = result.Single(r => r.EquipmentName == "设备C");
        c.HasRecord.Should().BeTrue();
        c.ProductionBatchNo.Should().Be("BATCH-C");
        c.WorkOrderNo.Should().Be("WO-C");
        c.ScanInspectionTime.Should().Be(now.AddHours(-1));
        c.ScanReportTime.Should().Be(now.AddHours(-3));
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_活跃窗口取配置_配置8小时后10小时前记录视为空置()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedInspectionAsync(ctx, "设备A", now.AddHours(-10), batchNo: "BATCH-10H");

        // 默认窗口 12h → 10h 前仍在窗口内
        var defaultSvc = CreateService(ctx);
        (await defaultSvc.GetEquipmentBoardAsync(now)).Single().HasRecord.Should().BeTrue();

        // 配置 8h → 10h 前超出窗口 → 设备空置
        var configService = new Mock<IConfigParameterService>();
        configService.Setup(s => s.GetConfigMapAsync(EquipmentThresholdKeys.Category))
            .ReturnsAsync(new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
            {
                [EquipmentThresholdKeys.ScanActiveWindowHoursKey] = 8m
            });
        var configuredSvc = CreateService(ctx, configService: configService.Object);
        var configured = (await configuredSvc.GetEquipmentBoardAsync(now)).Single();
        configured.HasRecord.Should().BeFalse();
        configured.ScanInspectionTime.Should().BeNull();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_扫码报工超窗口视为空置_窗口内视为活跃()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedProductionRecordAsync(ctx, "设备A", now.AddHours(-12).AddMinutes(-1), batchNo: "BATCH-OUT");
        await SeedProductionRecordAsync(ctx, "设备B", now.AddHours(-11), batchNo: "BATCH-IN");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        result.Single(r => r.EquipmentName == "设备A").HasRecord.Should().BeFalse();
        var b = result.Single(r => r.EquipmentName == "设备B");
        b.HasRecord.Should().BeTrue();
        b.ProductionBatchNo.Should().Be("BATCH-IN");
        b.ScanReportTime.Should().Be(now.AddHours(-11));
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_紧急等级关联产检执行计划_无计划记录为null()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedEquipmentAsync(ctx, "设备B", "A区", SectionKeys.ColdRolling);
        await SeedInspectionAsync(ctx, "设备A", now.AddMinutes(-5), batchNo: "BATCH-URGENT");
        await SeedInspectionAsync(ctx, "设备B", now.AddMinutes(-5), batchNo: "BATCH-NOPLAN");

        var planService = new Mock<IBatchPlanService>();
        planService.Setup(s => s.GetPlanFlowLevelMapAsync())
            .ReturnsAsync(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["batch-urgent"] = 1 });

        var svc = CreateService(ctx, batchPlanService: planService.Object);
        var result = await svc.GetEquipmentBoardAsync(now);

        result.Single(r => r.EquipmentName == "设备A").PlanFlowLevel.Should().Be(1);
        result.Single(r => r.EquipmentName == "设备B").PlanFlowLevel.Should().BeNull();
    }

    [Fact]
    public async Task GetEquipmentBoardAsync_未注入产检计划服务_等级为null不报错()
    {
        var ctx = CreateDbContext();
        var now = new DateTime(2026, 12, 23, 12, 0, 0);
        await SeedEquipmentAsync(ctx, "设备A", "A区", SectionKeys.ColdRolling);
        await SeedInspectionAsync(ctx, "设备A", now.AddMinutes(-5), batchNo: "BATCH001");

        var svc = CreateService(ctx);
        var result = await svc.GetEquipmentBoardAsync(now);

        result.Single().PlanFlowLevel.Should().BeNull();
    }
}
