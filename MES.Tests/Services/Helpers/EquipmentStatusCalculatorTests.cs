using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Equipment;
using MES.Services.Helpers;
using MES.Tests.Tests;

namespace MES.Tests.Services.Helpers;

/// <summary>
/// 设备物化状态计算器 EquipmentStatusCalculator 测试（基于 InMemory + 行版本覆盖 TestBase）：
/// 仅运行状态 RunningStatus 仍物化落库（无维修/维修中/已结束/无起止/取最新单）。
/// 点检状况 / 保养状况已改为查询时实时计算，不在本计算器范围。
/// </summary>
public class EquipmentStatusCalculatorTests : TestBase
{
    private static async Task<Equipment> SeedEquipmentAsync(AppDbContext ctx)
    {
        var e = new Equipment
        {
            EquipmentCode = "EQ001",
            EquipmentName = "测试设备",
            Location = "车间A",
            LifecycleStatus = "Active",
            UsageType = "Primary"
        };
        ctx.Equipment.Add(e);
        await ctx.SaveChangesAsync();
        return e;
    }

    private static async Task SeedRepairAsync(AppDbContext ctx, int equipmentId, string no,
        DateTime? start = null, DateTime? end = null)
    {
        ctx.RepairOrders.Add(new RepairOrder
        {
            RepairOrderNo = no,
            EquipmentId = equipmentId,
            RepairStartTime = start,
            RepairEndTime = end,
            FaultDescription = "异响",
            ReportPerson = "王五",
            RepairStatus = "Pending"
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task<Equipment> ReloadAsync(AppDbContext ctx, int id)
        => await ctx.Equipment.AsNoTracking().SingleAsync(e => e.Id == id);

    [Fact]
    public async Task Running_无维修记录_返回Normal()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);

        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.Normal));
    }

    [Fact]
    public async Task Running_维修中有开始无结束_返回InProgress()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairAsync(ctx, eq.Id, "WX-001", start: DateTime.Today);

        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.InProgress));
    }

    [Fact]
    public async Task Running_维修已结束_返回Normal()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairAsync(ctx, eq.Id, "WX-001",
            start: DateTime.Today.AddDays(-1), end: DateTime.Today);

        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.Normal));
    }

    [Fact]
    public async Task Running_维修单无起止时间_返回Pending()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairAsync(ctx, eq.Id, "WX-001");

        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.Pending));
    }

    [Fact]
    public async Task Running_多维修单_取最新单据决定状态()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx);
        await SeedRepairAsync(ctx, eq.Id, "WX-已结束",
            start: DateTime.Today.AddDays(-2), end: DateTime.Today.AddDays(-2));
        await SeedRepairAsync(ctx, eq.Id, "WX-维修中", start: DateTime.Today); // 最新，无结束

        await EquipmentStatusCalculator.RecalculateRunningStatusAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.InProgress));
    }

    [Fact]
    public async Task RecalculateAndSave_仅落运行状态()
    {
        var ctx = CreateDbContext();
        var eq = await SeedEquipmentAsync(ctx); // 无维修

        await EquipmentStatusCalculator.RecalculateAndSaveAsync(ctx, eq.Id);

        (await ReloadAsync(ctx, eq.Id)).RunningStatus.Should().Be(nameof(RunningStatus.Normal));
    }

    [Fact]
    public async Task RecalculateAndSave_设备不存在_静默返回不抛异常()
    {
        var ctx = CreateDbContext();

        await EquipmentStatusCalculator.RecalculateAndSaveAsync(ctx, 99999);

        // 无异常即通过
    }
}
