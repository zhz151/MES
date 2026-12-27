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
using MES.Core.DTOs.Auth;
using MES.Core.Interfaces.Auth;
using MES.Shared.Constants;

namespace MES.Tests.Services;

/// <summary>
/// 员工管理服务测试：分页查询、按工号查询、新增/更新、删除、登录账号联动（建同步建/删同步删/一键补齐）
/// </summary>
public class EmployeeServiceTests : TestBase
{
    /// <summary>默认 mock：FindId 返回 null、Create 返回成功、Delete 返回成功、Sync 返回成功</summary>
    private static Mock<IUserManagementService> CreateUserMock()
    {
        var mock = new Mock<IUserManagementService>();
        mock.Setup(x => x.FindIdByUserNameAsync(It.IsAny<string>())).ReturnsAsync((string?)null);
        mock.Setup(x => x.CreateAsync(It.IsAny<CreateUserRequest>()))
            .ReturnsAsync((CreateUserRequest r) => ApiResponse<UserDto>.Ok(new UserDto { UserName = r.UserName ?? "" }, "ok"));
        mock.Setup(x => x.DeleteAsync(It.IsAny<string>()))
            .ReturnsAsync(ApiResponse<object>.Ok(new object(), "ok"));
        mock.Setup(x => x.SyncAccountByEmployeeAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<bool>()))
            .ReturnsAsync(ApiResponse<object>.Ok(new object(), "ok"));
        return mock;
    }

    private EmployeeService CreateService(AppDbContext ctx)
        => new(ctx, CreateUserMock().Object, CreateSectionNameDisplay(ctx), CreateProcessDefinitionServiceMock());

    private EmployeeService CreateService(AppDbContext ctx, Mock<IUserManagementService> userMock)
        => new(ctx, userMock.Object, CreateSectionNameDisplay(ctx), CreateProcessDefinitionServiceMock());

    /// <summary>工段显示映射：用真实实现（空 StandardWorkDays 表 → 兜底 SectionDefs 39 键中文）</summary>
    private static SectionNameDisplayService CreateSectionNameDisplay(AppDbContext ctx)
        => new(ctx, new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));

    private async Task<Employee> SeedEmployeeAsync(AppDbContext ctx,
        string code = "EMP001", string name = "张三", bool isActive = true, string? sectionName = null,
        string? groupName = null, string? position = null,
        string? department = null)
    {
        var emp = new Employee
        {
            Code = code,
            Name = name,
            Department = department ?? "车间生产",
            Position = position ?? "切割",
            SectionName = sectionName,
            GroupName = groupName,
            IsActive = isActive
        };
        ctx.Employees.Add(emp);
        await ctx.SaveChangesAsync();
        return emp;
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
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        await SeedEmployeeAsync(ctx, "EMP002", "李四");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPagedAsync_按关键字搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        await SeedEmployeeAsync(ctx, "EMP002", "李四");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "张三" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Name.Should().Be("张三");
    }

    [Fact]
    public async Task GetPagedAsync_默认排序为Code()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP002", "李四");
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var svc = CreateService(ctx);

        // IsDescending 默认为 true，Code 降序
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items[0].Code.Should().Be("EMP002");
        result.Items[1].Code.Should().Be("EMP001");
    }

    /// <summary>
    /// 扫码/批次页操作人下拉统一携带 IsActive 筛选（服务端下推），
    /// 保证在 200 条分页截断之前就排除停用员工，不会挤掉启用员工。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_IsActive等于True_只返回启用员工()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001", "张三", isActive: true);
        await SeedEmployeeAsync(ctx, "EMP002", "李四", isActive: false);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 200,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "IsActive", Operator = "equals", Value = "true" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].Code.Should().Be("EMP001");
        result.TotalCount.Should().Be(1);
    }

    // ========== GetByCodeAsync ==========

    [Fact]
    public async Task GetByCodeAsync_存在_返回员工()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("EMP001");

        result.Should().NotBeNull();
        result!.Name.Should().Be("张三");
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
        await SeedEmployeeAsync(ctx, isActive: false);
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("EMP001");

        result.Should().BeNull();
    }

    // ========== SaveAsync ==========

    [Fact]
    public async Task SaveAsync_新增_成功创建()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Code = "EMP001",
            Name = "张三",
            Department = "生产部"
        });

        result.Should().BeTrue();

        var saved = await ctx.Employees.FirstAsync();
        saved.Name.Should().Be("张三");
    }

    [Fact]
    public async Task SaveAsync_新增_工号已存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new EmployeeDto { Code = "EMP001", Name = "李四" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task SaveAsync_更新_工号改为他人已存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var emp2 = await SeedEmployeeAsync(ctx, "EMP002", "李四");
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new EmployeeDto { Id = emp2.Id, Code = "EMP001", Name = "李四" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task SaveAsync_更新_成功修改()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Id = emp.Id,
            Code = "EMP001",
            Name = "张三(改)",
            Department = "质检部"
        });

        result.Should().BeTrue();

        var updated = await ctx.Employees.FindAsync(emp.Id);
        updated!.Name.Should().Be("张三(改)");
        updated.Department.Should().Be("质检部");
    }

    [Fact]
    public async Task SaveAsync_更新不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.SaveAsync(new EmployeeDto
        {
            Id = 999,
            Code = "EMP001",
            Name = "不存在"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.DeleteAsync(emp.Id);

        result.Should().BeTrue();
        var deleted = await ctx.Employees.FindAsync(emp.Id);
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

    // ========== SectionName（扫码操作人按工段过滤） ==========

    [Fact]
    public async Task GetPagedAsync_返回工段字段()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(1);
        result.Items[0].SectionName.Should().Be(SectionKeys.ColdRolling);
    }

    [Fact]
    public async Task GetByCodeAsync_返回工段字段()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: SectionKeys.Pickle);
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("EMP001");

        result.Should().NotBeNull();
        result!.SectionName.Should().Be(SectionKeys.Pickle);
    }

    [Fact]
    public async Task SaveAsync_新增_保存工段()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Code = "EMP001",
            Name = "张三",
            Department = "生产部",
            SectionName = SectionKeys.Degrease
        });

        result.Should().BeTrue();

        var saved = await ctx.Employees.FirstAsync();
        saved.SectionName.Should().Be(SectionKeys.Degrease);
    }

    [Fact]
    public async Task SaveAsync_更新_修改工段()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, sectionName: SectionKeys.ColdRolling);
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Id = emp.Id,
            Code = "EMP001",
            Name = "张三",
            Department = "生产部",
            SectionName = SectionKeys.Straighten
        });

        result.Should().BeTrue();

        var updated = await ctx.Employees.FindAsync(emp.Id);
        updated!.SectionName.Should().Be(SectionKeys.Straighten);
    }

    // ========== 多工段（逗号分隔）筛选 ==========

    [Fact]
    public async Task GetPagedAsync_多工段_按末尾工段命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling,Straighten");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "equals", Value = "Straighten" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SectionName.Should().Be("ColdRolling,Straighten");
    }

    [Fact]
    public async Task GetPagedAsync_多工段_按中间工段命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "Pickle,WeldingHead,Inspection");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "equals", Value = "WeldingHead" }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPagedAsync_多工段_子串不误匹配()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "WeldingHead");
        var svc = CreateService(ctx);

        // Welding ⊂ WeldingHead，但作为独立工段不应命中
        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "equals", Value = "Welding" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_单值工段_仍精确命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "Pickle");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "equals", Value = "Pickle" }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    // ========== 组类（GroupName 逗号分隔可多组，扫码先选组再选人） ==========

    [Fact]
    public async Task GetPagedAsync_返回组类字段()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲班");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(1);
        result.Items[0].GroupName.Should().Be("甲班");
    }

    [Fact]
    public async Task GetByCodeAsync_返回组类字段()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, groupName: "乙班");
        var svc = CreateService(ctx);

        var result = await svc.GetByCodeAsync("EMP001");

        result!.GroupName.Should().Be("乙班");
    }

    [Fact]
    public async Task SaveAsync_新增_保存组类()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Code = "EMP001",
            Name = "张三",
            Department = "生产部",
            SectionName = SectionKeys.ColdRolling,
            GroupName = "甲班,乙班"
        });

        result.Should().BeTrue();

        var saved = await ctx.Employees.FirstAsync();
        saved.GroupName.Should().Be("甲班,乙班");
    }

    [Fact]
    public async Task SaveAsync_更新_修改组类()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, groupName: "甲班");
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Id = 1,
            Code = "EMP001",
            Name = "张三",
            Department = "生产部",
            SectionName = SectionKeys.ColdRolling,
            GroupName = "乙班"
        });

        result.Should().BeTrue();

        var updated = await ctx.Employees.FirstAsync();
        updated.GroupName.Should().Be("乙班");
    }

    [Fact]
    public async Task GetPagedAsync_组类多组_按末尾组命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲班,乙班");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "GroupName", Operator = "equals", Value = "乙班" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].GroupName.Should().Be("甲班,乙班");
    }

    [Fact]
    public async Task GetPagedAsync_组类多组_按中间组命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲班,乙班,丙班");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "GroupName", Operator = "equals", Value = "乙班" }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPagedAsync_组类_子串不误匹配()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲一班");
        var svc = CreateService(ctx);

        // 甲班 ⊂ 甲一班，但作为独立组类不应命中
        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "GroupName", Operator = "equals", Value = "甲班" }
            }
        });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_组类_工位未配置组类时按工段候选()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling"); // 未设组类
        var svc = CreateService(ctx);

        // 组类筛选传空 = 不过滤组类（「全部组」语义），仅按工段
        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "equals", Value = "ColdRolling" },
                new() { Field = "GroupName", Operator = "equals", Value = (string?)null }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    // ========== 列头多选 in 筛选（逗号列表任一元素命中） ==========

    [Fact]
    public async Task GetPagedAsync_多工段_列头多选in_命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling,Straighten");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", sectionName: "Pickle");
        var svc = CreateService(ctx);

        // ExcelFilter 走 Operator="in"，选项为单个工段，命中逗号列表任一元素
        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "in", Values = new List<string> { "Straighten" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SectionName.Should().Be("ColdRolling,Straighten");
    }

    [Fact]
    public async Task GetPagedAsync_多工段_列头多选in_多选项任一命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "Straighten");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", sectionName: "Pickle");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "in", Values = new List<string> { "Straighten", "ColdRolling" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SectionName.Should().Be("Straighten");
    }

    [Fact]
    public async Task GetPagedAsync_多工段_列头多选in_子串不误匹配()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "WeldingHead");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "SectionName", Operator = "in", Values = new List<string> { "Welding" } }
            }
        });

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_组类_列头多选in_命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲班,乙班");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "GroupName", Operator = "in", Values = new List<string> { "乙班" } }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPagedAsync_组类_列头多选in_整串选项仍命中()
    {
        // 组类筛选上下文为存量整串选项，整串选项通过 in 也应精确命中
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "甲班,乙班");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "GroupName", Operator = "in", Values = new List<string> { "甲班,乙班" } }
            }
        });

        result.Items.Should().HaveCount(1);
    }

    // ========== GetFilterContextsAsync（列头筛选上下文） ==========

    [Fact]
    public async Task GetFilterContextsAsync_布尔列_返回完整选项()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        // 布尔开关 = 是/否
        result["IsActive"].Should().Equal("True", "False");
        // 成检项目列已删除：筛选上下文不再提供该键
        result.Should().NotContainKey("InspectionItems");
    }

    [Fact]
    public async Task GetFilterContextsAsync_自由文本列_取存量去重值()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001");
        await SeedEmployeeAsync(ctx, "EMP002");
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["Department"].Should().Contain("车间生产"); // SeedEmployeeAsync 固定岗位类别（自由文本）
        result["Code"].Should().Contain("EMP001");
        result["Code"].Should().Contain("EMP002");
        result["Code"].Should().HaveCount(2);
    }

    [Fact]
    public async Task GetFilterContextsAsync_工段列_拆分逗号串取片段_补充标准工段()
    {
        // 员工工段为逗号串多工段，筛选上下文按片段提供选项（含存量非标准片段），供列头多选筛选
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling,Straighten");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", sectionName: "自定段");
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["SectionName"].Should().Contain(SectionKeys.ColdRolling); // 标准工段补充
        result["SectionName"].Should().Contain("Straighten"); // 存量片段拆分
        result["SectionName"].Should().Contain("自定段"); // 存量非标准片段补充
        result["SectionName"].Should().HaveCountGreaterThan(SectionKeys.All.Length);
    }

    [Fact]
    public async Task GetFilterContextsAsync_组类列_拆分逗号串取片段_补充标准生产模式()
    {
        // 员工生产模式为逗号串多生产模式（生产模式英文 Key），筛选上下文按片段提供选项（含存量非标准片段），供列头多选筛选
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, sectionName: "ColdRolling", groupName: "ColdRoll60,ColdRoll20");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", sectionName: "Pickle", groupName: "ColdRoll60,ColdRoll20");
        await SeedEmployeeAsync(ctx, "EMP003", "王五", sectionName: "Pickle", groupName: "自定生产模式");
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["GroupName"].Should().Contain(ProcessKeys.ColdRoll60); // 标准生产模式补充
        result["GroupName"].Should().Contain(ProcessKeys.ColdRoll20); // 存量片段拆分
        result["GroupName"].Should().Contain("自定生产模式"); // 存量非标准片段补充
        result["GroupName"].Should().HaveCountGreaterThan(ProcessKeys.All.Length);
    }

    // ========== 岗位 / 岗位类别（2026-11-02 工资结算上下文删除后改为自由文本直存直显） ==========

    [Fact]
    public async Task GetPagedAsync_返回岗位字段()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, position: "成检");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(1);
        result.Items[0].Position.Should().Be("成检");
    }

    [Fact]
    public async Task SaveAsync_新增_保存岗位()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.SaveAsync(new EmployeeDto
        {
            Code = "EMP001",
            Name = "张三",
            Department = "生产部",
            Position = "成检"
        });

        result.Should().BeTrue();

        var saved = await ctx.Employees.FirstAsync();
        saved.Position.Should().Be("成检");
        saved.Department.Should().Be("生产部");
    }

    [Fact]
    public async Task GetPagedAsync_按岗位搜索_命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, position: "切割");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", position: "打磨");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "切割" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Code.Should().Be("EMP001");
    }

    [Fact]
    public async Task GetFilterContextsAsync_岗位列_取存量去重值()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["Position"].Should().Contain("切割");
        result["Position"].Should().HaveCount(1);
    }

    // ========== 岗位类别（Department 自由文本） ==========

    [Fact]
    public async Task GetPagedAsync_按岗位类别in筛选_命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, department: "车间生产");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", department: "质量检验");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "Department", Operator = "in", Values = new List<string> { "车间生产" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].Code.Should().Be("EMP001");
    }

    [Fact]
    public async Task GetPagedAsync_按岗位类别搜索_命中()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, department: "车间生产");
        await SeedEmployeeAsync(ctx, "EMP002", "李四", department: "质量检验");
        var svc = CreateService(ctx);

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "车间生产" });

        result.Items.Should().HaveCount(1);
        result.Items[0].Code.Should().Be("EMP001");
    }

    [Fact]
    public async Task GetFilterContextsAsync_岗位类别列_取存量去重值()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        result["Department"].Should().Contain("车间生产");
        result["Department"].Should().HaveCount(1);
    }

    // ========== 登录账号联动（建同步建 / 删同步删 / 一键补齐） ==========

    [Fact]
    public async Task SaveAsync_新增_自动创建最小扫码账号()
    {
        var ctx = CreateDbContext();
        var userMock = CreateUserMock();
        var svc = CreateService(ctx, userMock);

        await svc.SaveAsync(new EmployeeDto { Code = "EMP001", Name = "张三", Department = "生产部" });

        userMock.Verify(x => x.CreateAsync(It.Is<CreateUserRequest>(r =>
            r.UserName == "EMP001"
            && r.Password == EmployeeService.DefaultAccountPassword
            && r.FullName == "张三"
            && r.Roles.SequenceEqual(new[] { Roles.Menus.ScanViewer }))), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_新增_账号已存在_跳过创建()
    {
        var ctx = CreateDbContext();
        var userMock = CreateUserMock();
        userMock.Setup(x => x.FindIdByUserNameAsync("EMP001")).ReturnsAsync("existing-user");
        var svc = CreateService(ctx, userMock);

        await svc.SaveAsync(new EmployeeDto { Code = "EMP001", Name = "张三" });

        userMock.Verify(x => x.CreateAsync(It.IsAny<CreateUserRequest>()), Times.Never);
    }

    [Fact]
    public async Task SaveAsync_新增_账号创建失败_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var userMock = CreateUserMock();
        userMock.Setup(x => x.CreateAsync(It.IsAny<CreateUserRequest>()))
            .ReturnsAsync(ApiResponse<UserDto>.Fail("创建失败"));
        var svc = CreateService(ctx, userMock);

        var act = () => svc.SaveAsync(new EmployeeDto { Code = "EMP001", Name = "张三" });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*创建登录账号失败*");
    }

    [Fact]
    public async Task SaveAsync_更新_不创建账号()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx);
        var userMock = CreateUserMock();
        var svc = CreateService(ctx, userMock);

        await svc.SaveAsync(new EmployeeDto { Id = emp.Id, Code = "EMP001", Name = "张三(改)" });

        userMock.Verify(x => x.CreateAsync(It.IsAny<CreateUserRequest>()), Times.Never);
    }

    [Fact]
    public async Task SaveAsync_更新_工号变更同步登录账号用户名()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var userMock = CreateUserMock();
        var svc = CreateService(ctx, userMock);

        await svc.SaveAsync(new EmployeeDto { Id = emp.Id, Code = "EMP002", Name = "张三", IsActive = true });

        userMock.Verify(x => x.SyncAccountByEmployeeAsync("EMP001", "EMP002", "张三", true), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_更新_停用员工同步停用登录账号()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var userMock = CreateUserMock();
        var svc = CreateService(ctx, userMock);

        await svc.SaveAsync(new EmployeeDto { Id = emp.Id, Code = "EMP001", Name = "张三", IsActive = false });

        userMock.Verify(x => x.SyncAccountByEmployeeAsync("EMP001", "EMP001", "张三", false), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_更新_账号同步失败_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001", "张三");
        var userMock = CreateUserMock();
        userMock.Setup(x => x.SyncAccountByEmployeeAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<bool>()))
            .ReturnsAsync(ApiResponse<object>.Fail("工号 EMP002 已存在登录账号"));
        var svc = CreateService(ctx, userMock);

        var act = () => svc.SaveAsync(new EmployeeDto { Id = emp.Id, Code = "EMP002", Name = "张三", IsActive = true });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*同步登录账号失败*");
    }

    [Fact]
    public async Task DeleteAsync_删除关联账号失败_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001");
        var userMock = CreateUserMock();
        userMock.Setup(x => x.FindIdByUserNameAsync("EMP001")).ReturnsAsync("user-abc");
        userMock.Setup(x => x.DeleteAsync("user-abc")).ReturnsAsync(ApiResponse<object>.Fail("不能删除管理员账号"));
        var svc = CreateService(ctx, userMock);

        var act = () => svc.DeleteAsync(emp.Id);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*删除关联登录账号失败*");
    }

    [Fact]
    public async Task DeleteAsync_删除员工_同时删除账号()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001");
        var userMock = CreateUserMock();
        userMock.Setup(x => x.FindIdByUserNameAsync("EMP001")).ReturnsAsync("user-abc");
        var svc = CreateService(ctx, userMock);

        await svc.DeleteAsync(emp.Id);

        userMock.Verify(x => x.DeleteAsync("user-abc"), Times.Once);
        (await ctx.Employees.FindAsync(emp.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_删除员工_账号不存在_不删账号()
    {
        var ctx = CreateDbContext();
        var emp = await SeedEmployeeAsync(ctx, "EMP001");
        var userMock = CreateUserMock();
        var svc = CreateService(ctx, userMock);

        await svc.DeleteAsync(emp.Id);

        userMock.Verify(x => x.DeleteAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task SyncAccountsAsync_补齐缺失账号_返回新建数()
    {
        var ctx = CreateDbContext();
        await SeedEmployeeAsync(ctx, "EMP001", "张三");
        await SeedEmployeeAsync(ctx, "EMP002", "李四");
        await SeedEmployeeAsync(ctx, "EMP003", "王五", isActive: false); // 停用员工不补齐
        var userMock = CreateUserMock();
        // EMP001 已有账号；EMP002 缺失（需新建）；EMP003 停用（不处理）
        userMock.Setup(x => x.FindIdByUserNameAsync("EMP001")).ReturnsAsync("existing-user");
        var svc = CreateService(ctx, userMock);

        var created = await svc.SyncAccountsAsync();

        created.Should().Be(1);
        userMock.Verify(x => x.CreateAsync(It.Is<CreateUserRequest>(r => r.UserName == "EMP002")), Times.Once);
        userMock.Verify(x => x.CreateAsync(It.Is<CreateUserRequest>(r => r.UserName == "EMP001")), Times.Never);
        userMock.Verify(x => x.CreateAsync(It.Is<CreateUserRequest>(r => r.UserName == "EMP003")), Times.Never);
    }
}
