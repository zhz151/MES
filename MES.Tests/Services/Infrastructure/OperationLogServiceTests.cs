using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Infrastructure;
using MES.Services.Infrastructure;

namespace MES.Tests;

/// <summary>
/// 操作日志服务测试（写入：Admin 跳过 / 操作人「用户名（姓名）」/ 截断；查询：分页 / 关键字 / 模块 / 操作类型 / 日期闭区间 / 排序）
/// </summary>
public class OperationLogServiceTests
{
    private sealed class Harness : IDisposable
    {
        public AppDbContext Context { get; }
        public Mock<ICurrentUser> CurrentUserMock { get; } = new();
        public OperationLogService Service { get; }
        private readonly string _dbName;

        public Harness()
        {
            _dbName = $"OperationLogTest_{Guid.NewGuid():N}";
            Context = CreateContext();
            CurrentUserMock.Setup(x => x.GetUserName()).Returns("zhangsan");
            CurrentUserMock.Setup(x => x.IsAdmin()).Returns(false);
            Service = new OperationLogService(Context, CurrentUserMock.Object);
        }

        public AppDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(_dbName)
                .Options;
            return new AppDbContext(options);
        }

        public async Task AddUserAsync(string userName, string? fullName)
        {
            Context.Users.Add(new AppUser { Id = $"u-{userName}", UserName = userName, FullName = fullName });
            await Context.SaveChangesAsync();
        }

        /// <summary>直接落库一条日志并回写时间（SaveChangesAsync 会覆盖 Added 实体时间）</summary>
        public async Task AddLogAsync(string module, int entityId, string operationType, string? detail, string? entityNo, string? operatorName, DateTimeOffset createdTime)
        {
            var log = new OperationLog
            {
                Module = module,
                EntityId = entityId,
                OperationType = operationType,
                Detail = detail,
                EntityNo = entityNo,
                OperatorName = operatorName
            };
            Context.OperationLogs.Add(log);
            await Context.SaveChangesAsync();
            log.CreatedTime = createdTime;
            await Context.SaveChangesAsync();
        }

        public void Dispose() => Context.Dispose();
    }

    [Fact]
    public async Task AddLogAsync_记录日志并解析操作人为用户名加姓名()
    {
        using var h = new Harness();
        await h.AddUserAsync("zhangsan", "张三");

        await h.Service.AddLogAsync("Batch", 12, "创建", "生产批号=B001", "B001");

        var log = h.Context.OperationLogs.AsNoTracking().Single();
        log.Module.Should().Be("Batch");
        log.EntityId.Should().Be(12);
        log.OperationType.Should().Be("创建");
        log.Detail.Should().Be("生产批号=B001");
        log.EntityNo.Should().Be("B001");
        log.OperatorName.Should().Be("zhangsan（张三）");
    }

    [Fact]
    public async Task AddLogAsync_用户无姓名时仅记录用户名()
    {
        using var h = new Harness();
        await h.AddUserAsync("lisi", null);

        h.CurrentUserMock.Setup(x => x.GetUserName()).Returns("lisi");
        await h.Service.AddLogAsync("Order", 5, "变更", "备注: a → b");

        var log = h.Context.OperationLogs.AsNoTracking().Single();
        log.OperatorName.Should().Be("lisi");
    }

    [Fact]
    public async Task AddLogAsync_超级管理员不记录()
    {
        using var h = new Harness();
        await h.AddUserAsync("admin", "管理员");
        h.CurrentUserMock.Setup(x => x.GetUserName()).Returns("admin");
        h.CurrentUserMock.Setup(x => x.IsAdmin()).Returns(true);

        await h.Service.AddLogAsync("Batch", 1, "创建", "生产批号=B001", "B001");

        h.Context.OperationLogs.AsNoTracking().Count().Should().Be(0);
    }

    [Fact]
    public async Task AddLogAsync_无当前用户时操作人留空()
    {
        using var h = new Harness();
        var service = new OperationLogService(h.Context);

        await service.AddLogAsync("Batch", 1, "创建", "生产批号=B001", "B001");

        var log = h.Context.OperationLogs.AsNoTracking().Single();
        log.OperatorName.Should().BeNull();
        log.Module.Should().Be("Batch");
    }

    [Fact]
    public async Task AddLogAsync_超长详情与业务编号截断()
    {
        using var h = new Harness();
        await h.AddUserAsync("zhangsan", "张三");

        await h.Service.AddLogAsync("Batch", 1, "创建", new string('D', 2500), new string('N', 200));

        var log = h.Context.OperationLogs.AsNoTracking().Single();
        log.Detail!.Length.Should().Be(2000);
        log.EntityNo!.Length.Should().Be(100);
    }

    [Fact]
    public async Task GetLogsAsync_按模块与实体返回新字段()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddLogAsync("Batch", 1, "创建", "d1", "B001", "zhangsan（张三）", t);
        await h.AddLogAsync("Batch", 1, "变更", "d2", "B001", "zhangsan（张三）", t.AddMinutes(1));
        await h.AddLogAsync("Batch", 2, "创建", "d3", "B002", "lisi", t);
        await h.AddLogAsync("Order", 1, "创建", "d4", "SO001", "lisi", t);

        var logs = await h.Service.GetLogsAsync("Batch", 1);

        logs.Should().HaveCount(2);
        logs.Select(x => x.OperationType).Should().Equal("变更", "创建");
        logs.First().OperatorName.Should().Be("zhangsan（张三）");
        logs.First().EntityNo.Should().Be("B001");
    }

    [Fact]
    public async Task GetPagedAsync_按时间倒序分页()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddLogAsync("Batch", 1, "创建", "d1", "B001", "u1", t);
        await h.AddLogAsync("Batch", 2, "创建", "d2", "B002", "u2", t.AddMinutes(1));
        await h.AddLogAsync("Batch", 3, "创建", "d3", "B003", "u3", t.AddMinutes(2));

        var page1 = await h.Service.GetPagedAsync(1, 2);
        page1.TotalCount.Should().Be(3);
        page1.Items.Select(x => x.EntityNo).Should().Equal("B003", "B002");

        var page2 = await h.Service.GetPagedAsync(2, 2);
        page2.Items.Select(x => x.EntityNo).Should().Equal("B001");
    }

    [Fact]
    public async Task GetPagedAsync_关键字匹配操作人业务编号与详情()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddLogAsync("Batch", 1, "创建", "生产批号=B001", "B001", "zhangsan（张三）", t);
        await h.AddLogAsync("Order", 2, "删除", "订单号=SO002", "SO002", "lisi", t.AddMinutes(1));
        await h.AddLogAsync("WorkOrder", 3, "变更", "状态: Created → InProgress", "WO003", "wangwu（王五）", t.AddMinutes(2));

        (await h.Service.GetPagedAsync(1, 20, keyword: "张三")).Items.Should().ContainSingle(x => x.EntityNo == "B001");
        (await h.Service.GetPagedAsync(1, 20, keyword: "SO002")).Items.Should().ContainSingle(x => x.EntityNo == "SO002");
        (await h.Service.GetPagedAsync(1, 20, keyword: "InProgress")).Items.Should().ContainSingle(x => x.EntityNo == "WO003");
    }

    [Fact]
    public async Task GetPagedAsync_模块与操作类型精确过滤()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddLogAsync("Batch", 1, "创建", "d1", "B001", "u1", t);
        await h.AddLogAsync("Batch", 1, "变更", "d2", "B001", "u1", t.AddMinutes(1));
        await h.AddLogAsync("Order", 2, "创建", "d3", "SO002", "u2", t.AddMinutes(2));

        var byModule = await h.Service.GetPagedAsync(1, 20, module: "Batch");
        byModule.TotalCount.Should().Be(2);
        byModule.Items.Should().OnlyContain(x => x.Module == "Batch");

        var byType = await h.Service.GetPagedAsync(1, 20, operationType: "创建");
        byType.TotalCount.Should().Be(2);

        var combined = await h.Service.GetPagedAsync(1, 20, module: "Batch", operationType: "创建");
        combined.TotalCount.Should().Be(1);
        combined.Items.Single().Module.Should().Be("Batch");
    }

    [Fact]
    public async Task GetPagedAsync_日期闭区间含结束当日全天()
    {
        using var h = new Harness();
        var offset = TimeSpan.FromHours(8);
        await h.AddLogAsync("Batch", 1, "创建", null, "before", "u1", new DateTimeOffset(2026, 12, 19, 23, 59, 59, offset));
        await h.AddLogAsync("Batch", 1, "创建", null, "fromMorning", "u1", new DateTimeOffset(2026, 12, 20, 0, 0, 0, offset));
        await h.AddLogAsync("Batch", 1, "创建", null, "toLateNight", "u1", new DateTimeOffset(2026, 12, 21, 23, 30, 0, offset));
        await h.AddLogAsync("Batch", 1, "创建", null, "after", "u1", new DateTimeOffset(2026, 12, 22, 0, 0, 1, offset));

        var result = await h.Service.GetPagedAsync(1, 20,
            dateFrom: new DateTime(2026, 12, 20),
            dateTo: new DateTime(2026, 12, 21));

        result.TotalCount.Should().Be(2);
        result.Items.Select(x => x.EntityNo).Should().BeEquivalentTo(new[] { "fromMorning", "toLateNight" });
    }

    [Fact]
    public async Task GetPagedAsync_升降序与非法分页兜底()
    {
        using var h = new Harness();
        var t = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));
        await h.AddLogAsync("Batch", 1, "创建", null, "B001", "u1", t);
        await h.AddLogAsync("Batch", 2, "创建", null, "B002", "u1", t.AddMinutes(1));

        var asc = await h.Service.GetPagedAsync(1, 20, isDescending: false);
        asc.Items.Select(x => x.EntityNo).Should().Equal("B001", "B002");

        var fallback = await h.Service.GetPagedAsync(0, 0);
        fallback.PageIndex.Should().Be(1);
        fallback.PageSize.Should().Be(20);
        fallback.Items.Should().HaveCount(2);
    }
}
