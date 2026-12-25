using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Services.StandardRegister;
using MES.Tests.Tests;
using MES.Data.Entities.StandardRegister;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Shared;

namespace MES.Tests.Services;

/// <summary>
/// 牌号对照服务测试：CRUD、关键字搜索、排序
/// </summary>
public class GradeMappingServiceTests : TestBase
{
    private GradeMappingService CreateService(AppDbContext ctx) => new(ctx);

    private async Task SeedMappingAsync(AppDbContext ctx, string standardGrade = "Q345B",
        string plantGrade = "Q345B", decimal density = 7.85m, bool specialMaterial = false)
    {
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = standardGrade,
            PlantGrade = plantGrade,
            Density = density,
            SpecialMaterial = specialMaterial,
            SteelProperty = GradeMappingService.ComputeSteelProperty(plantGrade)
        });
        await ctx.SaveChangesAsync();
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
    public async Task GetPagedAsync_按标准牌号搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "A-Q345B", plantGrade: "X-Q345B");
        await SeedMappingAsync(ctx, standardGrade: "20#", plantGrade: "20#G");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "Q345" });

        result.Items.Should().HaveCount(1);
        result.Items[0].StandardGrade.Should().Be("A-Q345B");
    }

    [Fact]
    public async Task GetPagedAsync_按工厂牌号搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "S-GRADE-1", plantGrade: "304");
        await SeedMappingAsync(ctx, standardGrade: "S-GRADE-2", plantGrade: "316L");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "304" });

        result.Items.Should().HaveCount(1);
        result.Items[0].PlantGrade.Should().Be("304");
    }

    [Fact]
    public async Task GetPagedAsync_关键字无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_按标准牌号排序_成功()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "B-Grade");
        await SeedMappingAsync(ctx, standardGrade: "A-Grade");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "StandardGrade", IsDescending = false });

        result.Items[0].StandardGrade.Should().Be("A-Grade");
        result.Items[1].StandardGrade.Should().Be("B-Grade");
    }

    [Fact]
    public async Task GetPagedAsync_删除后不显示()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        result.Items.Should().BeEmpty();
    }

    // ========== GetAllAsync ==========

    [Fact]
    public async Task GetAllAsync_返回所有非删除记录()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "A");
        await SeedMappingAsync(ctx, standardGrade: "B");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync();

        result.Should().HaveCount(2);
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(id);

        result.Should().NotBeNull();
        result.StandardGrade.Should().Be("Q345B");
        result.Density.Should().Be(7.85m);
    }

    [Fact]
    public async Task GetByIdAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetByIdAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*牌号映射不存在*");
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_成功创建牌号对照()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "20#",
            PlantGrade = "20#G",
            Density = 7.85m,
            HeatTreatment = "正火",
            SpecialMaterial = false
        });

        result.Should().NotBeNull();
        result.StandardGrade.Should().Be("20#");
        result.PlantGrade.Should().Be("20#G");
        result.Density.Should().Be(7.85m);
        result.SteelProperty.Should().Be("双相钢");

        var saved = await ctx.StandardGradeMappings.FirstAsync(g => g.StandardGrade == "20#");
        saved.StandardGrade.Should().Be("20#");
        saved.SteelProperty.Should().Be("双相钢");
    }

    [Fact]
    public async Task CreateAsync_重复标准牌号_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "Q345B");
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345C",
            Density = 7.85m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新牌号对照()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateGradeMappingRequest
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345C",
            Density = 7.93m,
            HeatTreatment = "调质"
        });

        result.PlantGrade.Should().Be("Q345C");
        result.Density.Should().Be(7.93m);
        result.SteelProperty.Should().Be("镍基合金");

        var saved = await ctx.StandardGradeMappings.FirstAsync(g => g.Id == id);
        saved.PlantGrade.Should().Be("Q345C");
        saved.Density.Should().Be(7.93m);
        saved.SteelProperty.Should().Be("镍基合金");
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateGradeMappingRequest
        {
            StandardGrade = "NEW",
            PlantGrade = "NEW",
            Density = 7.85m
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*牌号映射不存在*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var deleted = await ctx.StandardGradeMappings.FindAsync(id);
        deleted.Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*牌号映射不存在*");
    }

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetPagedAsync_关键词搜索特殊要求_返回匹配()
    {
        var ctx = CreateDbContext();
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "TEST-SPECIAL",
            PlantGrade = "TEST-PLANT",
            Density = 7.85m,
            SpecialNote = "特殊工艺要求"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "特殊工艺" });

        result.Items.Should().HaveCount(1);
        result.Items[0].SpecialNote.Should().Be("特殊工艺要求");
    }

    // ========== 钢性计算测试 ==========

    [Theory]
    [InlineData("304", "奥氏体")]
    [InlineData("316L", "奥氏体")]
    [InlineData("321H", "奥氏体")]
    [InlineData("904L", "奥氏体")]
    [InlineData("9Cr18", "奥氏体")]
    [InlineData("2205", "双相钢")]
    [InlineData("2507", "双相钢")]
    [InlineData("2Cr13", "双相钢")]
    [InlineData("06Cr19Ni10", "镍基合金")]
    [InlineData("022Cr17Ni12Mo2", "镍基合金")]
    [InlineData("12Cr17Mn6Ni5N", "镍基合金")]
    [InlineData("", "镍基合金")]
    [InlineData(null, "镍基合金")]
    public void ComputeSteelProperty_工厂牌号首字_返回正确钢性(string? plantGrade, string expected)
    {
        var result = GradeMappingService.ComputeSteelProperty(plantGrade!);
        result.Should().Be(expected);
    }

    [Fact]
    public async Task CreateAsync_工厂牌号首字3_钢性为奥氏体()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "TEST-3",
            PlantGrade = "3xx",
            Density = 7.85m
        });

        result.SteelProperty.Should().Be("奥氏体");
    }

    [Fact]
    public async Task UpdateAsync_工厂牌号变更_钢性重新计算()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "TEST-UPDATE", plantGrade: "Q345B");
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateGradeMappingRequest
        {
            StandardGrade = "TEST-UPDATE",
            PlantGrade = "304",
            Density = 7.85m
        });

        result.SteelProperty.Should().Be("奥氏体");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetPagedAsync_Filters标准牌号Contains_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "Q345B", plantGrade: "Q345B");
        await SeedMappingAsync(ctx, standardGrade: "20#", plantGrade: "20#G");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "StandardGrade", Operator = "contains", Value = "Q345" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].StandardGrade.Should().Be("Q345B");
    }

    [Fact]
    public async Task GetPagedAsync_Filters工厂牌号Equals_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "A", plantGrade: "304");
        await SeedMappingAsync(ctx, standardGrade: "B", plantGrade: "316L");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "PlantGrade", Operator = "equals", Value = "304" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].PlantGrade.Should().Be("304");
    }

    [Fact]
    public async Task GetPagedAsync_Filters无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "StandardGrade", Operator = "equals", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "Q345B", plantGrade: "Q345B");
        await SeedMappingAsync(ctx, standardGrade: "20#", plantGrade: "20#G");
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("StandardGrade");
        contexts["StandardGrade"].Should().BeEquivalentTo(new[] { "20#", "Q345B" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("PlantGrade");
        contexts["PlantGrade"].Should().BeEquivalentTo(new[] { "20#G", "Q345B" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("SteelProperty");
        contexts["SteelProperty"].Should().Contain(new[] { "双相钢", "镍基合金" });
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["StandardGrade"].Should().BeEmpty();
        contexts["PlantGrade"].Should().BeEmpty();
        contexts["HeatTreatment"].Should().BeEmpty();
        contexts["SteelProperty"].Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilterContextsAsync_Nullable字段排除null()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx, standardGrade: "A", plantGrade: "A");
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        // HeatTreatment 为 null 的不会被返回
        var contexts = await svc.GetFilterContextsAsync();
        contexts["HeatTreatment"].Should().BeEmpty();
    }

    // ========== 打印回归（2026-09-09：删手写 ToPrintDict → DTO 反射） ==========

    [Fact]
    public async Task PrintGradeMappingBatchAsync_覆盖页面全列_生成PDF成功()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        // 打印列全集 = StandardGradeMappingDto 属性名（TablePrintHelper 按列 Key 反射取值，
        // 特殊列由 resolver 兜底：Density=F4、SpecialMaterial=特殊/常规）
        var columns = new[]
        {
            "StandardGrade", "StandardGradeCategory", "PlantGrade", "Density",
            "HeatTreatment", "SuggestedSolutionTemp", "SpecialMaterial", "SpecialNote", "SteelProperty", "Remark"
        }.Select(k => new PrintColumnDef { Key = k }).ToList();

        var pdf = await svc.PrintGradeMappingBatchAsync(new[] { id }, columns);

        pdf.Should().NotBeNull();
        pdf.Length.Should().BeGreaterThan(0);
    }

    // ========== 建议固溶温度（取热处理温度区间中间值） ==========

    [Theory]
    [InlineData("1020~1100", 1060)]      // 常规区间
    [InlineData("1025~1125", 1075)]      // 常规区间
    [InlineData("1025~1126", 1075.5)]    // 两数和为奇数 → 保留 .5，不做舍入
    [InlineData("1050", 1050)]           // 单点工艺 → 取该值
    [InlineData("固溶 1050~1100", 1075)] // 带前缀文字 → 仍抽出两个数字
    public void SolutionTemperatureHelper_区间文本_返回中间值(string heatTreatment, decimal expected)
    {
        SolutionTemperatureHelper.GetMidpoint(heatTreatment).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("固溶")]
    [InlineData("固溶1050~1100，时效800~850")] // 多区间语义不明 → 不猜，返回 null
    public void SolutionTemperatureHelper_无法确定唯一区间_返回null(string? heatTreatment)
    {
        SolutionTemperatureHelper.GetMidpoint(heatTreatment).Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_热处理温度为区间_建议固溶温度自动取中值()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "S30408",
            PlantGrade = "30400",
            Density = 7.93m,
            HeatTreatment = "1010~1150"
        });

        result.SuggestedSolutionTemp.Should().Be(1080m);
        var saved = await ctx.StandardGradeMappings.FirstAsync(g => g.StandardGrade == "S30408");
        saved.SuggestedSolutionTemp.Should().Be(1080m);
    }

    [Fact]
    public async Task CreateAsync_热处理温度为空_建议固溶温度为null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "N4400",
            PlantGrade = "N4400",
            Density = 8.2m
        });

        result.SuggestedSolutionTemp.Should().BeNull();
    }

    [Fact]
    public async Task CreateAsync_手工输入钢性与建议固溶温度_以手工值为准()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "S30408",
            PlantGrade = "30400",
            Density = 7.93m,
            HeatTreatment = "1010~1150",
            SteelProperty = "铁素体",
            SuggestedSolutionTemp = 1100m
        });

        result.SteelProperty.Should().Be("铁素体");
        result.SuggestedSolutionTemp.Should().Be(1100m);
        var saved = await ctx.StandardGradeMappings.FirstAsync(g => g.StandardGrade == "S30408");
        saved.SteelProperty.Should().Be("铁素体");
        saved.SuggestedSolutionTemp.Should().Be(1100m);
    }

    [Fact]
    public async Task CreateAsync_钢性留空_回退按工厂牌号首字自动推导()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateGradeMappingRequest
        {
            StandardGrade = "S30408",
            PlantGrade = "30400",
            Density = 7.93m,
            SteelProperty = "  "
        });

        result.SteelProperty.Should().Be("奥氏体");
    }

    [Fact]
    public async Task UpdateAsync_热处理温度变更_建议固溶温度按新区间重算()
    {
        var ctx = CreateDbContext();
        await SeedMappingAsync(ctx);
        var id = await ctx.StandardGradeMappings.Select(g => g.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.UpdateAsync(id, new UpdateGradeMappingRequest
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B",
            HeatTreatment = "1020~1100"
        });

        // 热处理温度未变时人工覆盖生效
        await svc.UpdateAsync(id, new UpdateGradeMappingRequest
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B",
            HeatTreatment = "1020~1100",
            SuggestedSolutionTemp = 1099m
        });
        (await ctx.StandardGradeMappings.FirstAsync(g => g.Id == id)).SuggestedSolutionTemp.Should().Be(1099m);

        // 热处理温度变化时覆盖任何传入值，一律按新区间重算
        await svc.UpdateAsync(id, new UpdateGradeMappingRequest
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B",
            HeatTreatment = "1025~1125",
            SuggestedSolutionTemp = 1099m
        });
        (await ctx.StandardGradeMappings.FirstAsync(g => g.Id == id)).SuggestedSolutionTemp.Should().Be(1075m);
    }
}
