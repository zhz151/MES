using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests.Services.Configuration;

/// <summary>
/// 生产模式定义服务测试：CRUD + 禁用生产模式自动删除机台数配置/清理段落替代关系。
/// </summary>
public class ProcessDefinitionServiceTests : TestBase
{
    private static ProcessDefinitionService CreateService(AppDbContext ctx)
        => new(ctx, new MemoryCache(new MemoryCacheOptions()));

    private static ProcessDefinitionDto BuildDto(int id, string key, string name, bool isEnabled, bool isColdRoll = true, bool isColdDraw = false)
        => new()
        {
            Id = id,
            ProcessKey = key,
            ProcessName = name,
            DisplayOrder = 1,
            IsEnabled = isEnabled,
            IsColdRoll = isColdRoll,
            IsColdDraw = isColdDraw,
            MainSection = SectionKeys.ColdRolling,
        };

    [Fact]
    public async Task SaveAsync_禁用冷轧生产模式_自动删除机台数配置()
    {
        using var ctx = CreateDbContext();
        var pd = new ProcessDefinition { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "60冷轧", DisplayOrder = 1, IsEnabled = true, IsColdRoll = true };
        ctx.ProcessDefinitions.Add(pd);
        ctx.ColdRollMachineConfigs.Add(new ColdRollMachineConfig { ProcessType = ProcessKeys.ColdRoll60, OwnedCount = 3, MinMachines = 2, MaxMachines = 4 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.SaveAsync(BuildDto(pd.Id, ProcessKeys.ColdRoll60, "60冷轧", isEnabled: false));

        result.Should().BeTrue();
        ctx.ColdRollMachineConfigs.Should().BeEmpty();
        (await ctx.ProcessDefinitions.FindAsync(pd.Id))!.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task SaveAsync_禁用冷轧生产模式_清除指向它的段落替代关系()
    {
        using var ctx = CreateDbContext();
        var pd = new ProcessDefinition { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "60冷轧", DisplayOrder = 1, IsEnabled = true, IsColdRoll = true };
        ctx.ProcessDefinitions.Add(pd);
        ctx.SectionParagraphConfigs.Add(new SectionParagraphConfig
        {
            CategoryType = ParagraphCategoryTypes.Cold,
            ParagraphKey = ProcessKeys.ColdRoll50,
            ParagraphName = "50冷轧",
            DisplayOrder = 2,
            SubstituteByMode = ProcessKeys.ColdRoll60,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(BuildDto(pd.Id, ProcessKeys.ColdRoll60, "60冷轧", isEnabled: false));

        var paragraph = await ctx.SectionParagraphConfigs.SingleAsync();
        paragraph.SubstituteByMode.Should().BeNull();
    }

    [Fact]
    public async Task SaveAsync_禁用其它模式_不改变无关替代关系()
    {
        using var ctx = CreateDbContext();
        var pd = new ProcessDefinition { ProcessKey = ProcessKeys.ColdDraw, ProcessName = "冷拔", DisplayOrder = 6, IsEnabled = true, IsColdDraw = true };
        ctx.ProcessDefinitions.Add(pd);
        ctx.SectionParagraphConfigs.Add(new SectionParagraphConfig
        {
            CategoryType = ParagraphCategoryTypes.Cold,
            ParagraphKey = ProcessKeys.ColdRoll20,
            ParagraphName = "20冷轧",
            DisplayOrder = 4,
            SubstituteByMode = ProcessKeys.ColdRoll30,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(BuildDto(pd.Id, ProcessKeys.ColdDraw, "冷拔", isEnabled: false, isColdRoll: false, isColdDraw: true));

        var paragraph = await ctx.SectionParagraphConfigs.SingleAsync();
        paragraph.SubstituteByMode.Should().Be(ProcessKeys.ColdRoll30);
    }

    [Fact]
    public async Task SaveAsync_保持启用_机台数配置保留()
    {
        using var ctx = CreateDbContext();
        var pd = new ProcessDefinition { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "60冷轧", DisplayOrder = 1, IsEnabled = true, IsColdRoll = true };
        ctx.ProcessDefinitions.Add(pd);
        ctx.ColdRollMachineConfigs.Add(new ColdRollMachineConfig { ProcessType = ProcessKeys.ColdRoll60, OwnedCount = 3, MinMachines = 2, MaxMachines = 4 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(BuildDto(pd.Id, ProcessKeys.ColdRoll60, "60冷轧", isEnabled: true));

        ctx.ColdRollMachineConfigs.Should().ContainSingle();
    }
}
