using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;

namespace MES.Tests.Services;

/// <summary>
/// 工位管理服务测试：分页查询、按编码查询、新增/更新、删除
/// </summary>
public class WorkstationServiceTests : TestBase
{
    private WorkstationService CreateService(AppDbContext ctx)
        => new(ctx, new SectionNameDisplayService(ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));

    private async Task<Workstation> SeedWorkstationAsync(AppDbContext ctx,
        string code = "WS001", string? sectionName = SectionKeys.Pickle, bool isActive = true,
        ReportTemplateType reportType = ReportTemplateType.PicklingInOut)
    {
        var ws = new Workstation
        {
            Code = code,
            Name = "测试工位",
            SectionName = sectionName,
            ReportType = reportType.ToString(),
            IsActive = isActive
        };
        ctx.Workstations.Add(ws);
        await ctx.SaveChangesAsync();
        return ws;
    }

    private async Task SeedEmployeeAsync(AppDbContext ctx, string code = "EMP001",
        string? sectionName = null, string? reportDuties = null)
    {
        ctx.Employees.Add(new Employee
        {
            Code = code,
            Name = "测试员工",
            SectionName = sectionName,
            ReportDuties = reportDuties,
            IsActive = true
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
    public async Task GetPagedAsync_返回分页数据()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS001");
        await SeedWorkstationAsync(ctx, "WS002");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPagedAsync_按关键字搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS001", SectionKeys.Pickle);
        await SeedWorkstationAsync(ctx, "WS002", SectionKeys.Degrease);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = SectionKeys.Pickle });

        result.Items.Should().HaveCount(1);
        result.Items[0].SectionName.Should().Be(SectionKeys.Pickle);
    }

    [Fact]
    public async Task GetPagedAsync_默认排序为Code()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS002");
        await SeedWorkstationAsync(ctx, "WS001");
        var svc = CreateService(ctx);

        // IsDescending 默认为 true，Code 降序
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items[0].Code.Should().Be("WS002");
        result.Items[1].Code.Should().Be("WS001");
    }

    // ========== GetByCodeAsync ==========

    [Fact]
    public async Task GetByCodeAsync_存在_返回工位()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("WS001");

        result.Should().NotBeNull();
        result!.Code.Should().Be("WS001");
    }

    [Fact]
    public async Task GetByCodeAsync_不存在_返回Null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("NONEXISTENT");

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetByCodeAsync_未启用_返回Null()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, isActive: false);
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("WS001");

        result.Should().BeNull();
    }

    // ========== GetOptionsAsync（扫码页「选择工位」，2026-12-12） ==========

    [Fact]
    public async Task GetOptionsAsync_仅返回启用工位_按工段配置顺序与编码排序()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-B", sectionName: SectionKeys.Inspection, isActive: false,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-002", sectionName: SectionKeys.Pickle,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-001", sectionName: SectionKeys.Pickle,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-PATROL", sectionName: null,
            reportType: ReportTemplateType.Patrol);
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync(null, isAdmin: true);

        result.Should().HaveCount(3); // 停用的 WS-B 不返回
        // 未配置工段显示顺序 → 全部排后，按工位编码排序
        result.Select(o => o.Code).Should().Equal("WS-001", "WS-002", "WS-PATROL");
        result[0].SectionName.Should().Be(SectionKeys.Pickle);
        result[2].SectionName.Should().BeNull();
        result[2].ReportType.Should().Be(ReportTemplateType.Patrol);
    }

    [Fact]
    public async Task GetOptionsAsync_同报工类型_按工段配置顺序DisplayOrder排序()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-DRAW", sectionName: SectionKeys.ColdDraw,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-ROLL", sectionName: SectionKeys.ColdRolling,
            reportType: ReportTemplateType.ProductionRecord);
        ctx.StandardWorkDays.AddRange(
            new StandardWorkDay { SectionName = "冷轧", SectionKey = SectionKeys.ColdRolling, DisplayOrder = 1, IsEnabled = true },
            new StandardWorkDay { SectionName = "冷拔", SectionKey = SectionKeys.ColdDraw, DisplayOrder = 2, IsEnabled = true });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync(null, isAdmin: true);

        // 字母序 ColdDraw 在前，但应按工段配置顺序：ColdRolling(1) → ColdDraw(2)
        result.Select(o => o.Code).Should().Equal("WS-ROLL", "WS-DRAW");
    }

    [Fact]
    public async Task GetOptionsAsync_跨报工类型_按工段配置顺序排序_无工段排后()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-PATROL", sectionName: null,
            reportType: ReportTemplateType.Patrol);
        await SeedWorkstationAsync(ctx, "WS-POLISH", sectionName: SectionKeys.ClothPolish,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-DEGREASE", sectionName: SectionKeys.Degrease,
            reportType: ReportTemplateType.PicklingInOut);
        ctx.StandardWorkDays.AddRange(
            new StandardWorkDay { SectionName = "去油", SectionKey = SectionKeys.Degrease, DisplayOrder = 5, IsEnabled = true },
            new StandardWorkDay { SectionName = "布抛", SectionKey = SectionKeys.ClothPolish, DisplayOrder = 8, IsEnabled = true });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync(null, isAdmin: true);

        // 入缸出缸(Degrease 序号 5) 排在 普通报工(布抛 序号 8) 之前（不再按报工类型枚举序分块）；无工段（巡检）排最后
        result.Select(o => o.Code).Should().Equal("WS-DEGREASE", "WS-POLISH", "WS-PATROL");
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_按员工工段过滤普通报工与入缸()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-PICKLE", sectionName: SectionKeys.Pickle,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-DEGREASE", sectionName: SectionKeys.Degrease,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedWorkstationAsync(ctx, "WS-IN", sectionName: SectionKeys.Degrease,
            reportType: ReportTemplateType.PicklingInOut);
        await SeedEmployeeAsync(ctx, "EMP001", sectionName: SectionKeys.Pickle);
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("EMP001", isAdmin: false);

        // 仅员工工段 Pickle 命中；同工段的入缸工位（Degrease）不显示
        result.Select(o => o.Code).Should().Equal("WS-PICKLE");
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_按报工职责过滤巡检委外称重()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-PATROL", reportType: ReportTemplateType.Patrol);
        await SeedWorkstationAsync(ctx, "WS-SUBCON", reportType: ReportTemplateType.SubcontractInOut);
        await SeedWorkstationAsync(ctx, "WS-WEIGH", reportType: ReportTemplateType.BilletWeighing);
        await SeedWorkstationAsync(ctx, "WS-SELF", reportType: ReportTemplateType.SelfInspection);
        await SeedEmployeeAsync(ctx, "EMP001",
            reportDuties: $"{ReportDutyKeys.Patrol},{ReportDutyKeys.Weighing}");
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("EMP001", isAdmin: false);

        // 巡检 + 称重命中；委外未命中职责；自检不限制（有任意范围即显示）
        result.Select(o => o.Code).Should().BeEquivalentTo(new[] { "WS-PATROL", "WS-WEIGH", "WS-SELF" });
        result.Select(o => o.ReportType).Should().Contain(ReportTemplateType.SelfInspection);
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_无员工档案_返回空()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-PICKLE", sectionName: SectionKeys.Pickle,
            reportType: ReportTemplateType.ProductionRecord);
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("NONEXISTENT", isAdmin: false);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_工段与职责皆空_返回空()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-SELF", reportType: ReportTemplateType.SelfInspection);
        await SeedEmployeeAsync(ctx, "EMP001");
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("EMP001", isAdmin: false);

        // 自检虽不限制，但员工无任何工作范围 → 严格档返回空
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_工段匹配忽略大小写()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS-PICKLE", sectionName: SectionKeys.Pickle,
            reportType: ReportTemplateType.ProductionRecord);
        await SeedEmployeeAsync(ctx, "EMP001", sectionName: SectionKeys.Pickle.ToUpperInvariant());
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("EMP001", isAdmin: false);

        result.Select(o => o.Code).Should().Equal("WS-PICKLE");
    }

    [Fact]
    public async Task GetOptionsAsync_非管理员_成品检验历史枚举名_归一后匹配()
    {
        var ctx = CreateDbContext();
        // 历史工位工段列存枚举名 VisualInspection，员工工段存归一键 Inspection
        await SeedWorkstationAsync(ctx, "WS-FINAL", sectionName: "VisualInspection",
            reportType: ReportTemplateType.ProductionRecord);
        await SeedEmployeeAsync(ctx, "EMP001", sectionName: SectionKeys.Inspection);
        var svc = CreateService(ctx);

        var result = await svc.GetOptionsAsync("EMP001", isAdmin: false);

        result.Select(o => o.Code).Should().Equal("WS-FINAL");
    }

    // ========== SaveAsync ==========

    [Fact]
    public async Task SaveAsync_新增_成功创建()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS001",
            Name = "酸洗工位",
            SectionName = SectionKeys.Pickle,
            ReportType = ReportTemplateType.PicklingInOut
        });

        result.Should().BeTrue();

        var saved = await ctx.Workstations.FirstAsync();
        saved.Code.Should().Be("WS001");
    }

    [Fact]
    public async Task SaveAsync_更新_成功修改()
    {
        var ctx = CreateDbContext();
        var ws = await SeedWorkstationAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Id = ws.Id,
            Code = "WS001",
            Name = "更新名称",
            SectionName = SectionKeys.Degrease,
            ReportType = ReportTemplateType.PicklingInOut,
            IsActive = true
        });

        result.Should().BeTrue();

        var updated = await ctx.Workstations.FindAsync(ws.Id);
        updated!.Name.Should().Be("更新名称");
        updated.SectionName.Should().Be(SectionKeys.Degrease);
    }

    [Fact]
    public async Task SaveAsync_更新不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Id = 999,
            Code = "WS001",
            SectionName = SectionKeys.Pickle,
            ReportType = ReportTemplateType.PicklingInOut
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var ws = await SeedWorkstationAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.DeleteAsync(ws.Id);

        result.Should().BeTrue();
        var deleted = await ctx.Workstations.FindAsync(ws.Id);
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

    // ========== 检验项并入工段列（2026-11-04）；2026-12-11 起 6 类型模型 ==========

    [Fact]
    public async Task SaveAsync_成品检验_工段列存检验项_保存并投影()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-FINAL",
            Name = "成品检验工位",
            SectionName = SectionKeys.Inspection,
            ReportType = ReportTemplateType.ProductionRecord
        });

        result.Should().BeTrue();

        var saved = await ctx.Workstations.FirstAsync();
        saved.SectionName.Should().Be(SectionKeys.Inspection);

        var page = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        page.Items.Should().HaveCount(1);
        page.Items[0].SectionName.Should().Be(SectionKeys.Inspection);
    }

    [Fact]
    public async Task SaveAsync_普通报工_非标准工段值_抛出BusinessException()
    {
        // 2026-12-11：普通报工绑定工段/检验项，取值必须落在 SectionKeys 键空间内
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-FINAL",
            Name = "普通报工工位",
            SectionName = "任意段",
            ReportType = ReportTemplateType.ProductionRecord
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不合法*");
    }

    [Fact]
    public async Task SaveAsync_入缸出缸_填检验项_抛出BusinessException()
    {
        // 入缸出缸工位必须绑定生产工段，不能选择检验项
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-PICK-ITEM",
            Name = "入缸工位",
            SectionName = SectionKeys.Inspection,
            ReportType = ReportTemplateType.PicklingInOut
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能选择检验项*");
    }

    [Fact]
    public async Task SaveAsync_成品检验_历史枚举名_归一为工段Key()
    {
        // 存量枚举名 VisualInspection 经 InspectionItemDefs.ToSectionKey 归一为工段 Key Inspection
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-FINAL-LEGACY",
            Name = "成品检验工位",
            SectionName = "VisualInspection",
            ReportType = ReportTemplateType.ProductionRecord
        });

        result.Should().BeTrue();
        var saved = await ctx.Workstations.FirstAsync();
        saved.SectionName.Should().Be(SectionKeys.Inspection);
    }

    [Fact]
    public async Task SaveAsync_普通生产_按生产工段保存()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-PICKLE",
            Name = "酸洗工位",
            SectionName = SectionKeys.Pickle,
            ReportType = ReportTemplateType.ProductionRecord
        });

        result.Should().BeTrue();
        var saved = await ctx.Workstations.FirstAsync();
        saved.SectionName.Should().Be(SectionKeys.Pickle);
    }

    // ========== 普通报工/入缸出缸 工段必填 ==========

    [Fact]
    public async Task SaveAsync_普通生产_无工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-PROD-NOSEC",
            Name = "普通生产工位",
            SectionName = null,
            ReportType = ReportTemplateType.ProductionRecord
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段*");
    }

    [Fact]
    public async Task SaveAsync_过程检验_无工段_抛出BusinessException()
    {
        // 过程检验扫码需按工位工段过滤生产模式 + 写记录定位生产模式，工段保持必填
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-PROC-NOSEC",
            Name = "过程检验工位",
            SectionName = null,
            ReportType = ReportTemplateType.ProductionRecord
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段*");
    }

    [Fact]
    public async Task SaveAsync_入缸_无工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-IN-NOSEC",
            Name = "入缸工位",
            SectionName = null,
            ReportType = ReportTemplateType.PicklingInOut
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工段*");
    }

    // ========== 过程检验（工段「表检」，统一走普通报工） ==========

    [Fact]
    public async Task SaveAsync_过程检验_绑定表检工段_可保存()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-PROC",
            Name = "过程检验工位",
            SectionName = SectionKeys.Inspection,
            ReportType = ReportTemplateType.ProductionRecord
        });

        result.Should().BeTrue();

        var saved = await ctx.Workstations.FirstAsync();
        saved.SectionName.Should().Be(SectionKeys.Inspection);
    }

    [Fact]
    public async Task SaveAsync_委外收发_不绑定工段_工段置空()
    {
        // 2026-12-11：委外收发/轧拉坯称重/巡检/自检不绑定工段，保存时强制置空
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new WorkstationDto
        {
            Code = "WS-SUBCON",
            Name = "委外收发工位",
            SectionName = SectionKeys.Pickle,
            ReportType = ReportTemplateType.SubcontractInOut
        });

        result.Should().BeTrue();
        var saved = await ctx.Workstations.FirstAsync();
        saved.SectionName.Should().BeNull();
    }

    // ========== GetFilterContextsAsync（列头筛选上下文） ==========

    [Fact]
    public async Task GetFilterContextsAsync_枚举与布尔列_返回完整选项()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        // 报工模板类型 = 枚举全部
        result["ReportType"].Should().HaveCount(Enum.GetValues<ReportTemplateType>().Length);
        result["ReportType"].Should().Contain(ReportTemplateType.ProductionRecord.ToString());
        // 检验项已并入工段列（2026-11-04）：不再有独立的成检项目筛选键，检验项由 SectionName 选项覆盖
        result.Should().NotContainKey("InspectionItem");
        result["SectionName"].Should().Contain(SectionKeys.Inspection);
        // 启用 = 是/否
        result["IsActive"].Should().Equal("True", "False");
    }

    [Fact]
    public async Task GetFilterContextsAsync_自由文本列_取存量去重值()
    {
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, "WS001");
        await SeedWorkstationAsync(ctx, "WS001"); // 重复 Code 不应出现在选项中两次
        await SeedWorkstationAsync(ctx, "WS002");
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["Code"].Should().Contain("WS001");
        result["Code"].Should().HaveCount(2); // WS001/WS002 去重
    }

    [Fact]
    public async Task GetFilterContextsAsync_工段列_含标准工段与存量非标准值()
    {
        // 历史非法存量值（手输/中文）仍需补充进选项，便于筛出后修正
        var ctx = CreateDbContext();
        await SeedWorkstationAsync(ctx, sectionName: SectionKeys.Pickle);
        await SeedWorkstationAsync(ctx, "WS-ARB", sectionName: "任意段");
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["SectionName"].Should().Contain(SectionKeys.Pickle); // 标准工段
        result["SectionName"].Should().Contain("任意段"); // 存量非标准值补充
        result["SectionName"].Should().HaveCountGreaterThan(SectionKeys.All.Length);
    }

}
