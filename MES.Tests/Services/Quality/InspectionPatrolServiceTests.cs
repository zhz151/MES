using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 巡检单服务测试：CRUD、巡检内容/结果判定/现场处理/上报、批次带出、附件上限与磁盘联动、打印、扫码定位。
/// </summary>
public class InspectionPatrolServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();
    private readonly Mock<IProcessDefinitionService> _processDefinitionService = new();
    private readonly Mock<ISectionNameDisplayService> _sectionNameDisplayService = new();
    private readonly Mock<IOperatorNameValidator> _operatorNameValidator = new();

    public InspectionPatrolServiceTests()
    {
        _storage.SetupGet(s => s.MaxFileSizeBytes).Returns(5 * 1024 * 1024);
        _storage.Setup(s => s.SaveAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("stored.jpg");
        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new byte[] { 1, 2, 3 });
        _storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // 打印用：生产模式/工段显示名映射（测试不关心中文，返回空表走常量兜底）
        _processDefinitionService.Setup(s => s.GetProcessNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
        _sectionNameDisplayService.Setup(s => s.GetSectionNameMapAsync())
            .ReturnsAsync(new Dictionary<string, string>());
    }

    private InspectionPatrolService CreateService(AppDbContext ctx, IConfigParameterService? configService = null)
        => new(ctx,
            new MemoryCache(new MemoryCacheOptions()), _storage.Object,
            _processDefinitionService.Object, _sectionNameDisplayService.Object,
            _operatorNameValidator.Object, configService);

    private static IConfigParameterService CreateConfigService(Dictionary<string, decimal> map)
    {
        var mock = new Mock<IConfigParameterService>();
        mock.Setup(s => s.GetConfigMapAsync(It.IsAny<string>())).ReturnsAsync(map);
        return mock.Object;
    }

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
        string? spec = "168*6", int seq = 1, int? straighten = 2)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            ProductionBatchNo = "BATCH001",
            SequenceNumber = seq,
            ProcessName = processName,
            ManufacturingSpec = spec,
            Straighten = straighten
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        return pg;
    }

    private static CreateInspectionPatrolRequest CreateRequest(
        InspectionResultJudgment judgment = InspectionResultJudgment.Pass,
        bool needReport = false,
        string content = "外径尺寸 12.3mm，表面无异常")
    {
        return new CreateInspectionPatrolRequest
        {
            PatrolDate = DateTime.Today,
            Inspector = "李四",
            DataSource = "MANUAL",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            ProductionUnit = "一车间",
            InspectionContent = content,
            ResultJudgment = judgment,
            OnSiteAction = judgment == InspectionResultJudgment.Fail ? "调整辊缝" : "不应保留",
            NeedReportToNcr = needReport
        };
    }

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
    public async Task GetAllAsync_关键字匹配工单号与巡检内容()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.CreateAsync(CreateRequest());

        var byWorkOrder = await svc.GetAllAsync(new QueryParams { Keyword = "WO-001" });
        var byContent = await svc.GetAllAsync(new QueryParams { Keyword = "外径尺寸" });
        var none = await svc.GetAllAsync(new QueryParams { Keyword = "不存在" });

        byWorkOrder.TotalCount.Should().Be(1);
        byContent.TotalCount.Should().Be(1);
        none.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_巡检日期区间过滤()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.CreateAsync(CreateRequest());

        var hit = await svc.GetAllAsync(new QueryParams
        {
            ReportDateFrom = DateTime.Today.AddDays(-1),
            ReportDateTo = DateTime.Today
        });
        var miss = await svc.GetAllAsync(new QueryParams
        {
            ReportDateFrom = DateTime.Today.AddDays(2),
            ReportDateTo = DateTime.Today.AddDays(3)
        });

        hit.TotalCount.Should().Be(1);
        miss.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_列表带出照片数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        var result = await svc.GetAllAsync(new QueryParams());

        result.Items.Should().HaveCount(1);
        result.Items[0].AttachmentCount.Should().Be(1);
    }

    // ========== CreateAsync ==========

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
    public async Task CreateAsync_巡检人为空白_抛业务异常()
    {
        // 巡检人校验由 DTO [Required] 下移到本方法（扫码链先在 ScanQualityService 补值再调用），
        // 用例锁死守卫仍在，避免「去掉 [Required]」演变成「完全不校验」。
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.Inspector = "   ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("巡检人不能为空");
    }

    [Fact]
    public async Task CreateAsync_巡检内容为空白_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest(content: "   ");

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*巡检内容*");
    }

    [Fact]
    public async Task CreateAsync_不合格未填现场处理_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest(InspectionResultJudgment.Fail);
        req.OnSiteAction = "  ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*现场处理*");
    }

    [Fact]
    public async Task CreateAsync_冗余批次字段并自动计算序号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var dto = await svc.CreateAsync(CreateRequest());

        dto.WorkOrderNo.Should().Be("WO-001");
        dto.PlantGrade.Should().Be("304");
        dto.ProductionBatchId.Should().Be(batch.Id);
        dto.ProcessGroupId.Should().Be(pg.Id);
        dto.SequenceNumber.Should().Be(2);              // 对齐生产模式 Straighten=2
        dto.DataSource.Should().Be("MANUAL");
        dto.InspectionContent.Should().Be("外径尺寸 12.3mm，表面无异常");
        dto.ResultJudgment.Should().Be(InspectionResultJudgment.Pass);
    }

    [Fact]
    public async Task CreateAsync_合格_清空现场处理与上报()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var req = CreateRequest(InspectionResultJudgment.Pass, needReport: true);
        var dto = await svc.CreateAsync(req);

        dto.ResultJudgment.Should().Be(InspectionResultJudgment.Pass);
        dto.OnSiteAction.Should().BeNull();
        dto.NeedReportToNcr.Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsync_不合格_保留现场处理与上报()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var dto = await svc.CreateAsync(CreateRequest(InspectionResultJudgment.Fail, needReport: true));

        dto.ResultJudgment.Should().Be(InspectionResultJudgment.Fail);
        dto.OnSiteAction.Should().Be("调整辊缝");
        dto.NeedReportToNcr.Should().BeTrue();
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_不存在_返回null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.GetByIdAsync(999)).Should().BeNull();
    }

    [Fact]
    public async Task GetByIdAsync_带出附件()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        var dto = await svc.GetByIdAsync(created.Id);

        dto.Should().NotBeNull();
        dto!.InspectionContent.Should().Be("外径尺寸 12.3mm，表面无异常");
        dto.Attachments.Should().HaveCount(1);
        dto.AttachmentCount.Should().Be(1);
    }

    // ========== UpdateAsync / DeleteAsync ==========

    [Fact]
    public async Task UpdateAsync_字段更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var updated = await svc.UpdateAsync(created.Id, new UpdateInspectionPatrolRequest
        {
            PatrolDate = DateTime.Today,
            Inspector = "王五",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            ProductionUnit = "二车间",
            InspectionContent = "壁厚检测正常",
            ResultJudgment = InspectionResultJudgment.Fail,
            OnSiteAction = "降速复核",
            NeedReportToNcr = true
        });

        updated.Inspector.Should().Be("王五");
        updated.ProductionUnit.Should().Be("二车间");
        updated.InspectionContent.Should().Be("壁厚检测正常");
        updated.ResultJudgment.Should().Be(InspectionResultJudgment.Fail);
        updated.OnSiteAction.Should().Be("降速复核");
        updated.NeedReportToNcr.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateInspectionPatrolRequest { ProductionBatchNo = "BATCH001" });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task DeleteAsync_连同附件磁盘文件一起删除()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        await svc.DeleteAsync(created.Id);

        _storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.Once);
        (await svc.GetByIdAsync(created.Id)).Should().BeNull();
        (await ctx.InspectionPatrolAttachments.CountAsync(a => a.PatrolId == created.Id)).Should().Be(0);
    }

    // ========== 筛选上下文 / 批次带出 / 在产候选 ==========

    [Fact]
    public async Task GetFilterContextsAsync_含各字段去重值()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.CreateAsync(CreateRequest());

        var ctxMap = await svc.GetFilterContextsAsync();

        ctxMap["Inspector"].Should().Contain("李四");
        ctxMap["ProductionBatchNo"].Should().Contain("BATCH001");
        ctxMap["ProcessName"].Should().Contain("60冷轧");
        ctxMap["ProductionUnit"].Should().Contain("一车间");
        ctxMap["PatrolDate"].Should().Contain(DateTime.Today.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task LookupBatchAsync_不存在返回null_存在带出生产模式与工段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        (await svc.LookupBatchAsync("NOPE")).Should().BeNull();

        var hit = await svc.LookupBatchAsync("BATCH001");

        hit.Should().NotBeNull();
        hit!.ProductionBatchId.Should().Be(batch.Id);
        hit.WorkOrderNo.Should().Be("WO-001");
        hit.PlantGrade.Should().Be("304");
        hit.ProcessGroups.Should().HaveCount(1);
        hit.ProcessGroups[0].ProcessName.Should().Be("60冷轧");
        hit.ProcessGroups[0].Sections.Should().Contain(SectionKeys.Straighten);
    }

    [Fact]
    public async Task LookupBatchAsync_带出批次当前委外单位()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        // 厂内在产：CurrentOutsource 为空
        batch.CurrentOutsource = null;
        await ctx.SaveChangesAsync();

        var internalHit = await svc.LookupBatchAsync("BATCH001");
        internalHit!.CurrentOutsource.Should().BeNull();

        // 委外在产：CurrentOutsource 有值（前端据此带出「在产单位/车间」）
        batch.CurrentOutsource = "一车间";
        await ctx.SaveChangesAsync();

        var outsourceHit = await svc.LookupBatchAsync("BATCH001");
        outsourceHit!.CurrentOutsource.Should().Be("一车间");
    }

    [Fact]
    public async Task LookupBatchAsync_按批次当前位置建议工段_在产与待产两态()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        // 在产：当前工段未完工 → 建议当前工段，IsPending=false
        batch.CurrentGroupName = "60冷轧";
        batch.CurrentSectionName = SectionKeys.Straighten;
        batch.CurrentSectionCompleted = false;
        batch.NextSectionName = null;
        await ctx.SaveChangesAsync();

        var onCurrent = await svc.LookupBatchAsync("BATCH001");
        onCurrent!.SuggestedProcessGroupId.Should().Be(pg.Id);
        onCurrent.SuggestedSectionKey.Should().Be(SectionKeys.Straighten);
        onCurrent.SuggestedIsPending.Should().BeFalse();

        // 待产：当前工段已完工 → 建议下一工段，IsPending=true
        batch.CurrentSectionCompleted = true;
        batch.NextSectionName = SectionKeys.Straighten;
        await ctx.SaveChangesAsync();

        var pending = await svc.LookupBatchAsync("BATCH001");
        pending!.SuggestedProcessGroupId.Should().Be(pg.Id);
        pending.SuggestedSectionKey.Should().Be(SectionKeys.Straighten);
        pending.SuggestedIsPending.Should().BeTrue();
    }

    [Fact]
    public async Task GetPositionOptionsAsync_候选来自启用档案()
    {
        var ctx = CreateDbContext();
        ctx.OutsourceVendorProfiles.Add(new OutsourceVendorProfile
        {
            VendorCode = "V1", VendorName = "一车间", SectionName = SectionKeys.Straighten, IsActive = true
        });
        ctx.OutsourceVendorProfiles.Add(new OutsourceVendorProfile
        {
            VendorCode = "V2", VendorName = "停用车间", SectionName = SectionKeys.Straighten, IsActive = false
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var options = await svc.GetPositionOptionsAsync();

        options.ProductionUnits.Should().Contain("一车间").And.NotContain("停用车间");
    }

    // ========== 附件 ==========

    [Fact]
    public async Task AddAttachmentAsync_保存并记录大小()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        using var ms = new MemoryStream(new byte[42]);

        var att = await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            ms, "photo.jpg", "image/jpeg");

        att.PhotoType.Should().Be(InspectionPatrolPhotoTypes.Patrol);
        att.FileName.Should().Be("photo.jpg");
        att.SizeBytes.Should().Be(42);
        _storage.Verify(s => s.SaveAsync(It.IsAny<Stream>(), "photo.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddAttachmentAsync_超过张数上限_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        for (var i = 0; i < svc.MaxAttachmentPerType; i++)
            await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
                new MemoryStream(new byte[1]), $"{i}.jpg", "image/jpeg");

        var act = () => svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
    }

    [Fact]
    public async Task AddAttachmentAsync_张数上限读配置表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, CreateConfigService(new Dictionary<string, decimal>
        {
            [QualityThresholdKeys.PhotoMaxPerTypeKey] = 2m
        }));
        var created = await svc.CreateAsync(CreateRequest());
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "p0.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "p1.jpg", "image/jpeg");

        var act = () => svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "p2.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限（2 张）*");
    }

    [Fact]
    public async Task AddAttachmentAsync_类型无效_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var act = () => svc.AddAttachmentAsync(created.Id, "Bogus",
            new MemoryStream(new byte[1]), "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*类型无效*");
    }

    [Fact]
    public async Task AddAttachmentAsync_落库失败_回收已写盘文件且不留跟踪实体()
    {
        var ctx = CreateFailingDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        ctx.FailOnSave = true;

        var act = () => svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "orphan.jpg", "image/jpeg");

        await act.Should().ThrowAsync<InvalidOperationException>();
        // 文件已落盘但落库失败 → 必须回收磁盘文件，且不残留被跟踪实体（否则下次 SaveChanges 会重试插入）
        _storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.Once);
        ctx.ChangeTracker.Entries<InspectionPatrolAttachment>().Should().BeEmpty();
        (await ctx.InspectionPatrolAttachments.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AddAttachmentAsync_巡检单不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.AddAttachmentAsync(999, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task GetAttachmentContentAsync_返回文件内容_不存在返回null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        var att = await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        var content = await svc.GetAttachmentContentAsync(created.Id, att.Id);

        content.Should().NotBeNull();
        content!.Content.Should().Equal(1, 2, 3);
        content.ContentType.Should().Be("image/jpeg");
        (await svc.GetAttachmentContentAsync(created.Id, 9999)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAttachmentAsync_删除记录与磁盘文件()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        var att = await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

        await svc.DeleteAttachmentAsync(created.Id, att.Id);

        (await svc.GetAttachmentsAsync(created.Id)).Should().BeEmpty();
        _storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    // ========== 打印 ==========

    /// <summary>1×1 PNG（最小合法图片，用于验证照片嵌入渲染路径）</summary>
    private const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public async Task GetPrintPdfAsync_无照片_生成PDF()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest(InspectionResultJudgment.Fail, needReport: true));

        var pdf = await svc.GetPrintPdfAsync(created.Id);

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task GetPrintPdfAsync_含照片_嵌入图片不抛异常()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest(InspectionResultJudgment.Fail, needReport: true));
        await svc.AddAttachmentAsync(created.Id, InspectionPatrolPhotoTypes.Patrol,
            new MemoryStream(new byte[1]), "a.jpg", "image/jpeg");

        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Convert.FromBase64String(TinyPngBase64));

        var pdf = await svc.GetPrintPdfAsync(created.Id);

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task GetPrintPdfAsync_巡检单不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetPrintPdfAsync(999);

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ========== 按「批次+生产模式+工段」定位 ==========

    [Fact]
    public async Task GetByKeyAsync_按批次生产模式工段过滤_新到旧()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var older = await svc.CreateAsync(CreateRequest(content: "第一次巡检"));
        var newer = await svc.CreateAsync(CreateRequest(content: "第二次巡检"));

        // 干扰项：同批次同生产模式，但工段不同 → 不得命中
        var otherSection = CreateRequest();
        otherSection.SectionName = SectionKeys.Solution;
        await svc.CreateAsync(otherSection);

        var list = await svc.GetByKeyAsync("BATCH001", pg.Id, SectionKeys.Straighten);

        list.Should().HaveCount(2);
        list.Should().OnlyContain(d => d.ProductionBatchNo == "BATCH001"
                                      && d.ProcessGroupId == pg.Id
                                      && d.SectionName == SectionKeys.Straighten);
        // 新到旧：后建者在前
        list.Select(d => d.Id).Should().Equal(newer.Id, older.Id);
    }

    [Fact]
    public async Task GetByKeyAsync_批次号为空_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var list = await svc.GetByKeyAsync("", 1, SectionKeys.Straighten);

        list.Should().BeEmpty();
    }
}
