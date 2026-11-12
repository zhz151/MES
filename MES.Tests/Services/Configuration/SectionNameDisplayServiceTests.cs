using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests.Services.Configuration;

/// <summary>
/// 工段显示名解析服务测试：配置表优先、兜底 SectionDefs 全键、缓存、双向转换。
/// ⚠️ 2026-10-14 起删除牌号前缀维度（1 工段 1 行），原「同 Key 多行取通用行」用例已删除。
/// </summary>
public class SectionNameDisplayServiceTests : TestBase
{
    private SectionNameDisplayService CreateService(AppDbContext ctx)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()));

    // ========== GetSectionNameMapAsync ==========

    [Fact]
    public async Task GetSectionNameMapAsync_无配置行_兜底SectionDefs全键()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var map = await svc.GetSectionNameMapAsync();

        // 键空间随工段演进（2026-11-01 中途检并入表检后为 39）：断言与 SectionKeys.All 同步，避免硬编码漂移
        map.Should().HaveCount(SectionKeys.All.Length);
        foreach (var key in SectionKeys.All)
        {
            map.Should().ContainKey(key);
            map[key].Should().Be(SectionKeys.ToChinese(key));
        }
    }

    [Fact]
    public async Task GetSectionNameMapAsync_配置覆盖兜底()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "成品切割",
            SectionKey = SectionKeys.CutToLength,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var map = await svc.GetSectionNameMapAsync();

        map[SectionKeys.CutToLength].Should().Be("成品切割"); // 配置优先
        map[SectionKeys.Pickle].Should().Be(SectionDefs.Pickle); // 未配置兜底
    }

    [Fact]
    public async Task GetSectionNameMapAsync_SectionKey大小写不敏感_同组归一()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "小写key",
            SectionKey = "cuttolength", // 小写
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var map = await svc.GetSectionNameMapAsync();

        map[SectionKeys.CutToLength].Should().Be("小写key");
    }

    [Fact]
    public async Task GetSectionNameMapAsync_SectionName为空_跳过该行()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "", // 空显示名
            SectionKey = SectionKeys.CutToLength,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var map = await svc.GetSectionNameMapAsync();

        // 空显示名不覆盖兜底
        map[SectionKeys.CutToLength].Should().Be(SectionDefs.CutToLength);
    }

    [Fact]
    public async Task GetSectionNameMapAsync_英文种子值_回退规范中文()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = nameof(SectionDefs.ColdRolling), // 种子 SectionName 存英文 Key（如 "ColdRolling"）
            SectionKey = SectionKeys.ColdRolling,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var map = await svc.GetSectionNameMapAsync();

        map[SectionKeys.ColdRolling].Should().Be(SectionDefs.ColdRolling); // 英文种子值回退规范中文
    }

    // ========== 缓存 ==========

    [Fact]
    public async Task GetSectionNameMapAsync_5分钟内缓存命中()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var map1 = await svc.GetSectionNameMapAsync();
        map1[SectionKeys.CutToLength].Should().Be(SectionDefs.CutToLength);

        // 修改数据库后，同一 service（同一缓存实例）仍返回缓存旧值
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "改了",
            SectionKey = SectionKeys.CutToLength,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();

        var map2 = await svc.GetSectionNameMapAsync();
        map2[SectionKeys.CutToLength].Should().Be(SectionDefs.CutToLength, "5 分钟 TTL 内应命中缓存");
    }

    [Fact]
    public async Task SaveAsync_工段改名_映射缓存立即失效()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = SectionDefs.OilPipeCut, // 「油管断」
            SectionKey = SectionKeys.OilPipeCut,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();

        // 共用一个缓存实例：模拟同一进程内 写服务 与 显示服务 面对同一份 IMemoryCache
        var cache = new MemoryCache(new MemoryCacheOptions());
        var displaySvc = new SectionNameDisplayService(ctx, cache);
        var daySvc = new StandardWorkDayService(ctx, cache);

        (await displaySvc.GetSectionNameMapAsync())[SectionKeys.OilPipeCut]
            .Should().Be(SectionDefs.OilPipeCut);

        // 改名（页面上把「油管断」改成「断切」）
        var id = await ctx.StandardWorkDays.Select(w => w.Id).FirstAsync();
        var dto = await daySvc.GetByIdAsync(id);
        dto!.SectionName = "断切";
        await daySvc.SaveAsync(dto);

        (await displaySvc.GetSectionNameMapAsync())[SectionKeys.OilPipeCut]
            .Should().Be("断切", "保存工段配置必须立即失效 Key→显示中文 映射缓存，否则生产模式定义「默认工段」等消费方最长 5 分钟仍显示旧名");
    }

    [Fact]
    public async Task DeleteAsync_删除工段_映射缓存立即失效()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "断切", // 自定义名，与规范中文「油管断」不同，便于区分缓存与兜底
            SectionKey = SectionKeys.OilPipeCut,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var displaySvc = new SectionNameDisplayService(ctx, cache);
        var daySvc = new StandardWorkDayService(ctx, cache);

        (await displaySvc.GetSectionNameMapAsync())[SectionKeys.OilPipeCut].Should().Be("断切");

        var id = await ctx.StandardWorkDays.Select(w => w.Id).FirstAsync();
        await daySvc.DeleteAsync(id);

        (await displaySvc.GetSectionNameMapAsync())[SectionKeys.OilPipeCut]
            .Should().Be(SectionDefs.OilPipeCut, "删除工段配置后应立即失效缓存，回退规范中文");
    }

    // ========== ToDisplayAsync ==========

    [Fact]
    public async Task ToDisplayAsync_Key转配置中文()
    {
        var ctx = CreateDbContext();
        ctx.StandardWorkDays.Add(new StandardWorkDay
        {
            SectionName = "成品切割",
            SectionKey = SectionKeys.CutToLength,
            DisplayOrder = 1,
            IsEnabled = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        (await svc.ToDisplayAsync(SectionKeys.CutToLength)).Should().Be("成品切割");
    }

    [Fact]
    public async Task ToDisplayAsync_Key无配置_兜底规范中文()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.ToDisplayAsync(SectionKeys.CutToLength)).Should().Be(SectionDefs.CutToLength);
    }

    [Fact]
    public async Task ToDisplayAsync_未知Key_按原样兜底()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 未知 Key 不是 IsKey → 原样返回
        (await svc.ToDisplayAsync("UnknownKey")).Should().Be("UnknownKey");
    }

    [Fact]
    public async Task ToDisplayAsync_中文原样返回()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.ToDisplayAsync("断切")).Should().Be("断切");
        (await svc.ToDisplayAsync("切管")).Should().Be("切管"); // 别名原样
    }

    [Fact]
    public async Task ToDisplayAsync_null或空返回null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.ToDisplayAsync(null)).Should().BeNull();
        (await svc.ToDisplayAsync("")).Should().BeNull();
    }

}
