using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Order;

namespace MES.Tests;

/// <summary>
/// 客户业务类型（销售/加工）落库哨兵护栏。
/// ⚠️ <see cref="CustomerBusinessType.Sales"/>=0 既是 CLR 默认值又是真实业务值。
///    BusinessType 配了 HasDefaultValue(Sales)，若不同时配 HasSentinel(-1)，
///    EF 会把「未赋值」的 Sales(0) 当成哨兵 → INSERT 省略该列 → 落库取库默认值（虽然也是 Sales，
///    但语义上仍是「静默改写」隐患，与全仓枚举列口径保持一致，强制配哨兵）。
/// </summary>
public class CustomerBusinessTypeSentinelTests
{
    private static AppDbContext CreateModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=.;Database=__ModelOnlyCheck;Trusted_Connection=True;TrustServerCertificate=True;")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void 客户业务类型_哨兵不得等于Sales()
    {
        using var ctx = CreateModelOnlyContext();
        var entityType = ctx.Model.FindEntityType(typeof(CustomerProfile))!;

        var prop = entityType.FindProperty(nameof(CustomerProfile.BusinessType))!;
        prop.Sentinel.Should().Be((CustomerBusinessType)(-1),
            "BusinessType 不配 HasSentinel(-1) 时，Sales(0) 会被当成未赋值哨兵，INSERT 被省略并落库套用库默认值");
    }
}
