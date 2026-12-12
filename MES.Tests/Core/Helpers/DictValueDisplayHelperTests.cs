using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 字典显示辅助测试：OverrideMap 配置优先 → Keys 常量兜底 → 原样返回。
/// OverrideMap 为进程级静态状态，每个用例 finally 复位。
/// </summary>
public class DictValueDisplayHelperTests
{
    [Fact]
    public void GetText_无覆盖_Keys兜底中文()
    {
        DictValueDisplayHelper.OverrideMap = null;
        DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "RoughTube").Should().Be("荒管");
        DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, "Urgent").Should().Be(UrgencyLevelKeys.ToChinese("Urgent"));
        DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, null).Should().BeNull();
        DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "").Should().BeNull();
    }

    [Fact]
    public void GetText_无覆盖_未知值原样返回()
    {
        DictValueDisplayHelper.OverrideMap = null;
        DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "NewKey").Should().Be("NewKey");
    }

    [Fact]
    public void GetText_Ncr责任类别_无覆盖_Keys兜底中文()
    {
        DictValueDisplayHelper.OverrideMap = null;
        DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, "ProductionInternal").Should().Be("生产-厂内");
        DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, "MaterialSurplus").Should().Be("原料-余库料");
        DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, "NcrRC_1").Should().Be("NcrRC_1"); // 新加值原样
        DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, null).Should().BeNull();
    }

    [Fact]
    public void GetText_覆盖优先_未覆盖兜底()
    {
        try
        {
            DictValueDisplayHelper.OverrideMap = new Dictionary<string, Dictionary<string, string>>
            {
                [DictValueDefaults.ProductStatus] = new()
                {
                    ["RoughTube"] = "荒管（新）"
                }
            };

            DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "RoughTube").Should().Be("荒管（新）");
            DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "InProgress").Should().Be("在制");
        }
        finally
        {
            DictValueDisplayHelper.OverrideMap = null;
        }
    }

    [Fact]
    public void GetText_原锁类型_无覆盖_Keys兜底中文()
    {
        DictValueDisplayHelper.OverrideMap = null;
        DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, "QualityReplenish").Should().Be("质量补料");
        DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, "ImprovePlan").Should().Be("完善用料");
        DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, null).Should().BeNull();
    }

    [Fact]
    public void GetText_入库来源_无覆盖_Keys兜底中文()
    {
        DictValueDisplayHelper.OverrideMap = null;
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.Purchase).Should().Be("外购");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.Subcontract).Should().Be("委外穿孔");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.SubcontractManufacturing).Should().Be("委外制成品");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.ProductionInbound).Should().Be("生产");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.InspectionInbound).Should().Be("检验");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, InboundSourceKeys.Other).Should().Be("其它");
        DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, null).Should().BeNull();
    }

    [Fact]
    public void InboundSourceKeys_固定七类_免检转入排最后()
    {
        InboundSourceKeys.All.Should().HaveCount(7);
        InboundSourceKeys.All.Should().Equal(
            InboundSourceKeys.Purchase,
            InboundSourceKeys.Subcontract,
            InboundSourceKeys.SubcontractManufacturing,
            InboundSourceKeys.ProductionInbound,
            InboundSourceKeys.InspectionInbound,
            InboundSourceKeys.Other,
            InboundSourceKeys.ExemptTransferIn);
        InboundSourceKeys.All[^1].Should().Be(InboundSourceKeys.ExemptTransferIn);
        InboundSourceKeys.ToKey("其它").Should().Be(InboundSourceKeys.Other);
        InboundSourceKeys.ToKey("委外穿孔").Should().Be(InboundSourceKeys.Subcontract);
        InboundSourceKeys.ToKey("委外制成品").Should().Be(InboundSourceKeys.SubcontractManufacturing);
        InboundSourceKeys.ToKey("免检转入").Should().Be(InboundSourceKeys.ExemptTransferIn);
    }

    [Fact]
    public void DictKeys_不含工段生产模式_防配置页双入口()
    {
        // 工段/生产模式由专门配置表管理，不得在配置页下拉暴露（否则恢复默认会注入死行）
        DictValueDefaults.DictKeys.Should().NotContain(DictValueDefaults.SectionKey);
        DictValueDefaults.DictKeys.Should().NotContain(DictValueDefaults.ProcessKey);
        // 新增 2 字典必须可配置
        DictValueDefaults.DictKeys.Should().Contain(DictValueDefaults.RawMaterialLockRemarkKey);
        DictValueDefaults.DictKeys.Should().Contain(DictValueDefaults.NcrResponsibilityKey);
        DictValueDefaults.DictKeys.Should().Contain(DictValueDefaults.InboundSourceKey);
    }

    [Fact]
    public void GetText_覆盖含新加值()
    {
        try
        {
            DictValueDisplayHelper.OverrideMap = new Dictionary<string, Dictionary<string, string>>
            {
                [DictValueDefaults.ProductStatus] = new()
                {
                    ["NewValue"] = "新产类"
                }
            };

            DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, "NewValue").Should().Be("新产类");
        }
        finally
        {
            DictValueDisplayHelper.OverrideMap = null;
        }
    }
}
