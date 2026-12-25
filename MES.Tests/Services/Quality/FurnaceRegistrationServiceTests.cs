using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Services.Quality;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;

namespace MES.Tests.Services;

/// <summary>
/// 来料炉号登记服务测试：CRUD、关键字搜索、牌号映射查询、化学成分验证
/// </summary>
public class FurnaceRegistrationServiceTests : TestBase
{
    private FurnaceRegistrationService CreateService(AppDbContext ctx)
    {
        return new(ctx, new MemoryCache(new MemoryCacheOptions()),
            new Moq.Mock<MES.Core.Interfaces.Quality.IQualityTestAttachmentService>().Object);
    }

    private async Task SeedFurnaceAsync(AppDbContext ctx, string furnaceNo = "FUR001",
        string unit = "钢厂A", string grade = "Q345B")
    {
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = unit,
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = grade,
            RelatedPlantGrade = grade,
            FurnaceNumber = furnaceNo,
            Specification = "219*8",
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
    }

    // ========== GetAllAsync ==========

    [Fact]
    public async Task GetAllAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetAllAsync_按炉号搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR001");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR002");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "FUR001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].FurnaceNumber.Should().Be("FUR001");
    }

    [Fact]
    public async Task GetAllAsync_关键字无匹配_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "NONEXISTENT" });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAllAsync_排序_成功()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "B-FUR");
        await SeedFurnaceAsync(ctx, furnaceNo: "A-FUR");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "furnacenumber", IsDescending = false });

        result.Items[0].FurnaceNumber.Should().Be("A-FUR");
    }

    // ========== GetByIdAsync ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回Dto()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var id = await ctx.FurnaceRegistrations.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(id);

        result.Should().NotBeNull();
        result!.FurnaceNumber.Should().Be("FUR001");
    }

    [Fact]
    public async Task GetByIdAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetByIdAsync(999);

        result.Should().BeNull();
    }

    // ========== BatchCreateAsync ==========

    [Fact]
    public async Task BatchCreateAsync_成功创建()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateFurnaceRegistrationRequest>
        {
            new()
            {
                IncomingDate = DateTime.Today, RawMaterialUnit = "钢厂A", RawMaterialType = MaterialForm.RoughTube,
                RegisteredGrade = "Q345B", FurnaceNumber = "FUR001", Quantity = 10, Weight = 1000m
            },
            new()
            {
                IncomingDate = DateTime.Today, RawMaterialUnit = "钢厂B", RawMaterialType = MaterialForm.RoughTube,
                RegisteredGrade = "20#", FurnaceNumber = "FUR002", Quantity = 20, Weight = 2000m
            }
        });

        result.Should().HaveCount(2);
        result[0].FurnaceNumber.Should().Be("FUR001");
    }

    [Fact]
    public async Task BatchCreateAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateFurnaceRegistrationRequest>());

        result.Should().BeEmpty();
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_成功更新()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var id = await ctx.FurnaceRegistrations.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateFurnaceRegistrationRequest
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "新钢厂",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "304",
            FurnaceNumber = "FUR001-NEW",
            Quantity = 15
        });

        result.RawMaterialUnit.Should().Be("新钢厂");
        result.Quantity.Should().Be(15);
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(999, new UpdateFurnaceRegistrationRequest
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "钢厂",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "Q345B",
            FurnaceNumber = "FUR999"
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var id = await ctx.FurnaceRegistrations.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        await svc.DeleteAsync(id);

        var deleted = await ctx.FurnaceRegistrations.FindAsync(id);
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

    // ========== LookupPlantGradeAsync ==========

    [Fact]
    public async Task LookupPlantGradeAsync_存在映射_返回工厂牌号()
    {
        var ctx = CreateDbContext();
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B-Plant",
            Density = 7.85m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.LookupPlantGradeAsync("Q345B");

        result.Should().Be("Q345B-Plant");
    }

    [Fact]
    public async Task LookupPlantGradeAsync_前后空格与大小写不同_仍命中()
    {
        var ctx = CreateDbContext();
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B-Plant",
            Density = 7.85m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.LookupPlantGradeAsync("  q345b  ");

        result.Should().Be("Q345B-Plant");
    }

    [Fact]
    public async Task LookupPlantGradeAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupPlantGradeAsync("NONEXISTENT");

        result.Should().BeNull();
    }

    [Fact]
    public async Task LookupPlantGradeAsync_空参数_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.LookupPlantGradeAsync("");

        result.Should().BeNull();
    }

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetAllAsync_关键词搜索规格_返回匹配()
    {
        var ctx = CreateDbContext();
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "Q345B",
            RelatedPlantGrade = "Q345B",
            FurnaceNumber = "FUR-SPEC",
            Specification = "325*12",
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "325*12" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Specification.Should().Be("325*12");
    }

    [Fact]
    public async Task GetAllAsync_关键词搜索备注_返回匹配()
    {
        var ctx = CreateDbContext();
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "Q345B",
            RelatedPlantGrade = "Q345B",
            FurnaceNumber = "FUR-REMARK",
            Specification = "219*8",
            Quantity = 10,
            Weight = 1000m,
            Remark = "炉号备注信息"
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "炉号备注" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Remark.Should().Be("炉号备注信息");
    }

    // ========== B10 专项测试 ==========

    [Fact]
    public async Task GetAllAsync_按炉号排序_成功()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR-B", grade: "Q345B");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR-A", grade: "Q235B");
        var svc = CreateService(ctx);

        var resultAsc = await svc.GetAllAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "furnacenumber", IsDescending = false });

        resultAsc.Items[0].FurnaceNumber.Should().Be("FUR-A");
        resultAsc.Items[1].FurnaceNumber.Should().Be("FUR-B");
    }

    [Fact]
    public async Task GetAllAsync_按相关牌号排序_成功()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR-001", grade: "B-Grade");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR-002", grade: "A-Grade");
        var svc = CreateService(ctx);

        var resultAsc = await svc.GetAllAsync(new QueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "relatedplantgrade", IsDescending = false });

        resultAsc.Items[0].RelatedPlantGrade.Should().Be("A-Grade");
        resultAsc.Items[1].RelatedPlantGrade.Should().Be("B-Grade");
    }

    // ========== 筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetAllAsync_Filters_RawMaterialUnitContains_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR001", unit: "钢厂A");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR002", unit: "钢厂B");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "RawMaterialUnit", Operator = "contains", Value = "钢厂A" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].RawMaterialUnit.Should().Be("钢厂A");
    }

    [Fact]
    public async Task GetAllAsync_Filters_FurnaceNumberIn_返回匹配()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR001");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR002");
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "FurnaceNumber", Operator = "in", Values = new List<string> { "FUR001" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].FurnaceNumber.Should().Be("FUR001");
    }

    [Fact]
    public async Task GetAllAsync_Filters_NoMatch_返回空列表()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetAllAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "FurnaceNumber", Operator = "contains", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR001", unit: "钢厂A", grade: "Q345B");
        await SeedFurnaceAsync(ctx, furnaceNo: "FUR002", unit: "钢厂B", grade: "20#");
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("RawMaterialUnit");
        contexts["RawMaterialUnit"].Should().BeEquivalentTo(new[] { "钢厂A", "钢厂B" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("FurnaceNumber");
        contexts["FurnaceNumber"].Should().BeEquivalentTo(new[] { "FUR001", "FUR002" }, opts => opts.WithStrictOrdering());
        contexts["RegisteredGrade"].Should().BeEquivalentTo(new[] { "20#", "Q345B" }, opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["RawMaterialUnit"].Should().BeEmpty();
        contexts["FurnaceNumber"].Should().BeEmpty();
        contexts["RegisteredGrade"].Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilterContextsAsync_Nullable字段排除null()
    {
        var ctx = CreateDbContext();
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "Q345B",
            FurnaceNumber = "FUR001",
            Specification = null,
            RelatedPlantGrade = null,
            Remark = null,
            Quantity = 10,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["FurnaceNumber"].Should().HaveCount(1);
        contexts["Specification"].Should().BeEmpty();
        contexts["Remark"].Should().BeEmpty();
    }

    // ========== LookupByFurnaceNumberAsync ==========

    [Fact]
    public async Task LookupByFurnaceNumberAsync_多行同炉号_返回最近入库的一条()
    {
        var ctx = CreateDbContext();
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = new DateTime(2026, 1, 1),
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "旧牌号",
            RelatedPlantGrade = "旧牌号",
            FurnaceNumber = "FUR100",
            Quantity = 1,
            Weight = 10m
        });
        ctx.FurnaceRegistrations.Add(new FurnaceRegistration
        {
            IncomingDate = new DateTime(2026, 2, 1),
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "新牌号",
            RelatedPlantGrade = null,
            FurnaceNumber = "FUR100",
            Quantity = 1,
            Weight = 10m
        });
        await ctx.SaveChangesAsync();

        var dto = await CreateService(ctx).LookupByFurnaceNumberAsync("FUR100");

        dto.Should().NotBeNull();
        dto!.RegisteredGrade.Should().Be("新牌号");
        dto.RelatedPlantGrade.Should().BeNull();
    }

    [Fact]
    public async Task LookupByFurnaceNumberAsync_空值或未命中_返回null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        (await svc.LookupByFurnaceNumberAsync("")).Should().BeNull();
        (await svc.LookupByFurnaceNumberAsync("NOT-EXIST")).Should().BeNull();
    }

    // ========== CheckCompositionAsync（化学成分符合性检查） ==========

    private static async Task SeedCompositionAsync(AppDbContext ctx, string grade, string? category,
        string? chromium = null, string? nickel = null, string? molybdenum = null,
        string? niobium = null, string? pren = null)
    {
        ctx.GradeChemicalCompositions.Add(new GradeChemicalComposition
        {
            StandardGrade = grade,
            StandardGradeCategory = category,
            Chromium = chromium,
            Nickel = nickel,
            Molybdenum = molybdenum,
            Niobium = niobium,
            PREN = pren
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task CheckCompositionAsync_所有类目均符合_无提示消息()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S32205", "国数", chromium: "21.0~23.0", nickel: "4.5~6.5", pren: "≥34");
        await SeedCompositionAsync(ctx, "S32205", "美数", chromium: "21.0~23.0", nickel: "4.5~6.5", pren: "≥35");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S32205", Chromium = 22m, Nickel = 5.5m, Molybdenum = 3m, Nitrogen = 0.2m }
        });

        results.Should().ContainSingle();
        results[0].RowIndex.Should().Be(1);
        results[0].Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task CheckCompositionAsync_只符合部分类目_提示符合与不符合()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0", nickel: "8.0~12.0");
        await SeedCompositionAsync(ctx, "S30403", "美数", chromium: "18.0~20.0", nickel: "8.0~10.5");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 19m, Nickel = 11m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should().Be("符合国数，不符合美数（Ni 实测 11，标准 8.0~10.5），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_登记牌号不在标准牌号化学成分_提示不是标准牌号()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "UNKNOWN-GRADE", Chromium = 19m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should().Be("登记牌号「UNKNOWN-GRADE」不是标准牌号（标准牌号化学成分中未找到），未校验化学成分及PREN腐蚀当量，请确认！");
    }

    [Fact]
    public async Task CheckCompositionAsync_单一类目不符合_提示不符合()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "022Cr22Ni5Mo3N", "国牌", chromium: "21.0~23.0");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "022Cr22Ni5Mo3N", Chromium = 10m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should().Be("不符合国牌（Cr 实测 10，标准 21.0~23.0），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_全部类目均不符合_提示不符合任何类目()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0");
        await SeedCompositionAsync(ctx, "S30403", "美数", chromium: "18.0~20.0");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 10m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should()
            .Be("不符合任何类目（国数：Cr 实测 10，标准 18.0~20.0；美数：Cr 实测 10，标准 18.0~20.0），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_PREN低于标准要求_给出提示()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "022Cr22Ni5Mo3N", "国牌", chromium: "21.0~23.0", pren: "≥34");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "022Cr22Ni5Mo3N", Chromium = 22m }
        });

        // PREN = 22 < 34：成分命中但 PREN 不足
        results[0].Messages.Should().ContainSingle().Which.Should()
            .Be("PREN腐蚀当量(22) 小于标准牌号要求(≥34)（Cr=22、Mo=0、N=0），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_空元素跳过_不误判()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0", nickel: "8.0~10.5");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 19m }, // 镍未填 → 跳过
            new() { RowIndex = 2, RegisteredGrade = "S30403" }                   // 元素全空 → 全部跳过
        });

        results[0].Messages.Should().BeEmpty();
        results[1].Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task CheckCompositionAsync_碳系数公式_按C值判定()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "321", "国数", niobium: "10×C%");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "321", Carbon = 0.03m, Niobium = 0.3m }, // 10×0.03=0.3 → 符合
            new() { RowIndex = 2, RegisteredGrade = "321", Carbon = 0.03m, Niobium = 0.2m }  // 10×0.03=0.3 → 不符合
        });

        results[0].Messages.Should().BeEmpty();
        results[1].Messages.Should().ContainSingle().Which.Should().Be("不符合国数（Nb 实测 0.2，标准 10×C%=0.3），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_多元素不符合_按表列顺序列出元素明细()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0", nickel: "8.0~12.0", molybdenum: "2.0~3.0");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 10m, Nickel = 13m, Molybdenum = 1.5m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should()
            .Be("不符合国数（Ni 实测 13，标准 8.0~12.0、Cr 实测 10，标准 18.0~20.0、Mo 实测 1.5，标准 2.0~3.0），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_多类目部分符合_各不符合类目附元素明细()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "S30403", "国数", chromium: "18.0~20.0", nickel: "8.0~12.0");
        await SeedCompositionAsync(ctx, "S30403", "美数", chromium: "18.0~20.0", nickel: "8.0~10.5");
        await SeedCompositionAsync(ctx, "S30403", "欧数", chromium: "20.0~22.0", nickel: "8.0~12.0");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 19m, Nickel = 11m }
        });

        results[0].Messages.Should().ContainSingle().Which.Should()
            .Be("符合国数，不符合美数（Ni 实测 11，标准 8.0~10.5）；欧数（Cr 实测 19，标准 20.0~22.0），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_碳氮系数公式_显示计算值()
    {
        var ctx = CreateDbContext();
        await SeedCompositionAsync(ctx, "321", "国数", niobium: "10×(C+N)%");
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "321", Carbon = 0.03m, Nitrogen = 0.2m, Niobium = 2m }
        });

        // 10×(0.03+0.2)=2.3 → 2 不符合
        results[0].Messages.Should().ContainSingle().Which.Should()
            .Be("不符合国数（Nb 实测 2，标准 10×(C+N)%=2.3），请确认");
    }

    [Fact]
    public async Task CheckCompositionAsync_空列表_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var results = await svc.CheckCompositionAsync(new List<FurnaceCompositionCheckRow>());

        results.Should().BeEmpty();
    }

    // ========== 关联工厂牌号 / PREN 自动计算 ==========

    [Fact]
    public async Task BatchCreateAsync_自动填充关联工厂牌号与PREN()
    {
        var ctx = CreateDbContext();
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "S32205",
            PlantGrade = "厂牌X",
            Density = 7.98m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.BatchCreateAsync(new List<CreateFurnaceRegistrationRequest>
        {
            new()
            {
                IncomingDate = DateTime.Today, RawMaterialUnit = "钢厂A", RawMaterialType = MaterialForm.RoughTube,
                RegisteredGrade = " s32205 ", FurnaceNumber = "FUR-P1", Quantity = 1, Weight = 10m,
                Chromium = 22m, Molybdenum = 3m, Nitrogen = 0.2m
            },
            new()
            {
                IncomingDate = DateTime.Today, RawMaterialUnit = "钢厂A", RawMaterialType = MaterialForm.RoughTube,
                RegisteredGrade = "未知牌号", FurnaceNumber = "FUR-P2", Quantity = 1, Weight = 10m
            }
        });

        // 大小写/空格不敏感命中映射；非标准牌号不阻断创建
        result.Should().HaveCount(2);
        result[0].RelatedPlantGrade.Should().Be("厂牌X");
        result[0].PREN.Should().Be(35.1m); // 22 + 3.3*3 + 16*0.2
        result[1].RelatedPlantGrade.Should().BeNull();
        result[1].PREN.Should().BeNull(); // Cr 为空 → PREN 为空
    }

    [Fact]
    public async Task UpdateAsync_改为非标准牌号_不阻断并重算PREN()
    {
        var ctx = CreateDbContext();
        await SeedFurnaceAsync(ctx);
        var id = await ctx.FurnaceRegistrations.Select(f => f.Id).FirstAsync();
        var svc = CreateService(ctx);

        var result = await svc.UpdateAsync(id, new UpdateFurnaceRegistrationRequest
        {
            IncomingDate = DateTime.Today,
            RawMaterialUnit = "钢厂A",
            RawMaterialType = MaterialForm.RoughTube,
            RegisteredGrade = "未知牌号",
            FurnaceNumber = "FUR001",
            Chromium = 22.5m,
            Molybdenum = 3m,
            Nitrogen = 0.2m
        });

        result.RelatedPlantGrade.Should().BeNull();
        result.PREN.Should().Be(35.6m); // 22.5 + 3.3*3 + 16*0.2
    }
}
