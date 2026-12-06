using FluentAssertions;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using MES.Tests.Tests;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 订单阶段 + 订单工单分布统一出口（订单列表 / 工单用料 / 工单需求调整 / 定尺现况 四页共用）护栏。
/// </summary>
public class OrderStageDistributionHelperTests : TestBase
{
    // ==================== FormatDistribution ====================

    [Fact]
    public void FormatDistribution_顺序固定为锁产检停完()
    {
        // 数组下标 = 工单阶段：0暂停 1完成 2原锁 3在产 4成检
        var counts = new int[5];
        counts[2] = 2; // 原锁
        counts[3] = 3; // 在产
        counts[4] = 1; // 成检
        counts[0] = 1; // 暂停
        counts[1] = 1; // 完成

        OrderStageDistributionHelper.FormatDistribution(counts).Should().Be("2锁3产1检1停1完");
    }

    [Fact]
    public void FormatDistribution_零值省略()
    {
        var counts = new int[5];
        counts[3] = 3;

        OrderStageDistributionHelper.FormatDistribution(counts).Should().Be("3产");
    }

    [Fact]
    public void FormatDistribution_全零返回短横线()
    {
        OrderStageDistributionHelper.FormatDistribution(new int[5]).Should().Be("-");
    }

    // ==================== LoadOrderStageMapAsync ====================

    [Fact]
    public async Task LoadOrderStageMapAsync_按订单号返回阶段_无摘要行不出现()
    {
        await using var ctx = CreateDbContext();
        ctx.Set<OrderListSummary>().AddRange(
            new OrderListSummary { OrderId = 1, OrderNumber = "SO-A", Salesman = "张", CustomerShortName = "甲", ScheduleStage = 3 },
            new OrderListSummary { OrderId = 2, OrderNumber = "SO-B", Salesman = "李", CustomerShortName = "乙", ScheduleStage = null });
        await ctx.SaveChangesAsync();

        var map = await OrderStageDistributionHelper.LoadOrderStageMapAsync(ctx, new[] { "SO-A", "SO-B", "SO-C" });

        map.Should().HaveCount(2, "SO-C 无订单读模型行 = 未排，不应出现在映射里");
        map["SO-A"].Should().Be(3);
        map.ContainsKey("SO-B").Should().BeTrue("有摘要行但阶段为空也须返回（值为 null）");
        map["SO-B"].Should().BeNull();
    }

    [Fact]
    public async Task LoadOrderStageMapAsync_空输入返回空映射()
    {
        await using var ctx = CreateDbContext();
        var map = await OrderStageDistributionHelper.LoadOrderStageMapAsync(ctx, Array.Empty<string?>());
        map.Should().BeEmpty();
    }

    // ==================== LoadDistributionMapAsync ====================

    [Fact]
    public async Task LoadDistributionMapAsync_按订单分阶段计数_零值省略()
    {
        await using var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().AddRange(
            SeedExec("WO-1", "SO-A", ScheduleStageConsts.Locked),
            SeedExec("WO-2", "SO-A", ScheduleStageConsts.Locked),
            SeedExec("WO-3", "SO-A", ScheduleStageConsts.Producing),
            SeedExec("WO-4", "SO-B", ScheduleStageConsts.Paused));
        await ctx.SaveChangesAsync();

        var map = await OrderStageDistributionHelper.LoadDistributionMapAsync(ctx, new[] { "SO-A", "SO-B", "SO-C" });

        map.Should().HaveCount(2, "SO-C 无工单 → 不出现（前端按 null 显示「-」）");
        map["SO-A"].Should().Be("2锁1产");
        map["SO-B"].Should().Be("1停");
    }

    [Fact]
    public async Task LoadDistributionMapAsync_空输入返回空映射()
    {
        await using var ctx = CreateDbContext();
        var map = await OrderStageDistributionHelper.LoadDistributionMapAsync(ctx, Array.Empty<string?>());
        map.Should().BeEmpty();
    }

    private static WorkOrderExecutionSummary SeedExec(string workOrderNo, string salesOrderNo, int scheduleStage)
        => new()
        {
            WorkOrderNo = workOrderNo,
            Salesman = "测试业务员",
            CustomerShortName = "测试客户",
            SettlementMethod = "过磅",
            SalesOrderNo = salesOrderNo,
            MaterialName = "成品",
            DeliveryState = "冷硬",
            PlantGrade = "Q345B",
            Specification = "Φ50×3",
            LengthStatus = "NonFixed",
            ScheduleStage = scheduleStage
        };

    /// <summary>工单阶段常量（避免魔法数字，值与 IntStatusDisplayHelper 对齐）</summary>
    private static class ScheduleStageConsts
    {
        public const int Paused = 0;
        public const int Producing = 3;
        public const int Locked = 2;
    }
}
