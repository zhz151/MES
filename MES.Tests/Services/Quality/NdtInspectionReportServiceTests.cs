using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 无损检验报告（涡流/超声波）服务测试（2026-11-01 新增）。
/// 覆盖：创建时检验类型归一（仅 EddyCurrent/Ultrasonic，大小写不敏感）+ 非法类型抛业务异常、
/// 关键词/日期范围筛选、null 补丁更新、删除、批量创建、筛选上下文去重。
/// </summary>
public class NdtInspectionReportServiceTests : TestBase
{
    private static NdtInspectionReportService CreateService(AppDbContext ctx)
        => new(ctx, NullLogger<NdtInspectionReportService>.Instance, new MemoryCache(new MemoryCacheOptions()));

    private static CreateNdtInspectionReportRequest NewCreate(string type = nameof(SectionKeys.EddyCurrent),
        string batchNo = "BATCH001", string inspector = "张三",
        DateTime? date = null) => new()
    {
        ProductionBatchNo = batchNo,
        InspectionDate = date ?? new DateTime(2026, 11, 1),
        Inspector = inspector,
        InspectionType = type,
        QualificationLevel = "Ⅱ级",
        InspectionStandard = "GB/T 7735",
        InstrumentModel = "EC-9000",
        NdtMethod = "自动涡流",
        Judgment = "合格"
    };

    private static async Task<NdtInspectionReport> SeedAsync(AppDbContext ctx, string type, string batchNo,
        DateTime date, string inspector = "张三")
    {
        var e = new NdtInspectionReport
        {
            ProductionBatchNo = batchNo,
            InspectionDate = date,
            Inspector = inspector,
            InspectionType = type,
            Judgment = "合格"
        };
        ctx.NdtInspectionReports.Add(e);
        await ctx.SaveChangesAsync();
        return e;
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
        dto.QualificationLevel.Should().Be("Ⅱ级");
        var row = await ctx.NdtInspectionReports.SingleAsync();
        row.InspectionStandard.Should().Be("GB/T 7735");
    }

    [Fact]
    public async Task CreateAsync_检验类型小写_归一为枚举名落库()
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

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*检验类型*");
    }

    [Fact]
    public async Task CreateAsync_检验类型为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(NewCreate(type: ""));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*检验类型不能为空*");
    }

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto_不存在返回Null()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, nameof(SectionKeys.Ultrasonic), "BATCH007", new DateTime(2026, 11, 2));
        var svc = CreateService(ctx);

        var dto = await svc.GetByIdAsync(e.Id);
        dto.Should().NotBeNull();
        dto!.InspectionType.Should().Be(nameof(SectionKeys.Ultrasonic));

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
            Judgment = null // 空值保留原值
        });

        dto.InspectionDate.Should().Be(new DateTime(2026, 11, 3));
        dto.Inspector.Should().Be("王五");
        dto.Judgment.Should().Be("合格");
    }

    [Fact]
    public async Task UpdateAsync_校验检验类型_非法抛异常_合法归一()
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
    public async Task BatchCreateAsync_逐行归一检验类型_小写落库为枚举名()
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
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空键集()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKeys("ProductionBatchNo", "InspectionType", "QualificationLevel", "Judgment");
        contexts["ProductionBatchNo"].Should().BeEmpty();
        contexts["InspectionType"].Should().BeEmpty();
    }
}
