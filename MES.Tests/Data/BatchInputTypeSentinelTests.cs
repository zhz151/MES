using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Batch;

namespace MES.Tests;

/// <summary>
/// 护栏（2026-11-06）：ProductionBatch.InputType 配了 HasDefaultValue(SplitFromNumber)，
/// 而枚举 CLR 默认值 0 = Warehouse。若不显式配 HasSentinel，
/// EF 会把「仓库出库」当成「未赋值」而在 INSERT 省略该列，
/// 落库套用列默认约束 → 仓库投料被静默写成「编号拆分」。
/// 真库实测：批号 2611-0001（Id=1088）新建时一次性带仓库来源即踩中。
/// </summary>
public class BatchInputTypeSentinelTests
{
    private static AppDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__ModelOnlyCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void 生产批次投料类型_哨兵不得等于任何实际枚举值()
    {
        using var ctx = CreateModelOnlyContext();
        var prop = ctx.Model.FindEntityType(typeof(ProductionBatch))!.FindProperty(nameof(ProductionBatch.InputType))!;

        prop.Sentinel.Should().Be((BatchInputType)(-1),
            "不配 HasSentinel(-1) 时，Warehouse（CLR 默认值 0）会在 INSERT 被省略并落库成「编号拆分」");
    }

    [Fact]
    public void 生产批次投料类型_哨兵不得为仓库出库()
    {
        using var ctx = CreateModelOnlyContext();
        var prop = ctx.Model.FindEntityType(typeof(ProductionBatch))!.FindProperty(nameof(ProductionBatch.InputType))!;

        prop.Sentinel.Should().NotBe(BatchInputType.Warehouse,
            "Warehouse 是仓库投料的正常取值，绝不能充当「未赋值」哨兵");
    }

    /// <summary>
    /// 同一陷阱的另一处（2026-11-08）：投料来源明细 SourceType 也配了 HasDefaultValue(Warehouse)，
    /// 而 Warehouse = CLR 默认值 0，同样必须显式 HasSentinel(-1)。
    /// </summary>
    [Fact]
    public void 投料来源明细来源类型_哨兵不得为仓库投料()
    {
        using var ctx = CreateModelOnlyContext();
        var prop = ctx.Model.FindEntityType(typeof(ProductionBatchInventory))!
            .FindProperty(nameof(ProductionBatchInventory.SourceType))!;

        prop.Sentinel.Should().Be((BatchInputType)(-1),
            "SourceType 配了 HasDefaultValue(Warehouse)，Warehouse 又是 CLR 默认值 0 → 不配哨兵会在 INSERT 被省略");
    }
}
