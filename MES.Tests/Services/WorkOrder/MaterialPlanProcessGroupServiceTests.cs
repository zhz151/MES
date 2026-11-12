using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Services.WorkOrder;
using MES.Tests.Tests;

namespace MES.Tests.Services;

/// <summary>
/// 用料计划生产模式服务测试：按计划类型读取生产模式（1/4 两类映射）、非法类型抛业务异常。
/// 注：SaveAsync 依赖事务 + 原生 SQL（ExecuteSqlRawAsync），EF InMemory 不支持，故仅覆盖查询路径。
/// 库料改制（3）的生产模式已于「库料使用」改造中删除，故不再支持。
/// </summary>
public class MaterialPlanProcessGroupServiceTests : TestBase
{
    private static MaterialPlanProcessGroupService CreateService(AppDbContext ctx) => new(
        ctx,
        new Mock<IStandardWorkDayService>().Object,
        new Mock<IProcessCycleDefaultService>().Object);

    /// <summary>9 个检验项（「表检」=Inspection + 8 项）的序号组合，用于映射往返断言。</summary>
    private sealed class InspectionSeqs
    {
        public int? Inspection { get; init; }
        public int? PMIInspection { get; init; }
        public int? Endoscopy { get; init; }
        public int? HydrostaticPressure { get; init; }
        public int? UnderwaterPneumatic { get; init; }
        public int? EddyCurrent { get; init; }
        public int? Ultrasonic { get; init; }
        public int? PortColoring { get; init; }
    }

    private static readonly InspectionSeqs Sample8 = new()
    {
        Inspection = 2, PMIInspection = 3, Endoscopy = 5, HydrostaticPressure = 6,
        UnderwaterPneumatic = 7, EddyCurrent = 8, Ultrasonic = 9, PortColoring = 10
    };

    private static async Task SeedGroupAsync(AppDbContext ctx, int planType, int planId, int seq,
        string processName = "冷拔", int? cut = 1, InspectionSeqs? inspection = null)
    {
        switch (planType)
        {
            case 1:
                ctx.SemiPlanProcessGroups.Add(new SemiPlanProcessGroup
                {
                    PurchaseSemiPlanId = planId, SequenceNumber = seq, ProcessName = processName, CutToLength = cut,
                    Inspection = inspection?.Inspection, PMIInspection = inspection?.PMIInspection,
                    Endoscopy = inspection?.Endoscopy,
                    HydrostaticPressure = inspection?.HydrostaticPressure,
                    UnderwaterPneumatic = inspection?.UnderwaterPneumatic,
                    EddyCurrent = inspection?.EddyCurrent, Ultrasonic = inspection?.Ultrasonic,
                    PortColoring = inspection?.PortColoring
                });
                break;
            case 4:
                ctx.PiercingPlanProcessGroups.Add(new PiercingPlanProcessGroup
                {
                    RoundBarPiercingPlanId = planId, SequenceNumber = seq, ProcessName = processName, CutToLength = cut,
                    Inspection = inspection?.Inspection, PMIInspection = inspection?.PMIInspection,
                    Endoscopy = inspection?.Endoscopy,
                    HydrostaticPressure = inspection?.HydrostaticPressure,
                    UnderwaterPneumatic = inspection?.UnderwaterPneumatic,
                    EddyCurrent = inspection?.EddyCurrent, Ultrasonic = inspection?.Ultrasonic,
                    PortColoring = inspection?.PortColoring
                });
                break;
        }
        await ctx.SaveChangesAsync();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task GetByPlanAsync_支持类型_按序号返回生产模式(int planType)
    {
        var ctx = CreateDbContext();
        await SeedGroupAsync(ctx, planType, 7, 1, "断切", 1);
        await SeedGroupAsync(ctx, planType, 7, 2, "冷拔", 3);
        await SeedGroupAsync(ctx, planType, 99, 1, "无关计划"); // 其它计划 → 排除
        var svc = CreateService(ctx);

        var rows = await svc.GetByPlanAsync(planType, 7);

        rows.Should().HaveCount(2);
        rows.Select(r => r.SequenceNumber).Should().Equal(1, 2); // 按序号升序
        rows[0].ProcessName.Should().Be("断切");
        rows[1].ProcessName.Should().Be("冷拔");
        rows[1].CutToLength.Should().Be(3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task GetByPlanAsync_支持类型_无记录返回空(int planType)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var rows = await svc.GetByPlanAsync(planType, 12345);

        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByPlanAsync_非法计划类型_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.GetByPlanAsync(5, 1);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*无效的用料计划类型: 5*");
    }

    [Fact]
    public async Task GetByPlanAsync_库料改制类型3_已删除故抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.GetByPlanAsync(3, 1);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*无效的用料计划类型: 3*");
    }

    // ========== 8 个检验项（「表检」+ 7 项）两类计划映射往返 ==========

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task GetByPlanAsync_八项检验映射_两类计划完整往返(int planType)
    {
        var ctx = CreateDbContext();
        await SeedGroupAsync(ctx, planType, 7, 1, "冷拔", 1, Sample8);
        var svc = CreateService(ctx);

        var rows = await svc.GetByPlanAsync(planType, 7);

        rows.Should().HaveCount(1);
        var r = rows[0];
        r.Inspection.Should().Be(2);              // 「表检」
        r.PMIInspection.Should().Be(3);
        r.Endoscopy.Should().Be(5);
        r.HydrostaticPressure.Should().Be(6);
        r.UnderwaterPneumatic.Should().Be(7);
        r.EddyCurrent.Should().Be(8);
        r.Ultrasonic.Should().Be(9);
        r.PortColoring.Should().Be(10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task GetByPlanAsync_未填检验项_两类计划均为空(int planType)
    {
        var ctx = CreateDbContext();
        await SeedGroupAsync(ctx, planType, 7, 1, "冷拔", 1); // inspection = null
        var svc = CreateService(ctx);

        var rows = await svc.GetByPlanAsync(planType, 7);

        rows[0].Inspection.Should().BeNull();
        rows[0].PMIInspection.Should().BeNull();
        rows[0].Endoscopy.Should().BeNull();
        rows[0].HydrostaticPressure.Should().BeNull();
        rows[0].UnderwaterPneumatic.Should().BeNull();
        rows[0].EddyCurrent.Should().BeNull();
        rows[0].Ultrasonic.Should().BeNull();
        rows[0].PortColoring.Should().BeNull();
    }
}
