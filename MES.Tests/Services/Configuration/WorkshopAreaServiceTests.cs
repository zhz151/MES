using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests.Services.Configuration;

/// <summary>
/// 区域车间服务测试：存储复用 DictValueDefinition（DictKey=WorkshopArea），
/// 校验分页/关键字、候选排序、自动生成 Value、名称唯一与删除范围。
/// </summary>
public class WorkshopAreaServiceTests : TestBase
{
    private static WorkshopAreaService CreateService(AppDbContext ctx) => new(ctx);

    private static DictValueDefinition Row(string name, int order, bool enabled = true, string? remark = null, string? value = null)
        => new()
        {
            DictKey = WorkshopAreaKeys.DictKey,
            Value = value ?? $"WA{order:D3}",
            DisplayName = name,
            DisplayOrder = order,
            IsEnabled = enabled,
            Remark = remark
        };

    [Fact]
    public async Task GetPagedAsync_只返回区域车间字典_且按显示顺序()
    {
        var ctx = CreateDbContext();
        ctx.DictValueDefinitions.Add(Row("一厂", 1));
        ctx.DictValueDefinitions.Add(Row("3#车间", 3));
        // 其它字典键不应出现
        ctx.DictValueDefinitions.Add(new DictValueDefinition
        {
            DictKey = "PositionKey", Value = "AcidWashing", DisplayName = "酸洗", DisplayOrder = 1, IsEnabled = true
        });
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetPagedAsync(new QueryParams
        {
            PageIndex = 1, PageSize = 20, IsDescending = false
        });

        result.TotalCount.Should().Be(2);
        result.Items.Select(i => i.Name).Should().Equal("一厂", "3#车间");
    }

    [Fact]
    public async Task GetPagedAsync_关键字多词与匹配名称或备注()
    {
        var ctx = CreateDbContext();
        ctx.DictValueDefinitions.Add(Row("一厂", 1, remark: "冷轧主车间"));
        ctx.DictValueDefinitions.Add(Row("3#车间", 2, remark: "酸洗"));
        await ctx.SaveChangesAsync();

        var result = await CreateService(ctx).GetPagedAsync(new QueryParams
        {
            PageIndex = 1, PageSize = 20, Keyword = "一厂 冷轧"
        });

        result.Items.Should().ContainSingle().Which.Name.Should().Be("一厂");
    }

    [Fact]
    public async Task GetOptionsAsync_只含启用项_按显示顺序()
    {
        var ctx = CreateDbContext();
        ctx.DictValueDefinitions.Add(Row("一厂", 2));
        ctx.DictValueDefinitions.Add(Row("3#车间", 1));
        ctx.DictValueDefinitions.Add(Row("停用车间", 3, enabled: false));
        await ctx.SaveChangesAsync();

        var options = await CreateService(ctx).GetOptionsAsync();

        options.Should().Equal("3#车间", "一厂");
    }

    [Fact]
    public async Task SaveAsync_新增_自动生成Value并排到末尾()
    {
        var ctx = CreateDbContext();
        ctx.DictValueDefinitions.Add(Row("一厂", 1, value: "WA001"));
        ctx.DictValueDefinitions.Add(Row("三厂", 2, value: "WA004"));
        await ctx.SaveChangesAsync();

        var ok = await CreateService(ctx).SaveAsync(new WorkshopAreaDto
        {
            Name = " 12#车间 ", Remark = " 西区 ", IsEnabled = true
        });

        ok.Should().BeTrue();
        var added = ctx.DictValueDefinitions.Single(d => d.DisplayName == "12#车间");
        added.DictKey.Should().Be(WorkshopAreaKeys.DictKey);
        added.Value.Should().Be("WA005"); // 取现有最大号 + 1，不受断号影响
        added.DisplayOrder.Should().Be(3);
        added.Remark.Should().Be("西区");
    }

    [Fact]
    public async Task SaveAsync_同字典重名_抛业务异常()
    {
        var ctx = CreateDbContext();
        ctx.DictValueDefinitions.Add(Row("一厂", 1));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(new WorkshopAreaDto { Name = "一厂", IsEnabled = true });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task SaveAsync_更新_只改名称备注启用_不动Value()
    {
        var ctx = CreateDbContext();
        var row = Row("一厂", 1, value: "WA001");
        ctx.DictValueDefinitions.Add(row);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.SaveAsync(new WorkshopAreaDto
        {
            Id = row.Id, Name = "一厂（主）", Remark = "主线", IsEnabled = false
        });

        var updated = ctx.DictValueDefinitions.Single(d => d.Id == row.Id);
        updated.DisplayName.Should().Be("一厂（主）");
        updated.Remark.Should().Be("主线");
        updated.IsEnabled.Should().BeFalse();
        updated.Value.Should().Be("WA001");
    }

    [Fact]
    public async Task DeleteAsync_不存在或非本字典_抛业务异常()
    {
        var ctx = CreateDbContext();
        var other = new DictValueDefinition
        {
            DictKey = "PositionKey", Value = "AcidWashing", DisplayName = "酸洗", DisplayOrder = 1, IsEnabled = true
        };
        ctx.DictValueDefinitions.Add(other);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = async () => await svc.DeleteAsync(other.Id);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
        ctx.DictValueDefinitions.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteAsync_本字典行_物理删除()
    {
        var ctx = CreateDbContext();
        var row = Row("一厂", 1);
        ctx.DictValueDefinitions.Add(row);
        await ctx.SaveChangesAsync();

        await CreateService(ctx).DeleteAsync(row.Id);

        ctx.DictValueDefinitions.Any(d => d.DictKey == WorkshopAreaKeys.DictKey).Should().BeFalse();
    }
}
