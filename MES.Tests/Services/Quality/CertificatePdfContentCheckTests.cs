using System.IO.Compression;
using System.Text.RegularExpressions;
using FluentAssertions;
using MES.Core.Constants;
using MES.Data.Entities.Quality;
using MES.Services.Printing;
using MES.Tests.Tests;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services.Quality;

/// <summary>
/// 质量证明书多页 PDF 回归守卫：验证「基本信息组每页均重复」。
/// QuestPDF 对所有文本（含 ASCII）使用字形索引（非 Unicode），无法直接匹配文本内容，
/// 故用「按页统计文本对象 Tj 数量」代理验证——若基本信息组每页重复，两页内容结构对称
/// （差异仅数据行数：第 1 页 4 行 / 第 2 页 1 行+3 空行），第 2 页 Tj 应与第 1 页相近。
/// 实测依据（2026-08-18 对照验证）：旧版「仅第一页有基本信息」第 2 页 Tj=331 / 第 1 页 534（0.620）；
/// 新版「每页有基本信息」第 2 页 Tj=357 / 第 1 页 534（0.669），差 26 ≈ 基本信息组文本对象数。
/// </summary>
public class CertificatePdfContentCheckTests : TestBase
{
    static CertificatePdfContentCheckTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private static int Find(byte[] data, byte[] pattern, int from)
    {
        for (int i = from; i <= data.Length - pattern.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    private static string? TryInflate(byte[] block)
    {
        try
        {
            using var ms = new MemoryStream(block);
            using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
            using var reader = new StreamReader(zlib);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>按 /Contents 引用定位每个物理页的内容流并解压（返回 页号 → 内容文本）</summary>
    private static List<string> ExtractPageContentStreams(byte[] pdfBytes)
    {
        var ascii = System.Text.Encoding.ASCII.GetString(pdfBytes);
        var streamStart = System.Text.Encoding.ASCII.GetBytes("stream");
        var streamEnd = System.Text.Encoding.ASCII.GetBytes("endstream");

        var refs = Regex.Matches(ascii, @"/Contents (\d+) 0 R")
            .Select(m => int.Parse(m.Groups[1].Value))
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        var pages = new List<string>();
        foreach (var r in refs)
        {
            var marker = System.Text.Encoding.ASCII.GetBytes($"{r} 0 obj");
            int objStart = Find(pdfBytes, marker, 0);
            if (objStart < 0) continue;
            int s = Find(pdfBytes, streamStart, objStart);
            if (s < 0) continue;
            int contentStart = s + streamStart.Length;
            if (pdfBytes[contentStart] == '\r') contentStart++;
            if (contentStart < pdfBytes.Length && pdfBytes[contentStart] == '\n') contentStart++;
            int e = Find(pdfBytes, streamEnd, contentStart);
            if (e < 0) continue;
            var content = TryInflate(pdfBytes[contentStart..e]);
            if (content != null) pages.Add(content);
        }
        return pages;
    }

    private static Certificate BuildCert(int itemCount)
    {
        var cert = new Certificate
        {
            CertificateNo = "SO20240714001-REG",
            IssueDate = DateTime.UtcNow,
            CustomerName = "某某石化装备有限公司",
            ProductStandard = "GB/T 14976-2012",
            ProductName = "不锈钢无缝钢管",
            DeliveryStatus = "SolutionAnnealedAndPickled",
            Remark = "多页回归：基本信息组每页均重复",
            Items = Enumerable.Range(1, itemCount).Select(i => new CertificateItem
            {
                SeqNo = i,
                ProductionBatchNo = $"BATCH-{i}",
                HeatNo = $"HEAT-{i}",
                SteelGrade = "304",
                Specification = "219×8",
                Quantity = 10 + i,
                Meters = 120m + i,
                Weight = 500m + i,
                InspPMI = "合格",
                InspVisual = "合格",
                InspDimension = "合格",
                InspEndoscopy = "合格",
                InspHydro = "合格",
                InspUnderwaterPneumatic = "合格",
                InspEddyCurrent = "合格",
                InspUltrasonic = "合格",
                InspPortDye = "合格"
            }).ToList()
        };
        return cert;
    }

    [Fact]
    public void MultipagePdfBasicInfoRepeatsOnEveryPage()
    {
        // 5 子项 → 每页 4 行 → 2 页；每页均应含基本信息组（两页 Tj 数相近）
        var pdfBytes = CertificatePrintHelper.GeneratePdf(
            new List<Certificate> { BuildCert(5) },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var pages = ExtractPageContentStreams(pdfBytes);
        pages.Count.Should().Be(2, "5 子项按每页 4 行应拆为 2 页");

        var tjCounts = pages.Select(p => Regex.Matches(p, @"Tj|TJ").Count).ToList();
        // 旧版（仅第一页有基本信息）：第 2 页 / 第 1 页 = 331/534 ≈ 0.620；
        // 新版（每页有基本信息）：357/534 ≈ 0.669 → 阈值取 0.64，低于则说明第二页缺少基本信息组文本
        tjCounts[0].Should().BeGreaterThan(0);
        (tjCounts[1] / (double)tjCounts[0]).Should().BeGreaterThan(0.64,
            $"基本信息组每页重复 → 第二页 Tj 应与第一页相近；实际两页 Tj 数 {string.Join(" / ", tjCounts)}");
    }

    /// <summary>与真库一致的新默认打印配置（迁移 SeedCertificatePrintFooterStatement2AndTableFontDefaults 之后的值）</summary>
    private static Dictionary<string, string> BuildDbLikeSettings() => new(StringComparer.OrdinalIgnoreCase)
    {
        [CertificatePrintKeys.CompanyName] = "XXX市XXX不锈钢管有限公司",
        [CertificatePrintKeys.CompanyNameEn] = "XXX XXX Stainless Steel Pipe Co.,Ltd",
        [CertificatePrintKeys.CompanyAddress] = "地址：XXX市XXXXXX路 12 号",
        [CertificatePrintKeys.CompanyAddressEn] = "Add：XXXXXXXX",
        [CertificatePrintKeys.CompanyContact] = "电话/Tel: 86-111-1111111111",
        [CertificatePrintKeys.HeaderTitle] = "产品质量证明书",
        [CertificatePrintKeys.HeaderTitleEn] = "PRODUCT QUALITY CERTIFICATE",
        [CertificatePrintKeys.FooterStatement] = "1. 特此证明，我所生产的材料已按照规范要求和产品标准等级要求进行了检验和试验，结果合格。We hereby certify that the materials produced have been inspected and tested in accordance with the association's regulations and standard grade requirements, and the results are satisfactory.",
        [CertificatePrintKeys.FooterStatement2] = "2. 本“产品质量证明书”须盖有“产品质量专用章”有效，除非有本公司的书面批准，否则证书不允许复制。This \"Product Quality Certificate\" shall be issued with a \"Product Quality Seal\" valid, the certificate is not allowed to be reproduced unless approved in writing by the Company.",
        [CertificatePrintKeys.FooterRemark] = "备注Note：",
        [CertificatePrintKeys.SealText] = "质量检验专用章",
        [CertificatePrintKeys.SealTextEn] = "QUALITY INSPECTION SEAL",
        [CertificatePrintKeys.SignerText] = "签发人：________________",
        [CertificatePrintKeys.SignerTextEn] = "Signatory: ________________",
        [CertificatePrintKeys.PageFontFamily] = "SimSun",
        [CertificatePrintKeys.PageFontSize] = "12",
        [CertificatePrintKeys.ContentFontFamily] = "FangSong",
        [CertificatePrintKeys.HeaderFontFamily] = "SimSun",
        [CertificatePrintKeys.HeaderFontSize] = "18",
        [CertificatePrintKeys.HeaderCompanyNameFontSize] = "14",
        [CertificatePrintKeys.HeaderCompanyNameEnFontSize] = "9",
        [CertificatePrintKeys.HeaderAddressFontSize] = "8",
        [CertificatePrintKeys.HeaderAddressEnFontSize] = "8",
        [CertificatePrintKeys.HeaderContactFontSize] = "8",
        [CertificatePrintKeys.HeaderTitleEnFontSize] = "13",
        [CertificatePrintKeys.BasicInfoLabelFontSize] = "7",
        [CertificatePrintKeys.BasicInfoValueFontSize] = "9",
        [CertificatePrintKeys.SectionTitleFontSize] = "9",
        [CertificatePrintKeys.MaterialTableFontSize] = "8.5",
        [CertificatePrintKeys.ChemistryTableFontSize] = "6.5",
        [CertificatePrintKeys.InspectionTableFontSize] = "5.5",
        [CertificatePrintKeys.TableHeaderFontSizeDelta] = "0.5",
        [CertificatePrintKeys.SectionSpacing] = "5",
        [CertificatePrintKeys.FooterStatementFontSize] = "8",
        [CertificatePrintKeys.FooterTextFontSize] = "8",
    };

    [Fact]
    public void 页眉左栏公司名称可用宽_容纳13字16pt公司名不换行()
    {
        // 2026-12-23：真库公司名称「常州市神能金属制品有限公司」13 字 × 字号 16pt = 208pt；
        // 页眉左栏（Logo 后）可用文本宽须 ≥ 208pt（原左栏权重 1.6 仅约 196.7pt，公司名称被迫换行成两行）
        CertificatePrintHelper.HeaderCompanyTextWidth.Should().BeGreaterThanOrEqualTo(13 * 16f);
    }

    [Fact]
    public void 页眉长公司名与16pt标题_生成PDF不抛布局异常()
    {
        var settings = BuildDbLikeSettings();
        settings[CertificatePrintKeys.CompanyName] = "常州市神能金属制品有限公司";
        settings[CertificatePrintKeys.HeaderCompanyNameFontSize] = "16";
        settings[CertificatePrintKeys.HeaderFontSize] = "16";
        settings[CertificatePrintKeys.HeaderTitleEnFontSize] = "12";

        var pdfBytes = CertificatePrintHelper.GeneratePdf(
            new List<Certificate> { BuildCert(4) },
            settings);

        pdfBytes.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void FourItemsWithDbLikeSettingsFitsOnePage()
    {
        // 回归：真库默认字号（Material 8.5 / Chem 6.5 / Insp 5.5 / BasicInfoLabel 7）+ 两条页脚说明
        // + 检验检测「合格 OK」同行显示 → 4 个数据行应恰好 1 页
        var pdfBytes = CertificatePrintHelper.GeneratePdf(
            new List<Certificate> { BuildCert(4) },
            BuildDbLikeSettings());

        var pages = ExtractPageContentStreams(pdfBytes);
        pages.Count.Should().Be(1, "4 个数据行按默认配置应放得下 1 页");
    }

    [Fact]
    public void FiveItemsWithDbLikeSettingsNeedsTwoPages()
    {
        // 边界：超过 4 行后按每页 4 行分页 → 2 页
        var pdfBytes = CertificatePrintHelper.GeneratePdf(
            new List<Certificate> { BuildCert(5) },
            BuildDbLikeSettings());

        var pages = ExtractPageContentStreams(pdfBytes);
        pages.Count.Should().Be(2, "5 个数据行应拆为 2 页");
    }
}
