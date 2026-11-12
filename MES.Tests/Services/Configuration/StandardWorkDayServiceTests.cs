using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 工段定义服务测试：CRUD、缺失抛业务异常、GetStandardDaysMapAsync 按 SectionKey 建映射（忽略空键行）、
/// GetEnabledSectionsAsync 启用过滤 + DisplayOrder 升序。
/// ⚠️ 2026-10-14 起删除牌号前缀维度（1 工段 1 行，UNIQUE(SectionKey)），原前缀精确匹配/同名取通用行用例已随之删除。
/// </summary>
public class StandardWorkDayServiceTests : TestBase
{
    private static StandardWorkDayService CreateService(AppDbContext ctx)
        => new(ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));

    private static async Task<StandardWorkDay> SeedAsync(AppDbContext ctx, string sectionName, string? sectionKey,
        double days, bool enabled = true, int displayOrder = 1)
    {
        var e = new StandardWorkDay
        {
            SectionName = sectionName,
            SectionKey = sectionKey,
            IsEnabled = enabled,
            DisplayOrder = displayOrder
        };
        ctx.StandardWorkDays.Add(e);
        // 2026-11-04 标准天数已拆到 SectionStandardDays（按 SectionKey 关联）
        if (!string.IsNullOrEmpty(sectionKey))
            ctx.SectionStandardDays.Add(new SectionStandardDay { SectionKey = sectionKey!, StandardDays = days });
        await ctx.SaveChangesAsync();
        return e;
    }

    private static StandardWorkDayDto NewDto(string sectionKey = "OilPipeCut") => new()
    {
        SectionName = "断切",
        SectionKey = sectionKey,
        DisplayOrder = 1,
        IsEnabled = true,
        Remark = "备注"
    };

    // ========== Save / GetById / Delete ==========

    [Fact]
    public async Task SaveAsync_新增_落库可读()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.SaveAsync(NewDto())).Should().BeTrue();

        var row = await ctx.StandardWorkDays.SingleAsync();
        row.SectionKey.Should().Be("OilPipeCut");
        // 标准天数不再随工段定义落库（2026-11-04 拆表）
        (await ctx.SectionStandardDays.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_更新缺失_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(new StandardWorkDayDto { Id = 99999 });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段定义配置不存在*");
    }

    [Fact]
    public async Task GetByIdAsync_缺失_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.GetByIdAsync(99999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段定义配置不存在*");
    }

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var e = await SeedAsync(ctx, "断切", "OilPipeCut", 3);
        var svc = CreateService(ctx);

        (await svc.DeleteAsync(e.Id)).Should().BeTrue();

        ctx.StandardWorkDays.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteAsync_缺失_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.DeleteAsync(99999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段定义配置不存在*");
    }

    // ========== GetPagedAsync ==========

    [Fact]
    public async Task GetPagedAsync_关键字命中工段名或备注()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, "冷拔", "ColdDraw", 15, displayOrder: 1);
        await SeedAsync(ctx, "断切", "OilPipeCut", 3, displayOrder: 2);
        var svc = CreateService(ctx);

        var hit = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "冷拔" });
        hit.Items.Should().ContainSingle().Which.SectionKey.Should().Be("ColdDraw");
    }

    [Fact]
    public async Task GetPagedAsync_无数据_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var page = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        page.Items.Should().BeEmpty();
    }

    // ========== GetStandardDaysMapAsync ==========

    [Fact]
    public async Task GetStandardDaysMapAsync_按SectionKey建映射_忽略空键行()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, "断切", "OilPipeCut", 3);
        await SeedAsync(ctx, "冷拔", "ColdDraw", 15);
        await SeedAsync(ctx, "历史无键", null, 99); // SectionKey 为空 → 忽略
        var svc = CreateService(ctx);

        var map = await svc.GetStandardDaysMapAsync();

        map.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            ["OilPipeCut"] = 3,
            ["ColdDraw"] = 15
        });
        map.Should().NotContainKey("");
    }

    [Fact]
    public async Task GetStandardDaysMapAsync_键大小写不敏感_视为同Key()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, "断切", "OILPIPECUT", 3);
        var svc = CreateService(ctx);

        var map = await svc.GetStandardDaysMapAsync();

        map["oilpipecut"].Should().Be(3, "SectionKey 大小写变体应视为同一 Key");
    }

    // ========== GetEnabledSectionsAsync ==========

    [Fact]
    public async Task GetEnabledSectionsAsync_禁用过滤_按DisplayOrder升序()
    {
        var ctx = CreateDbContext();
        await SeedAsync(ctx, "断切", "OilPipeCut", 22, enabled: true, displayOrder: 2);
        await SeedAsync(ctx, "退火", "Annealing", 10, enabled: false, displayOrder: 3);
        await SeedAsync(ctx, "冷拔", "ColdDraw", 15, enabled: true, displayOrder: 1);
        var svc = CreateService(ctx);

        var rows = await svc.GetEnabledSectionsAsync();

        rows.Should().HaveCount(2);
        rows.Select(r => r.SectionKey).Should().ContainInOrder("ColdDraw", "OilPipeCut");
        rows.Select(r => r.DisplayOrder).Should().ContainInOrder(1, 2);
    }

    [Fact]
    public async Task GetEnabledSectionsAsync_无启用行_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var rows = await svc.GetEnabledSectionsAsync();

        rows.Should().BeEmpty();
    }
}
