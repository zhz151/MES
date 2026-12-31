using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Data;
using MES.Services.Configuration;

namespace MES.Tests;

/// <summary>
/// 单位信息服务测试（2027-01-01）：
/// 默认回落 / 单行 upsert / 校验。
/// </summary>
public class SystemProfileServiceTests
{
    private sealed class Harness : IDisposable
    {
        public AppDbContext Context { get; }
        public SystemProfileService Service { get; }

        public Harness()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase($"SystemProfileTest_{Guid.NewGuid():N}")
                .Options;
            Context = new AppDbContext(options);
            Service = new SystemProfileService(Context);
        }

        public void Dispose() => Context.Dispose();
    }

    [Fact]
    public async Task GetAsync_无配置行_返回默认标题()
    {
        using var h = new Harness();
        var dto = await h.Service.GetAsync();
        dto.Id.Should().Be(0);
        dto.CompanyName.Should().BeEmpty();
        dto.SystemTitle.Should().Be(SystemProfileDto.DefaultTitle);
    }

    [Fact]
    public async Task SaveAsync_首次创建_再次保存更新同一行()
    {
        using var h = new Harness();

        var ok = await h.Service.SaveAsync(new SystemProfileDto
        {
            CompanyName = " 常州市神能金属制品有限公司 ",
            SystemTitle = " MES 制造系统 ",
            Remark = " 测试 ",
        });
        ok.Should().BeTrue();

        var dto = await h.Service.GetAsync();
        dto.CompanyName.Should().Be("常州市神能金属制品有限公司");
        dto.SystemTitle.Should().Be("MES 制造系统");
        dto.Remark.Should().Be("测试");
        dto.UpdatedTime.Should().NotBeNull();

        await h.Service.SaveAsync(new SystemProfileDto
        {
            CompanyName = "无锡XX金属",
            SystemTitle = "XX MES",
            Remark = "   ",
        });

        var rows = await h.Context.SystemProfiles.AsNoTracking().ToListAsync();
        rows.Should().HaveCount(1);
        rows[0].CompanyName.Should().Be("无锡XX金属");
        rows[0].SystemTitle.Should().Be("XX MES");
        rows[0].Remark.Should().BeNull();
    }

    [Fact]
    public async Task SaveAsync_单位名称为空_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new SystemProfileDto
        {
            CompanyName = "   ",
            SystemTitle = "MES 制造系统",
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*单位名称不能为空*");
    }

    [Fact]
    public async Task SaveAsync_系统标题超长_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new SystemProfileDto
        {
            CompanyName = "某单位",
            SystemTitle = new string('A', 51),
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*系统标题长度不能超过 50 个字符*");
    }

    [Fact]
    public async Task SaveAsync_备注超长_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new SystemProfileDto
        {
            CompanyName = "某单位",
            SystemTitle = "MES 制造系统",
            Remark = new string('长', 201),
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*备注长度不能超过 200 个字符*");
    }
}
