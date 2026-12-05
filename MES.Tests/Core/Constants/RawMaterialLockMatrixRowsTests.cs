using FluentAssertions;
using MES.Blazor.Shared;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 「原料需求」矩阵行定义测试（2026-12 用户决策改版：完善用料/质量补料各单行 + 执行用料 5 阶段 +
/// 成购（外购成品）对齐原料侧四档流转拆 4 行）。
/// 单一出口 = <see cref="RawMaterialLockMatrixRows"/>，两个矩阵按子集渲染、弹窗形态由
/// <see cref="PendingMaterialDialogKindExtensions.Resolve"/> 解析 —— 行键改名/增删时本文件先红。
/// </summary>
public class RawMaterialLockMatrixRowsTests
{
    [Fact]
    public void SplitRows_全行集11行_行序固定()
    {
        RawMaterialLockMatrixRows.SplitRows.Should().HaveCount(11);
        RawMaterialLockMatrixRows.SplitRows.Should().ContainInOrder(
            // 待投料 7 行：完善用料 → 执行 5 阶段 → 质量补料
            RawMaterialLockRemarkKeys.ImprovePlan,
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened,
            RawMaterialLockMatrixRows.ExecutePlanUnplanned,
            RawMaterialLockRemarkKeys.QualityReplenish,
            // 成购 4 行：未购 → 已购未至 → 已至在库 → 已出库未开卡
            RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened);
    }

    [Fact]
    public void 两个矩阵子集_待投料7行_成购4行()
    {
        RawMaterialLockMatrixRows.PendingRows.Should().HaveCount(7);
        RawMaterialLockMatrixRows.PendingRows.Should().Equal(
            RawMaterialLockRemarkKeys.ImprovePlan,
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened,
            RawMaterialLockMatrixRows.ExecutePlanUnplanned,
            RawMaterialLockRemarkKeys.QualityReplenish);

        RawMaterialLockMatrixRows.PurchaseRows.Should().HaveCount(4);
        RawMaterialLockMatrixRows.PurchaseRows.Should().ContainInOrder(
            RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened);

        // 两子集均为全行集的子集（前端按下标取值，漏项会 IndexOf 返 -1）
        RawMaterialLockMatrixRows.PendingRows.Should().BeSubsetOf(RawMaterialLockMatrixRows.SplitRows);
        RawMaterialLockMatrixRows.PurchaseRows.Should().BeSubsetOf(RawMaterialLockMatrixRows.SplitRows);
        // 待投料与成购两组行键互不重叠
        RawMaterialLockMatrixRows.PendingRows.Should().NotIntersectWith(RawMaterialLockMatrixRows.PurchaseRows);
    }

    [Fact]
    public void Sequence_拆行取11行_非拆行取基础3行()
    {
        RawMaterialLockMatrixRows.Sequence(true).Should().Equal(RawMaterialLockMatrixRows.SplitRows);
        RawMaterialLockMatrixRows.Sequence(false).Should().Equal(RawMaterialLockRemarkKeys.All);
    }

    [Fact]
    public void IsExecuteStageKey_五阶段键命中_其余不命中()
    {
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased).Should().BeTrue();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending).Should().BeTrue();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut).Should().BeTrue();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened).Should().BeTrue();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanUnplanned).Should().BeTrue();

        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockRemarkKeys.ImprovePlan).Should().BeFalse();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased).Should().BeFalse();
        RawMaterialLockMatrixRows.IsExecuteStageKey(RawMaterialLockRemarkKeys.QualityReplenish).Should().BeFalse();
        RawMaterialLockMatrixRows.IsExecuteStageKey(null).Should().BeFalse();
    }

    [Fact]
    public void IsFinishStageKey_成购四阶段键命中_其余不命中()
    {
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased).Should().BeTrue();
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending).Should().BeTrue();
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut).Should().BeTrue();
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened).Should().BeTrue();

        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockRemarkKeys.ImprovePlan).Should().BeFalse();
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased).Should().BeFalse();
        RawMaterialLockMatrixRows.IsFinishStageKey(RawMaterialLockRemarkKeys.QualityReplenish).Should().BeFalse();
        RawMaterialLockMatrixRows.IsFinishStageKey(null).Should().BeFalse();
    }

    [Fact]
    public void ToRemarkKey_拆行伪键回落所属档_其余原样()
    {
        // 执行 5 阶段伪键 → 执行用料
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanUnplanned)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);

        // 成购四伪键 → 执行用料
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened)
            .Should().Be(RawMaterialLockRemarkKeys.ExecutePlan);

        // 真实备注键原样
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockRemarkKeys.ImprovePlan)
            .Should().Be(RawMaterialLockRemarkKeys.ImprovePlan);
        RawMaterialLockMatrixRows.ToRemarkKey(RawMaterialLockRemarkKeys.QualityReplenish)
            .Should().Be(RawMaterialLockRemarkKeys.QualityReplenish);
    }

    [Fact]
    public void ToLabel_后缀拼接_未知键回落备注明文()
    {
        var improve = RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.ImprovePlan);
        var execute = RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan);

        // 执行 5 阶段后缀
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased)
            .Should().Be(execute + "·计划料未购");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending)
            .Should().Be(execute + "·计划料已购未至");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut)
            .Should().Be(execute + "·计划料已至在库");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened)
            .Should().Be(execute + "·计划料已出库未开卡");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanUnplanned)
            .Should().Be(execute + "·非计划料");

        // 成购四行后缀（对齐原料侧四档流转）
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased)
            .Should().Be(execute + "·未购");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending)
            .Should().Be(execute + "·已购未至");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut)
            .Should().Be(execute + "·已至在库");
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened)
            .Should().Be(execute + "·已出库未开卡");

        // 真实备注键 = 备注明文本身
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockRemarkKeys.ImprovePlan).Should().Be(improve);
        RawMaterialLockMatrixRows.ToLabel(RawMaterialLockRemarkKeys.QualityReplenish)
            .Should().Be(RawMaterialLockMatrixRows.RemarkLabel(RawMaterialLockRemarkKeys.QualityReplenish));
    }

    [Fact]
    public void 弹窗形态解析_行键两矩阵映射正确()
    {
        // 完善用料单行 → Improve（与 purchaseOnly 无关）
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockRemarkKeys.ImprovePlan, false)
            .Should().Be(PendingMaterialDialogKind.Improve);

        // 执行 5 阶段 → 各自形态
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, false)
            .Should().Be(PendingMaterialDialogKind.ExecutePlanUnpurchased);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending, false)
            .Should().Be(PendingMaterialDialogKind.ExecutePlanOrderedPending);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut, false)
            .Should().Be(PendingMaterialDialogKind.ExecutePlanArrivedPendingOut);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened, false)
            .Should().Be(PendingMaterialDialogKind.ExecutePlanOutSelfUnopened);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanUnplanned, false)
            .Should().Be(PendingMaterialDialogKind.ExecuteUnplanned);

        // 成购四行：成品口径形态（与 purchaseOnly 无关）
        foreach (var purchaseOnly in new[] { false, true })
        {
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.PurchaseUnpurchased);
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.PurchaseOrderedPending);
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.PurchaseArrivedPendingOut);
            PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened, purchaseOnly)
                .Should().Be(PendingMaterialDialogKind.PurchaseOutSelfUnopened);
        }

        // 质量补料：真实备注键 → 专属形态
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockRemarkKeys.QualityReplenish, false)
            .Should().Be(PendingMaterialDialogKind.QualityReplenish);
        PendingMaterialDialogKindExtensions.Resolve(RawMaterialLockRemarkKeys.QualityReplenish, true)
            .Should().Be(PendingMaterialDialogKind.QualityReplenish);

        // 待投料 7 行形态互不串位（完善 + 5 阶段 + 质量补料 = 7 个不同形态）
        RawMaterialLockMatrixRows.PendingRows
            .Select(k => PendingMaterialDialogKindExtensions.Resolve(k, false))
            .Should().OnlyHaveUniqueItems();
        // 成购 4 行形态互不串位（4 个不同成品形态）
        RawMaterialLockMatrixRows.PurchaseRows
            .Select(k => PendingMaterialDialogKindExtensions.Resolve(k, true))
            .Should().OnlyHaveUniqueItems();
    }
}
