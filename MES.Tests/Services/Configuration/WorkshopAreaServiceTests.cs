using FluentAssertions;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests.Services.Configuration;

/// <summary>
/// 区域车间服务测试：2026-12-25 起存储为实体表 WorkshopArea（原 DictValueDefinition 字典已迁出并删除），
/// 校验分页/关键字、候选排序、名称唯一与删除范围。
/// </summary>
public class WorkshopAreaServiceTests : TestBase
{
    private static WorkshopAreaService CreateService(AppDbContext ctx) => new(ctx);

    private static WorkshopArea Row(string name, int order, bool enabled = true, string? remark = null)
        => new()
        {
            Name = name,
            DisplayOrder = order,
            IsEnabled = enabled,
            Remark = remark
        };

    [Fact]
    public async Task GetPagedAsync_按显示顺序返回()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(Row("一厂", 1));
        ctx.WorkshopAreas.Add(Row("3#车间", 3));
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
        ctx.WorkshopAreas.Add(Row("一厂", 1, remark: "冷轧主车间"));
        ctx.WorkshopAreas.Add(Row("3#车间", 2, remark: "酸洗"));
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
        ctx.WorkshopAreas.Add(Row("一厂", 2));
        ctx.WorkshopAreas.Add(Row("3#车间", 1));
        ctx.WorkshopAreas.Add(Row("停用车间", 3, enabled: false));
        await ctx.SaveChangesAsync();

        var options = await CreateService(ctx).GetOptionsAsync();

        options.Should().Equal("3#车间", "一厂");
    }

    [Fact]
    public async Task SaveAsync_新增_排到末尾()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(Row("一厂", 1));
        ctx.WorkshopAreas.Add(Row("三厂", 5));
        await ctx.SaveChangesAsync();

        var ok = await CreateService(ctx).SaveAsync(new WorkshopAreaDto
        {
            Name = " 12#车间 ", Remark = " 西区 ", IsEnabled = true
        });

        ok.Should().BeTrue();
        var added = ctx.WorkshopAreas.Single(d => d.Name == "12#车间");
        added.DisplayOrder.Should().Be(6);
        added.Remark.Should().Be("西区");
    }

    [Fact]
    public async Task SaveAsync_重名_抛业务异常()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(Row("一厂", 1));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(new WorkshopAreaDto { Name = "一厂", IsEnabled = true });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task SaveAsync_更新_改名称备注启用()
    {
        var ctx = CreateDbContext();
        var row = Row("一厂", 1);
        ctx.WorkshopAreas.Add(row);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        await svc.SaveAsync(new WorkshopAreaDto
        {
            Id = row.Id, Name = "一厂（主）", Remark = "主线", IsEnabled = false
        });

        var updated = ctx.WorkshopAreas.Single(d => d.Id == row.Id);
        updated.Name.Should().Be("一厂（主）");
        updated.Remark.Should().Be("主线");
        updated.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAsync_不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = async () => await svc.DeleteAsync(999);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeleteAsync_实体行_物理删除()
    {
        var ctx = CreateDbContext();
        var row = Row("一厂", 1);
        ctx.WorkshopAreas.Add(row);
        await ctx.SaveChangesAsync();

        await CreateService(ctx).DeleteAsync(row.Id);

        ctx.WorkshopAreas.Any().Should().BeFalse();
    }
}
