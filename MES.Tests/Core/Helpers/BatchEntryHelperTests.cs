using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 库存包「附加生产批号」明细纯函数测试：
/// 1) Format：首尾逗号包裹，空集合返回 null；
/// 2) Parse：容错跳过非法项，绝不抛异常；
/// 3) Contains：前缀精确匹配（2611-0002 不得命中 2611-00020）；
/// 4) Validate：支数合计必须小于总支数、不得与主批号相同、不得重复。
/// </summary>
public class BatchEntryHelperTests
{
    // ========== Format ==========

    [Fact]
    public void Format_正常两项_首尾带逗号()
    {
        var raw = BatchEntryHelper.Format(new[]
        {
            new BatchEntryHelper.BatchEntry("2611-0002", 150),
            new BatchEntryHelper.BatchEntry("2611-0003", 50)
        });

        raw.Should().Be(",2611-0002:150,2611-0003:50,");
    }

    [Fact]
    public void Format_空集合_返回null()
    {
        BatchEntryHelper.Format(Array.Empty<BatchEntryHelper.BatchEntry>()).Should().BeNull();
    }

    [Fact]
    public void Format_null_返回null()
    {
        BatchEntryHelper.Format(null).Should().BeNull();
    }

    [Fact]
    public void Format_批号空白项被过滤()
    {
        var raw = BatchEntryHelper.Format(new[]
        {
            new BatchEntryHelper.BatchEntry("  ", 10),
            new BatchEntryHelper.BatchEntry("2611-0002", 20)
        });

        raw.Should().Be(",2611-0002:20,");
    }

    [Fact]
    public void Format_支数为空_保留冒号()
    {
        // 支数可空：写成「批号:」（保留冒号），保证 LIKE '%,批号:%' 判定仍命中
        var raw = BatchEntryHelper.Format(new[] { new BatchEntryHelper.BatchEntry("2611-0002", null) });

        raw.Should().Be(",2611-0002:,");
    }

    [Fact]
    public void Format_混合支数空与非空()
    {
        var raw = BatchEntryHelper.Format(new[]
        {
            new BatchEntryHelper.BatchEntry("2611-0002", null),
            new BatchEntryHelper.BatchEntry("2611-0003", 50)
        });

        raw.Should().Be(",2611-0002:,2611-0003:50,");
    }

    // ========== Parse ==========

    [Fact]
    public void Parse_正常格式_还原两项()
    {
        var entries = BatchEntryHelper.Parse(",2611-0002:150,2611-0003:50,");

        entries.Should().HaveCount(2);
        entries[0].ProductionBatchNo.Should().Be("2611-0002");
        entries[0].Quantity.Should().Be(150);
        entries[1].ProductionBatchNo.Should().Be("2611-0003");
        entries[1].Quantity.Should().Be(50);
    }

    [Fact]
    public void Parse_无首尾逗号也能解析()
    {
        BatchEntryHelper.Parse("2611-0002:150").Should().HaveCount(1);
    }

    [Fact]
    public void Parse_空值_返回空集合()
    {
        BatchEntryHelper.Parse(null).Should().BeEmpty();
        BatchEntryHelper.Parse("").Should().BeEmpty();
        BatchEntryHelper.Parse("  ").Should().BeEmpty();
    }

    [Fact]
    public void Parse_脏数据跳过且不抛异常()
    {
        var entries = BatchEntryHelper.Parse(",2611-0002:abc,2611-0003:,-50::10,2611-0004:30:5,2611-0005:20,");

        // "2611-0002:abc" 支数非数字 → 跳过；"2611-0003:" 支数为空 → 合法（支数可空）
        // "-50::10" 取最后一个冒号 → 批号 "-50:" 支数 10；"2611-0004:30:5" → 批号 "2611-0004:30" 支数 5
        entries.Should().Contain(e => e.ProductionBatchNo == "2611-0005" && e.Quantity == 20);
        entries.Should().Contain(e => e.ProductionBatchNo == "2611-0003" && e.Quantity == null);
        entries.Should().NotContain(e => e.ProductionBatchNo == "2611-0002");
    }

    [Fact]
    public void Parse_无冒号_批号保留_支数为空()
    {
        var entries = BatchEntryHelper.Parse(",2611-0002,");

        entries.Should().ContainSingle().Which.Should().Be(new BatchEntryHelper.BatchEntry("2611-0002", null));
    }

    [Fact]
    public void Parse_支数为零或负_跳过()
    {
        BatchEntryHelper.Parse(",2611-0002:0,2611-0003:-5,2611-0004:10,")
            .Should().ContainSingle().Which.ProductionBatchNo.Should().Be("2611-0004");
    }

    [Fact]
    public void Format_Then_Parse_往返一致()
    {
        var source = new[]
        {
            new BatchEntryHelper.BatchEntry("2611-0002", 150),
            new BatchEntryHelper.BatchEntry("2611-0003", 50)
        };

        var parsed = BatchEntryHelper.Parse(BatchEntryHelper.Format(source));

        parsed.Should().BeEquivalentTo(source);
    }

    [Fact]
    public void Format_Then_Parse_支数为空往返一致()
    {
        var source = new[]
        {
            new BatchEntryHelper.BatchEntry("2611-0002", null),
            new BatchEntryHelper.BatchEntry("2611-0003", 50)
        };

        var parsed = BatchEntryHelper.Parse(BatchEntryHelper.Format(source));

        parsed.Should().BeEquivalentTo(source);
    }

    // ========== Parse：宽松录入格式（全角/半角、逗号/分号、批号,支数） ==========

    [Fact]
    public void Parse_全角逗号加全角分号_正常配对()
    {
        var entries = BatchEntryHelper.Parse("2026-123，100；2026-154，300；");

        entries.Should().BeEquivalentTo(new[]
        {
            new BatchEntryHelper.BatchEntry("2026-123", 100),
            new BatchEntryHelper.BatchEntry("2026-154", 300)
        });
    }

    [Fact]
    public void Parse_半角逗号直接配支数_无尾分号()
    {
        var entries = BatchEntryHelper.Parse("SN001,200;SN002,300");

        entries.Should().BeEquivalentTo(new[]
        {
            new BatchEntryHelper.BatchEntry("SN001", 200),
            new BatchEntryHelper.BatchEntry("SN002", 300)
        });
    }

    [Fact]
    public void Parse_分号分隔纯批号_支数为空()
    {
        var entries = BatchEntryHelper.Parse("2026-123；2026-154；");

        entries.Should().BeEquivalentTo(new[]
        {
            new BatchEntryHelper.BatchEntry("2026-123", null),
            new BatchEntryHelper.BatchEntry("2026-154", null)
        });
    }

    [Fact]
    public void Parse_英文冒号加中文分号_正常配对()
    {
        var entries = BatchEntryHelper.Parse("2026-123:100；2026-154:300");

        entries.Should().BeEquivalentTo(new[]
        {
            new BatchEntryHelper.BatchEntry("2026-123", 100),
            new BatchEntryHelper.BatchEntry("2026-154", 300)
        });
    }

    [Fact]
    public void Parse_中文冒号_正常配对()
    {
        var entries = BatchEntryHelper.Parse("2026-123：100；2026-154：300");

        entries.Should().HaveCount(2);
        entries[0].Quantity.Should().Be(100);
        entries[1].Quantity.Should().Be(300);
    }

    [Fact]
    public void Parse_单个批号_无分隔符()
    {
        var entries = BatchEntryHelper.Parse("2026-123");

        entries.Should().ContainSingle().Which.Should().Be(new BatchEntryHelper.BatchEntry("2026-123", null));
    }

    [Fact]
    public void Parse_纯数字无主_跳过()
    {
        BatchEntryHelper.Parse("200;SN001,100").Should().ContainSingle()
            .Which.Should().Be(new BatchEntryHelper.BatchEntry("SN001", 100));
    }

    [Fact]
    public void Parse_支数已配后再来纯数字_跳过()
    {
        BatchEntryHelper.Parse("SN001:100,200")
            .Should().ContainSingle().Which.Should().Be(new BatchEntryHelper.BatchEntry("SN001", 100));
    }

    // ========== ValidateFormat（录入页严格校验） ==========

    [Theory]
    [InlineData("2026-123，100；2026-154，300；")]
    [InlineData("2026-123，100；2026-154，300")]
    [InlineData("2026-123；2026-154；")]
    [InlineData("2026-123；2026-154")]
    [InlineData("2026-123")]
    [InlineData("SN001,200;SN002,300")]
    [InlineData("2611-0002:150,2611-0003:50")]
    [InlineData("2611-0002,2611-0003")]
    [InlineData("2611-0002:")]
    public void ValidateFormat_合法写法_无错误(string raw)
    {
        BatchEntryHelper.ValidateFormat(raw).Should().BeEmpty();
    }

    /// <remarks>
    /// 注意：非纯数字 token 一律按「生产批号」处理（批号可以含字母，如 SN001），
    /// 因此 <c>SN001,abc</c> 会被理解为两个批号而非「支数写错」，不在此列报错。
    /// </remarks>
    [Theory]
    [InlineData("SN001:0")]
    [InlineData("200")]
    [InlineData("SN001:100,200")]
    [InlineData(":100")]
    public void ValidateFormat_非法写法_报错(string raw)
    {
        BatchEntryHelper.ValidateFormat(raw).Should().NotBeEmpty();
    }

    [Fact]
    public void ValidateFormat_空值_无错误()
    {
        BatchEntryHelper.ValidateFormat(null).Should().BeEmpty();
        BatchEntryHelper.ValidateFormat("").Should().BeEmpty();
        BatchEntryHelper.ValidateFormat("   ").Should().BeEmpty();
    }

    // ========== Contains ==========

    [Fact]
    public void Contains_命中附加批号_返回true()
    {
        BatchEntryHelper.Contains(",2611-0002:150,2611-0003:50,", "2611-0003").Should().BeTrue();
    }

    [Fact]
    public void Contains_前缀相同的更长批号_不误判()
    {
        BatchEntryHelper.Contains(",2611-0002:150,", "2611-00020").Should().BeFalse();
        BatchEntryHelper.Contains(",2611-00020:150,", "2611-0002").Should().BeFalse();
    }

    [Fact]
    public void Contains_支数为空项仍命中()
    {
        BatchEntryHelper.Contains(",2611-0002:,", "2611-0002").Should().BeTrue();
    }

    [Fact]
    public void Contains_忽略大小写()
    {
        BatchEntryHelper.Contains(",2611-0002A:150,", "2611-0002a").Should().BeTrue();
    }

    [Fact]
    public void Contains_源或目标为空_返回false()
    {
        BatchEntryHelper.Contains(null, "2611-0002").Should().BeFalse();
        BatchEntryHelper.Contains(",2611-0002:150,", null).Should().BeFalse();
    }

    // ========== Validate ==========

    [Fact]
    public void Validate_合法_无错误()
    {
        var errors = BatchEntryHelper.Validate(
            new[]
            {
                new BatchEntryHelper.BatchEntry("2611-0002", 150),
                new BatchEntryHelper.BatchEntry("2611-0003", 30)
            },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().BeEmpty();
    }

    [Fact]
    public void Validate_附加支数合计等于总数_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("2611-0002", 200) },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().NotBeEmpty();
        errors.Should().Contain(e => e.Contains("必须小于本库存包总支数"));
    }

    [Fact]
    public void Validate_附加支数合计超过总数_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[]
            {
                new BatchEntryHelper.BatchEntry("2611-0002", 150),
                new BatchEntryHelper.BatchEntry("2611-0003", 80)
            },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("必须小于本库存包总支数"));
    }

    [Fact]
    public void Validate_与主批号相同_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("2611-0001", 50) },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("不能与主生产批号相同"));
    }

    [Fact]
    public void Validate_与主批号相同_忽略大小写()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("2611-0001a", 50) },
            mainProductionBatchNo: "2611-0001A",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("不能与主生产批号相同"));
    }

    [Fact]
    public void Validate_批号重复_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[]
            {
                new BatchEntryHelper.BatchEntry("2611-0002", 50),
                new BatchEntryHelper.BatchEntry("2611-0002", 40)
            },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("重复"));
    }

    [Fact]
    public void Validate_支数非正_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("2611-0002", 0) },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("支数必须大于 0"));
    }

    [Fact]
    public void Validate_批号空白_报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("  ", 10) },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().Contain(e => e.Contains("附加生产批号不能为空"));
    }

    [Fact]
    public void Validate_支数为空_不报错()
    {
        var errors = BatchEntryHelper.Validate(
            new[] { new BatchEntryHelper.BatchEntry("2611-0002", null) },
            mainProductionBatchNo: "2611-0001",
            totalQuantity: 200);

        errors.Should().BeEmpty();
    }

    [Fact]
    public void Validate_空集合_无错误()
    {
        BatchEntryHelper.Validate(null, "2611-0001", 200).Should().BeEmpty();
        BatchEntryHelper.Validate(Array.Empty<BatchEntryHelper.BatchEntry>(), "2611-0001", 200).Should().BeEmpty();
    }
}
