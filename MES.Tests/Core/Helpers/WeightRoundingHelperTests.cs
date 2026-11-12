using FluentAssertions;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Data.Entities.Order;
using MES.Tests.Tests;

// 与同目录既有测试一致使用平铺命名空间：若声明 MES.Tests.Core.* 会遮蔽
// 其它测试文件里 `Core.Enums` 这类相对引用，导致全项目编译失败。
namespace MES.Tests;

/// <summary>
/// 重量列 1 位小数规则的统一出口测试：
/// ① <see cref="WeightRoundingHelper"/> 自身的取整/属性判定；
/// ② 写入侧拦截（<c>AppDbContext.SaveChangesAsync</c>）对重量属性生效、对非重量属性不生效。
/// </summary>
public class WeightRoundingHelperTests : TestBase
{
    [Theory]
    [InlineData(1234.5678, 1234.6)]
    [InlineData(1234.44, 1234.4)]
    [InlineData(1234.45, 1234.5)]   // 四舍五入（AwayFromZero），非银行家舍入
    [InlineData(-1234.45, -1234.5)] // 负数同样远离零
    [InlineData(0.05, 0.1)]
    [InlineData(1000, 1000)]
    public void Round_四舍五入到1位小数(decimal input, decimal expected)
        => WeightRoundingHelper.Round(input).Should().Be(expected);

    [Fact]
    public void Round_可空版_null透传()
    {
        WeightRoundingHelper.Round((decimal?)null).Should().BeNull();
        WeightRoundingHelper.Round((decimal?)1234.5678m).Should().Be(1234.6m);
    }

    [Theory]
    [InlineData("TotalWeight", true)]
    [InlineData("UnitWeight", true)]
    [InlineData("ContractWeight", true)]
    [InlineData("TheoreticalWeight", true)]
    [InlineData("DefectiveWeight", true)]
    [InlineData("InputWeight", true)]
    // 非「Weight」命名但在重量语义集合内（容量/日产量，吨口径）
    [InlineData("DailyOutput", true)]
    [InlineData("DailyCapacity", true)]
    [InlineData("DailyOutputTons", true)]
    [InlineData("PendingSection50Roll", true)]
    // 明确不是重量：化学/力学/长度/数量/单价/金额
    [InlineData("Density", false)]
    [InlineData("Carbon", false)]
    [InlineData("TensileStrength", false)]
    [InlineData("MaxLength", false)]
    [InlineData("Quantity", false)]
    [InlineData("UnitPrice", false)]
    [InlineData("TotalPrice", false)]
    [InlineData("TotalMeters", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsWeightProperty_按命名与显式集合判定(string? propertyName, bool expected)
        => WeightRoundingHelper.IsWeightProperty(propertyName).Should().Be(expected);

    [Fact]
    public async Task SaveChanges_重量属性自动四舍五入_非重量属性原样保留()
    {
        var ctx = CreateDbContext();
        var order = new SalesOrder
        {
            OrderNumber = "SO-W1",
            SignDate = new DateTime(2026, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "张三",
        };
        ctx.SalesOrders.Add(order);
        await ctx.SaveChangesAsync();

        var item = new OrderItem
        {
            SalesOrderId = order.Id,
            OrderNumber = "SO-W1",
            Sequence = 1,
            DeliveryDate = new DateTime(2026, 3, 1),
            StandardGrade = "304",
            PlantGrade = "304",
            Specification = "89*5",
            OuterDiameter = 89.123456m,   // 非重量：不得被取整
            WallThickness = 5.98765m,     // 非重量：不得被取整
            ContractWeight = 1234.5678m,  // 重量：应取整到 1234.6
            TheoreticalWeight = 999.4444m // 重量：应取整到 999.4
        };
        ctx.OrderItems.Add(item);
        await ctx.SaveChangesAsync();

        var saved = await ctx.OrderItems.FindAsync(item.Id);
        saved!.ContractWeight.Should().Be(1234.6m);
        saved.TheoreticalWeight.Should().Be(999.4m);
        saved.OuterDiameter.Should().Be(89.123456m, "外径不是重量列，精度不得被截断");
        saved.WallThickness.Should().Be(5.98765m, "壁厚不是重量列，精度不得被截断");

        // 已跟踪实体的「修改」路径同样拦截
        item.ContractWeight = 2000.4499m;
        await ctx.SaveChangesAsync();
        var updated = await ctx.OrderItems.FindAsync(item.Id);
        updated!.ContractWeight.Should().Be(2000.4m);
    }
}
