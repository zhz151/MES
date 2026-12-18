using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Services.Batch;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;

namespace MES.Tests.Services;

/// <summary>
/// 工段委外服务测试：委外发出CRUD、委外回收、批量操作、状态更新
/// </summary>
public class SectionOutsourceServiceTests : TestBase
{
    private static SectionOutsourceService CreateService(
        AppDbContext ctx, Mock<IOperatorNameValidator>? validatorMock = null)
    {
        var loggerMock = new Mock<ILogger<SectionOutsourceService>>();
        var prodRecSvcMock = new Mock<IProductionRecordService>();
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        validatorMock ??= new Mock<IOperatorNameValidator>();
        // 默认启用员工表含「张三」，供各创建用例的责任人实名校验通过
        var activeSet = new MES.Core.Helpers.ActiveEmployeeSet();
        activeSet.Names.Add("张三");
        activeSet.ByCode["YG001"] = "张三";
        validatorMock.Setup(x => x.LoadActiveAsync()).ReturnsAsync(activeSet);
        return new SectionOutsourceService(ctx, loggerMock.Object, prodRecSvcMock.Object, configMock.Object, new MemoryCache(new MemoryCacheOptions()), Mock.Of<ISectionNameDisplayService>(), CreateProcessDefinitionServiceMock(), validatorMock.Object);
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
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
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

    private async Task<SectionOutsource> SeedOutsourceAsync(AppDbContext ctx, int batchId,
        string vendor = "委外厂A", SectionOutsourceStatus status = SectionOutsourceStatus.PendingRecovery,
        bool isInternal = false)
    {
        var entity = new SectionOutsource
        {
            ProductionBatchId = batchId,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = vendor,
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = status,
            IsInternal = isInternal
        };
        ctx.SectionOutsources.Add(entity);
        await ctx.SaveChangesAsync();
        return entity;
    }

    private static int _profileSeed;

    private static async Task<OutsourceVendorProfile> SeedVendorProfileAsync(AppDbContext ctx,
        string vendor = "委外厂A", string section = SectionKeys.ColdRolling,
        bool isWorkshop = false, bool active = true)
    {
        var profile = new OutsourceVendorProfile
        {
            VendorCode = $"WV{9000 + _profileSeed++}",
            VendorName = vendor,
            SectionName = section,
            IsWorkshop = isWorkshop,
            IsActive = active
        };
        ctx.OutsourceVendorProfiles.Add(profile);
        await ctx.SaveChangesAsync();
        return profile;
    }

    // ========== GetPagedAsync ==========

    [Fact]
    public async Task GetPagedAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetPagedAsync_按关键字搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂B");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "委外厂A" });

        result.Items.Should().HaveCount(1);
        result.Items[0].OutsourceVendor.Should().Be("委外厂A");
    }

    [Fact]
    public async Task GetPagedAsync_关键字无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    // ========== GetByIdsAsync ==========

    [Fact]
    public async Task GetByIdsAsync_存在_返回列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedOutsourceAsync(ctx, batch.Id);
        var id = await ctx.SectionOutsources.Select(s => s.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdsAsync(id.ToString());

        result.Should().HaveCount(1);
        result[0].Id.Should().Be(id);
    }

    [Fact]
    public async Task GetByIdsAsync_空数组_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdsAsync("");

        result.Should().BeEmpty();
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 需要生产模式包含"冷轧拔"工段，以便 ResolveSequenceNumber 能解析
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.Should().NotBeNull();
        result.OutsourceVendor.Should().Be("委外厂A");
        result.SendQuantity.Should().Be(10);
    }

    [Fact]
    public async Task CreateAsync_发出人为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*发出人不能为空*");
    }

    [Fact]
    public async Task CreateAsync_发出人不在启用员工表_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var validatorMock = new Mock<IOperatorNameValidator>();
        validatorMock
            .Setup(x => x.EnsureValidOrThrowAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string>()))
            .ThrowsAsync(new BusinessException("发出人「李四」不在启用员工表中，请选择有效发出人"));
        var svc = CreateService(ctx, validatorMock);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "李四",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在启用员工表*");
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收人为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var act = () => svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 500m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*回收人不能为空*");
    }

    [Fact]
    public async Task BatchCreateAsync_发出人为空_汇总报错()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>
        {
            new() { ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.ColdRolling, OutsourceVendor = "委外厂A", OutsourceSpec = "φ219×8",
                SendWeight = 1000m, SendOutDate = DateTime.Today }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*发出人不能为空*");
    }

    [Fact]
    public async Task CreateAsync_带发出人_落库并在分页返回()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            OperatorName = " 张三 ",
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        created.OperatorName.Should().Be("张三");
        (await ctx.SectionOutsources.AsNoTracking().SingleAsync()).OperatorName.Should().Be("张三");

        var page = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        page.Items.Single().OperatorName.Should().Be("张三");
    }

    [Fact]
    public async Task CreateAsync_多工段委外_制造规格按产出侧原样落库_产类按产出规格计算()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);   // Specification = "219*8"

        // 起始生产模式：投入侧规格 48*8.5
        var startPg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "48*8.5",
            ColdRolling = 1
        };
        // 截止生产模式：产出侧规格 219*8（== 批次成品规格）
        var endPg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            ColdDraw = 1
        };
        ctx.ProcessGroups.AddRange(startPg, endPg);
        await ctx.SaveChangesAsync();

        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdDraw);
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = startPg.Id,
            ProcessName = "60冷轧",
            // 前端 SyncManufacturingSpec 带出的是「产出规格」= 截止生产模式规格，服务端原样保存
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            EndProcessGroupId = endPg.Id,
            EndProcessName = "冷拔",
            EndSectionName = SectionKeys.ColdDraw,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        var saved = await ctx.SectionOutsources.AsNoTracking().SingleAsync();
        saved.ManufacturingSpec.Should().Be("219*8");
        saved.ProductStatus.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public async Task CreateAsync_仅全工段单位档案_允许单工段发外()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "全工段厂", section: OutsourceVendorSections.All);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "全工段厂",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.OutsourceVendor.Should().Be("全工段厂");
        result.IsInternal.Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsync_精确工段本厂优先于全工段外协()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "甲", section: SectionKeys.ColdRolling, isWorkshop: true);
        await SeedVendorProfileAsync(ctx, vendor: "甲", section: OutsourceVendorSections.All);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "甲",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        // 精确工段行（本厂车间）优先，全工段行不参与本次命中
        result.IsInternal.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "NONEXISTENT",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_成功批量创建()
    {
        var ctx = CreateDbContext();
        var b1 = await SeedBatchAsync(ctx, "BATCH001");
        var b2 = await SeedBatchAsync(ctx, "BATCH002");
        // 多工段校验：起止工段须分别存在于所属生产模式，故两批次各需一条含对应工段的生产模式
        await SeedColdRollDrawProcessGroupAsync(ctx, b1.Id);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = b2.Id,
            SequenceNumber = 1,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            Pickle = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂B", section: SectionKeys.Pickle);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>
        {
            new() { OperatorName = "张三", ProductionBatchNo ="BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.ColdRolling, OutsourceVendor = "委外厂A", OutsourceSpec = "219*8",
                SendWeight = 1000m, SendOutDate = DateTime.Today },
            new() { OperatorName = "张三", ProductionBatchNo ="BATCH002", ProcessName = "酸洗", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Pickle, OutsourceVendor = "委外厂B", OutsourceSpec = "219*8",
                SendWeight = 1000m, SendOutDate = DateTime.Today }
        });

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task BatchCreateAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>());

        result.Should().BeEmpty();
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedOutsourceAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "新委外厂", section: SectionKeys.ColdRolling);
        var id = await ctx.SectionOutsources.Select(s => s.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateSectionOutsourceRequest
        {
            OutsourceVendor = "新委外厂",
            SendQuantity = 15,
            SendWeight = 1500m
        });

        result.OutsourceVendor.Should().Be("新委外厂");
        result.SendQuantity.Should().Be(15);
    }

    [Fact]
    public async Task UpdateAsync_发出重量小于已回收重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出重量 1000
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 900m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { SendWeight = 800m });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能小于已回收重量*");
    }

    [Fact]
    public async Task UpdateAsync_发出重量下调至已回收量除以105百分比之上_允许()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出重量 1000
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 900m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 860 × 1.05 = 903 >= 已回收 900 → 放行（严格 100% 口径下 860 < 900 会被拒）
        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { SendWeight = 860m });

        result.SendWeight.Should().Be(860m);
    }

    [Fact]
    public async Task UpdateAsync_发出重量下调后已达标_状态重算为已回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出重量 1000，已回收 300
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 300m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 309 × 0.97 = 299.73 ≤ 已回收 300 → 状态应转为「已回收」
        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { SendWeight = 309m });

        result.SendWeight.Should().Be(309m);
        var db = await ctx.SectionOutsources.SingleAsync(s => s.Id == outsource.Id);
        db.Status.Should().Be(SectionOutsourceStatus.Recovered);
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateSectionOutsourceRequest());
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task UpdateAsync_改截止生产模式_制造规格按产出侧重算且产类重算()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);   // Specification = "219*8"

        // 起始生产模式：投入侧规格 48*8.5
        var startPg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "48*8.5",
            ColdRolling = 1
        };
        // 截止生产模式：产出侧规格 219*8（== 批次成品规格）
        var endPg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 2,
            ProcessName = "冷拔",
            ManufacturingSpec = "219*8",
            ColdDraw = 1
        };
        ctx.ProcessGroups.AddRange(startPg, endPg);
        await ctx.SaveChangesAsync();

        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 起始 60冷轧/冷轧，制造规格 219*8
        outsource.ProcessGroupId = startPg.Id;
        outsource.ManufacturingSpec = "48*8.5";
        outsource.EndProcessGroupId = startPg.Id;
        outsource.EndProcessName = "60冷轧";
        outsource.EndSectionName = SectionKeys.ColdRolling;
        outsource.EndSequenceNumber = 1;
        await ctx.SaveChangesAsync();

        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdDraw);
        var svc = CreateService(ctx);

        // 截止区间改为跨到「冷拔」生产模式
        await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest
        {
            EndProcessGroupId = endPg.Id,
            EndSectionName = SectionKeys.ColdDraw
        });

        var saved = await ctx.SectionOutsources.AsNoTracking().SingleAsync(s => s.Id == outsource.Id);
        saved.EndProcessGroupId.Should().Be(endPg.Id);
        saved.EndSectionName.Should().Be(SectionKeys.ColdDraw);
        saved.ManufacturingSpec.Should().Be("219*8");   // 产出侧（截止生产模式）规格
        saved.ProductStatus.Should().Be(ProductStatuses.Finished);
    }

    [Fact]
    public async Task UpdateAsync_发出日期晚于最早回收日期_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today.AddDays(-3),
            RecoveryWeight = 300m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { SendOutDate = DateTime.Today });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能晚于最早的回收日期*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedOutsourceAsync(ctx, batch.Id);
        var id = await ctx.SectionOutsources.Select(s => s.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var deleted = await ctx.SectionOutsources.FindAsync(id);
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

    // ========== 委外回收 ==========

    [Fact]
    public async Task GetRecoveriesPagedAsync_多工段委外_同时返回起始与截止两组字段()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-MULTI");

        var outsource = new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = 2,
            EndProcessName = "冷拔",
            EndSectionName = SectionKeys.Pickle,
            EndSequenceNumber = 2,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();

        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 10,
            RecoveryWeight = 980m
        });
        await ctx.SaveChangesAsync();

        var page = await CreateService(ctx).GetRecoveriesPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var dto = page.Items.Single();
        dto.StartProcessName.Should().Be("60冷轧");
        dto.StartSectionName.Should().Be(SectionKeys.ColdRolling);
        dto.ProcessName.Should().Be("冷拔");
        dto.SectionName.Should().Be(SectionKeys.Pickle);
    }

    [Fact]
    public async Task CreateRecoveryAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 8,
            RecoveryWeight = 800m
        });

        result.Should().NotBeNull();
        result.RecoveryQuantity.Should().Be(8);
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收人_落库并回传且可更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var created = await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 8,
            RecoveryWeight = 800m,
            OperatorName = "张三"
        });

        created.OperatorName.Should().Be("张三");
        (await ctx.OutsourceRecoveries.FindAsync(created.Id))!.OperatorName.Should().Be("张三");

        // Update：传值即覆盖
        var updated = await svc.UpdateRecoveryAsync(created.Id, new UpdateOutsourceRecoveryRequest
        {
            OperatorName = "李四"
        });
        updated.OperatorName.Should().Be("李四");
    }

    [Fact]
    public async Task UpdateRecoveryAsync_成功更新()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 5,
            RecoveryWeight = 500m
        };
        ctx.OutsourceRecoveries.Add(recovery);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateRecoveryAsync(recovery.Id, new UpdateOutsourceRecoveryRequest
        {
            RecoveryQuantity = 8,
            RecoveryWeight = 800m
        });

        result.RecoveryQuantity.Should().Be(8);
        result.RecoveryWeight.Should().Be(800m);
    }

    [Fact]
    public async Task UpdateRecoveryAsync_改成超发出重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出重量 1000
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 500m
        };
        ctx.OutsourceRecoveries.Add(recovery);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateRecoveryAsync(recovery.Id,
            new UpdateOutsourceRecoveryRequest { RecoveryWeight = 1200m });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能大于发出重量*");
    }

    [Fact]
    public async Task UpdateRecoveryAsync_回收日期早于发出日期_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出日期 = 今天
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 500m
        };
        ctx.OutsourceRecoveries.Add(recovery);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateRecoveryAsync(recovery.Id,
            new UpdateOutsourceRecoveryRequest { RecoveryDate = DateTime.Today.AddDays(-1) });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能早于发出日期*");
    }

    [Fact]
    public async Task DeleteRecoveryAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var recovery = new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 5
        };
        ctx.OutsourceRecoveries.Add(recovery);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.DeleteRecoveryAsync(recovery.Id);

        var deleted = await ctx.OutsourceRecoveries.FindAsync(recovery.Id);
        deleted.Should().BeNull();
    }

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetPagedAsync_关键词搜索规格_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-SPEC");
        // 创建带不同规格的委外记录
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "273*10",
            PlantGrade = "304",
            OutsourceSpec = "273*10",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "273*10" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ManufacturingSpec.Should().Be("273*10");
    }

    [Fact]
    public async Task GetPagedAsync_关键词搜索备注_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-REM");
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery,
            Remark = "工段委外备注"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "工段委外" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Remark.Should().Be("工段委外备注");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetPagedAsync_Filters_ProcessName_Contains_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-FLTR");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 2,
            OutsourceVendor = "委外厂B",
            SendOutDate = DateTime.Today,
            SendQuantity = 20,
            SendWeight = 2000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProcessName", Operator = "contains", Value = "酸洗" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProcessName.Should().Be("酸洗");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_OutsourceVendor_In_返回匹配()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-VENDOR");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂B");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "OutsourceVendor", Operator = "in", Values = new List<string> { "委外厂A" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].OutsourceVendor.Should().Be("委外厂A");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_BatchNo_In_返回匹配()
    {
        var ctx = CreateDbContext();
        var batchA = await SeedBatchAsync(ctx, "BATCH-FLTR-A");
        var batchB = await SeedBatchAsync(ctx, "BATCH-FLTR-B");
        await SeedOutsourceAsync(ctx, batchA.Id, vendor: "委外厂A");
        await SeedOutsourceAsync(ctx, batchB.Id, vendor: "委外厂B");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProductionBatchNo", Operator = "in", Values = new List<string> { "BATCH-FLTR-A" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("BATCH-FLTR-A");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_NoMatch_返回空列表()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NOMATCH");
        await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProcessName", Operator = "contains", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-CTX");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "酸洗",
            ManufacturingSpec = "273*10",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 2,
            OutsourceVendor = "委外厂B",
            SendOutDate = DateTime.Today,
            SendQuantity = 20,
            SendWeight = 2000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProcessName");
        contexts["ProcessName"].Should().Contain(new[] { "60冷轧", "酸洗" });
        contexts.Should().ContainKey("OutsourceVendor");
        contexts["OutsourceVendor"].Should().Contain(new[] { "委外厂A", "委外厂B" });
        contexts.Should().ContainKey("ProductionBatchNo");
        contexts["ProductionBatchNo"].Should().Contain("BATCH-CTX");
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ProcessName"].Should().BeEmpty();
        contexts["OutsourceVendor"].Should().BeEmpty();
        contexts["ProductionBatchNo"].Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilterContextsAsync_计算字段排除null()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-NULL");
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery,
            ExpectedReturnDate = null
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["ExpectedReturnDate"].Should().BeEmpty();
    }

    // ========== 厂内（虚拟发外） ==========

    private async Task SeedColdRollDrawProcessGroupAsync(AppDbContext ctx, int batchId)
    {
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task CreateAsync_去油_已存在本厂入缸记录_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.Degrease);

        // 同工段已走本厂入缸形态
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            SequenceNumber = 2,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            OutsourceVendor = "委外厂A",
            SendWeight = 1000m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*本厂生产记录*");
    }

    [Fact]
    public async Task CreateAsync_厂内虚拟发外_同工段存在本厂生产记录_允许并存()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.Degrease = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.Degrease, isWorkshop: true);

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            SequenceNumber = 2,
            ExecDate = DateTime.Today,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Degrease,
            OutsourceVendor = "一车间",
            SendWeight = 1000m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        result.IsInternal.Should().BeTrue();
        result.Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task CreateAsync_外协_检验项工段_抛出BusinessException()
    {
        // 外协单位不得对「检验项（3检验/4检验备用）」发外，检验须在检验模块登记
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.PMIInspection = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.PMIInspection);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.PMIInspection,
            OutsourceVendor = "委外厂A",
            SendWeight = 1000m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*属于检验项*");
    }

    [Fact]
    public async Task BatchCreateAsync_外协_检验项工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.PMIInspection = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.PMIInspection);
        var svc = CreateService(ctx);

        var act = () => svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>
        {
            new() { OperatorName = "张三", ProductionBatchNo = "BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.PMIInspection, OutsourceVendor = "委外厂A",
                OutsourceSpec = "φ219×8", SendWeight = 1000m, SendOutDate = DateTime.Today }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*属于检验项*");
    }

    [Fact]
    public async Task CreateAsync_厂内_检验项工段_允许()
    {
        // 厂内（虚拟发外）只作位置标记，不受检验项限制
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.PMIInspection = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.PMIInspection, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.PMIInspection,
            OutsourceVendor = "一车间",
            SendWeight = 1000m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        result.IsInternal.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_同工段已提交过委外_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);

        // 同批次+同生产模式+同工段+同委外单位已有一条委外（对应唯一索引 UK_SectionOutsource_Section_Vendor）
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendWeight = 1000m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*提交过委外*");
    }

    [Fact]
    public async Task CreateAsync_同工段不同委外单位_允许创建()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        var pg = await ctx.ProcessGroups.SingleAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂B", section: SectionKeys.ColdRolling);

        // 同批次+同生产模式+同工段，先给委外厂A
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 同工段分包给委外厂B：唯一键含委外单位，应放行
        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂B",
            SendWeight = 500m,
            SendOutDate = DateTime.Today,
            OutsourceSpec = "φ219×8"
        });

        result.OutsourceVendor.Should().Be("委外厂B");
        (await ctx.SectionOutsources.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task UpdateAsync_改成已被占用的同工段委外单位_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂B");
        await SeedVendorProfileAsync(ctx, vendor: "委外厂B", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "委外厂B" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已向委外单位「委外厂B」提交过委外*");
    }

    [Fact]
    public async Task CreateAsync_发出重量为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*发出重量必填*");
    }

    [Fact]
    public async Task CreateAsync_委外规格为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*委外规格不能为空*");
    }

    [Fact]
    public async Task CreateAsync_发出重量超批次领料重量105上限_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.InputWeight = 500m;
        await ctx.SaveChangesAsync();
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        // 500 × 105% = 525，超出 0.5 即拒绝
        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 525.5m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能超过批次领料重量*105%*上限*");
    }

    [Fact]
    public async Task CreateAsync_发出重量等于批次领料重量105_允许()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        batch.InputWeight = 500m;
        await ctx.SaveChangesAsync();
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        // 500 × 105% = 525，恰好等于上限应通过（磅差余量口径）
        var created = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendWeight = 525m,
            OutsourceSpec = "φ219×8"
        });

        created.SendWeight.Should().Be(525m);
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收重量为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        var act = () => svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*回收重量必填*");
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收总重量超发出重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id); // 发出重量 1000
        var svc = CreateService(ctx);

        var act = () => svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 1200m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能大于发出重量*");
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收总重量恰为发出重量105百分比_允许()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id); // 发出重量 1000
        var svc = CreateService(ctx);

        // 表面带油 + 磅差：回收 1050 = 发出重量 × 105%，边界值放行
        var result = await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 1050m
        });

        result.RecoveryWeight.Should().Be(1050m);
    }

    [Fact]
    public async Task CreateRecoveryAsync_回收总重量超出发出重量105百分比_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id); // 发出重量 1000
        var svc = CreateService(ctx);

        var act = () => svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 1050.01m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*105%*");
    }

    [Fact]
    public async Task CreateAsync_厂内_非冷轧拔工段_允许且状态为略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        // 2026-11-03 起厂内（虚拟发外）放开至全部工段：酸洗工段同样允许
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.Pickle = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.Pickle, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            OutsourceVendor = "一车间",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.IsInternal.Should().BeTrue();
        result.Status.Should().Be(SectionOutsourceStatus.Virtual);
        var db = await ctx.SectionOutsources.SingleAsync();
        db.IsInternal.Should().BeTrue();
        db.Status.Should().Be(SectionOutsourceStatus.Virtual);
        db.UnitPrice.Should().BeNull();
        db.TotalAmount.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_厂内_冷轧拔_状态为略且无价()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.ColdRolling, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "一车间",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.IsInternal.Should().BeTrue();
        result.Status.Should().Be(SectionOutsourceStatus.Virtual);
        var db = await ctx.SectionOutsources.SingleAsync();
        db.IsInternal.Should().BeTrue();
        db.Status.Should().Be(SectionOutsourceStatus.Virtual);
        db.PricingUnit.Should().BeNull();
        db.UnitPrice.Should().BeNull();
        db.TotalAmount.Should().BeNull();
    }

    [Fact]
    public async Task BatchCreateAsync_厂内_非冷轧拔工段_允许且状态为略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        // 2026-11-03 起厂内（虚拟发外）放开至全部工段
        var pg = await ctx.ProcessGroups.SingleAsync();
        pg.Pickle = 2;
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.Pickle, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>
        {
            new() { OperatorName = "张三", ProductionBatchNo ="BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.Pickle, OutsourceVendor = "一车间",
                OutsourceSpec = "219*8", SendWeight = 1000m, SendOutDate = DateTime.Today }
        });

        result.Should().ContainSingle();
        result[0].IsInternal.Should().BeTrue();
        result[0].Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task BatchCreateAsync_厂内_冷轧拔_状态为略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH001");
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.ColdRolling, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateSectionOutsourceRequest>
        {
            new() { OperatorName = "张三", ProductionBatchNo ="BATCH001", ProcessName = "60冷轧", ManufacturingSpec = "219*8",
                SectionName = SectionKeys.ColdRolling, OutsourceVendor = "一车间",
                OutsourceSpec = "219*8", SendWeight = 1000m, SendOutDate = DateTime.Today }
        });

        result.Should().HaveCount(1);
        result[0].IsInternal.Should().BeTrue();
        result[0].Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task CreateRecoveryAsync_厂内_允许登记回收_达阈值转已回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, status: SectionOutsourceStatus.Virtual, isInternal: true);
        var svc = CreateService(ctx);

        // 2026-11-03（C1）：厂内虚拟发外允许登记回收，仅作进度证据、不计价；状态机照跑
        var result = await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 1000m
        });

        result.SectionOutsourceId.Should().Be(outsource.Id);
        var db = await ctx.SectionOutsources.SingleAsync(s => s.Id == outsource.Id);
        db.Status.Should().Be(SectionOutsourceStatus.Recovered);
    }

    [Fact]
    public async Task CreateRecoveryAsync_厂内_未达阈值_转部分回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, status: SectionOutsourceStatus.Virtual, isInternal: true);
        var svc = CreateService(ctx);

        await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 500m
        });

        var db = await ctx.SectionOutsources.SingleAsync(s => s.Id == outsource.Id);
        db.Status.Should().Be(SectionOutsourceStatus.PartialRecovery);
    }

    [Fact]
    public async Task DeleteRecoveryAsync_部分回收_删完后外协回退待回收_厂内回退厂内委外()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var ext = await SeedOutsourceAsync(ctx, batch.Id, status: SectionOutsourceStatus.PartialRecovery);
        var inner = await SeedOutsourceAsync(ctx, batch.Id, vendor: "一车间", status: SectionOutsourceStatus.PartialRecovery, isInternal: true);
        var rec1 = new OutsourceRecovery { SectionOutsourceId = ext.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 500m };
        var rec2 = new OutsourceRecovery { SectionOutsourceId = inner.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 500m };
        ctx.OutsourceRecoveries.AddRange(rec1, rec2);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.DeleteRecoveryAsync(rec1.Id);
        await svc.DeleteRecoveryAsync(rec2.Id);

        (await ctx.SectionOutsources.SingleAsync(s => s.Id == ext.Id)).Status.Should().Be(SectionOutsourceStatus.PendingRecovery);
        (await ctx.SectionOutsources.SingleAsync(s => s.Id == inner.Id)).Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task GetPartialRecoveryAlertsAsync_仅返回部分回收批次_去重按批号升序()
    {
        var ctx = CreateDbContext();
        var batchA = await SeedBatchAsync(ctx, "BATCH-B");
        var batchB = await SeedBatchAsync(ctx, "BATCH-A");
        await SeedOutsourceAsync(ctx, batchA.Id, status: SectionOutsourceStatus.PartialRecovery);
        await SeedOutsourceAsync(ctx, batchA.Id, vendor: "委外厂B", status: SectionOutsourceStatus.PartialRecovery);
        await SeedOutsourceAsync(ctx, batchB.Id, status: SectionOutsourceStatus.PartialRecovery);
        await SeedOutsourceAsync(ctx, batchB.Id, vendor: "委外厂B", status: SectionOutsourceStatus.PendingRecovery);
        var svc = CreateService(ctx);

        var alerts = await svc.GetPartialRecoveryAlertsAsync();

        alerts.Should().HaveCount(2);
        alerts.Select(a => a.ProductionBatchNo).Should().Equal("BATCH-A", "BATCH-B");
    }

    [Fact]
    public async Task GetAbnormalRecoveryAlertsAsync_已回收但正常回收不足阈值_返回异常回收批次_去重按批号升序()
    {
        var ctx = CreateDbContext();
        var batchB = await SeedBatchAsync(ctx, "BATCH-B");
        var batchA = await SeedBatchAsync(ctx, "BATCH-A");
        // BATCH-B：两条异常回收（正常 600 < 950，非正常 400 补足到 1000 → 状态已回收）
        var ab1 = await SeedOutsourceAsync(ctx, batchB.Id, status: SectionOutsourceStatus.Recovered);
        var ab2 = await SeedOutsourceAsync(ctx, batchB.Id, vendor: "委外厂B", status: SectionOutsourceStatus.Recovered);
        // BATCH-A：一条异常回收（厂内委外同样适用）
        var ab3 = await SeedOutsourceAsync(ctx, batchA.Id, vendor: "一车间", status: SectionOutsourceStatus.Recovered, isInternal: true);
        // 干扰项：正常 950 + 非正常 50（正常达阈值）→ 不返回
        var ok = await SeedOutsourceAsync(ctx, batchA.Id, vendor: "委外厂B", status: SectionOutsourceStatus.Recovered);
        // 干扰项：部分回收状态 → 不返回
        await SeedOutsourceAsync(ctx, batchB.Id, vendor: "委外厂C", status: SectionOutsourceStatus.PartialRecovery);
        ctx.OutsourceRecoveries.AddRange(
            new OutsourceRecovery { SectionOutsourceId = ab1.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 600m, UnprocessedWeight = 400m },
            new OutsourceRecovery { SectionOutsourceId = ab2.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 500m, UnprocessedWeight = 500m },
            new OutsourceRecovery { SectionOutsourceId = ab3.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 600m, UnprocessedWeight = 400m },
            new OutsourceRecovery { SectionOutsourceId = ok.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 950m, UnprocessedWeight = 50m });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var alerts = await svc.GetAbnormalRecoveryAlertsAsync();

        alerts.Should().HaveCount(2);
        alerts.Select(a => a.ProductionBatchNo).Should().Equal("BATCH-A", "BATCH-B");
    }

    [Fact]
    public async Task GetAbnormalRecoveryAlertsAsync_多工段按90百分比阈值判定()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-MULTI");
        // 单工段：发出 1000、正常 920 < 950 → 异常回收
        var single = await SeedOutsourceAsync(ctx, batch.Id, status: SectionOutsourceStatus.Recovered);
        // 多工段（起止工段不同）：发出 1000、正常 920 ≥ 900 → 正常，不返回
        var multi = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂B", status: SectionOutsourceStatus.Recovered);
        multi.EndSectionName = SectionKeys.Pickle;
        ctx.OutsourceRecoveries.AddRange(
            new OutsourceRecovery { SectionOutsourceId = single.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 920m, UnprocessedWeight = 80m },
            new OutsourceRecovery { SectionOutsourceId = multi.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 920m, UnprocessedWeight = 80m });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var alerts = await svc.GetAbnormalRecoveryAlertsAsync();

        alerts.Should().ContainSingle().Which.ProductionBatchNo.Should().Be("BATCH-MULTI");
    }

    [Fact]
    public async Task BatchCreateRecoveriesAsync_厂内_允许登记回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, status: SectionOutsourceStatus.Virtual, isInternal: true);
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateRecoveriesAsync(new List<CreateOutsourceRecoveryRequest>
        {
            new() { OperatorName = "张三", SectionOutsourceId =outsource.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 1000m }
        });

        result.Should().ContainSingle();
        var db = await ctx.SectionOutsources.SingleAsync(s => s.Id == outsource.Id);
        db.Status.Should().Be(SectionOutsourceStatus.Recovered);
    }

    [Fact]
    public async Task BatchCreateRecoveriesAsync_非正常回收累计超发出重量_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 发出重量 1000
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today.AddDays(-2),
            RecoveryWeight = 600m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // 已回收 600；本次正常 300 + 非正常 200 = 500 → 合计 1100 > 1000，必须拦截
        var act = () => svc.BatchCreateRecoveriesAsync(new List<CreateOutsourceRecoveryRequest>
        {
            new() { OperatorName = "张三", SectionOutsourceId =outsource.Id, RecoveryDate = DateTime.Today, RecoveryWeight = 300m, UnprocessedWeight = 200m }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能大于发出重量*");
    }

    [Fact]
    public async Task GetPagedAsync_厂内_IsInternal投影正确()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL");
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "一车间", status: SectionOutsourceStatus.Virtual, isInternal: true);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(1);
        result.Items[0].IsInternal.Should().BeTrue();
        result.Items[0].Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task UpdateAsync_改厂内_非冷轧拔工段_允许且状态为略()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        // 改起始工段须同步改截止工段（否则起止不一致＝多工段区间）
        outsource.SectionName = SectionKeys.Pickle;
        outsource.EndSectionName = SectionKeys.Pickle;
        await ctx.SaveChangesAsync();
        // 2026-11-03 起厂内（虚拟发外）放开至全部工段：酸洗工段同样允许
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.Pickle, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "一车间" });

        result.IsInternal.Should().BeTrue();
        result.Status.Should().Be(SectionOutsourceStatus.Virtual);
        var db = await ctx.SectionOutsources.SingleAsync();
        db.IsInternal.Should().BeTrue();
        db.Status.Should().Be(SectionOutsourceStatus.Virtual);
    }

    [Fact]
    public async Task UpdateAsync_改厂内_冷轧拔_状态为略且无价()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.ColdRolling, isWorkshop: true);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "一车间" });

        result.IsInternal.Should().BeTrue();
        result.Status.Should().Be(SectionOutsourceStatus.Virtual);
        var db = await ctx.SectionOutsources.SingleAsync();
        db.IsInternal.Should().BeTrue();
        db.Status.Should().Be(SectionOutsourceStatus.Virtual);
        db.PricingUnit.Should().BeNull();
        db.UnitPrice.Should().BeNull();
        db.TotalAmount.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_改厂内_已有回收记录_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 800m
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "一车间", section: SectionKeys.ColdRolling, isWorkshop: true);
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "一车间" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已有回收记录*厂内*");
    }

    [Fact]
    public async Task UpdateAsync_厂内改回真委外_状态为待回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, vendor: "一车间", status: SectionOutsourceStatus.Virtual, isInternal: true);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "委外厂A" });

        result.IsInternal.Should().BeFalse();
        result.Status.Should().Be(SectionOutsourceStatus.PendingRecovery);
        var db = await ctx.SectionOutsources.SingleAsync();
        db.IsInternal.Should().BeFalse();
        db.Status.Should().Be(SectionOutsourceStatus.PendingRecovery);
        db.PricingUnit.Should().Be(PricingUnit.PerKg);
        db.UnitPrice.Should().BeNull();   // 未填单价不自动带默认价
    }

    // ========== 计价（手填优先 + 档外校验） ==========

    [Fact]
    public async Task CreateAsync_厂外_冷轧拔_未填单价_单价与总金额均为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.PricingUnit.Should().Be(PricingUnit.PerKg);
        result.UnitPrice.Should().BeNull();      // 不再按工段自动带 1.4 元/kg
        result.TotalAmount.Should().BeNull();
        result.OutsourceSpec.Should().Be("φ219×8");
    }

    [Fact]
    public async Task CreateAsync_厂外_其他工段_未填单价_单价与总金额均为空()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            Pickle = 1
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂B", section: SectionKeys.Pickle);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            OutsourceVendor = "委外厂B",
            SendOutDate = DateTime.Today,
            SendWeight = 500m,
            OutsourceSpec = "φ219×8"
        });

        result.PricingUnit.Should().Be(PricingUnit.PerKg);
        result.UnitPrice.Should().BeNull();      // 不再按工段自动带 0.8 元/kg
        result.TotalAmount.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_厂外_手填单价总价优先()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8",
            UnitPrice = 2.0m,
            TotalAmount = 999m
        });

        result.UnitPrice.Should().Be(2.0m);
        result.TotalAmount.Should().Be(999m);
    }

    [Fact]
    public async Task CreateAsync_档外委外单位_抛无档案()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        // 委外厂A在冷轧拔有档案，但"档外厂"无档案
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "档外厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*无档案*建档*");
    }

    [Fact]
    public async Task CreateAsync_档案已停用_抛业务异常()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        await SeedColdRollDrawProcessGroupAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "停用厂", section: SectionKeys.ColdRolling, active: false);
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "停用厂",
            SendOutDate = DateTime.Today,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已停用*");
    }

    [Fact]
    public async Task UpdateAsync_改成档外委外单位_抛无档案()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 委外厂A 记录，但未建档案
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "档外厂" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*无档案*建档*");
    }

    [Fact]
    public async Task UpdateAsync_委外单位不变_不强制命中档案()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        // 历史档外单位记录：档案未建但原值保留，不改委外单位就不拦
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, vendor: "历史档外单位");
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(outsource.Id, new UpdateSectionOutsourceRequest { OutsourceVendor = "历史档外单位" });

        result.OutsourceVendor.Should().Be("历史档外单位");
        result.IsInternal.Should().BeFalse();
    }

    // ========== 月度委外数据汇总 + 厂内单位 ==========

    [Fact]
    public async Task GetMonthlyOutsourceAsync_发回退按月聚合_含合计行()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        var batch = await SeedBatchAsync(ctx, "BATCH-MONTHLY");
        // 委外厂A：60冷轧/冷轧拔，1月发出 1000，1月回收 800 + 退 200
        var outsource = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        outsource.SendOutDate = new DateTime(year, 1, 15);
        outsource.SendWeight = 1000m;
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = new DateTime(year, 1, 20),
            RecoveryWeight = 800m,
            UnprocessedWeight = 200m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        var row = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂A").Subject;
        row.SectionName.Should().Be("冷轧-60冷轧");
        row.Months.Should().HaveCount(12);
        row.Months[0].Send.Should().Be(1000m);
        row.Months[0].Recover.Should().Be(800m);
        row.Months[0].Unprocessed.Should().Be(200m);
        row.TotalSend.Should().Be(1000m);
        row.TotalRecover.Should().Be(800m);
        row.TotalUnprocessed.Should().Be(200m);
        // 回 800 + 退 200 = 发出 1000 → 已回收完，现在产 0
        row.NowInProduction.Should().Be(0m);

        var total = result.Should().ContainSingle(r => r.OutsourceVendor == "合计").Subject;
        total.SectionName.Should().Be("合计");
        total.TotalSend.Should().Be(1000m);
        total.TotalRecover.Should().Be(800m);
        total.TotalUnprocessed.Should().Be(200m);
        total.Months[0].Send.Should().Be(1000m);
        total.Months[0].Recover.Should().Be(800m);
        total.Months[0].Unprocessed.Should().Be(200m);
        total.NowInProduction.Should().Be(0m);
    }

    [Fact]
    public async Task GetMonthlyOutsourceAsync_厂内IsInternal过滤_不计入()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-MONTHLY");
        // 厂内（IsInternal=true，车间名）记录不应出现在月度委外数据中
        var internalOut = await SeedOutsourceAsync(ctx, batch.Id, vendor: "一车间", status: SectionOutsourceStatus.Virtual, isInternal: true);
        internalOut.SendOutDate = new DateTime(DateTime.Today.Year, 1, 15);
        internalOut.SendWeight = 1000m;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        result.Should().NotContain(r => r.OutsourceVendor == "一车间");
        // 唯一数据被过滤后仅剩全 0「合计」行
        result.Should().ContainSingle(r => r.OutsourceVendor == "合计");
    }

    [Fact]
    public async Task GetMonthlyOutsourceAsync_冷轧拔按生产模式分化_非冷轧生产模式丢弃()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        var batch = await SeedBatchAsync(ctx, "BATCH-SPLIT");
        // 60冷轧/冷轧拔 → 冷轧拔-60冷轧
        var o60 = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        o60.ProcessName = "60冷轧";
        o60.SendOutDate = new DateTime(year, 2, 10);
        o60.SendWeight = 500m;
        // 50冷轧/冷轧拔 → 冷轧拔-50冷轧
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "50冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            OutsourceVendor = "委外厂B",
            SendOutDate = new DateTime(year, 2, 12),
            SendWeight = 300m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        // 酸洗/冷轧拔：非冷轧/冷拔生产模式的冷轧拔记录应丢弃（无对应行）
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 2,
            OutsourceVendor = "委外厂C",
            SendOutDate = new DateTime(year, 2, 14),
            SendWeight = 999m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        var row60 = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂A").Subject;
        row60.SectionName.Should().Be("冷轧-60冷轧");
        row60.Months[1].Send.Should().Be(500m);
        var row50 = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂B").Subject;
        row50.SectionName.Should().Be("冷轧-50冷轧");
        row50.Months[1].Send.Should().Be(300m);
        result.Should().NotContain(r => r.OutsourceVendor == "委外厂C");
        // 合计行：60+50 = 800
        var total = result.Should().ContainSingle(r => r.OutsourceVendor == "合计").Subject;
        total.TotalSend.Should().Be(800m);
    }

    [Fact]
    public async Task GetMonthlyOutsourceAsync_无数据_仅合计行()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        result.Should().ContainSingle(r => r.OutsourceVendor == "合计");
        result[0].Months.Should().HaveCount(12);
        result[0].Months.All(m => m.Send == 0 && m.Recover == 0 && m.Unprocessed == 0).Should().BeTrue();
        result[0].TotalSend.Should().Be(0m);
        result[0].NowInProduction.Should().Be(0m);
    }

    [Fact]
    public async Task GetMonthlyOutsourceAsync_现在产_未回收发出重量_已回收不计_跨年度计入()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        var batch = await SeedBatchAsync(ctx, "BATCH-NOW");
        // 委外厂A：本年发出 1000 无回收 → 未回收，现在产 1000
        var a = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        a.SendOutDate = new DateTime(year, 1, 15);
        a.SendWeight = 1000m;
        // 委外厂B：本年发出 1000，已回收 1000 → 已回收完，现在产 0
        var b = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂B");
        b.SendOutDate = new DateTime(year, 1, 15);
        b.SendWeight = 1000m;
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = b.Id,
            RecoveryDate = new DateTime(year, 1, 20),
            RecoveryWeight = 1000m
        });
        // 委外厂C：去年发出 500 未回收 → 本年发聚合无，但现在产 500（与发出年度无关的实时存量）
        var c = await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂C");
        c.SendOutDate = new DateTime(year - 1, 12, 1);
        c.SendWeight = 500m;
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        var rowA = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂A").Subject;
        rowA.TotalSend.Should().Be(1000m);
        rowA.NowInProduction.Should().Be(1000m);
        var rowB = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂B").Subject;
        rowB.TotalSend.Should().Be(1000m);
        rowB.NowInProduction.Should().Be(0m);
        // 委外厂C 行：本年发/回/退全 0 但现在产 500 → 行仍显示（隐藏判定含现在产）
        var rowC = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂C").Subject;
        rowC.TotalSend.Should().Be(0m);
        rowC.NowInProduction.Should().Be(500m);
        var total = result.Should().ContainSingle(r => r.OutsourceVendor == "合计").Subject;
        total.NowInProduction.Should().Be(1500m);   // 1000 + 0 + 500
    }

    [Fact]
    public async Task GetInternalVendorsAsync_返回厂内单位去重集合()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx, "BATCH-INTERNAL-VENDORS");
        // 厂内车间（IsInternal=true）
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "一车间", status: SectionOutsourceStatus.Virtual, isInternal: true);
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "二车间", status: SectionOutsourceStatus.Virtual, isInternal: true);
        // 非厂内委外厂
        await SeedOutsourceAsync(ctx, batch.Id, vendor: "委外厂A");
        var svc = CreateService(ctx);

        var result = await svc.GetInternalVendorsAsync();

        result.Should().BeEquivalentTo(new[] { "一车间", "二车间" });
    }

    [Fact]
    public void ApplyOutsourceSort_回收聚合列_SQL可翻译()
    {
        // 回归：委外列表 5 个回收聚合列（实际回收日期 / 正常回收支数·重量 / 非正常回收支数·重量）
        // 的排序走导航集合子查询（MAX / SUM），在 OrderBy 中必须能被 EF Core 翻译为 SQL。
        // ⚠️ 测试用 InMemory provider 不会校验翻译，故用 UseSqlServer + ToQueryString 只编译表达式、不连库（同 WorkOrderServiceTests 先例）。
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__TranslationCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        using var ctx = new AppDbContext(options);

        var method = typeof(SectionOutsourceService)
            .GetMethod("ApplyOutsourceSort", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        method.Should().NotBeNull("ApplyOutsourceSort 应存在（委外列表排序白名单）");

        var sortKeys = new[]
        {
            "actualrecoverydate",
            "totalrecoveredquantity",
            "totalrecoveredweight",
            "totalunprocessedquantity",
            "totalunprocessedweight",
        };

        foreach (var key in sortKeys)
        {
            foreach (var desc in new[] { false, true })
            {
                var ordered = (IQueryable<SectionOutsource>)method!.Invoke(null, new object?[]
                {
                    ctx.Set<SectionOutsource>()
                        .AsNoTracking()
                        .Include(s => s.ProductionBatch)
                        .Include(s => s.OutsourceRecoveries),
                    key,
                    desc,
                })!;

                var sql = ordered.Skip(0).Take(20).ToQueryString();
                sql.Should().NotBeNullOrWhiteSpace();
                sql.Should().Contain("ORDER BY", $"{key}（IsDescending={desc}）排序表达式须可翻译");
            }
        }
    }

    // ========== 多工段区间（起始 + 截止，可跨生产模式） ==========

    /// <summary>种子：同批次两条生产模式（60冷轧/冷轧拔 序号1、酸洗 序号2）</summary>
    private static async Task<(ProcessGroup Pg1, ProcessGroup Pg2)> SeedTwoProcessGroupsAsync(AppDbContext ctx, int batchId)
    {
        var pg1 = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            ColdRolling = 1
        };
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = 2,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            Pickle = 1
        };
        ctx.ProcessGroups.AddRange(pg1, pg2);
        await ctx.SaveChangesAsync();
        return (pg1, pg2);
    }

    /// <summary>种子：多工段委外（起始冷轧拔 → 截止酸洗），发出重量 1000</summary>
    private static async Task<SectionOutsource> SeedMultiOutsourceAsync(AppDbContext ctx, int batchId)
    {
        var entity = new SectionOutsource
        {
            ProductionBatchId = batchId,
            ProcessGroupId = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = 2,
            EndProcessName = "酸洗",
            EndSectionName = SectionKeys.Pickle,
            EndSequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.SectionOutsources.Add(entity);
        await ctx.SaveChangesAsync();
        return entity;
    }

    [Fact]
    public async Task CreateAsync_多工段跨生产模式_保存起止字段与区间()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var (pg1, pg2) = await SeedTwoProcessGroupsAsync(ctx, batch.Id);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.ColdRolling);
        await SeedVendorProfileAsync(ctx, vendor: "委外厂A", section: SectionKeys.Pickle);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            EndProcessGroupId = pg2.Id,
            EndSectionName = SectionKeys.Pickle,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        result.SectionName.Should().Be(SectionKeys.ColdRolling);
        result.SequenceNumber.Should().Be(1);
        result.EndProcessGroupId.Should().Be(pg2.Id);
        result.EndProcessName.Should().Be("酸洗");
        result.EndSectionName.Should().Be(SectionKeys.Pickle);
        result.EndSequenceNumber.Should().Be(1);
        result.IsMultiSection.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_截止早于起始_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var (pg1, pg2) = await SeedTwoProcessGroupsAsync(ctx, batch.Id);
        var svc = CreateService(ctx);

        // 起始=酸洗（全局 2）、截止=冷轧拔（全局 1）→ 逆序
        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = pg2.Id,
            ProcessName = "酸洗",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.Pickle,
            EndProcessGroupId = pg1.Id,
            EndSectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能早于起始工段*");
    }

    [Fact]
    public async Task CreateAsync_区间与既有委外重叠_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var (pg1, pg2) = await SeedTwoProcessGroupsAsync(ctx, batch.Id);
        // 既有：区间 [冷轧拔, 酸洗] 已向委外厂A 发出
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            EndProcessGroupId = pg2.Id,
            EndProcessName = "酸洗",
            EndSectionName = SectionKeys.Pickle,
            EndSequenceNumber = 1,
            OutsourceVendor = "委外厂A",
            SendOutDate = DateTime.Today,
            SendQuantity = 10,
            SendWeight = 1000m,
            Status = SectionOutsourceStatus.PendingRecovery
        });
        await ctx.SaveChangesAsync();
        await SeedVendorProfileAsync(ctx, vendor: "委外厂B", section: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        // 新单：单工段冷轧拔（落在既有区间内、单位不同 → 非重复，但区间相交）
        var act = () => svc.CreateAsync(new CreateSectionOutsourceRequest
        {
            OperatorName = "张三",
            ProductionBatchNo = "BATCH001",
            ProcessGroupId = pg1.Id,
            ProcessName = "60冷轧",
            ManufacturingSpec = "219*8",
            SectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外厂B",
            SendOutDate = DateTime.Today,
            SendQuantity = 5,
            SendWeight = 500m,
            OutsourceSpec = "φ219×8"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*重叠*");
    }

    [Fact]
    public async Task CreateRecoveryAsync_单工段_900不达95百分比_转部分回收()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedOutsourceAsync(ctx, batch.Id);   // 单工段，发出 1000
        var svc = CreateService(ctx);

        await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 9,
            RecoveryWeight = 900m
        });

        (await ctx.SectionOutsources.FindAsync(outsource.Id))!.Status
            .Should().Be(SectionOutsourceStatus.PartialRecovery);
    }

    [Fact]
    public async Task CreateRecoveryAsync_多工段_900达90百分比即完成()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedMultiOutsourceAsync(ctx, batch.Id);   // 多工段，发出 1000
        var svc = CreateService(ctx);

        await svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 9,
            RecoveryWeight = 900m
        });

        (await ctx.SectionOutsources.FindAsync(outsource.Id))!.Status
            .Should().Be(SectionOutsourceStatus.Recovered);
    }

    [Fact]
    public async Task CreateRecoveryAsync_多工段_超105百分比上限_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedBatchAsync(ctx);
        var outsource = await SeedMultiOutsourceAsync(ctx, batch.Id);   // 发出 1000，上限 1050
        var svc = CreateService(ctx);

        var act = () => svc.CreateRecoveryAsync(new CreateOutsourceRecoveryRequest
        {
            OperatorName = "张三",
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryWeight = 1100m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*上限*");
    }

    [Fact]
    public async Task GetMonthlyOutsourceAsync_多工段_按起止区间单独成行()
    {
        var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        var batch = await SeedBatchAsync(ctx, "BATCH-MULTI-MONTHLY");
        var outsource = await SeedMultiOutsourceAsync(ctx, batch.Id);
        outsource.SendOutDate = new DateTime(year, 1, 15);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetMonthlyOutsourceAsync();

        var row = result.Should().ContainSingle(r => r.OutsourceVendor == "委外厂A").Subject;
        // 多工段不再整段归到截止工段，而是「起始工段@生产模式 → 截止工段@生产模式」区间单独成行
        // （种子：起始 60冷轧/冷轧 → ColdRoll60；截止 ProcessName="酸洗" 非生产模式 → 原样回显）
        row.SectionName.Should().Be("冷轧@ColdRoll60 → 酸洗@酸洗");
        row.Months[0].Send.Should().Be(1000m);
    }
}
