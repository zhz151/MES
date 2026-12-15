using Bunit;
using FluentAssertions;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Blazor.Pages.Batches;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;

namespace MES.Tests.Components;

public class BatchesTests : TestBase
{
    public BatchesTests()
    {
        RegisterServices(typeof(BatchService), typeof(ProductionRecordService),
            typeof(WorkOrderService), typeof(OrderService), typeof(MaterialPlanService),
            typeof(NotificationService), typeof(SectionOutsourceService), typeof(OrderProgressService));
        ConfigureEmptyResponse("/api/batch/list");
        ConfigureEmptyResponse("/api/batch/filter-contexts");
    }

    [Fact]
    public void Render_HasTitle()
    {
        var cut = RenderPage<Batches>();
        cut.Markup.Should().Contain("生产批次");
    }

    [Fact]
    public void Render_HasFilter()
    {
        var cut = RenderPage<Batches>();
        cut.Markup.Should().Contain("模糊搜索");
    }

    [Fact]
    public void PartialRecoveryAlert_显示不可消除通知()
    {
        ConfigureResponse("/api/section-outsource/partial-recovery-alerts", new ApiResponse<List<PartialRecoveryAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<PartialRecoveryAlertDto>
            {
                new() { ProductionBatchId = 1, ProductionBatchNo = "BATCH001" }
            }
        });
        var cut = RenderPage<Batches>();
        cut.WaitForState(() => cut.Markup.Contains("部分回收，禁止流转"));
        cut.Markup.Should().Contain("生产批次：BATCH001，部分回收，禁止流转！如需流转，必须拆分原批次，本委外及回收，改为以分批次流转！");
    }

    [Fact]
    public void AbnormalRecoveryAlert_显示不可消除通知()
    {
        ConfigureResponse("/api/section-outsource/abnormal-recovery-alerts", new ApiResponse<List<AbnormalRecoveryAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<AbnormalRecoveryAlertDto>
            {
                new() { ProductionBatchId = 2, ProductionBatchNo = "BATCH002" }
            }
        });
        var cut = RenderPage<Batches>();
        cut.WaitForState(() => cut.Markup.Contains("异常回收，禁止流转"));
        cut.Markup.Should().Contain("生产批次：BATCH002，异常回收，禁止流转！如需流转，必须拆分原批次，本委外及回收，改为以分批次流转！");
    }

    [Fact]
    public void SplitAlert_原批次须非工单且完成_显示不可消除通知()
    {
        ConfigureResponse("/api/batch/split-alerts", new ApiResponse<List<SplitAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<SplitAlertDto>
            {
                new()
                {
                    ProductionBatchId = 3,
                    ProductionBatchNo = "BATCH003",
                    OriginalWeight = 1000m,
                    SplitCount = 2,
                    SplitWeight = 900m,
                    MustBeNotWorkOrderAndCompleted = true
                }
            }
        });
        var cut = RenderPage<Batches>();
        cut.WaitForState(() => cut.Markup.Contains("此原始批号必须为"));
        cut.Markup.Should().Contain("生产批号：BATCH003，原始领料量1000公斤，现已拆分2个分批号（共900公斤），此原始批号必须为");
    }

    [Fact]
    public void SplitAlert_拆分数量存疑_显示不可消除通知()
    {
        ConfigureResponse("/api/batch/split-alerts", new ApiResponse<List<SplitAlertDto>>
        {
            Success = true,
            Code = 200,
            Data = new List<SplitAlertDto>
            {
                new()
                {
                    ProductionBatchId = 4,
                    ProductionBatchNo = "BATCH004",
                    OriginalWeight = 1000m,
                    SplitCount = 1,
                    SplitWeight = 1200m,
                    QuantitySuspicious = true
                }
            }
        });
        var cut = RenderPage<Batches>();
        cut.WaitForState(() => cut.Markup.Contains("数量存在疑问，请修正"));
        cut.Markup.Should().Contain("生产批号：BATCH004，原始领料量1000公斤，现已拆分1个分批号（共1200公斤），数量存在疑问，请修正！");
    }

    [Theory]
    [InlineData(BatchStatus.None, "未产")]
    [InlineData(BatchStatus.InProgress, "在产")]
    [InlineData(BatchStatus.Completed, "完成")]
    [InlineData(BatchStatus.InFinalInspection, "成检")]
    [InlineData(BatchStatus.Suspended, "暂停")]
    public void StatusColumn_DisplaysCorrectText(BatchStatus status, string expectedText)
    {
        ConfigureListResponse(status);
        var cut = RenderPage<Batches>();
        cut.Markup.Should().Contain(expectedText);
    }

    private void ConfigureListResponse(BatchStatus status)
    {
        ConfigureEmptyResponse("/api/batch/list");
        var pagedResult = new PagedResult<ProductionBatchListDto>
        {
            Items = new List<ProductionBatchListDto>
            {
                new()
                {
                    Id = 1,
                    ProductionBatchNo = "BATCH001",
                    Status = status,
                    WorkOrderNo = "WO001",
                    SalesOrderNo = "SO001",
                    ManufacturingItem = OrderMatch.Order,
                    CreatedBy = "test",
                    SignDate = DateTime.Today,
                    Salesman = "测试",
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    MaterialName = "无缝管",
                    SettlementMethod = SettlementMethod.Theoretical,
                    StandardCode = "GB/T 8163",
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                    PlantGrade = "304",
                    Specification = "219*8",
                    LengthStatus = LengthStatus.Fixed,
                    TotalQuantity = 100,
                    TotalMeters = 600,
                    TotalWeight = 2500m,
                    TechnicalRequirements = "NORMAL",
                    ProductionRatio = 1
                }
            },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        ConfigureResponse("/api/batch/list", new ApiResponse<PagedResult<ProductionBatchListDto>>
        {
            Success = true,
            Code = 200,
            Data = pagedResult
        });
    }
}
