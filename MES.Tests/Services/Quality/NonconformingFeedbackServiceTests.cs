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
/// 自检反馈单服务测试：CRUD、工段归一化、批次带出、附件上限与磁盘联动。
/// </summary>
public class NonconformingFeedbackServiceTests : TestBase
{
    private readonly Mock<IAttachmentStorage> _storage = new();
    private readonly Mock<IProcessDefinitionService> _processDefinitionService = new();
    private readonly Mock<ISectionNameDisplayService> _sectionNameDisplayService = new();
    private readonly Mock<IOperatorNameValidator> _operatorNameValidator = new();

    public NonconformingFeedbackServiceTests()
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

    private NonconformingFeedbackService CreateService(
        AppDbContext ctx, Mock<IOperatorNameValidator>? operatorNameValidator = null,
        IConfigParameterService? configService = null)
        => new(ctx,
            new MemoryCache(new MemoryCacheOptions()), _storage.Object,
            _processDefinitionService.Object, _sectionNameDisplayService.Object,
            (operatorNameValidator ?? _operatorNameValidator).Object, configService);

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

    private static CreateNonconformingFeedbackRequest CreateRequest()
        => new()
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            ProblemDescription = "表面划伤"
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
    public async Task GetAllAsync_关键字匹配工单号与问题描述()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.OnSiteAction = "降速观察";
        await svc.CreateAsync(req);

        var byWorkOrder = await svc.GetAllAsync(new QueryParams { Keyword = "WO-001" });
        var byDesc = await svc.GetAllAsync(new QueryParams { Keyword = "划伤" });
        var byAction = await svc.GetAllAsync(new QueryParams { Keyword = "降速" });
        var none = await svc.GetAllAsync(new QueryParams { Keyword = "不存在" });

        byWorkOrder.TotalCount.Should().Be(1);
        byDesc.TotalCount.Should().Be(1);
        byAction.TotalCount.Should().Be(1);
        none.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_反馈日期区间过滤()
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
    public async Task CreateAsync_反馈人为空白_抛业务异常()
    {
        // 反馈人校验由 DTO [Required] 下移到本方法（扫码链先在 ScanQualityService 补值再调用），
        // 用例锁死守卫仍在，避免「去掉 [Required]」演变成「完全不校验」。
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.Reporter = "   ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("反馈人不能为空");
    }

    [Fact]
    public async Task CreateAsync_反馈人不在启用员工表_抛业务异常()
    {
        // 反馈人实名：必须命中启用员工表（与巡检人同口径）
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var validatorMock = new Mock<IOperatorNameValidator>();
        validatorMock
            .Setup(x => x.EnsureValidOrThrowAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ThrowsAsync(new BusinessException("反馈人「李四」不在启用员工表中，请选择有效反馈人"));
        var svc = CreateService(ctx, validatorMock);

        var act = () => svc.CreateAsync(CreateRequest());

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在启用员工表*");
    }

    [Fact]
    public async Task CreateAsync_问题描述为空白_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.ProblemDescription = "   ";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("问题描述不能为空");
    }

    [Fact]
    public async Task CreateAsync_现场处理前后空白_Trim后保存_空白置null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var req = CreateRequest();
        req.OnSiteAction = "  暂停生产  ";
        var trimmed = await svc.CreateAsync(req);

        var req2 = CreateRequest();
        req2.OnSiteAction = "   ";
        var blank = await svc.CreateAsync(req2);

        trimmed.OnSiteAction.Should().Be("暂停生产");
        blank.OnSiteAction.Should().BeNull();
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
    }

    [Fact]
    public async Task CreateAsync_工段名称前后空白_归一化后保留()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.SectionName = $"  {SectionKeys.Straighten}  ";

        var dto = await svc.CreateAsync(req);

        dto.SectionName.Should().Be(SectionKeys.Straighten);
    }

    [Fact]
    public async Task CreateAsync_缺工段_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var req = CreateRequest();
        req.SectionName = null;

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段*");
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_不存在_返回null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.GetByIdAsync(999);

        dto.Should().BeNull();
    }

    [Fact]
    public async Task GetByIdAsync_带出附件与张数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
        {
            FeedbackId = created.Id,
            FileName = "a.jpg",
            StoredName = "s1.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 10,
            SortOrder = 0
        });
        await ctx.SaveChangesAsync();

        var dto = await svc.GetByIdAsync(created.Id);

        dto.Should().NotBeNull();
        dto!.Attachments.Should().HaveCount(1);
        dto.AttachmentCount.Should().Be(1);
    }

    // ========== UpdateAsync / DeleteAsync ==========

    [Fact]
    public async Task UpdateAsync_更新反馈人与问题描述()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var updated = await svc.UpdateAsync(created.Id, new UpdateNonconformingFeedbackRequest
        {
            ReportDate = DateTime.Today,
            Reporter = "王五",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            ProblemDescription = "改描述",
            OnSiteAction = "  停机检查  "
        });

        updated.Reporter.Should().Be("王五");
        updated.ProblemDescription.Should().Be("改描述");
        updated.OnSiteAction.Should().Be("停机检查");
    }

    [Fact]
    public async Task UpdateAsync_问题描述为空白_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var act = () => svc.UpdateAsync(created.Id, new UpdateNonconformingFeedbackRequest
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            ProblemDescription = "   "
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("问题描述不能为空");
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateNonconformingFeedbackRequest { ProductionBatchNo = "BATCH001" });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task UpdateAsync_缺工段_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());

        var act = () => svc.UpdateAsync(created.Id, new UpdateNonconformingFeedbackRequest
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = null
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段*");
    }

    [Fact]
    public async Task DeleteAsync_连同附件磁盘文件一起删除()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        var created = await svc.CreateAsync(CreateRequest());
        ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
        {
            FeedbackId = created.Id,
            FileName = "a.jpg",
            StoredName = "s1.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 10
        });
        await ctx.SaveChangesAsync();

        await svc.DeleteAsync(created.Id);

        _storage.Verify(s => s.DeleteAsync("s1.jpg", It.IsAny<CancellationToken>()), Times.Once);
        (await svc.GetByIdAsync(created.Id)).Should().BeNull();
    }

    // ========== 筛选上下文 / 批次带出 ==========

    [Fact]
    public async Task GetFilterContextsAsync_含各字段去重值()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);
        await svc.CreateAsync(CreateRequest());

        var ctxMap = await svc.GetFilterContextsAsync();

        ctxMap["Reporter"].Should().Contain("李四");
        ctxMap["ProductionBatchNo"].Should().Contain("BATCH001");
        ctxMap["ProcessName"].Should().Contain("60冷轧");
        ctxMap["ReportDate"].Should().Contain(DateTime.Today.ToString("yyyy-MM-dd"));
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
        hit!.WorkOrderNo.Should().Be("WO-001");
        hit.PlantGrade.Should().Be("304");
        hit.ProcessGroups.Should().HaveCount(1);
        hit.ProcessGroups[0].ProcessName.Should().Be("60冷轧");
        hit.ProcessGroups[0].Sections.Should().Contain(SectionKeys.Straighten);
    }

    [Fact]
    public async Task LookupBatchAsync_批次含附加成检_标记HasAdditionalFinalInspection()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var without = await svc.LookupBatchAsync("BATCH001");
        without!.HasAdditionalFinalInspection.Should().BeFalse();

        // 补一道「附加成检」生产模式 → 成检类型推导依据翻转
        await SeedProcessGroupAsync(ctx, batch.Id,
            processName: ProcessKeys.AdditionalFinalInspection, spec: "168*6", seq: 3, straighten: null);

        var withAdd = await svc.LookupBatchAsync("BATCH001");

        withAdd!.HasAdditionalFinalInspection.Should().BeTrue();
        withAdd.ProcessGroups.Should().HaveCount(2);
    }

    [Fact]
    public async Task LookupBatchAsync_当前工段未完工_建议在产当前工段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentGroupName = "60冷轧";
        batch.CurrentSectionName = SectionKeys.Straighten;
        batch.CurrentSectionCompleted = false;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var hit = await svc.LookupBatchAsync("BATCH001");

        hit!.SuggestedProcessGroupId.Should().Be(pg.Id);
        hit.SuggestedSectionKey.Should().Be(SectionKeys.Straighten);
        hit.SuggestedIsPending.Should().BeFalse();
    }

    [Fact]
    public async Task LookupBatchAsync_当前工段已完工_建议待产下一工段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.CurrentGroupName = "60冷轧";
        batch.CurrentSectionName = SectionKeys.Straighten;
        batch.CurrentSectionCompleted = true;
        batch.NextSectionName = SectionKeys.Straighten;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var hit = await svc.LookupBatchAsync("BATCH001");

        hit!.SuggestedProcessGroupId.Should().Be(pg.Id);
        hit.SuggestedSectionKey.Should().Be(SectionKeys.Straighten);
        hit.SuggestedIsPending.Should().BeTrue();
    }

    [Fact]
    public async Task LookupBatchAsync_尚未开工_建议待产下一工段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var pg = await SeedProcessGroupAsync(ctx, batch.Id);
        batch.NextSectionName = SectionKeys.Straighten;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var hit = await svc.LookupBatchAsync("BATCH001");

        hit!.SuggestedProcessGroupId.Should().Be(pg.Id);
        hit.SuggestedSectionKey.Should().Be(SectionKeys.Straighten);
        hit.SuggestedIsPending.Should().BeTrue();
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

        var att = await svc.AddAttachmentAsync(created.Id, ms, "photo.jpg", "image/jpeg");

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
        for (var i = 0; i < svc.MaxAttachmentCount; i++)
        {
            ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
            {
                FeedbackId = created.Id,
                FileName = $"{i}.jpg",
                StoredName = $"s{i}.jpg",
                ContentType = "image/jpeg",
                SizeBytes = 1,
                SortOrder = i
            });
        }
        await ctx.SaveChangesAsync();
        using var ms = new MemoryStream(new byte[1]);

        var act = () => svc.AddAttachmentAsync(created.Id, ms, "x.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
    }

    [Fact]
    public async Task AddAttachmentAsync_张数上限读配置表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedProcessGroupAsync(ctx, batch.Id);
        var svc = CreateService(ctx, configService: CreateConfigService(new Dictionary<string, decimal>
        {
            [QualityThresholdKeys.PhotoMaxPerRecordKey] = 2m
        }));
        var created = await svc.CreateAsync(CreateRequest());
        using var ms1 = new MemoryStream(new byte[1]);
        using var ms2 = new MemoryStream(new byte[1]);
        using var ms3 = new MemoryStream(new byte[1]);
        await svc.AddAttachmentAsync(created.Id, ms1, "p0.jpg", "image/jpeg");
        await svc.AddAttachmentAsync(created.Id, ms2, "p1.jpg", "image/jpeg");

        var act = () => svc.AddAttachmentAsync(created.Id, ms3, "p2.jpg", "image/jpeg");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限（2 张）*");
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
        using var ms = new MemoryStream(new byte[1]);

        var act = () => svc.AddAttachmentAsync(created.Id, ms, "orphan.jpg", "image/jpeg");

        await act.Should().ThrowAsync<InvalidOperationException>();
        // 文件已落盘但落库失败 → 必须回收磁盘文件，且不残留被跟踪实体（否则下次 SaveChanges 会重试插入）
        _storage.Verify(s => s.DeleteAsync("stored.jpg", It.IsAny<CancellationToken>()), Times.Once);
        ctx.ChangeTracker.Entries<NonconformingFeedbackAttachment>().Should().BeEmpty();
        (await ctx.NonconformingFeedbackAttachments.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AddAttachmentAsync_反馈单不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        using var ms = new MemoryStream(new byte[1]);

        var act = () => svc.AddAttachmentAsync(999, ms, "x.jpg", "image/jpeg");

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
        var att = await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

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
        var att = await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[3]), "a.jpg", "image/jpeg");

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
        var created = await svc.CreateAsync(CreateRequest());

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
        var created = await svc.CreateAsync(CreateRequest());
        await svc.AddAttachmentAsync(created.Id, new MemoryStream(new byte[1]), "a.jpg", "image/jpeg");

        _storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Convert.FromBase64String(TinyPngBase64));

        var pdf = await svc.GetPrintPdfAsync(created.Id);

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task GetPrintPdfAsync_反馈单不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetPrintPdfAsync(999);

        await act.Should().ThrowAsync<BusinessException>();
    }
}
