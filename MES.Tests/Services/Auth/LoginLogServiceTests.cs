using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Auth.Services;
using MES.Data;
using MES.Data.Entities.Auth;

namespace MES.Tests;

/// <summary>
/// 登录日志查询服务测试（分页 / 关键字 / 结果过滤 / 日期闭区间 / 排序）
/// </summary>
public class LoginLogServiceTests
{
    private sealed class Harness : IDisposable
    {
        public AppDbContext Context { get; }
        public LoginLogService Service { get; }
        private readonly string _dbName;

        public Harness()
        {
            _dbName = $"LoginLogTest_{Guid.NewGuid():N}";
            Context = CreateContext();
            Service = new LoginLogService(Context);
        }

        public AppDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(_dbName)
                .Options;
            return new AppDbContext(options);
        }

        /// <summary>落库后再回写 CreatedTime（SaveChangesAsync 对 Added 实体会覆盖为当前时间）</summary>
        public async Task AddAsync(string userName, bool success, string? failReason, string? ip, string? userAgent, DateTimeOffset createdTime, string? fullName = null)
        {
            var log = new LoginLog
            {
                UserName = userName,
                FullName = fullName,
                Success = success,
                FailReason = failReason,
                Ip = ip,
                UserAgent = userAgent
            };
            Context.LoginLogs.Add(log);
            await Context.SaveChangesAsync();
            log.CreatedTime = createdTime;
            await Context.SaveChangesAsync();
        }

        public void Dispose() => Context.Dispose();
    }

    [Fact]
    public async Task GetPagedAsync_按时间倒序分页()
    {
        using var h = new Harness();
        var baseTime = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("u1", true, null, "1.1.1.1", "UA1", baseTime);
        await h.AddAsync("u2", false, "用户名或密码错误", "2.2.2.2", "UA2", baseTime.AddMinutes(1));
        await h.AddAsync("u3", true, null, "3.3.3.3", "UA3", baseTime.AddMinutes(2));

        var page1 = await h.Service.GetPagedAsync(1, 2);
        page1.TotalCount.Should().Be(3);
        page1.Items.Select(x => x.UserName).Should().Equal("u3", "u2");

        var page2 = await h.Service.GetPagedAsync(2, 2);
        page2.Items.Select(x => x.UserName).Should().Equal("u1");
    }

    [Fact]
    public async Task GetPagedAsync_关键字匹配用户名Ip与失败原因()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("zhangsan", true, null, "192.168.1.5", "Chrome", t);
        await h.AddAsync("lisi", false, "账号已被停用，请联系管理员", "10.0.0.8", "Edge", t.AddMinutes(1));
        await h.AddAsync("wangwu", false, "用户名或密码错误", "10.0.0.9", "Safari", t.AddMinutes(2));

        (await h.Service.GetPagedAsync(1, 20, keyword: "zhang")).Items.Should().ContainSingle(x => x.UserName == "zhangsan");
        (await h.Service.GetPagedAsync(1, 20, keyword: "10.0.0.8")).Items.Should().ContainSingle(x => x.UserName == "lisi");
        (await h.Service.GetPagedAsync(1, 20, keyword: "停用")).Items.Should().ContainSingle(x => x.UserName == "lisi");
        (await h.Service.GetPagedAsync(1, 20, keyword: "Safari")).Items.Should().ContainSingle(x => x.UserName == "wangwu");
    }

    [Fact]
    public async Task GetPagedAsync_关键字匹配姓名且投影返回姓名()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("zhangsan", true, null, null, null, t, fullName: "张三");
        await h.AddAsync("lisi", true, null, null, null, t.AddMinutes(1), fullName: "李四");

        var result = await h.Service.GetPagedAsync(1, 20, keyword: "张三");
        result.TotalCount.Should().Be(1);
        result.Items.Single().UserName.Should().Be("zhangsan");
        result.Items.Single().FullName.Should().Be("张三");
    }

    [Fact]
    public async Task GetPagedAsync_仅失败过滤()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("u1", true, null, null, null, t);
        await h.AddAsync("u2", false, "用户名或密码错误", null, null, t.AddMinutes(1));

        var failed = await h.Service.GetPagedAsync(1, 20, success: false);
        failed.TotalCount.Should().Be(1);
        failed.Items.Single().UserName.Should().Be("u2");

        var ok = await h.Service.GetPagedAsync(1, 20, success: true);
        ok.TotalCount.Should().Be(1);
        ok.Items.Single().UserName.Should().Be("u1");
    }

    [Fact]
    public async Task GetPagedAsync_日期闭区间含结束当日全天()
    {
        using var h = new Harness();
        var offset = TimeSpan.FromHours(8);
        await h.AddAsync("before", true, null, null, null, new DateTimeOffset(2026, 12, 19, 23, 59, 59, offset));
        await h.AddAsync("fromMorning", true, null, null, null, new DateTimeOffset(2026, 12, 20, 0, 0, 0, offset));
        await h.AddAsync("toLateNight", true, null, null, null, new DateTimeOffset(2026, 12, 21, 23, 30, 0, offset));
        await h.AddAsync("after", true, null, null, null, new DateTimeOffset(2026, 12, 22, 0, 0, 1, offset));

        var result = await h.Service.GetPagedAsync(1, 20,
            dateFrom: new DateTime(2026, 12, 20),
            dateTo: new DateTime(2026, 12, 21));

        result.TotalCount.Should().Be(2);
        result.Items.Select(x => x.UserName).Should().BeEquivalentTo(new[] { "fromMorning", "toLateNight" });
    }

    [Fact]
    public async Task GetPagedAsync_升序排列()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("u1", true, null, null, null, t);
        await h.AddAsync("u2", true, null, null, null, t.AddMinutes(1));

        var asc = await h.Service.GetPagedAsync(1, 20, isDescending: false);
        asc.Items.Select(x => x.UserName).Should().Equal("u1", "u2");
    }

    [Fact]
    public async Task GetPagedAsync_非法页码与页大小兜底()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddAsync("u1", true, null, null, null, t);

        var result = await h.Service.GetPagedAsync(0, 0);
        result.PageIndex.Should().Be(1);
        result.PageSize.Should().Be(20);
        result.Items.Should().HaveCount(1);
    }
}
