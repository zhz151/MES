using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Services.Quality;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;

namespace MES.Tests.Services;

/// <summary>
/// NCR 不合格品报告服务测试：CRUD、状态变更、批次调取、筛选上下文、待处理卡片
/// </summary>
public class NcrServiceTests : TestBase
{
    private NcrService CreateService(AppDbContext ctx)
        => CreateService(ctx, Mock.Of<IAttachmentStorage>());

    private NcrService CreateService(AppDbContext ctx, IAttachmentStorage storage)
        => CreateService(ctx, storage, null);

    private NcrService CreateService(AppDbContext ctx, IOperationLogService operationLogService)
        => CreateService(ctx, Mock.Of<IAttachmentStorage>(), operationLogService);

    private NcrService CreateService(AppDbContext ctx, IAttachmentStorage storage, IOperationLogService? operationLogService)
    {
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        return new(ctx, Microsoft.Extensions.Logging.Abstractions.NullLogger<NcrService>.Instance, configMock.Object, new MemoryCache(new MemoryCacheOptions()), storage, operationLogService);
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

    /// <summary>过程检验记录（记录级：定位键含该记录 Id）；defectTotal = 严重次品支（2026-11-02 前为返整支数）</summary>
    private static QualityInspectionRecord NewProcessInspectionRecord(int batchId, int quantity, int defectTotal,
        string processName = "冷拔")
        => new()
        {
            ProductionBatchId = batchId,
            ProductionBatchNo = "BATCH001",
            ProcessName = processName,
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            InspectionDate = DateTime.Today,
            Quantity = quantity,
            QualifiedQuantity = quantity - defectTotal,
            DefectTotalQuantity = defectTotal,
            Inspector = "张三"
        };

    /// <summary>成品检验记录（组定位 = 批次 + 成检类型 + 检验项目）</summary>
    private static QualityInspectionRecord NewFinalInspectionRecord(int batchId, InspectionStage? inspectionStage = InspectionStage.FormalInspection,
        string sectionKey = nameof(SectionKeys.Inspection))
        => new()
        {
            ProductionBatchId = batchId,
            ProductionBatchNo = "BATCH001",
            SectionName = sectionKey,
            // 成检类型由生产模式名称推导（2026-10-18）：仅「成检」名称 → 成检，其余（含 null）→ 无成检类型
            ProcessName = inspectionStage == InspectionStage.FormalInspection
                ? ProcessKeys.AdditionalFinalInspection
                : ProcessKeys.RoughTubeProcessing,
            InspectionDate = DateTime.Today,
            Quantity = 100,
            QualifiedQuantity = 80,
            DefectTotalQuantity = 20,
            Inspector = "张三"
        };

    private async Task<Ncr> SeedNcrAsync(AppDbContext ctx, NcrStatus status = NcrStatus.Processing)
    {
        var ncr = new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            DefectiveQuantity = 10,
            Status = status
        };
        ctx.Ncrs.Add(ncr);
        await ctx.SaveChangesAsync();
        return ncr;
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
    public async Task GetAllAsync_按批次号搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedNcrAsync(ctx);
        await SeedBatchAsync(ctx, "BATCH002");
        ctx.Ncrs.Add(new Ncr { ReportDate = DateTime.Today, ProductionBatchNo = "BATCH002", Status = NcrStatus.Processing });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "BATCH001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task GetAllAsync_关键字无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(ncr.Id);

        result.Should().NotBeNull();
        result!.ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task GetByIdAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(999);

        result.Should().BeNull();
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            DefectiveQuantity = 5,
            DefectiveWeight = 30,
            ProblemDescription = "表面裂纹"
        });

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().Be("BATCH001");
        result.DefectiveQuantity.Should().Be(5);
        result.DefectiveWeight.Should().Be(30);
        result.Status.Should().Be(NcrStatus.Processing);

        var saved = await ctx.Ncrs.FirstAsync();
        saved.ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task CreateAsync_自动填充批次冗余字段()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
        });

        result.WorkOrderNo.Should().Be("WO-001");
        result.PlantGrade.Should().Be("304");
        result.Specification.Should().Be("219*8");
    }

    [Fact]
    public async Task CreateAsync_G2G3满足_自动关闭()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            DisposalCompleteDate = DateTime.Today,
            AnalysisConfirmer = "张三",
            AnalysisConfirmDate = DateTime.Today,
            VerifyResult = VerifyResult.Passed
        });

        result.Status.Should().Be(NcrStatus.Closed);
    }

    [Fact]
    public async Task CreateAsync_处置方式中文归一为字典Key_现场处理原样落库()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            SectionName = SectionKeys.ColdRolling,
            OnSiteAction = "隔离标识并暂停流转",
            DisposalMethod = "入次品库(报废)"
        });

        // 处置方式 = 字典 Key（中文反查归一），现场处理/工段原样落库
        result.DisposalMethod.Should().Be(NcrDisposalKeys.Scrap);
        result.SectionName.Should().Be(SectionKeys.ColdRolling);
        result.OnSiteAction.Should().Be("隔离标识并暂停流转");
        var saved = await ctx.Ncrs.FirstAsync();
        saved.DisposalMethod.Should().Be(NcrDisposalKeys.Scrap);
        saved.SectionName.Should().Be(SectionKeys.ColdRolling);
        saved.OnSiteAction.Should().Be("隔离标识并暂停流转");
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(ncr.Id, new UpdateNcrRequest
        {
            ReportDate = DateTime.Today,
            DefectiveQuantity = 20,
            DefectiveWeight = 40,
            ProblemDescription = "更新描述"
        });

        result.DefectiveQuantity.Should().Be(20);
        result.DefectiveWeight.Should().Be(40);
        result.ProblemDescription.Should().Be("更新描述");
    }

    [Fact]
    public async Task UpdateAsync_次品支数为空_落库清空()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx); // 初始 DefectiveQuantity = 10
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(ncr.Id, new UpdateNcrRequest
        {
            ReportDate = DateTime.Today,
            DefectiveQuantity = null
        });

        // 编辑页把输入框删空后应能保存为空，而不是保留旧值
        result.DefectiveQuantity.Should().BeNull();
        var saved = await ctx.Ncrs.FirstAsync(x => x.Id == ncr.Id);
        saved.DefectiveQuantity.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateNcrRequest { ReportDate = DateTime.Today });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_条件满足_自动关闭()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(ncr.Id, new UpdateNcrRequest
        {
            ReportDate = DateTime.Today,
            DisposalCompleteDate = DateTime.Today,
            AnalysisConfirmer = "张三",
            AnalysisConfirmDate = DateTime.Today,
            VerifyResult = VerifyResult.Passed
        });

        result.Status.Should().Be(NcrStatus.Closed);
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        await svc.DeleteAsync(ncr.Id);

        var deleted = await ctx.Ncrs.FindAsync(ncr.Id);
        deleted.Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== UpdateStatusAsync ==========

    [Fact]
    public async Task UpdateStatusAsync_成功变更()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        // 设置关闭必要条件（G2 处置完结日期 + G3 分析日期 + 验证通过）
        ncr.DisposalCompleteDate = DateTime.Today;
        ncr.AnalysisConfirmer = "张三";
        ncr.AnalysisConfirmDate = DateTime.Today;
        ncr.VerifyResult = VerifyResult.Passed;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateStatusAsync(ncr.Id, new UpdateNcrStatusRequest
        {
            Status = NcrStatus.Closed
        });

        result.Status.Should().Be(NcrStatus.Closed);
    }

    [Fact]
    public async Task UpdateStatusAsync_关闭时检查必要条件()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.UpdateStatusAsync(ncr.Id, new UpdateNcrStatusRequest
        {
            Status = NcrStatus.Closed
        });

        // 默认处置完结日期为空、G3 分析人/日期为空、VerifyResult 为 null → 不能关闭
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*处置完结日期未填*");
    }

    [Fact]
    public async Task UpdateStatusAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateStatusAsync(999, new UpdateNcrStatusRequest { Status = NcrStatus.Closed });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== LookupBatchAsync ==========

    [Fact]
    public async Task LookupBatchAsync_存在_返回批次信息()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.WorkOrderNo.Should().Be("WO-001");
        result.PlantGrade.Should().Be("304");
        // 批次主键回带（建单页「批次执行进度」入口依赖）
        result.ProductionBatchId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task LookupBatchAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("NONEXISTENT");

        result.Should().BeNull();
    }

    [Fact]
    public async Task LookupBatchAsync_批次含检验记录_返回次品支数合计()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 过程检验：严重次品 13 支（2026-11-02 起三档合并为单值，次品重量不再计算）
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            InspectionDate = DateTime.Today,
            Quantity = 100,
            DefectTotalQuantity = 13,
            Inspector = "张三"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.LookupBatchAsync("BATCH001");

        result.Should().NotBeNull();
        result!.DefectiveQuantity.Should().Be(13);
        // 2026-11-02 起缺陷重量全链路不再计算，恒为 0
        result.DefectiveWeight.Should().Be(0);
    }

    // ========== GetSourcePhotosAsync（来源照片：记录级一对一）==========

    [Fact]
    public async Task GetSourcePhotosAsync_过程检验记录键_只返回该条记录的照片()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var target = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20);
        var other = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20);
        ctx.QualityInspectionRecords.AddRange(target, other);
        await ctx.SaveChangesAsync();

        ctx.QualityInspectionRecordAttachments.AddRange(
            new QualityInspectionRecordAttachment { QualityInspectionRecordId =target.Id, FileName = "a.jpg", StoredName = "s-a.jpg", ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1 },
            new QualityInspectionRecordAttachment { QualityInspectionRecordId =other.Id, FileName = "b.jpg", StoredName = "s-b.jpg", ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1 });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var groupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{target.Id}";
        var result = await svc.GetSourcePhotosAsync(groupKey, null);

        var group = result.Should().ContainSingle().Which;
        group.RecordId.Should().Be(target.Id);
        group.Photos.Should().ContainSingle().Which.FileName.Should().Be("a.jpg");
    }

    [Fact]
    public async Task GetSourcePhotosAsync_该记录无照片_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var inspection = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var groupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{inspection.Id}";
        var result = await svc.GetSourcePhotosAsync(groupKey, null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSourcePhotosAsync_成品检验记录键_返回该条记录照片()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var inspection = NewFinalInspectionRecord(batch.Id, InspectionStage.FormalInspection);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();

        ctx.QualityInspectionRecordAttachments.Add(new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId =inspection.Id, FileName = "f.jpg", StoredName = "s-f.jpg",
            ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var groupKey = $"{nameof(NcrPendingSourceType.FinalInspection)}|{batch.Id}|{ProcessKeys.AdditionalFinalInspection}|{nameof(InspectionStage.FormalInspection)}|{SectionKeys.Inspection}|{inspection.Id}";
        var result = await svc.GetSourcePhotosAsync(groupKey, null);

        var group = result.Should().ContainSingle().Which;
        group.Kind.Should().Be(nameof(NcrPendingSourceType.FinalInspection));
        group.Photos.Should().ContainSingle().Which.FileName.Should().Be("f.jpg");
    }

    [Fact]
    public async Task GetSourcePhotosAsync_自检反馈_返回反馈单照片()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var feedback = new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "冷拔",
            SectionName = SectionKeys.ColdRolling
        };
        ctx.NonconformingFeedbacks.Add(feedback);
        await ctx.SaveChangesAsync();

        ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
        {
            FeedbackId = feedback.Id, FileName = "fb.jpg", StoredName = "s-fb.jpg",
            ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetSourcePhotosAsync(null, feedback.Id);

        var group = result.Should().ContainSingle().Which;
        group.Kind.Should().Be(nameof(NcrPendingSourceType.NonconformingFeedback));
        group.Photos.Should().ContainSingle().Which.FileName.Should().Be("fb.jpg");
    }

    [Fact]
    public async Task GetSourcePhotosAsync_存量旧5段键_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var inspection = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();

        ctx.QualityInspectionRecordAttachments.Add(new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId =inspection.Id, FileName = "a.jpg", StoredName = "s-a.jpg",
            ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 存量 5 段旧键无检验记录 Id，无法记录级定位 → 不展示入口
        var legacyKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔||";
        var result = await svc.GetSourcePhotosAsync(legacyKey, null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSourcePhotosAsync_键与参数均为空_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetSourcePhotosAsync(null, null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSourcePhotosAsync_巡检来源_返回巡检单照片()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var patrol = new InspectionPatrol
        {
            PatrolDate = DateTime.Today,
            Inspector = "王五",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "冷拔",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            InspectionContent = "外表面划伤",
            ResultJudgment = InspectionResultJudgment.Fail,
            NeedReportToNcr = true
        };
        ctx.InspectionPatrols.Add(patrol);
        await ctx.SaveChangesAsync();

        ctx.InspectionPatrolAttachments.Add(new InspectionPatrolAttachment
        {
            PatrolId = patrol.Id, PhotoType = InspectionPatrolPhotoTypes.Patrol,
            FileName = "p.jpg", StoredName = "s-p.jpg",
            ContentType = "image/jpeg", SizeBytes = 10, SortOrder = 1
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetSourcePhotosAsync(null, null, patrol.Id);

        var group = result.Should().ContainSingle().Which;
        group.Kind.Should().Be(nameof(NcrPendingSourceType.InspectionPatrol));
        group.RecordId.Should().Be(patrol.Id);
        group.Photos.Should().ContainSingle().Which.FileName.Should().Be("p.jpg");
    }

    [Fact]
    public async Task GetAllAsync_按来源回填照片张数_三通道()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);

        // 通道 1：自检反馈单
        var feedback = new NonconformingFeedback
        {
            ReportDate = DateTime.Today, Reporter = "李四",
            ProductionBatchId = batch.Id, ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1, ProcessName = "冷拔", SectionName = SectionKeys.ColdRolling
        };
        ctx.NonconformingFeedbacks.Add(feedback);

        // 通道 2：巡检单
        var patrol = new InspectionPatrol
        {
            PatrolDate = DateTime.Today, Inspector = "王五",
            ProductionBatchId = batch.Id, ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1, ProcessName = "冷拔", SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1, InspectionContent = "外表面划伤",
            ResultJudgment = InspectionResultJudgment.Fail, NeedReportToNcr = true
        };
        ctx.InspectionPatrols.Add(patrol);

        // 通道 3：检验记录（被动来源组定位键）
        var inspection = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal: 20);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();

        ctx.Ncrs.AddRange(
            new Ncr { ReportDate = DateTime.Today, ProductionBatchNo = "BATCH001", NonconformingFeedbackId = feedback.Id },
            new Ncr { ReportDate = DateTime.Today, ProductionBatchNo = "BATCH001", InspectionPatrolId = patrol.Id },
            new Ncr
            {
                ReportDate = DateTime.Today, ProductionBatchNo = "BATCH001",
                SourceGroupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{inspection.Id}"
            });
        await ctx.SaveChangesAsync();

        ctx.NonconformingFeedbackAttachments.AddRange(
            new NonconformingFeedbackAttachment { FeedbackId = feedback.Id, FileName = "f1.jpg", StoredName = "s-f1.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 1 },
            new NonconformingFeedbackAttachment { FeedbackId = feedback.Id, FileName = "f2.jpg", StoredName = "s-f2.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 2 });
        ctx.InspectionPatrolAttachments.Add(
            new InspectionPatrolAttachment { PatrolId = patrol.Id, PhotoType = InspectionPatrolPhotoTypes.Patrol, FileName = "p1.jpg", StoredName = "s-p1.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 1 });
        ctx.QualityInspectionRecordAttachments.AddRange(
            new QualityInspectionRecordAttachment { QualityInspectionRecordId = inspection.Id, FileName = "r1.jpg", StoredName = "s-r1.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 1 },
            new QualityInspectionRecordAttachment { QualityInspectionRecordId = inspection.Id, FileName = "r2.jpg", StoredName = "s-r2.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 2 },
            new QualityInspectionRecordAttachment { QualityInspectionRecordId = inspection.Id, FileName = "r3.jpg", StoredName = "s-r3.jpg", ContentType = "image/jpeg", SizeBytes = 1, SortOrder = 3 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(3);
        result.Items.Single(i => i.NonconformingFeedbackId == feedback.Id).SourcePhotoCount.Should().Be(2);
        result.Items.Single(i => i.InspectionPatrolId == patrol.Id).SourcePhotoCount.Should().Be(1);
        result.Items.Single(i => i.NonconformingFeedbackId == null && i.InspectionPatrolId == null)
            .SourcePhotoCount.Should().Be(3);
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        // 牌号/规格已作为存档快照落在 Ncr 上，筛选项直接取快照列
        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Status = NcrStatus.Processing,
            SectionName = SectionKeys.ColdRolling,
            PlantGrade = "304"
        });
        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH002",
            Status = NcrStatus.Closed,
            SectionName = SectionKeys.Straighten,
            PlantGrade = "316L"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["SectionName"].Should().BeEquivalentTo(new[] { SectionKeys.ColdRolling, SectionKeys.Straighten }, opts => opts.WithStrictOrdering());
        contexts["PlantGrade"].Should().BeEquivalentTo(new[] { "304", "316L" }, opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["SectionName"].Should().BeEmpty();
    }

    // ========== GetPendingChecksAsync ==========

    [Fact]
    public async Task GetPendingChecksAsync_过程检验触发_卡片含次品支数()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            InspectionDate = DateTime.Today,
            Quantity = 90,
            DefectTotalQuantity = 10,
            Weight = 900m,
            Inspector = "张三"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 2026-11-02 起三档合并为「严重次品支」，流向恒判报废；
        // 次品理论重量 = 检验记录单支重 × 次品支数 = (900 / 90) × 10 = 100
        result.Should().Contain(r => r.FlowDirection == FlowDirection.Scrap
            && r.DefectQuantity == 10 && r.DefectiveWeight == 100);
    }

    [Fact]
    public async Task GetPendingChecksAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_过程检验触发_返回卡片()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Inspection,
            InspectionDate = DateTime.Today,
            Quantity = 90,
            DefectTotalQuantity = 10,
            Inspector = "张三"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().NotBeEmpty();
        result.Should().Contain(r => r.FlowDirection == FlowDirection.Scrap);
        result[0].ProductionBatchNo.Should().Be("BATCH001");
    }

    [Fact]
    public async Task GetPendingChecksAsync_该条记录已建NCR_不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var inspection = NewProcessInspectionRecord(batch.Id, quantity: 90, defectTotal:10);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();

        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            // 记录级定位键：{来源类型}|{批次Id}|{生产模式}|{成检类型}|{检验项目}|{检验记录Id}
            SourceGroupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{inspection.Id}",
            Status = NcrStatus.Processing
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_该条记录已建NCR_同维度其它记录仍列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var handled = NewProcessInspectionRecord(batch.Id, quantity: 90, defectTotal:10);
        ctx.QualityInspectionRecords.Add(handled);
        await ctx.SaveChangesAsync();

        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            SourceGroupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{handled.Id}",
            Status = NcrStatus.Processing
        });
        var other = NewProcessInspectionRecord(batch.Id, quantity: 90, defectTotal:10);
        ctx.QualityInspectionRecords.Add(other);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 记录级去重：同一批次同一生产模式的另一条检验记录不受影响
        var row = result.Should().ContainSingle().Which;
        row.InspectionRecordId.Should().Be(other.Id);
    }

    [Fact]
    public async Task GetPendingChecksAsync_存量旧键NCR_该维度全部记录不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 90, defectTotal:10));
        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            // 记录级改造前的 5 段旧键：视为该维度全部检验记录已处理
            SourceGroupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔||",
            Status = NcrStatus.Processing
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_自检反馈_未生成NCR_无条件列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.NonconformingFeedbacks.Add(new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            DataSource = "MANUAL",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            WorkOrderNo = "WO-001",
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            PlantGrade = "304",
            ProblemDescription = "表面划伤"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 自检反馈不受阈值约束：凡未生成 NCR 的反馈单一律列出
        var item = result.Should().ContainSingle(r =>
            r.SourceType == nameof(NcrPendingSourceType.NonconformingFeedback)).Which;
        item.ProductionBatchNo.Should().Be("BATCH001");
        item.FlowDirection.Should().BeNull();           // 流向留空（人工上报无检验记录带出）
        // 2026-12-10 起自检反馈不再采集支数/重量/占比 → 数量列全 0、重量 null
        item.DefectQuantity.Should().Be(0);
        item.DefectiveWeight.Should().BeNull();
        item.TotalQuantity.Should().Be(0);
        item.Percentage.Should().Be(0m);
        item.NonconformingFeedbackId.Should().NotBeNull();
    }

    [Fact]
    public async Task GetPendingChecksAsync_回填订单号_供工单进度树链接()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);  // SalesOrderNo = "SO-001"
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 90, defectTotal:10));
        ctx.NonconformingFeedbacks.Add(new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            DataSource = "MANUAL",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            WorkOrderNo = "WO-001",
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "168*6",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            PlantGrade = "304",
            ProblemDescription = "表面划伤"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 过程检验来源：按批次 Id 查 BatchInfo 带出订单号
        result.Should().Contain(r => r.SourceType == nameof(NcrPendingSourceType.ProcessInspection)
            && r.SalesOrderNo == "SO-001");
        // 自检反馈来源：实体无订单号，按生产批号快照回填
        result.Should().Contain(r => r.SourceType == nameof(NcrPendingSourceType.NonconformingFeedback)
            && r.SalesOrderNo == "SO-001");
    }

    [Fact]
    public async Task GetPendingChecksAsync_自检反馈_带出录入时间与现场处理()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.NonconformingFeedbacks.Add(new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            DataSource = "MANUAL",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            ProblemDescription = "表面划伤",
            OnSiteAction = "暂停生产"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var item = (await svc.GetPendingChecksAsync())
            .Should().ContainSingle(r => r.SourceType == nameof(NcrPendingSourceType.NonconformingFeedback)).Which;

        item.DefectDescription.Should().Be("表面划伤");
        item.OnSiteAction.Should().Be("暂停生产");
        item.SectionName.Should().Be(SectionKeys.Straighten);
        item.CreatedTime.Should().BeAfter(DateTimeOffset.Now.AddMinutes(-5));
    }

    [Fact]
    public async Task GetPendingChecksAsync_巡检_问题描述与现场处理分开()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.InspectionPatrols.Add(new InspectionPatrol
        {
            PatrolDate = DateTime.Today,
            Inspector = "王五",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            WorkOrderNo = "WO-001",
            ProcessGroupId = 1,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Straighten,
            SequenceNumber = 1,
            PlantGrade = "304",
            InspectionContent = "内壁划伤",
            ResultJudgment = InspectionResultJudgment.Fail,
            OnSiteAction = "隔离待判",
            NeedReportToNcr = true
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var item = (await svc.GetPendingChecksAsync())
            .Should().ContainSingle(r => r.SourceType == nameof(NcrPendingSourceType.InspectionPatrol)).Which;

        // 问题描述取巡检内容原文，现场处理单独成字段（不再拼进描述）
        item.DefectDescription.Should().Be("内壁划伤");
        item.OnSiteAction.Should().Be("隔离待判");
        item.SectionName.Should().Be(SectionKeys.Straighten);
        item.CreatedTime.Should().BeAfter(DateTimeOffset.Now.AddMinutes(-5));
    }

    [Fact]
    public async Task GetPendingChecksAsync_成品检验_工段列取记录工段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewFinalInspectionRecord(batch.Id, sectionKey: SectionKeys.Inspection));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var item = (await svc.GetPendingChecksAsync())
            .Should().ContainSingle(r => r.SourceType == nameof(NcrPendingSourceType.FinalInspection)).Which;

        item.SectionName.Should().Be(SectionKeys.Inspection);
        item.InspectionItem.Should().Be(SectionKeys.Inspection);
        item.CreatedTime.Should().BeAfter(DateTimeOffset.Now.AddMinutes(-5));
    }

    [Fact]
    public async Task GetPendingChecksAsync_自检反馈_已生成NCR_不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var feedback = new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            SectionName = SectionKeys.Straighten
        };
        ctx.NonconformingFeedbacks.Add(feedback);
        await ctx.SaveChangesAsync();

        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            NonconformingFeedbackId = feedback.Id,
            Status = NcrStatus.Processing
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().NotContain(r => r.SourceType == nameof(NcrPendingSourceType.NonconformingFeedback));
    }

    // ---------- 阈值口径（单条检验记录严格大于绝对支数与占比）----------

    [Fact]
    public async Task GetPendingChecksAsync_恰好等于绝对支数阈值_不列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 5 支 / 6 支 = 83%(远超占比阈值)，隔离出「绝对支数须严格大于」这一条
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 6, defectTotal:5));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_超过绝对支数阈值_列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 6, defectTotal:6));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().ContainSingle().Which.Bucket.Should().Be(NcrPendingBucket.OverageMissing);
    }

    [Fact]
    public async Task GetPendingChecksAsync_恰好等于占比阈值_不列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 10 > 5 但 10/100 = 10% 并非严格大于，隔离出占比阈值边界
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:10));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_同批次同生产模式_单条不超则均不列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 记录级口径：单条 10/100=10%（不过占比）、5 支（不过支数）→ 均不列出（不再按组合计 15/110=13.6% 触发）
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:10));
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 10, defectTotal:5));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPendingChecksAsync_同批次同生产模式_多条各自成行()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20));
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 80, defectTotal:16));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 同一批次同一生产模式的 2 条检验记录各自成行（记录级），定位键互不相同
        result.Should().HaveCount(2);
        result.Should().OnlyContain(r => r.DefectQuantity == 20 || r.DefectQuantity == 16);
        result.Select(r => r.TotalQuantity).Should().BeEquivalentTo(new[] { 100, 80 });
        result.Select(r => r.GroupKey).Should().OnlyHaveUniqueItems();
        result.Should().OnlyContain(r => r.InspectionRecordId > 0);
    }

    [Fact]
    public async Task GetPendingChecksAsync_同批次不同生产模式_各自成行()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20, processName: "冷拔"));
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20, processName: "矫直"));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().HaveCount(2);
        result.Select(r => r.GroupKey).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task GetPendingChecksAsync_检验项按生产模式分属过程检验与成品检验_各自成行()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 记录类型只看生产模式（2026-11-03）：水压挂非成检行 → 过程检验；表检挂「成检」行 → 成品检验
        ctx.QualityInspectionRecords.Add(NewFinalInspectionRecord(batch.Id, null, SectionKeys.HydrostaticPressure));
        ctx.QualityInspectionRecords.Add(NewFinalInspectionRecord(batch.Id, InspectionStage.FormalInspection));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().HaveCount(2);
        result.Select(r => r.SourceType)
            .Should().BeEquivalentTo(new[]
            {
                nameof(NcrPendingSourceType.ProcessInspection),
                nameof(NcrPendingSourceType.FinalInspection)
            });
    }

    [Fact]
    public async Task GetPendingChecksAsync_已有主动反馈_被动行不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.QualityInspectionRecords.Add(NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20));
        ctx.NonconformingFeedbacks.Add(new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "冷拔",
            SectionName = SectionKeys.ColdRolling
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        // 被动行被主动反馈覆盖；主动反馈本身仍作为「正常提交」列出
        result.Should().ContainSingle()
            .Which.Bucket.Should().Be(NcrPendingBucket.NormalSubmitted);
    }

    [Fact]
    public async Task GetPendingChecksAsync_已有主动NCR_主动反馈不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var feedback = new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "李四",
            ProductionBatchId = batch.Id,
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = 1,
            ProcessName = "冷拔",
            SectionName = SectionKeys.ColdRolling
        };
        ctx.NonconformingFeedbacks.Add(feedback);
        await ctx.SaveChangesAsync();
        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            NonconformingFeedbackId = feedback.Id,
            Status = NcrStatus.Processing
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().NotContain(r => r.Bucket == NcrPendingBucket.NormalSubmitted);
    }

    // ---------- 忽略（登记即忽略） ----------

    [Fact]
    public async Task CreateAsync_忽略状态_存为忽略档()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Status = NcrStatus.Ignored
        });

        result.Status.Should().Be(NcrStatus.Ignored);
        (await ctx.Ncrs.SingleAsync()).Status.Should().Be(NcrStatus.Ignored);
    }

    [Fact]
    public async Task CreateAsync_非忽略状态_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            Status = NcrStatus.Processing
        });

        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task GetPendingChecksAsync_该条记录已登记忽略NCR_不再列出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var inspection = NewProcessInspectionRecord(batch.Id, quantity: 100, defectTotal:20);
        ctx.QualityInspectionRecords.Add(inspection);
        await ctx.SaveChangesAsync();

        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            SourceGroupKey = $"{nameof(NcrPendingSourceType.ProcessInspection)}|{batch.Id}|冷拔|||{inspection.Id}",
            Status = NcrStatus.Ignored
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPendingChecksAsync();

        result.Should().NotContain(r => r.Bucket == NcrPendingBucket.OverageMissing);
    }

    // ========== GetMonthlySummaryAsync ==========

    [Fact]
    public async Task GetMonthlySummaryAsync_按反馈日期分月_四级分组聚合()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Ncrs.AddRange(
            new Ncr
            {
                ReportDate = new DateTime(year, 1, 10), ProductionBatchNo = "B1",
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Rework, DefectiveQuantity = 10, DefectiveWeight = 50, Status = NcrStatus.Processing
            },
            new Ncr
            {
                ReportDate = new DateTime(year, 1, 20), ProductionBatchNo = "B2",
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.InProcessWarehouse, DefectiveQuantity = 5, DefectiveWeight = 30, Status = NcrStatus.Processing
            },
            new Ncr
            {
                ReportDate = new DateTime(year, 2, 5), ProductionBatchNo = "B3",
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Rework, DefectiveQuantity = 3, DefectiveWeight = 20, Status = NcrStatus.Processing
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlySummaryAsync();

        result.MonthLabels.Should().HaveCount(12);
        result.MonthLabels[0].Should().Be($"{year}-01");
        result.CurrentMonthIndex.Should().Be(DateTime.Today.Month - 1);
        // 同 类别×部门 两种处置方式 → 2 行，责任类别/单位正确归一
        result.Rows.Should().HaveCount(2);
        // 来源类型均为空 → 归「人工录入」，不按批统计
        result.Rows.Should().OnlyContain(r => r.SourceTypeDisplay == "人工录入");
        result.Rows.Should().OnlyContain(r => !r.CountByBatch);
        result.Rows.Should().OnlyContain(r => r.CategoryDisplay == "生产-厂内");
        result.Rows.Should().OnlyContain(r => r.ResponsibleDept == "生产一部");
        result.Rows.Should().OnlyContain(r => !string.IsNullOrEmpty(r.DisposalMethodDisplay));
        // 返整行：1月=10支/50kg，2月=3支/20kg，合计 13支/70kg
        var rework = result.Rows.Single(r => r.DisposalMethod == NcrDisposalKeys.Rework);
        rework.Months.Should().HaveCount(12);
        rework.Months[0].Quantity.Should().Be(10);
        rework.Months[0].Weight.Should().Be(50);
        rework.Months[1].Quantity.Should().Be(3);
        rework.Months[1].Weight.Should().Be(20);
        rework.TotalQuantity.Should().Be(13);
        rework.TotalWeight.Should().Be(70);
        // 入在制库行：1月=5支/30kg
        var warehouse = result.Rows.Single(r => r.DisposalMethod == NcrDisposalKeys.InProcessWarehouse);
        warehouse.TotalQuantity.Should().Be(5);
        warehouse.TotalWeight.Should().Be(30);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_空值归未填写_全量守恒()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Ncrs.AddRange(
            new Ncr
            {
                ReportDate = new DateTime(year, 3, 1), ProductionBatchNo = "B1",
                ResponsibilityCategory = null, ResponsibleDept = null, DisposalMethod = null,
                DefectiveQuantity = 7, DefectiveWeight = 25, Status = NcrStatus.Processing
            },
            new Ncr
            {
                ReportDate = new DateTime(year, 3, 2), ProductionBatchNo = "B2",
                ResponsibilityCategory = NcrResponsibilityKeys.MaterialTubeBlank, ResponsibleDept = "原料库",
                DisposalMethod = NcrDisposalKeys.Scrap, DefectiveQuantity = 2, DefectiveWeight = 8, Status = NcrStatus.Processing
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlySummaryAsync();

        result.Rows.Should().HaveCount(2);
        // 空值行归「未填写」
        var emptyRow = result.Rows.Single(r => r.CategoryDisplay == "未填写");
        emptyRow.ResponsibleDept.Should().Be("未填写");
        emptyRow.DisposalMethodDisplay.Should().Be("未填写");
        emptyRow.Months[2].Quantity.Should().Be(7);
        emptyRow.TotalWeight.Should().Be(25);
        // 全量守恒：两行次品支数/重量合计 = 录入合计
        result.Rows.Sum(r => r.TotalQuantity).Should().Be(9);
        result.Rows.Sum(r => r.TotalWeight ?? 0).Should().Be(33);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_跨年不统计()
    {
        var ctx = CreateDbContext();
        ctx.Ncrs.Add(new Ncr
        {
            ReportDate = DateTime.Today.AddYears(-1),
            ProductionBatchNo = "OLD",
            ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal,
            DisposalMethod = NcrDisposalKeys.Rework,
            DefectiveQuantity = 99,
            DefectiveWeight = 500,
            Status = NcrStatus.Processing
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlySummaryAsync();

        result.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_忽略档不纳入统计()
    {
        var ctx = CreateDbContext();
        var today = DateTime.Today;
        ctx.Ncrs.AddRange(
            new Ncr
            {
                ReportDate = today,
                ProductionBatchNo = "B1",
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal,
                ResponsibleDept = "生产部",
                DisposalMethod = NcrDisposalKeys.Rework,
                DefectiveQuantity = 10,
                DefectiveWeight = 100,
                Status = NcrStatus.Processing
            },
            new Ncr
            {
                ReportDate = today,
                ProductionBatchNo = "B2",
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal,
                ResponsibleDept = "生产部",
                DisposalMethod = NcrDisposalKeys.Rework,
                DefectiveQuantity = 77,
                DefectiveWeight = 700,
                Status = NcrStatus.Ignored
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlySummaryAsync();

        // 忽略档整行不参与：合计只累计 Processing 那条
        var row = result.Rows.Should().ContainSingle().Subject;
        row.TotalQuantity.Should().Be(10);
        row.TotalWeight.Should().Be(100);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_自检反馈与巡检_按批统计()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        ctx.Ncrs.AddRange(
            // 自检反馈 2 条（同 类别×单位×处置）→ 1 批 + 1 批 = 2 批；支数/重量不参与
            new Ncr
            {
                ReportDate = new DateTime(year, 4, 1), ProductionBatchNo = "B1",
                SourceType = nameof(NcrPendingSourceType.NonconformingFeedback),
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Rework, DefectiveQuantity = 10, DefectiveWeight = 50, Status = NcrStatus.Processing
            },
            new Ncr
            {
                ReportDate = new DateTime(year, 4, 20), ProductionBatchNo = "B2",
                SourceType = nameof(NcrPendingSourceType.NonconformingFeedback),
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Rework, DefectiveQuantity = 99, DefectiveWeight = 999, Status = NcrStatus.Processing
            },
            // 巡检 1 条（5 月）→ 单独分组
            new Ncr
            {
                ReportDate = new DateTime(year, 5, 3), ProductionBatchNo = "B3",
                SourceType = nameof(NcrPendingSourceType.InspectionPatrol),
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Rework, DefectiveQuantity = 1, DefectiveWeight = 2, Status = NcrStatus.Processing
            },
            // 过程检验 1 条 → 仍按支/重量统计，且排在自检反馈之前
            new Ncr
            {
                ReportDate = new DateTime(year, 6, 8), ProductionBatchNo = "B4",
                SourceType = nameof(NcrPendingSourceType.ProcessInspection),
                ResponsibilityCategory = NcrResponsibilityKeys.ProductionInternal, ResponsibleDept = "生产一部",
                DisposalMethod = NcrDisposalKeys.Return, DefectiveQuantity = 4, DefectiveWeight = 12, Status = NcrStatus.Processing
            });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlySummaryAsync();

        // 来源类型排序：过程检验 → 自检反馈 → 巡检
        result.Rows.Select(r => r.SourceTypeDisplay)
            .Should().Equal("过程检验", "自检反馈", "巡检");

        var feedbackRow = result.Rows.Single(r => r.SourceType == nameof(NcrPendingSourceType.NonconformingFeedback));
        feedbackRow.CountByBatch.Should().BeTrue();
        feedbackRow.Months[3].Count.Should().Be(2);   // 4 月 2 批
        feedbackRow.TotalCount.Should().Be(2);
        // 批统计不累计支数/重量（仍保留原值但不用于展示，验证 TotalCount 才是口径）
        feedbackRow.TotalQuantity.Should().Be(109);

        var patrolRow = result.Rows.Single(r => r.SourceType == nameof(NcrPendingSourceType.InspectionPatrol));
        patrolRow.CountByBatch.Should().BeTrue();
        patrolRow.Months[4].Count.Should().Be(1);     // 5 月 1 批
        patrolRow.TotalCount.Should().Be(1);

        var processRow = result.Rows.Single(r => r.SourceType == nameof(NcrPendingSourceType.ProcessInspection));
        processRow.CountByBatch.Should().BeFalse();
        processRow.Months[5].Quantity.Should().Be(4);
        processRow.Months[5].Weight.Should().Be(12);
        processRow.TotalCount.Should().Be(1);
    }

    // ========== 单据式打印（含关联自检反馈照片） ==========

    /// <summary>1×1 PNG（最小合法图片，用于验证照片嵌入渲染路径）</summary>
    private const string TinyPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    /// <summary>附件存储 mock：读取返回最小合法 PNG</summary>
    private static Mock<IAttachmentStorage> CreateStorageMock()
    {
        var storage = new Mock<IAttachmentStorage>();
        storage.SetupGet(s => s.MaxFileSizeBytes).Returns(5 * 1024 * 1024);
        storage.Setup(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Convert.FromBase64String(TinyPngBase64));
        return storage;
    }

    /// <summary>建关联反馈单 + 2 张照片，并把 NCR 挂到该反馈单</summary>
    private static async Task SeedFeedbackWithPhotosAsync(AppDbContext ctx, Ncr ncr)
    {
        var feedback = new NonconformingFeedback
        {
            ReportDate = DateTime.Today,
            Reporter = "张三",
            ProductionBatchNo = ncr.ProductionBatchNo,
            ProcessName = "60冷轧",
            SectionName = "ColdRolling"
        };
        ctx.NonconformingFeedbacks.Add(feedback);
        await ctx.SaveChangesAsync();

        ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
        {
            FeedbackId = feedback.Id,
            FileName = "问题1.jpg",
            StoredName = "s1.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 3,
            SortOrder = 0
        });
        ctx.NonconformingFeedbackAttachments.Add(new NonconformingFeedbackAttachment
        {
            FeedbackId = feedback.Id,
            FileName = "问题2.jpg",
            StoredName = "s2.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 3,
            SortOrder = 1
        });
        ncr.NonconformingFeedbackId = feedback.Id;
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task PrintSelectedAsync_无关联反馈_生成PDF()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var svc = CreateService(ctx);

        var pdf = await svc.PrintSelectedAsync(new[] { ncr.Id }, new List<PrintColumnDef>());

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task PrintSelectedAsync_含关联反馈照片_嵌入图片不抛异常()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        await SeedFeedbackWithPhotosAsync(ctx, ncr);
        var storage = CreateStorageMock();
        var svc = CreateService(ctx, storage.Object);

        var pdf = await svc.PrintSelectedAsync(new[] { ncr.Id }, new List<PrintColumnDef>());

        pdf.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
        storage.Verify(s => s.ReadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task PrintSelectedAsync_选中记录不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintSelectedAsync(new[] { 9999 }, new List<PrintColumnDef>());

        await act.Should().ThrowAsync<BusinessException>();
    }

    // ========== 操作日志（仅变更/删除） ==========

    [Fact]
    public async Task CreateAsync_不写操作日志()
    {
        var ctx = CreateDbContext();
        await SeedBatchAsync(ctx);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.CreateAsync(new CreateNcrRequest
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "BATCH001",
            DefectiveQuantity = 5,
            DefectiveWeight = 30,
            ProblemDescription = "表面裂纹"
        });

        logMock.Verify(x => x.AddLogAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_字段变化_写变更日志()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.UpdateAsync(ncr.Id, new UpdateNcrRequest
        {
            ReportDate = DateTime.Today,
            DefectiveQuantity = 20,
            DefectiveWeight = 40,
            ProblemDescription = "更新描述"
        });

        logMock.Verify(x => x.AddLogAsync("Ncr", ncr.Id, "变更",
            It.Is<string?>(d => d != null && d.Contains("生产批号=BATCH001") && d.Contains("次品支数：10 → 20") && d.Contains("次品重量：- → 40")),
            "BATCH001"), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_无字段变化_不写日志()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.UpdateAsync(ncr.Id, new UpdateNcrRequest
        {
            ReportDate = DateTime.Today,
            DefectiveQuantity = 10
        });

        logMock.Verify(x => x.AddLogAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAsync_写删除日志()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.DeleteAsync(ncr.Id);

        logMock.Verify(x => x.AddLogAsync("Ncr", ncr.Id, "删除",
            It.Is<string?>(d => d != null && d.Contains("生产批号=BATCH001") && d.Contains("处置方式=")),
            "BATCH001"), Times.Once);
    }

    [Fact]
    public async Task UpdateStatusAsync_状态变化_写变更日志()
    {
        var ctx = CreateDbContext();
        var ncr = await SeedNcrAsync(ctx);
        ncr.DisposalCompleteDate = DateTime.Today;
        ncr.AnalysisConfirmer = "张三";
        ncr.AnalysisConfirmDate = DateTime.Today;
        ncr.VerifyResult = VerifyResult.Passed;
        await ctx.SaveChangesAsync();
        var logMock = new Mock<IOperationLogService>();
        var svc = CreateService(ctx, logMock.Object);

        await svc.UpdateStatusAsync(ncr.Id, new UpdateNcrStatusRequest { Status = NcrStatus.Closed });

        logMock.Verify(x => x.AddLogAsync("Ncr", ncr.Id, "变更",
            It.Is<string?>(d => d != null && d.Contains("生产批号=BATCH001") && d.Contains("状态：") && d.Contains("→")),
            "BATCH001"), Times.Once);
    }
}
