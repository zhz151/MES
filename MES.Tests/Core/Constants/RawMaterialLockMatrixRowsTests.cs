using FluentAssertions;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Tests;

/// <summary>
/// 「原料需求」矩阵行定义测试（2026-09-17 用户决策：完善档拆 未完整 / 已计划 / 部分采购、执行档拆 未购 / 在途）。
/// 单一出口 = <see cref="RawMaterialLockMatrixRows"/>，两个矩阵按子集渲染、弹窗形态由
/// <see cref="PendingMaterialDialogKindExtensions.Resolve"/> 解析 —— 行键改名/增删时本文件先红。
/// </summary>
public class RawMaterialLockMatrixRowsTests
{
    [Fact]
    public void SplitRows_全行集7行_行序固定()
    {
        RawMaterialLockMatrixRows.SplitRows.Should().HaveCount(7);
        RawMaterialLockMatrixRows.SplitRows.Should().ContainInOrder(
            RawMaterialLockMatrixRows.ImprovePlanIncomplete,
            RawMaterialLockMatrixRows.ImprovePlanPlanned,
            RawMaterialLockMatrixRows.ImprovePlanPartialPurchase,
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanInTransit,
            RawMaterialLockRemarkKeys.QualityReplenish,
            RawMaterialLockRemarkKeys.ExecuteRework);
    }

    [Fact]
    public void 两个矩阵子集_待投料6行无部分采购_成购4行部分采购居首()
    {
        // 待投料矩阵：不含「部分采购」（该行只表达外购成品，待投料格恒 0）
        RawMaterialLockMatrixRows.PendingRows.Should().HaveCount(6);
        RawMaterialLockMatrixRows.PendingRows.Should().NotContain(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase);

        // 成购矩阵：部分采购居首 → 已计划 → 执行·未购 → 执行·在途
        RawMaterialLockMatrixRows.PurchaseRows.Should().ContainInOrder(
            RawMaterialLockMatrixRows.ImprovePlanPartialPurchase,
            RawMaterialLockMatrixRows.ImprovePlanPlanned,
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanInTransit);

        // 两子集均为全行集的子集（前端按下标取值，漏项会 IndexOf 返 -1）
        RawMaterialLockMatrixRows.PendingRows.Should().BeSubsetOf(RawMaterialLockMatrixRows.SplitRows);
        RawMaterialLockMatrixRows.PurchaseRows.Should().BeSubsetOf(RawMaterialLockMatrixRows.SplitRows);
    }

    [Fact]
    public void Sequence_拆行取7行_非拆行取基础4行()
    {
        RawMaterialLockMatrixRows.Sequence(true).Should().Equal(RawMaterialLockMatrixRows.SplitRows);
        RawMaterialLockMatrixRows.Sequence(false).Should().Equal(RawMaterialLockRemarkKeys.All);
    }

    [Fact]
    public void ToRemarkKey_拆行伪键回落所属档_其余原样()
    {
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ImprovePlanIncomplete)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ImprovePlanPlanned)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanUnpurchased)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanInTransit)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockRemarkKeys.QualityReplenish)
            .Should().Be(RawMaterialLockRemarkKeys.QualityReplenish);
    }

    [Fact]
    public void ToPlanStatuses_完善档三行互斥且并集等于四档全量()
    {
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanIncomplete)
            .Should().BeEquivalentTo(new[] { MaterialPlanStatus.NotPlanned, MaterialPlanStatus.Partial });
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanPlanned)
            .Should().BeEquivalentTo(new[] { MaterialPlanStatus.Satisfied, MaterialPlanStatus.Excess });
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase)
            .Should().BeEquivalentTo(new[] { MaterialPlanStatus.Partial });

        // 未完整 ∪ 已计划 = 四档全量；「部分采购」是未完整中「部分」子档的成购视角（不参与并集拆分）
        var incomplete = RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanIncomplete)!;
        var planned = RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanPlanned)!;
        incomplete.Should().NotIntersectWith(planned);
        incomplete.Concat(planned).Should().BeEquivalentTo(Enum.GetValues<MaterialPlanStatus>());
        // 「部分采购」⊆ 「未完整」
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase)!
            .Should().BeSubsetOf(incomplete);

        // 基础行键保持拆行前语义（= 未完整）；执行档两伪键 = 不限
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockRemarkKeys.ImprovePlan).Should().Equal(incomplete);
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ExecutePlanUnpurchased).Should().BeNull();
        RawMaterialLockMatrixRows.ToPlanStatuses(RawMaterialLockMatrixRows.ExecutePlanInTransit).Should().BeNull();
    }

    [Fact]
    public void ToLabel_后缀拼接_未知键回落备注明文()
    {
        var improve = RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.ImprovePlan);
        var execute = RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan);

        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ImprovePlanIncomplete)
            .Should().Be(improve + "·未完整");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ImprovePlanPlanned)
            .Should().Be(improve + "·已计划");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase)
            .Should().Be(improve + "·部分采购");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanUnpurchased)
            .Should().Be(execute + "·未购");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanInTransit)
            .Should().Be(execute + "·在途");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockRemarkKeys.QualityReplenish)
            .Should().Be(RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.QualityReplenish));
    }

    [Fact]
    public void ResolveRowKey_拆行时完善档归一未完整_其余原样()
    {
        // 完善档（未计划 / 部分 / 满足 / 超量）在拆行模式下 1:1 归「未完整」；满足/超量由服务层按量改落「已计划」
        RawMaterialLockMatrixRows.ResolveRowKey(RawMaterialLockRemarkKeys.ImprovePlan, true)
            .Should().Be(RawMaterialLockMatrixRows.ImprovePlanIncomplete);
        // 非拆行模式保持真实备注 Key
        RawMaterialLockMatrixRows.ResolveRowKey(RawMaterialLockRemarkKeys.ImprovePlan, false)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        // 执行档 / 其他档在两种模式下均原样
        RawMaterialLockMatrixRows.ResolveRowKey(RawMaterialLockRemarkKeys.ExecutePlan, true)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ResolveRowKey(RawMaterialLockRemarkKeys.QualityReplenish, true)
            .Should().Be(RawMaterialLockRemarkKeys.QualityReplenish);
        // 未知备注不入矩阵
        RawMaterialLockMatrixRows.ResolveRowKey(null, true).Should().BeNull();
        RawMaterialLockMatrixRows.ResolveRowKey("不存在的备注", true).Should().BeNull();
    }

    [Fact]
    public void 弹窗形态解析_七行键两矩阵全覆盖且与行集一致()
    {
        // 完善档三行：共同「完善·已计划」形态（用户拍板：成购不另设形态）
        foreach (var purchaseOnly in new[] { false, true })
        {
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ImprovePlanPlanned, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.ImprovePlanned);
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ImprovePlanPartialPurchase, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.ImprovePlanned);
        }
        // 未完整 → 「完善·未完整」
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ImprovePlanIncomplete, false)
            .Should().Be(PendingMaterialDialogKind.ImproveIncomplete);

        // 执行档两行按矩阵分流
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanUnpurchased, false)
            .Should().Be(PendingMaterialDialogKind.ExecuteUnpurchased);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanInTransit, false)
            .Should().Be(PendingMaterialDialogKind.ExecuteInTransit);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanUnpurchased, true)
            .Should().Be(PendingMaterialDialogKind.PurchaseUnpurchased);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanInTransit, true)
            .Should().Be(PendingMaterialDialogKind.PurchaseInTransit);

        // 质量补料：真实备注键 → 专属形态（11 列固定字段集，末列「理论补料量」）
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockRemarkKeys.QualityReplenish, false)
            .Should().Be(PendingMaterialDialogKind.QualityReplenish);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockRemarkKeys.QualityReplenish, true)
            .Should().Be(PendingMaterialDialogKind.QualityReplenish);   // 成购矩阵不渲染该行，形态与 purchaseOnly 无关

        // ⚠️ 生产返整补足行**不开放下钻**（前端 IsPendingCellClickable 白名单不含它）
        //    → 其行键走兜底形态属预期，不在本断言范围；此处只锁定五个可点行的形态互不串位
        var clickablePendingRows = new[]
        {
            RawMaterialLockMatrixRows.ImprovePlanIncomplete,
            RawMaterialLockMatrixRows.ImprovePlanPlanned,
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanInTransit,
            RawMaterialLockRemarkKeys.QualityReplenish,
        };
        clickablePendingRows.Select(k => PendingMaterialDialogKindExtensions.Resolve(k, false))
            .Should().OnlyHaveUniqueItems();
    }
}
