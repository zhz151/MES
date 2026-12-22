using MES.Services.Printing;

namespace MES.Tests;

/// <summary>
/// 打印列宽分配助手回归（2026-12-22）：窄列最小宽度保护（water-filling）。
/// 返回 null 的列保持相对权重，返回绝对宽度的列走 ConstantColumn。
/// </summary>
public class PrintColumnWidthHelperTests
{
    [Fact]
    public void Resolve_窄列权重过小_被固定到最小宽度_其余保持相对权重()
    {
        // 可用宽 100，最小列宽 12：权重 [8, 1, 1] → 窄列候选 10 < 12 → 固定两列各 12，剩余 76 给权重 8
        var plan = PrintColumnWidthHelper.Resolve(new[] { 8f, 1f, 1f }, new[] { 12f, 12f, 12f }, 100f);

        Assert.Null(plan[0]);          // 宽列保持相对权重
        Assert.Equal(12f, plan[1]);    // 窄列固定最小宽度
        Assert.Equal(12f, plan[2]);
    }

    [Fact]
    public void Resolve_所有列相对宽度均足够_全部返回null()
    {
        // 可用宽 300，权重 [1,1,1] → 每列 100 ≥ 最小宽 10 → 无需固定
        var plan = PrintColumnWidthHelper.Resolve(new[] { 1f, 1f, 1f }, new[] { 10f, 10f, 10f }, 300f);

        Assert.All(plan, p => Assert.Null(p));
    }

    [Fact]
    public void Resolve_最小宽度合计超过可用宽_回退为全部相对权重()
    {
        // 3 列 × 最小宽 10 = 30 > 可用宽 20 → 全部返回 null（由字号自适应兜底）
        var plan = PrintColumnWidthHelper.Resolve(new[] { 1f, 1f, 1f }, new[] { 10f, 10f, 10f }, 20f);

        Assert.All(plan, p => Assert.Null(p));
    }

    [Fact]
    public void Resolve_零或负权重_按1参与分配不报错()
    {
        var plan = PrintColumnWidthHelper.Resolve(new[] { 0f, 1f }, new[] { 10f, 10f }, 100f);

        Assert.Equal(2, plan.Length);
    }

    [Fact]
    public void MinColumnWidth_公式包含字号加内边距边框与余量()
    {
        // 12 × 1.05 + 2×2 + 0.5×2 + 0.5 = 12.6 + 4 + 1 + 0.5 = 18.1
        Assert.Equal(18.1f, PrintColumnWidthHelper.MinColumnWidth(12f, 2f, 0.5f), 3);
    }
}
