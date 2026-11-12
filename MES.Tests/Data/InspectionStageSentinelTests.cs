using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;

namespace MES.Tests;

/// <summary>
/// 检验阶段枚举（是/-）落库哨兵护栏。
/// ⚠️ 这两张表的 9/8 个检验项列都配了 HasDefaultValue(FinalOnly)。
///    若不同时配 HasSentinel(-1)，EF 会把属性 CLR 默认值 None(0) 当成「未赋值」，
///    INSERT 时把值为「-」的列整列省略 → 落库取 DEFAULT 变成「是」（2026-11-05 批次 1088 实测）。
/// </summary>
public class InspectionStageSentinelTests
{
    private static AppDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__ModelOnlyCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void 生产批次检验项_哨兵不得等于None_否则插入时被库默认值改写()
    {
        using var ctx = CreateModelOnlyContext();
        var entityType = ctx.Model.FindEntityType(typeof(ProductionBatch))!;

        var props = new[]
        {
            nameof(ProductionBatch.PmiInspection),
            nameof(ProductionBatch.SurfaceInspection),
            nameof(ProductionBatch.Endoscopy),
            nameof(ProductionBatch.HydrostaticTest),
            nameof(ProductionBatch.UnderwaterPressure),
            nameof(ProductionBatch.EddyCurrent),
            nameof(ProductionBatch.UltrasonicTest),
            nameof(ProductionBatch.PortColoring),
        };

        foreach (var name in props)
        {
            var prop = entityType.FindProperty(name)!;
            prop.Sentinel.Should().Be((InspectionRequirementStage)(-1),
                $"{name} 不配 HasSentinel(-1) 时，值为 None（「-」）会在 INSERT 被省略并落库成「是」");
        }
    }

    [Fact]
    public void 订单技术要求检验项_哨兵不得等于None()
    {
        using var ctx = CreateModelOnlyContext();
        var entityType = ctx.Model.FindEntityType(typeof(ProductRequirement))!;

        var props = new[]
        {
            nameof(ProductRequirement.PmiInspection),
            nameof(ProductRequirement.SurfaceInspection),
            nameof(ProductRequirement.Endoscopy),
            nameof(ProductRequirement.HydrostaticTest),
            nameof(ProductRequirement.UnderwaterPressure),
            nameof(ProductRequirement.EddyCurrent),
            nameof(ProductRequirement.UltrasonicTest),
            nameof(ProductRequirement.PortColoring),
            nameof(ProductRequirement.RadiographicTest),
        };

        foreach (var name in props)
        {
            var prop = entityType.FindProperty(name)!;
            prop.Sentinel.Should().Be((InspectionRequirementStage)(-1),
                $"{name} 不配 HasSentinel(-1) 时，值为 None（「-」）会在 INSERT 被省略并落库成「是」");
        }
    }
}
