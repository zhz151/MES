using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.Constants;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 「原料需求」矩阵单元格下钻弹窗（2026-09-17）：点击「完善用料 / 执行用料 / 成购」行的数值格 →
/// 该格对应工单清单（字段集 = 工单用料页同名字段）。
/// ⚠️ 数据由调用方（**报表总览 Tab3 待投原料矩阵**；工单用料页矩阵是「联动筛选列表」而非弹窗）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染、无加载态
///    （与 <see cref="OrderCellOrdersDialog"/> 同范式）。
/// ⚠️ 打印走当前 DOM（getElementHtml 取本表 outerHTML）→ 不重新请求；故内容必须是单张原生 HTML 表格。
/// ⚠️ 呈现方式 = **按业务员分组 + 组内按交货日期升序**；重量数值一律取整显示（不带小数位）。
/// ⚠️ 2026-09-17 修正：删除「待投料量」列，按 <see cref="Kind"/> 决定关键量列（见 <see cref="PendingMaterialDialogKind"/>），
///    标题栏与组标题的吨位取**本档关键量**之和。
/// </summary>
public partial class PendingMaterialOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题，如「原料需求 · 完善用料」）</summary>
    [Parameter] public string Title { get; set; } = "工单清单";

    /// <summary>口径副标题（如「A+急（100单加急）」）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格对应的工单清单（调用方预取，与格内「N 工单」同源同口径）</summary>
    [Parameter] public List<PendingMaterialOrderDto> Items { get; set; } = new();

    /// <summary>本弹窗的列形态（决定关键量列与吨位口径；由调用方按「行键 + 是否成购」解析）</summary>
    [Parameter] public PendingMaterialDialogKind Kind { get; set; } = PendingMaterialDialogKind.Improve;

    /// <summary>
    /// 「在途量」类数值点击回调（参数 = 工单号）：宿主弹「在途明细」卡片（同工单用料页列表）。
    /// ⚠️ 本组件不注入 <see cref="IDialogService"/>（与 <see cref="OrderCellOrdersDialog"/> 同范式），由宿主承接。
    /// </summary>
    [Parameter] public EventCallback<string> OnViewInTransit { get; set; }

    /// <summary>
    /// 「工单号」数值点击回调（参数 = 该行工单）：宿主弹「工单进度树」（原弹窗保留、进度树叠在上层）。
    /// ⚠️ 同 <see cref="OnViewInTransit"/> 范式：本组件不注入对话框服务，由宿主承接。
    /// </summary>
    [Parameter] public EventCallback<PendingMaterialOrderDto> OnViewProgressTree { get; set; }

    /// <summary>业务员分组（组标题行 + 组内工单），OnParametersSet 重建</summary>
    private List<SalesmanGroup> _groups = new();

    private decimal TotalWeightKg => Items.Sum(r => r.TotalWeight);

    private int TotalQuantity => Items.Sum(r => r.TotalQuantity);

    /// <summary>本档关键量合计（kg）—— 组标题与标题栏的「吨」取该值之和</summary>
    private decimal TotalKeyWeightKg => Items.Sum(KeyWeightOf);

    /// <summary>是否渲染「分类用料占比」列（执行 5 阶段 / 成购 4 阶段有，完善档与质量补料档无）</summary>
    private bool HasProportionColumn => Kind is PendingMaterialDialogKind.ExecutePlanUnpurchased
        or PendingMaterialDialogKind.ExecutePlanOrderedPending
        or PendingMaterialDialogKind.ExecutePlanArrivedPendingOut
        or PendingMaterialDialogKind.ExecutePlanOutSelfUnopened
        or PendingMaterialDialogKind.ExecuteUnplanned
        or PendingMaterialDialogKind.PurchaseUnpurchased
        or PendingMaterialDialogKind.PurchaseOrderedPending
        or PendingMaterialDialogKind.PurchaseArrivedPendingOut
        or PendingMaterialDialogKind.PurchaseOutSelfUnopened;

    /// <summary>
    /// 是否渲染「现用料计划」列 —— 仅**质量补料**形态不渲染
    /// （用户 2026-09-17 指定其字段集为 工单号 / 交货日期 / 交货状态 / 工厂牌号 / 规格 / 长度状态 /
    ///  总支数 / 总重量 / 执行阶段 / 紧急性 / 理论补料量，不含「现用料计划」）。
    /// </summary>
    private bool ShowMaterialPlanColumn => Kind != PendingMaterialDialogKind.QualityReplenish;

    /// <summary>
    /// 关键量列（单列）：完善用料 = 理论补料量（原「理论缺少量」列已于 2026-12-19 删除，与工单用料页待投料矩阵同口径）；
    /// 执行/成购 = 各阶段量列。
    /// ⚠️「未购量」列取 DTO 的**原料侧**未购量（2026-09-17 修正，剔除了成品档）——与待投料矩阵格同口径；
    ///    成购四阶段另由「成品未购量 / 已购未至 / 已至在库 / 已出库未开卡」单列各自表达，互不重复。
    /// </summary>
    private List<MetricColumn> MetricColumns => Kind switch
    {
        PendingMaterialDialogKind.Improve =>
        [
            new("理论补料量(kg)", r => r.TheoryReplenishWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.ExecutePlanUnpurchased =>
        [
            new("计划料未购(kg)", r => r.PlanUnpurchasedWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.ExecutePlanOrderedPending =>
        [
            new("计划料已购未至(kg)", r => r.PlanOrderedPendingWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.ExecutePlanArrivedPendingOut =>
        [
            new("计划料已至在库(kg)", r => r.PlanArrivedPendingOutWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.ExecutePlanOutSelfUnopened =>
        [
            new("计划料已出库未开卡(kg)", r => r.PlanOutSelfUnopenedWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.ExecuteUnplanned =>
        [
            new("非计划料(kg)", r => r.UnplannedWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.PurchaseUnpurchased =>
        [
            new("成品未购量(kg)", r => r.FinishUnpurchasedWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.PurchaseOrderedPending =>
        [
            new("成品已购未至(kg)", r => r.FinishOrderedPendingWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.PurchaseArrivedPendingOut =>
        [
            new("成品已至在库(kg)", r => r.FinishArrivedPendingOutWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.PurchaseOutSelfUnopened =>
        [
            new("成品已出库未开卡(kg)", r => r.FinishOutSelfUnopenedWeight, Clickable: false),
        ],
        PendingMaterialDialogKind.QualityReplenish =>
        [
            new("理论补料量(kg)", r => r.TheoryReplenishWeight, Clickable: false),
        ],
        _ =>
        [
            new("理论补料量(kg)", r => r.TheoryReplenishWeight, Clickable: false),
        ],
    };

    /// <summary>表格总列数（11 常显基础列 + 可选「现用料计划」列 + 可选占比列 + 关键量列 + 理论投料截止）</summary>
    private int ColumnCount => (ShowMaterialPlanColumn ? 12 : 11)
        + (HasProportionColumn ? 1 : 0) + MetricColumns.Count + 1;

    protected override void OnParametersSet()
    {
        _groups = (Items ?? new List<PendingMaterialOrderDto>())
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Salesman) ? "（未指定业务员）" : r.Salesman.Trim())
            .Select(g => new SalesmanGroup
            {
                Salesman = g.Key,
                // 组内按**交货日期升序**（用户 2026-09-17 指定，仿造「当前负荷」弹窗的组内日期升序）；
                // 同日期按工单号 Ordinal 稳定排序（与服务端投影排序一致）
                Rows = g.OrderBy(r => r.DeliveryDate)
                        .ThenBy(r => r.WorkOrderNo, StringComparer.Ordinal)
                        .ToList(),
                // ⚠️ 组吨位取**本档关键量**（与矩阵格同源口径，2026-09-17 用户决策），不是工单总重
                KeyWeightKg = g.Sum(KeyWeightOf),
            })
            // 组间：工单数多者在前，同数按业务员名序（与 OrderCellOrdersDialog 同口径）
            .OrderByDescending(g => g.Rows.Count)
            .ThenBy(g => g.Salesman, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 本档关键量（吨位口径）—— 与矩阵同格同源：
    /// 完善用料 = 理论补料量（CalcRoughPending）；执行 5 阶段 = 各自阶段量；
    /// 成购四阶段 = 未购 / 已购未至 / 已至在库 / 已出库未开卡 各自量；质量补料 = 理论补料量。
    /// </summary>
    private decimal KeyWeightOf(PendingMaterialOrderDto r) => Kind switch
    {
        PendingMaterialDialogKind.Improve => r.TheoryReplenishWeight,
        PendingMaterialDialogKind.ExecutePlanUnpurchased => r.PlanUnpurchasedWeight,
        PendingMaterialDialogKind.ExecutePlanOrderedPending => r.PlanOrderedPendingWeight,
        PendingMaterialDialogKind.ExecutePlanArrivedPendingOut => r.PlanArrivedPendingOutWeight,
        PendingMaterialDialogKind.ExecutePlanOutSelfUnopened => r.PlanOutSelfUnopenedWeight,
        PendingMaterialDialogKind.ExecuteUnplanned => r.UnplannedWeight,
        PendingMaterialDialogKind.PurchaseUnpurchased => r.FinishUnpurchasedWeight,
        PendingMaterialDialogKind.PurchaseOrderedPending => r.FinishOrderedPendingWeight,
        PendingMaterialDialogKind.PurchaseArrivedPendingOut => r.FinishArrivedPendingOutWeight,
        PendingMaterialDialogKind.PurchaseOutSelfUnopened => r.FinishOutSelfUnopenedWeight,
        PendingMaterialDialogKind.QualityReplenish => r.TheoryReplenishWeight,
        _ => r.TheoryReplenishWeight,
    };

    /// <summary>「在途量」数值点击 → 交宿主弹「在途明细」（本组件不自持对话框服务）</summary>
    private Task OnInTransitClickAsync(string workOrderNo)
        => OnViewInTransit.HasDelegate ? OnViewInTransit.InvokeAsync(workOrderNo) : Task.CompletedTask;

    /// <summary>工单号是否可点（宿主接了回调且该行有源订单号）</summary>
    private bool CanViewProgressTree(PendingMaterialOrderDto r)
        => OnViewProgressTree.HasDelegate && !string.IsNullOrWhiteSpace(r.SalesOrderNo);

    /// <summary>「工单号」数值点击 → 交宿主弹「工单进度树」（本组件不自持对话框服务）</summary>
    private Task OnProgressTreeClickAsync(PendingMaterialOrderDto r)
        => CanViewProgressTree(r) ? OnViewProgressTree.InvokeAsync(r) : Task.CompletedTask;

    private async Task PrintAsync()
    {
        try
        {
            // ⚠️ id 挂在 table 自身（外层 div 无 id）→ 必须用 getElementHtml 取该元素本体；
            //    getTableHtml 是「取容器内第一张表」，对 table 自身调用会因表内无嵌套表而恒返回空串
            var html = await JS.InvokeAsync<string>("getElementHtml", "#pending-material-orders-table");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    private static string FormatDate(DateTime? d) => d?.ToString("yyyy-MM-dd") ?? "-";

    /// <summary>
    /// 紧急性中文（与订单列表页同源出口：字典配置优先 → UrgencyLevelKeys 兜底）。
    /// ⚠️ 在页面侧（前端）解析而非 DTO 计算属性——字典 OverrideMap 由前端 MainLayout 注入，服务端序列化时不可靠。
    /// </summary>
    private static string FormatUrgency(string? urgencyKey)
        => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, urgencyKey) ?? "-";

    /// <summary>重量显示取整、不带小数位（用户 2026-09-17 指定）</summary>
    private static string FormatWeight(decimal weightKg)
        => Math.Round(weightKg, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>kg → 吨，保留 1 位（与矩阵格「N 工单 / X.X吨」同格式）</summary>
    private static string FormatTons(decimal weightKg) => $"{weightKg / 1000m:F1}吨";

    /// <summary>关键量列定义（标签 + 取值 + 是否可点）</summary>
    private sealed record MetricColumn(string Label, Func<PendingMaterialOrderDto, decimal> Value, bool Clickable);

    /// <summary>业务员分组（组标题 + 组内工单）</summary>
    private sealed class SalesmanGroup
    {
        public string Salesman { get; init; } = "";
        public List<PendingMaterialOrderDto> Rows { get; init; } = new();

        /// <summary>组内本档关键量合计（kg）</summary>
        public decimal KeyWeightKg { get; init; }
    }
}
