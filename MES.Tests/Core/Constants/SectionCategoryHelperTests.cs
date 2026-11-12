using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 工段归属分类（真源 = 「结构-工段」备注栏）护栏。
/// 生产记录只列 1生产/2生产备用，检验记录只列 3检验/4检验备用，5包装入库两边都不列。
/// </summary>
public class SectionCategoryHelperTests
{
    [Theory]
    [InlineData("1生产", SectionCategoryHelper.Production)]
    [InlineData("2生产备用", SectionCategoryHelper.ProductionSpare)]
    [InlineData("3检验", SectionCategoryHelper.Inspection)]
    [InlineData("4检验备用", SectionCategoryHelper.InspectionSpare)]
    [InlineData("5包装入库", SectionCategoryHelper.PackingWarehouse)]
    [InlineData("  3检验  ", SectionCategoryHelper.Inspection)]
    public void GetCategory_按备注首字符解析五类分类(string remark, string expected)
    {
        SectionCategoryHelper.GetCategory(remark).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("未分类")]
    public void GetCategory_空或无法识别_返回null(string? remark)
    {
        SectionCategoryHelper.GetCategory(remark).Should().BeNull();
    }

    [Theory]
    [InlineData("检验", SectionCategoryHelper.Inspection)]
    [InlineData("检验备用", SectionCategoryHelper.InspectionSpare)]
    [InlineData("生产", SectionCategoryHelper.Production)]
    [InlineData("生产备用", SectionCategoryHelper.ProductionSpare)]
    [InlineData("包装入库", SectionCategoryHelper.PackingWarehouse)]
    public void GetCategory_无分类数字时按关键字兜底(string remark, string expected)
    {
        SectionCategoryHelper.GetCategory(remark).Should().Be(expected);
    }

    [Theory]
    [InlineData(SectionKeys.ColdRolling, "1生产")]
    [InlineData(SectionKeys.Extra1, "2生产备用")]
    public void IsProductionSection_只认生产与生产备用(string key, string remark)
    {
        SectionCategoryHelper.IsProductionSection(key, remark).Should().BeTrue();
    }

    [Theory]
    [InlineData(SectionKeys.PMIInspection, "3检验")]
    [InlineData(SectionKeys.Inspection, "3检验")]
    [InlineData(SectionKeys.InspectionSpare1, "4检验备用")]
    [InlineData(SectionKeys.Packing, "5包装入库")]
    [InlineData(SectionKeys.Warehouse, "5包装入库")]
    public void IsProductionSection_检验与包装入库一律排除(string key, string remark)
    {
        SectionCategoryHelper.IsProductionSection(key, remark).Should().BeFalse();
    }

    [Theory]
    [InlineData(SectionKeys.Endoscopy, "3检验")]
    [InlineData(SectionKeys.InspectionSpare2, "4检验备用")]
    public void IsInspectionSection_只认检验与检验备用(string key, string remark)
    {
        SectionCategoryHelper.IsInspectionSection(key, remark).Should().BeTrue();
    }

    [Theory]
    [InlineData(SectionKeys.ColdRolling, "1生产")]
    [InlineData(SectionKeys.Packing, "5包装入库")]
    [InlineData(SectionKeys.Warehouse, "5包装入库")]
    public void IsInspectionSection_生产与包装入库一律排除(string key, string remark)
    {
        SectionCategoryHelper.IsInspectionSection(key, remark).Should().BeFalse();
    }

    [Theory]
    [InlineData(SectionKeys.ColdRolling, true)]
    [InlineData(SectionKeys.OtherDeformation, true)]
    [InlineData(SectionKeys.PMIInspection, false)]
    [InlineData(SectionKeys.InspectionSpare1, false)]
    [InlineData(SectionKeys.Packing, false)]
    [InlineData(SectionKeys.Warehouse, false)]
    public void IsProductionSection_备注为空时按Key兜底(string key, bool expected)
    {
        SectionCategoryHelper.IsProductionSection(key, null).Should().Be(expected);
    }

    [Theory]
    [InlineData(SectionKeys.PMIInspection, true)]
    [InlineData(SectionKeys.Inspection, true)]
    [InlineData(SectionKeys.InspectionSpare1, true)]
    [InlineData(SectionKeys.InspectionSpare2, true)]
    [InlineData(SectionKeys.ColdRolling, false)]
    [InlineData(SectionKeys.Packing, false)]
    public void IsInspectionSection_备注为空时按Key兜底(string key, bool expected)
    {
        SectionCategoryHelper.IsInspectionSection(key, null).Should().Be(expected);
    }

    [Fact]
    public void 备注与Key冲突时_以备注为准()
    {
        // 真源 = 备注：即便 Key 是检验项，备注改成「1生产」就归生产
        SectionCategoryHelper.IsProductionSection(SectionKeys.PMIInspection, "1生产").Should().BeTrue();
        // 反向同理：生产工段被标成「3检验」即归检验
        SectionCategoryHelper.IsInspectionSection(SectionKeys.ColdRolling, "3检验").Should().BeTrue();
    }
}
