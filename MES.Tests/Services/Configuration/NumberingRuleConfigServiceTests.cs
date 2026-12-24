using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Configuration;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 单据编号规则配置服务测试（2026-12-21 独立配置表 NumberingRuleConfigs）：
/// 17 条默认规则回填/兜底、保存白名单与列宽校验、非法脏值逐项回落默认、默认规则全量合法。
/// </summary>
public class NumberingRuleConfigServiceTests : TestBase
{
    private static NumberingRuleConfigService CreateService(AppDbContext ctx) => new(ctx);

    private static NumberingRuleConfigSaveRequest Request(string ruleKey, string prefix,
        string dateFormat = "", string prefixDateSep = "", string seqSep = "", int seqDigits = 3,
        string? remark = null)
        => new()
        {
            RuleKey = ruleKey,
            Prefix = prefix,
            DateFormat = dateFormat,
            PrefixDateSeparator = prefixDateSep,
            SeqSeparator = seqSep,
            SeqDigits = seqDigits,
            Remark = remark,
        };

    [Fact]
    public async Task GetAllAsync_无数据行_返回17条默认规则且示例可拼装()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var rows = await svc.GetAllAsync();

        rows.Should().HaveCount(17);
        rows.Select(r => r.RuleKey).Should().Equal(NumberingRuleKeys.Defaults.Select(d => d.RuleKey));
        rows.Should().OnlyContain(r => !string.IsNullOrEmpty(r.DisplayName) && !string.IsNullOrEmpty(r.SampleText));
        // 销售订单规则排第 1 行：前缀 A + yyMM + 3 位流水（如 A2612001），列宽上限统一 20
        rows[0].RuleKey.Should().Be(NumberingRuleKeys.SalesOrder);
        var so = rows[0];
        so.SampleText.Should().StartWith("A").And.EndWith("001");
        so.SampleText.Should().MatchRegex(@"^A\d{4}001$");
        so.MaxLength.Should().Be(20);
        rows.Should().OnlyContain(r => r.MaxLength == 20);
        var po = rows.Single(r => r.RuleKey == NumberingRuleKeys.PurchaseOrder);
        po.SampleText.Should().StartWith("CG").And.EndWith("001");
        po.MaxLength.Should().Be(20);
    }

    [Fact]
    public async Task SaveAsync_合法配置_落库并生效()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.SaveAsync(Request(NumberingRuleKeys.Customer, "KH", seqDigits: 3));

        dto.Id.Should().BeGreaterThan(0);
        dto.SampleText.Should().Be("KH001");
        (await ctx.NumberingRuleConfigs.CountAsync()).Should().Be(1);

        var rule = await svc.GetRuleAsync(NumberingRuleKeys.Customer);
        rule.Prefix.Should().Be("KH");
        rule.SeqDigits.Should().Be(3);
        rule.BuildPrefix(new DateTime(2026, 12, 21)).Should().Be("KH");
        rule.FormatSample(new DateTime(2026, 12, 21), 5).Should().Be("KH005");
    }

    [Fact]
    public async Task SaveAsync_日期格式为空_前缀日期分隔符强制清空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.SaveAsync(Request(NumberingRuleKeys.Equipment, "EQ",
            dateFormat: "", prefixDateSep: "-", seqSep: "-", seqDigits: 4));

        dto.DateFormat.Should().Be("");
        dto.PrefixDateSeparator.Should().Be("");
        dto.SampleText.Should().Be("EQ-0001");

        var rule = await svc.GetRuleAsync(NumberingRuleKeys.Equipment);
        rule.BuildPrefix(new DateTime(2026, 12, 21)).Should().Be("EQ-");
    }

    [Fact]
    public async Task SaveAsync_日期格式yy_按2位计算最坏长度()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var dto = await svc.SaveAsync(Request(NumberingRuleKeys.Supplier, "SU",
            dateFormat: "yy", seqDigits: 2));

        dto.DateFormat.Should().Be("yy");
        dto.SampleText.Should().MatchRegex(@"^SU\d{2}01$");

        var rule = await svc.GetRuleAsync(NumberingRuleKeys.Supplier);
        rule.BuildPrefix(new DateTime(2026, 12, 21)).Should().Be("SU26");

        // 统一列宽上限 20：前缀 12 位 + yy(2) + 流水 6 = 20 刚好通过
        var ok = await svc.SaveAsync(Request(NumberingRuleKeys.Supplier, new string('A', 12),
            dateFormat: "yy", seqDigits: 6));
        ok.SampleText.Should().MatchRegex(@"^A{12}\d{2}000001$");

        // 流水加到 7 位 → 最坏长度 21 > 20，拒绝（若 yy 未计 2 位则 19 不会超限）
        var act = async () => await svc.SaveAsync(Request(NumberingRuleKeys.Supplier, new string('A', 12),
            dateFormat: "yy", seqDigits: 7));
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*列宽上限*");
    }

    [Theory]
    [InlineData("!", "yyMMdd", "", "-", 3)]          // 前缀含非法字符
    [InlineData("AB-CD", "yyMMdd", "", "-", 3)]      // 前缀含分隔符
    [InlineData("CG", "MM", "", "-", 3)]             // 日期格式不在白名单
    [InlineData("CG", "yyMMdd", ":", "-", 3)]        // 前缀日期分隔符不在白名单
    [InlineData("CG", "yyMMdd", "", ":", 3)]         // 流水分隔符不在白名单
    [InlineData("CG", "yyMMdd", "", "-", 0)]         // 位数过小
    [InlineData("CG", "yyMMdd", "", "-", 10)]        // 位数过大
    public async Task SaveAsync_非法配置_抛业务异常(string prefix, string dateFormat,
        string prefixDateSep, string seqSep, int seqDigits)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(Request(NumberingRuleKeys.PurchaseOrder, prefix,
            dateFormat, prefixDateSep, seqSep, seqDigits));

        await act.Should().ThrowAsync<BusinessException>();
        (await ctx.NumberingRuleConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_拼装最大长度超过列宽上限_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 统一列宽上限 20：前缀 20 位 + 流水 1 位 = 21 > 20
        var act = async () => await svc.SaveAsync(Request(NumberingRuleKeys.Supplier,
            new string('A', 20), seqDigits: 1));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*列宽上限*");
    }

    [Fact]
    public async Task SaveAsync_备注超长_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(Request(NumberingRuleKeys.Customer, "KH",
            seqDigits: 4, remark: new string('备', 201)));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*备注*200*");
        (await ctx.NumberingRuleConfigs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_未知规则键_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = async () => await svc.SaveAsync(Request("NotExists", "XX"));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*未知的编号规则*");
    }

    [Fact]
    public async Task GetRuleAsync_库内脏值_逐项回落默认()
    {
        var ctx = CreateDbContext();
        ctx.NumberingRuleConfigs.Add(new NumberingRuleConfig
        {
            RuleKey = NumberingRuleKeys.PurchaseOrder,
            DisplayName = "采购订单",
            Prefix = "!",
            DateFormat = "MM",
            PrefixDateSeparator = ":",
            SeqSeparator = "?",
            SeqDigits = 0,
            DisplayOrder = 1,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        var def = NumberingRuleKeys.GetDefault(NumberingRuleKeys.PurchaseOrder);

        var rule = await svc.GetRuleAsync(NumberingRuleKeys.PurchaseOrder);

        rule.Prefix.Should().Be(def.Prefix);
        rule.DateFormat.Should().Be(def.DateFormat);
        rule.PrefixDateSeparator.Should().Be(def.PrefixDateSeparator);
        rule.SeqSeparator.Should().Be(def.SeqSeparator);
        rule.SeqDigits.Should().Be(def.SeqDigits);
    }

    [Fact]
    public async Task GetRuleAsync_无行_回落默认规则()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var rule = await svc.GetRuleAsync(NumberingRuleKeys.Certificate);

        rule.Should().BeEquivalentTo(NumberingRuleKeys.GetDefault(NumberingRuleKeys.Certificate));
    }

    [Fact]
    public async Task Defaults_17条默认规则_全部通过保存校验且键唯一()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        NumberingRuleKeys.Defaults.Should().HaveCount(17);
        NumberingRuleKeys.Defaults.Select(d => d.RuleKey).Should().OnlyHaveUniqueItems();

        foreach (var d in NumberingRuleKeys.Defaults)
        {
            var dto = await svc.SaveAsync(Request(d.RuleKey, d.Prefix, d.DateFormat,
                d.PrefixDateSeparator, d.SeqSeparator, d.SeqDigits, d.Remark));
            dto.RuleKey.Should().Be(d.RuleKey);
            dto.SampleText.Should().NotBeNullOrEmpty();
        }

        (await ctx.NumberingRuleConfigs.CountAsync()).Should().Be(17);
    }
}
