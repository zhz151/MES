using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Data;
using MES.Services.Configuration;
using MES.Services.Printing;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 打印配置服务测试（「系统-打印配置」）：
/// GetAsync 返回注册表全量；SaveAsync 写入前缀/覆盖、清空删除行、非法 Key/超长抛 BusinessException、
/// 保存后静态快照生效；单行全局配置不重复建行。
/// </summary>
[Collection("PrintTitleConfig")]
public class PrintTitleConfigServiceTests : TestBase, IDisposable
{
    public void Dispose()
    {
        PrintTitleResolver.Reset();
        PrintLayoutResolver.Reset();
    }

    private static PrintTitleConfigService CreateService(AppDbContext ctx) => new(ctx);

    private static PrintTitleConfigDto EmptyDto(string? prefix = null)
        => new()
        {
            TitlePrefix = prefix,
            Items = PrintTitleItems.All.Select(i => new PrintTitleItemDto
            {
                PrintKey = i.Key,
                PrintMode = i.Mode,
                PrintModeDisplayName = PrintTitleModes.GetDisplayName(i.Mode),
                DisplayName = i.DisplayName,
                DefaultTitle = i.DefaultTitle,
                Title = null,
            }).ToList(),
        };

    [Fact]
    public async Task GetAsync_无配置_返回注册表全量_默认标题与Key正确()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.GetAsync();

        dto.TitlePrefix.Should().BeNull();
        dto.UpdatedTime.Should().BeNull();
        dto.Items.Should().HaveCount(PrintTitleItems.All.Count);
        dto.Items.Select(i => i.PrintKey).Should().Equal(PrintTitleItems.All.Select(i => i.Key));
        dto.Items.Should().OnlyContain(i => i.Title == null && !string.IsNullOrEmpty(i.DefaultTitle));
        dto.Items.Should().OnlyContain(i => !string.IsNullOrEmpty(i.PrintModeDisplayName));

        var record = dto.Items.Single(i => i.PrintKey == "list.production-record");
        record.DefaultTitle.Should().Be("生产记录");
        record.PrintMode.Should().Be(PrintTitleModes.ListPdf);
        record.PrintModeDisplayName.Should().Be("列表打印");
    }

    [Fact]
    public async Task SaveAsync_写入前缀与细类覆盖_并刷新静态快照()
    {
        PrintTitleResolver.Reset();
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto("神能-");
        dto.Items.Single(i => i.PrintKey == "list.production-record").Title = "神能-生产记录";
        var changed = await svc.SaveAsync(dto);

        changed.Should().BeTrue();
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(1);
        (await ctx.PrintTitleConfigs.CountAsync()).Should().Be(1);

        // 静态快照即时生效
        PrintTitleResolver.Resolve("生产记录").Should().Be("神能-生产记录");
        PrintTitleResolver.Resolve("工单").Should().Be("神能-工单");
        PrintTitleResolver.Resolve("生产批次 - 2026-0001").Should().Be("神能-生产批次 - 2026-0001");

        var reloaded = await svc.GetAsync();
        reloaded.TitlePrefix.Should().Be("神能-");
        reloaded.UpdatedTime.Should().NotBeNull();
        reloaded.Items.Single(i => i.PrintKey == "list.production-record").Title.Should().Be("神能-生产记录");
        reloaded.Items.Single(i => i.PrintKey == "list.work-order").Title.Should().BeNull();
    }

    [Fact]
    public async Task SaveAsync_清空标题_删除覆盖行()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto("神能-");
        dto.Items.Single(i => i.PrintKey == "list.production-record").Title = "生产记录-定制";
        await svc.SaveAsync(dto);
        (await ctx.PrintTitleConfigs.CountAsync()).Should().Be(1);

        // 第二次清空标题（保留前缀）
        var dto2 = EmptyDto("神能-");
        var changed = await svc.SaveAsync(dto2);

        changed.Should().BeTrue();
        (await ctx.PrintTitleConfigs.CountAsync()).Should().Be(0);
        PrintTitleResolver.Resolve("生产记录").Should().Be("神能-生产记录");
    }

    [Fact]
    public async Task SaveAsync_重复保存_全局配置仍为单行()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.SaveAsync(EmptyDto("A-"));
        await svc.SaveAsync(EmptyDto("B-"));

        var global = await ctx.PrintTitleGlobalConfigs.SingleAsync();
        global.TitlePrefix.Should().Be("B-");
    }

    [Fact]
    public async Task SaveAsync_无变化_返回false()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await svc.SaveAsync(EmptyDto("神能-"));
        await svc.SaveAsync(EmptyDto("神能-"));   // 同参二次保存（先返回 true，再改动）
        var second = await svc.SaveAsync(EmptyDto("神能-"));

        // 第二次起无实际改动 → SaveChangesAsync 返回 0
        second.Should().BeFalse();
    }

    [Fact]
    public async Task SaveAsync_未知PrintKey_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.Items.Add(new PrintTitleItemDto { PrintKey = "not.exist.key", Title = "x" });

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*未知打印细类*not.exist.key*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_前缀超长_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto(new string('A', 51));

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*统一标题前缀*50*");
    }

    [Fact]
    public async Task SaveAsync_标题超长_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.Items.Single(i => i.PrintKey == "list.production-record").Title = new string('长', 201);

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*生产记录*200*");
    }

    [Fact]
    public async Task GetAsync_无配置_返回默认布局配置()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.GetAsync();

        dto.FooterShowOperator.Should().Be(PrintLayoutDefaults.FooterShowOperator);
        dto.FooterShowPrintTime.Should().Be(PrintLayoutDefaults.FooterShowPrintTime);
        dto.FooterShowPageNumber.Should().Be(PrintLayoutDefaults.FooterShowPageNumber);
        dto.ListPageOrientation.Should().Be(PrintLayoutOrientations.Landscape);
        dto.ListMinFontSize.Should().Be(PrintLayoutDefaults.ListMinFontSize);
        dto.ListShowSequenceColumn.Should().Be(PrintLayoutDefaults.ListShowSequenceColumn);
    }

    [Fact]
    public async Task SaveAsync_写入布局配置_并刷新静态快照()
    {
        PrintLayoutResolver.Reset();
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.FooterShowOperator = false;
        dto.FooterShowPrintTime = false;
        dto.FooterShowPageNumber = false;
        dto.ListPageOrientation = PrintLayoutOrientations.Portrait;
        dto.ListMinFontSize = 7;
        dto.ListShowSequenceColumn = false;

        var changed = await svc.SaveAsync(dto);

        changed.Should().BeTrue();
        PrintLayoutResolver.FooterShowOperator.Should().BeFalse();
        PrintLayoutResolver.FooterShowPrintTime.Should().BeFalse();
        PrintLayoutResolver.FooterShowPageNumber.Should().BeFalse();
        PrintLayoutResolver.IsPortrait.Should().BeTrue();
        PrintLayoutResolver.ListMinFontSize.Should().Be(7);
        PrintLayoutResolver.ListShowSequenceColumn.Should().BeFalse();

        var reloaded = await svc.GetAsync();
        reloaded.FooterShowOperator.Should().BeFalse();
        reloaded.FooterShowPrintTime.Should().BeFalse();
        reloaded.FooterShowPageNumber.Should().BeFalse();
        reloaded.ListPageOrientation.Should().Be(PrintLayoutOrientations.Portrait);
        reloaded.ListMinFontSize.Should().Be(7);
        reloaded.ListShowSequenceColumn.Should().BeFalse();
    }

    [Theory]
    [InlineData(6)]
    [InlineData(13)]
    public async Task SaveAsync_最小字号越界_抛BusinessException(int size)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.ListMinFontSize = size;

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*最小字号*7~12*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_纸张方向非法_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.ListPageOrientation = "Diagonal";

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*纸张方向*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task RefreshSnapshotAsync_从库加载_更新解析器()
    {
        PrintTitleResolver.Reset();
        var ctx = CreateDbContext();
        ctx.PrintTitleGlobalConfigs.Add(new MES.Data.Entities.Configuration.PrintTitleGlobalConfig { TitlePrefix = "神能-" });
        ctx.PrintTitleConfigs.Add(new MES.Data.Entities.Configuration.PrintTitleConfig { PrintKey = "list.work-order", Title = "工单-定制" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.RefreshSnapshotAsync();

        PrintTitleResolver.Resolve("工单").Should().Be("神能-工单-定制");
        PrintTitleResolver.Resolve("生产记录").Should().Be("神能-生产记录");
    }

    [Fact]
    public async Task GetAsync_无配置_返回默认字体与样式配置()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.GetAsync();

        dto.ListTitleFontSize.Should().Be(PrintLayoutDefaults.ListTitleFontSize);
        dto.ListHeaderFontSize.Should().Be(PrintLayoutDefaults.ListHeaderFontSize);
        dto.ListDataFontSize.Should().Be(PrintLayoutDefaults.ListDataFontSize);
        dto.ListHeaderAlign.Should().Be(PrintLayoutDefaults.ListHeaderAlign);
        dto.ListDataAlign.Should().Be(PrintLayoutDefaults.ListDataAlign);
        dto.ListFontFamily.Should().Be(PrintLayoutDefaults.ListFontFamily);
        dto.ListPageMargin.Should().Be(PrintLayoutDefaults.ListPageMargin);
        dto.ListNullDisplayText.Should().Be(PrintLayoutDefaults.ListNullDisplayText);
    }

    [Fact]
    public async Task SaveAsync_写入字体与样式_并刷新静态快照()
    {
        PrintLayoutResolver.Reset();
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.ListTitleFontSize = 20;
        dto.ListHeaderFontSize = 12;
        dto.ListDataFontSize = 11;
        dto.ListHeaderAlign = PrintHeaderAligns.Left;
        dto.ListDataAlign = PrintDataAligns.Right;
        dto.ListFontFamily = PrintLayoutFonts.SimHei;
        dto.ListPageMargin = 15;
        dto.ListNullDisplayText = " 无 ";

        var changed = await svc.SaveAsync(dto);

        changed.Should().BeTrue();
        PrintLayoutResolver.ListTitleFontSize.Should().Be(20);
        PrintLayoutResolver.ListHeaderFontSize.Should().Be(12);
        PrintLayoutResolver.ListDataFontSize.Should().Be(11);
        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintHeaderAligns.Left);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintDataAligns.Right);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutFonts.SimHei);
        PrintLayoutResolver.ListPageMargin.Should().Be(15);
        PrintLayoutResolver.ListNullDisplayText.Should().Be("无");

        var reloaded = await svc.GetAsync();
        reloaded.ListTitleFontSize.Should().Be(20);
        reloaded.ListHeaderFontSize.Should().Be(12);
        reloaded.ListDataFontSize.Should().Be(11);
        reloaded.ListHeaderAlign.Should().Be(PrintHeaderAligns.Left);
        reloaded.ListDataAlign.Should().Be(PrintDataAligns.Right);
        reloaded.ListFontFamily.Should().Be(PrintLayoutFonts.SimHei);
        reloaded.ListPageMargin.Should().Be(15);
        reloaded.ListNullDisplayText.Should().Be("无");
    }

    [Fact]
    public async Task SaveAsync_清空空值占位符_落库为null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.ListNullDisplayText = "   ";
        await svc.SaveAsync(dto);

        var global = await ctx.PrintTitleGlobalConfigs.SingleAsync();
        global.ListNullDisplayText.Should().BeNull();
    }

    [Theory]
    [InlineData(11)]
    [InlineData(25)]
    public async Task SaveAsync_标题字号越界_抛BusinessException(int size)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var dto = EmptyDto();
        dto.ListTitleFontSize = size;

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*标题字号*12~24*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(15)]
    public async Task SaveAsync_表头或数据字号越界_抛BusinessException(int size)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var dto = EmptyDto();
        dto.ListHeaderFontSize = size;

        var act = () => svc.SaveAsync(dto);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*表头字号*7~14*");

        dto = EmptyDto();
        dto.ListDataFontSize = size;
        var act2 = () => svc.SaveAsync(dto);
        await act2.Should().ThrowAsync<BusinessException>().WithMessage("*数据字号*7~14*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(31)]
    public async Task SaveAsync_页边距越界_抛BusinessException(int margin)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var dto = EmptyDto();
        dto.ListPageMargin = margin;

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*页边距*10~30*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_对齐或字体非法_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = EmptyDto();
        dto.ListHeaderAlign = "Bogus";
        Func<Task> act = () => svc.SaveAsync(dto);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*表头对齐*");

        dto = EmptyDto();
        dto.ListDataAlign = "Bogus";
        act = () => svc.SaveAsync(dto);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*数据对齐*");

        dto = EmptyDto();
        dto.ListFontFamily = "ComicSans";
        act = () => svc.SaveAsync(dto);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*字体族*");

        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_空值占位符超长_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var dto = EmptyDto();
        dto.ListNullDisplayText = new string('长', 11);

        var act = () => svc.SaveAsync(dto);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*空值占位符*10*");
        (await ctx.PrintTitleGlobalConfigs.CountAsync()).Should().Be(0);
    }
}
