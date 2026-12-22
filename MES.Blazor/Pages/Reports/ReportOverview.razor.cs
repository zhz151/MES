using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Blazored.LocalStorage;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Helpers;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MudBlazor;

namespace MES.Blazor.Pages.Reports;

/// <summary>
/// 报表系统总览页（6 Tab 聚合各上下文已有汇总数据，懒加载，Tab6 仓库报表嵌入现有组件）
/// </summary>
public partial class ReportOverview
{
    /// <summary>手机壳（MobileLayout）下传标记：手机端隐藏模糊搜索框 / 日期搜索 / 显示行数</summary>
    [CascadingParameter(Name = "IsMobile")] private bool IsMobile { get; set; }

    [Inject] private OrderService OrderService { get; set; } = null!;
    /// <summary>「生产投料产出-工单数」下钻卡片内「查看进度树」用（api/order/progress 已为仅需登录）</summary>
    [Inject] private OrderProgressService OrderProgressSvc { get; set; } = null!;
    [Inject] private PurchaseOrderService PurchaseService { get; set; } = null!;
    [Inject] private SubcontractOrderService SubcontractService { get; set; } = null!;
    /// <summary>委外制成品页（未完成实时 + 月度）同源服务</summary>
    [Inject] private SubcontractFinishedOrderService SubcontractFinishedSvc { get; set; } = null!;
    [Inject] private RawMaterialLockPlanAndExecutionService RawMaterialLockPlanService { get; set; } = null!;
    /// <summary>Tab2 原料需求下钻弹窗内点「在途量」→ 在途明细卡片（与工单用料页同端点）</summary>
    [Inject] private WorkOrderService WorkOrderService { get; set; } = null!;
    /// <summary>生产量汇总（近日/月度）：核心域，不走计划排程端点</summary>
    [Inject] private ProductionSummaryService ProductionSummarySvc { get; set; } = null!;
    [Inject] private SectionOutsourceService SectionOutsourceSvc { get; set; } = null!;
    [Inject] private QualityInspectionRecordService FinalInspectionSvc { get; set; } = null!;
    [Inject] private NcrService NcrSvc { get; set; } = null!;
    [Inject] private ISnackbar Snackbar { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ILocalStorageService LocalStorage { get; set; } = null!;

    // 三张「往来数据」表（客户/供应商/委外单位）：直接调源上下文列表同款分页端点取整表
    [Inject] private CustomerService CustomerSvc { get; set; } = null!;
    [Inject] private SupplierService SupplierSvc { get; set; } = null!;
    [Inject] private OutsourceVendorService OutsourceVendorSvc { get; set; } = null!;

    // ========== 懒加载状态 ==========

    private int _activeIndex;
    private readonly bool[] _loaded = new bool[6];
    private readonly bool[] _loading = new bool[6];
    private readonly bool[] _failed = new bool[6];
    private readonly string[] _errorMessages = new string[6];

    /// <summary>嵌入组件（Tab6 仓库报表）重建键，页面级刷新时 +1 强制重新实例化自动加载</summary>
    private int _refreshKey;

    protected override async Task OnInitializedAsync()
    {
        await LoadCollapsedCardsAsync();
        await LoadAmountTogglesAsync();
        _activeIndex = 0;
        await ActivateTabAsync(0);
    }

    // ========== 汇总卡折叠状态（localStorage 持久化） ==========
    // 方案B（业务总况/物料执行/生产执行/质量管理）：默认折叠「月度/历史」类低频卡，核心实时卡展开
    // 业务总况（2026-09-14）：全卡可折叠（客户往来/生产投料产出属历史类默认折叠，订单接单出库及现库存 / 当前负荷 为实时卡默认展开）
    // 业务总况（2026-09-16 拆分）：原「订单接单·出库及现负荷汇总」拆为「订单接单·出库及现库存」(report:inout-summary) + 「当前负荷」(report:current-load)，两卡各一个打印按钮
    // 原料需求 为单区域大表 Tab（非多卡），不参与折叠
    // 仓库报表 为嵌入组件 Tab，无可打印汇总卡，不参与折叠
    // 三张「往来数据」卡（2026-09-10 批二十二）：低频查看、默认折叠，展开默认显 10 行 + 行数切换

    /// <summary>卡折叠状态字典：key=卡片标识 → true=折叠；未记录时取默认折叠集</summary>
    private readonly Dictionary<string, bool> _cardCollapsed = new(StringComparer.OrdinalIgnoreCase);
    private const string CollapsedStorageKey = "reportoverview_card_collapsed";

    /// <summary>默认折叠的卡（首次进入/未持久化时的展示策略）</summary>
    private static readonly HashSet<string> DefaultCollapsedCards = new(StringComparer.OrdinalIgnoreCase)
    {
        // 三张「往来数据」卡（批二十二）：默认折叠，展开显 10 行
        "report:throughput",        // 生产投料产出（2026-09-14）：月度趋势/历史类，默认折叠
        "report:customer-trade",
        "report:supplier-trade",
        "report:outsource-trade",
        // 物料执行（方案B：月度历史卡默认折叠；委外制成品未完成实时卡默认展开）
        "material:semi-monthly",
        "material:finished-monthly",
        "material:piercing-monthly",
        "material:finished-order-monthly",
        // 生产执行（方案B：2 张月度历史卡默认折叠）
        "production:monthly-production",
        "production:monthly-outsource",
        // 质量管理（方案B：2 张月度历史卡默认折叠）
        "quality:monthly-inspection",
        "quality:ncr-monthly",
    };

    private async Task LoadCollapsedCardsAsync()
    {
        try
        {
            var saved = await LocalStorage.GetItemAsync<Dictionary<string, bool>>(CollapsedStorageKey);
            if (saved != null)
                foreach (var kv in saved)
                    _cardCollapsed[kv.Key] = kv.Value;
        }
        catch { /* 无持久化记录时使用默认折叠集 */ }
    }

    private bool IsCardCollapsed(string key)
        => _cardCollapsed.TryGetValue(key, out var c) ? c : DefaultCollapsedCards.Contains(key);

    private async Task ToggleCardAsync(string key)
    {
        _cardCollapsed[key] = !IsCardCollapsed(key);
        try { await LocalStorage.SetItemAsync(CollapsedStorageKey, _cardCollapsed); }
        catch { /* 持久化失败不影响本次交互 */ }
        StateHasChanged();
    }

    // ========== 金额显示开关（2026-09-16：业务总况两卡 + 三张往来数据卡各自独立） ==========
    // 默认隐藏金额：单元格由 z单/x吨/y万 收敛为 z单/x吨；金额需与打印同口径 → 打印取当前 DOM，先点「显示金额」再打印
    private const string AmountInOutStorageKey = "reportoverview_show_amount_inout";
    private const string AmountLoadStorageKey = "reportoverview_show_amount_load";
    private const string AmountCustomerTradeStorageKey = "reportoverview_show_amount_customer_trade";
    private const string AmountSupplierTradeStorageKey = "reportoverview_show_amount_supplier_trade";
    private const string AmountOutsourceTradeStorageKey = "reportoverview_show_amount_outsource_trade";

    /// <summary>金额开关所属卡片（各卡独立持久化；往来三卡仅报表页有开关，源列表页恒显金额）</summary>
    private enum AmountCard { InOut, Load, CustomerTrade, SupplierTrade, OutsourceTrade }

    /// <summary>卡A「订单接单·出库及现库存」是否显示金额成分（含汇总列），默认隐藏</summary>
    private bool _showAmountInOut;

    /// <summary>卡B「当前负荷」是否显示金额成分（含两张交期预估小表），默认隐藏</summary>
    private bool _showAmountLoad;

    /// <summary>「客户往来数据」是否显示金额成分（含合计行），默认隐藏</summary>
    private bool _showAmountCustomerTrade;

    /// <summary>「供应商往来数据」是否显示金额成分（含合计行），默认隐藏</summary>
    private bool _showAmountSupplierTrade;

    /// <summary>「委外单位往来数据」是否显示金额成分（含合计行），默认隐藏</summary>
    private bool _showAmountOutsourceTrade;

    private static string AmountStorageKey(AmountCard card) => card switch
    {
        AmountCard.InOut => AmountInOutStorageKey,
        AmountCard.Load => AmountLoadStorageKey,
        AmountCard.CustomerTrade => AmountCustomerTradeStorageKey,
        AmountCard.SupplierTrade => AmountSupplierTradeStorageKey,
        _ => AmountOutsourceTradeStorageKey,
    };

    /// <summary>该卡当前是否显示金额成分（手机端恒不显示金额：2026-12-22 用户拍板）</summary>
    private bool ShowAmount(AmountCard card) => IsMobile ? false : card switch
    {
        AmountCard.InOut => _showAmountInOut,
        AmountCard.Load => _showAmountLoad,
        AmountCard.CustomerTrade => _showAmountCustomerTrade,
        AmountCard.SupplierTrade => _showAmountSupplierTrade,
        _ => _showAmountOutsourceTrade,
    };

    private void SetShowAmount(AmountCard card, bool value)
    {
        switch (card)
        {
            case AmountCard.InOut: _showAmountInOut = value; break;
            case AmountCard.Load: _showAmountLoad = value; break;
            case AmountCard.CustomerTrade: _showAmountCustomerTrade = value; break;
            case AmountCard.SupplierTrade: _showAmountSupplierTrade = value; break;
            default: _showAmountOutsourceTrade = value; break;
        }
    }

    private async Task LoadAmountTogglesAsync()
    {
        // 手机端不显示金额（亦无切换按钮）：不读 localStorage，恒保持默认 false（2026-12-22 用户拍板）
        if (IsMobile) return;
        foreach (var card in Enum.GetValues<AmountCard>())
        {
            try { SetShowAmount(card, await LocalStorage.GetItemAsync<bool?>(AmountStorageKey(card)) ?? false); }
            catch { /* 无持久化记录时默认隐藏金额 */ }
        }
    }

    private async Task ToggleAmountAsync(AmountCard card)
    {
        var next = !ShowAmount(card);
        SetShowAmount(card, next);
        try { await LocalStorage.SetItemAsync(AmountStorageKey(card), next); }
        catch { /* 持久化失败不影响本次交互 */ }
        StateHasChanged();
    }

    // ========== 业务总况单元格下钻（2026-09-16：点击数值格 → 该格对应订单清单弹窗） ==========
    // 口径由服务端按 OrderCellMetrics 同源反查；**数据在此处取好再开弹窗**（弹窗只渲染，无加载态）

    /// <summary>接单量（订单级）/ 出库量（工单级）单元格（month 1-12 为月份格，0 为「汇总」年度格）</summary>
    private Task ShowInOutCellAsync(string metric, int month)
    {
        if (_inOutSummary == null) return Task.CompletedTask;
        var label = metric == OrderCellMetrics.Outbound ? "出库量" : "接单量";
        var scope = month is >= 1 and <= 12 ? _inOutSummary.MonthLabels[month - 1] : $"{_inOutSummary.Year}年全年";
        // 2026-12-19：出库量改工单级口径 → 走工单清单弹窗；接单量仍为订单级
        return metric == OrderCellMetrics.Outbound
            ? ShowCellWorkOrdersAsync(metric, label, scope, _inOutSummary.Year, month)
            : ShowCellOrdersAsync(metric, label, scope, _inOutSummary.Year, month);
    }

    /// <summary>成品库存(工单完工)单元格（当前时点存量，工单级）</summary>
    private Task ShowStockCompletedAsync()
        => ShowCellWorkOrdersAsync(OrderCellMetrics.StockCompleted, "成品库存(工单完工)", "当前时点库存");

    /// <summary>成品库存(工单未完工)单元格（当前时点存量，工单级）</summary>
    private Task ShowStockUncompletedAsync()
        => ShowCellWorkOrdersAsync(OrderCellMetrics.StockUncompleted, "成品库存(工单未完工)", "当前时点库存");

    /// <summary>订单负荷量(实时)单元格（当前时点存量；集合 = 全部未完工订单，含尚无成品入库者）</summary>
    private Task ShowLoadCellAsync()
        => ShowCellOrdersAsync(OrderCellMetrics.Load, "订单负荷量(实时)", "当前时点存量");

    /// <summary>两张交期预估小表的桶格（tableId = complete/delay，回传桶日期边界与服务端筛选取数）</summary>
    private Task ShowEstimateBucketAsync(string tableId, int bucketIndex)
    {
        var table = _deliveryEstimate?.Tables.FirstOrDefault(t => t.Id == tableId);
        if (table == null || bucketIndex < 0 || bucketIndex >= table.Buckets.Count) return Task.CompletedTask;
        var bucket = table.Buckets[bucketIndex];
        var label = bucketIndex < table.BucketLabels.Count ? table.BucketLabels[bucketIndex] : "";
        return ShowCellOrdersAsync(OrderCellMetrics.Estimate, table.Name, label, 0, 0, tableId, bucket.DateFrom, bucket.DateTo);
    }

    /// <summary>
    /// 取数 → 开弹窗。⚠️ **先取数再 ShowAsync**：弹窗组件只负责渲染（无 async / 无加载圈）。
    /// 失败（无权限 / 网络 / 参数）走 Snackbar，不弹空窗。
    /// </summary>
    private async Task ShowCellOrdersAsync(string metric, string title, string scopeText, int year = 0, int month = 0,
        string? table = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var resp = await OrderService.GetInOutCellOrdersAsync(metric, year, month, table, dateFrom, dateTo);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取订单清单失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(OrderCellOrdersDialog.Title), title },
            { nameof(OrderCellOrdersDialog.ScopeText), scopeText },
            { nameof(OrderCellOrdersDialog.Items), resp.Data ?? new List<OrderCellOrderDto>() },
            // 排序维度随卡片（用户 2026-09-16 指定，均升序）：卡 A 按签订日期、卡 B 按交期截止
            { nameof(OrderCellOrdersDialog.SortByDeliveryEnd),
                metric is OrderCellMetrics.Load or OrderCellMetrics.Estimate },
            // 「订单号」旁进度树入口（2026-09-17）：与本页投料产出下钻共用同一回调 → 就地再弹一层、不跳页
            { nameof(OrderCellOrdersDialog.OnViewProgressTree),
                EventCallback.Factory.Create<string>(this, ShowOrderProgressTreeAsync) }
        };
        await DialogService.ShowAsync<OrderCellOrdersDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    /// <summary>
    /// 工单级单元格下钻（出库量 / 成品库存(工单完工) / 成品库存(工单未完工)）：取数 → 开弹窗。
    /// 首列「工单号」点击经回调就地开「工单进度树」（不设订单进度树图标，2026-12-19 用户指定）。
    /// </summary>
    private async Task ShowCellWorkOrdersAsync(string metric, string title, string scopeText, int year = 0, int month = 0)
    {
        var resp = await OrderService.GetInOutCellWorkOrdersAsync(metric, year, month);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取工单清单失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(OrderCellWorkOrdersDialog.Title), title },
            { nameof(OrderCellWorkOrdersDialog.ScopeText), scopeText },
            { nameof(OrderCellWorkOrdersDialog.Items), resp.Data ?? new List<OrderCellWorkOrderDto>() },
            { nameof(OrderCellWorkOrdersDialog.OnViewProgressTree),
                EventCallback.Factory.Create<(string SalesOrderNo, string WorkOrderNo)>(this, ShowWorkOrderProgressTreeAsync) }
        };
        await DialogService.ShowAsync<OrderCellWorkOrdersDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    /// <summary>工单清单弹窗内点「工单号」→ 就地弹该工单的进度树（原弹窗保留、进度树叠在上面）</summary>
    private Task ShowWorkOrderProgressTreeAsync((string SalesOrderNo, string WorkOrderNo) args)
        => OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressSvc, Snackbar, args.SalesOrderNo, args.WorkOrderNo);

    private void OnActivePanelIndexChanged(int index)
    {
        _activeIndex = index;
        _ = ActivateTabAsync(index);
    }

    private async Task ActivateTabAsync(int index)
    {
        if (index < 0 || index >= 6 || _loaded[index] || _loading[index]) return;
        _loading[index] = true;
        StateHasChanged();
        try
        {
            switch (index)
            {
                case 0: await LoadTab1Async(); break;
                case 1: await LoadTab3Async(); break;
                case 2: await LoadTab4Async(); break;
                case 3: await LoadTab5Async(); break;
                case 4: await LoadTab6Async(); break;
                // 5 仓库报表：嵌入组件激活时自加载，无需拉取
            }
            _loaded[index] = true;
        }
        catch (Exception ex)
        {
            _failed[index] = true;
            _errorMessages[index] = ErrorMessageHelper.ToChinese(ex);
        }
        finally
        {
            _loading[index] = false;
            StateHasChanged();
        }
    }

    /// <summary>页面级「全部刷新」：已加载的数据 Tab 重拉 + 嵌入组件重建</summary>
    private async Task RefreshAllAsync()
    {
        _refreshKey++;
        for (var i = 0; i < 6; i++)
        {
            if (_loaded[i] && i is not 5)
            {
                _loaded[i] = false;
                _failed[i] = false;
                await ActivateTabAsync(i);
            }
        }
    }

    // ========== Tab1 业务总况：订单接单·出库及现库存 / 当前负荷（同一次取数供两卡） ==========

    private OrderInOutSummaryDto? _inOutSummary;

    /// <summary>订单交期预估（两小表：订单(整单)完成预估 / 风险-已延期订单(整单)，z单/x吨/y万，订单级口径）；归属「当前负荷」卡</summary>
    private OrderDeliveryEstimateDto? _deliveryEstimate;

    private async Task LoadTab1Async()
    {
        var t1 = OrderService.GetInOutSummaryAsync(DateTime.Today.Year);
        var t2 = OrderService.GetDeliveryEstimateAsync();
        var t3 = LoadCustomerTradeAsync();
        var t4 = LoadThroughputAsync();
        await Task.WhenAll(t1, t2, t3, t4);

        var r1 = await t1;
        if (r1.Success && r1.Data != null)
            _inOutSummary = r1.Data;
        else
            throw new InvalidOperationException(r1.Message ?? "订单接单·出库及现负荷汇总获取失败");

        var r2 = await t2;
        if (r2.Success && r2.Data != null)
            _deliveryEstimate = r2.Data;
        // 交期预估加载失败不阻断主表：保留 null，页面显示「暂无数据」
    }

    // ========== Tab1 业务总况·客户往来数据（同源客户管理列表：整表一次性加载 + 身份列排序 + 搜索） ==========

    private List<CustomerProfileDto> _customerTradeRows = new();
    private string _customerTradeKeyword = "";
    private string? _customerTradeSortBy;   // null=原序；salesman / businesstype / customershortname
    private bool _customerTradeDesc;
    private int _customerTradeTake = 10;    // 显示行数：0=全部；默认 10
    private string _customerTradeSignFrom = "";   // 接单区间-开始（yyyy-MM-dd，空=不限）
    private string _customerTradeSignTo = "";     // 接单区间-结束（yyyy-MM-dd，闭区间含当天）
    private string _customerTradeShipFrom = "";   // 发货区间-开始（yyyy-MM-dd，空=不限）
    private string _customerTradeShipTo = "";     // 发货区间-结束（yyyy-MM-dd，闭区间含当天）
    // 点击筛选（2026-12-22）：业务员 / 业务类型显示名 / 客户简称，各自独立、AND 组合
    private string? _filterCustomerSalesman;
    private string? _filterCustomerBusinessType;
    private string? _filterCustomerShortName;

    /// <summary>
    /// 是否处于「接单区间」模式（任一端填写即生效）。生效时服务端把「本年接单」改按 <c>SalesOrder.SignDate</c> 落区间重算。
    /// </summary>
    private bool CustomerTradeSignRangeMode => !string.IsNullOrWhiteSpace(_customerTradeSignFrom) || !string.IsNullOrWhiteSpace(_customerTradeSignTo);

    /// <summary>
    /// 是否处于「发货区间」模式（任一端填写即生效）。生效时服务端把「本年已发货」改按 <c>OutboundRecord.OutboundDate</c> 落区间重算。
    /// </summary>
    private bool CustomerTradeShipRangeMode => !string.IsNullOrWhiteSpace(_customerTradeShipFrom) || !string.IsNullOrWhiteSpace(_customerTradeShipTo);

    /// <summary>任一时间区间生效（两个区间互相独立、可叠加）。生效时只显示「有数据」的客户行。</summary>
    private bool CustomerTradeAnyRangeMode => CustomerTradeSignRangeMode || CustomerTradeShipRangeMode;

    /// <summary>接单区间生效时唯一有意义的列（服务端口径已切换）。</summary>
    private static readonly string[] CustomerTradeSignColumns = ["YearOrder"];
    /// <summary>发货区间生效时唯一有意义的列（服务端口径已切换）。</summary>
    private static readonly string[] CustomerTradeShipColumns = ["ShippedDone", "ShippedOther"];

    /// <summary>
    /// 当前区间模式下「有数据」的列集合；返回 null 表示未启用任何区间（8 列全部正常展示、不筛行）。
    /// 未激活的列渲染为「—」防视觉污染——因为该列仍为自然年/存量的旧口径，与所选区间不同源。
    /// </summary>
    private HashSet<string>? CustomerTradeActiveColumns()
    {
        if (!CustomerTradeAnyRangeMode) return null;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (CustomerTradeSignRangeMode) set.UnionWith(CustomerTradeSignColumns);
        if (CustomerTradeShipRangeMode) set.UnionWith(CustomerTradeShipColumns);
        return set;
    }

    /// <summary>该统计列在当前区间模式下是否有数据（无区间模式时恒 true）</summary>
    private bool CustomerTradeColumnActive(string col)
        => CustomerTradeActiveColumns()?.Contains(col) ?? true;

    /// <summary>拉取客户档案全量（PageSize=5000 覆盖全量小档案，统计随 GetPagedAsync 回填；失败不阻断总览）</summary>
    private async Task LoadCustomerTradeAsync()
    {
        try
        {
            var r = await CustomerSvc.GetPagedAsync(new QueryParams
            {
                PageIndex = 1,
                PageSize = 5000,
                SignDateFrom = ParseTradeDate(_customerTradeSignFrom),
                SignDateTo = ParseTradeDate(_customerTradeSignTo),
                ShipDateFrom = ParseTradeDate(_customerTradeShipFrom),
                ShipDateTo = ParseTradeDate(_customerTradeShipTo)
            });
            _customerTradeRows = OkData(r)?.Items ?? new List<CustomerProfileDto>();
        }
        catch { _customerTradeRows = new List<CustomerProfileDto>(); }
        ResetFilterIfNoMatch(ref _filterCustomerSalesman, _customerTradeRows.Select(r => r.Salesman));
        ResetFilterIfNoMatch(ref _filterCustomerBusinessType, _customerTradeRows.Select(r => EnumHelper.GetDisplayName(r.BusinessType)));
        ResetFilterIfNoMatch(ref _filterCustomerShortName, _customerTradeRows.Select(r => r.CustomerShortName));
    }

    /// <summary>解析区间日期文本（yyyy-MM-dd；空或非法一律返回 null，该端不参与过滤）</summary>
    private static DateTime? ParseTradeDate(string text)
        => DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    /// <summary>接单区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年接单」口径）</summary>
    private async Task OnCustomerTradeSignChangedAsync()
    {
        await LoadCustomerTradeAsync();
        StateHasChanged();
    }

    /// <summary>发货区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年已发货」口径）</summary>
    private async Task OnCustomerTradeShipChangedAsync()
    {
        await LoadCustomerTradeAsync();
        StateHasChanged();
    }

    /// <summary>清空全部区间条件（接单 + 发货），回到完全现状口径</summary>
    private async Task ClearCustomerTradeRangeAsync()
    {
        _customerTradeSignFrom = _customerTradeSignTo = "";
        _customerTradeShipFrom = _customerTradeShipTo = "";
        await LoadCustomerTradeAsync();
        StateHasChanged();
    }

    /// <summary>表头动态文本：各自区间生效时对应列改称「区间接单 / 区间已发货」（口径已切换，防误导）</summary>
    private string CustomerTradeHeader(string col) => col switch
    {
        "YearOrder" => CustomerTradeSignRangeMode ? "区间接单" : "本年接单",
        "ShippedDone" => CustomerTradeShipRangeMode ? "区间已发货(整单)" : "本年已发货(整单)",
        "ShippedOther" => CustomerTradeShipRangeMode ? "区间已发货(非整单)" : "本年已发货(非整单)",
        _ => col
    };

    /// <summary>区间/累计模式下的空值占位（灰色破折号，避免与真实 0 混淆）</summary>
    private static readonly MarkupString CustomerTradeDash = new("<span style=\"color:#9e9e9e\">—</span>");

    /// <summary>
    /// 客户往来可见行：任一区间生效时先剔除「激活列全为 0」的客户行（防区间口径下满屏空行），
    /// 再做身份列关键字过滤（业务员/业务类型显示名/客户简称，空格拆多关键词 AND）
    /// + 业务员/业务类型/客户简称点击排序（中文按 Unicode，客户端小集够用）。
    /// </summary>
    private List<CustomerProfileDto> CustomerTradeVisible()
    {
        IEnumerable<CustomerProfileDto> q = _customerTradeRows;

        var active = CustomerTradeActiveColumns();
        if (active != null)
        {
            q = q.Where(r => active.Any(col =>
            {
                var v = CustomerTradeValues(r, col);
                return v.Count > 0 || v.Weight > 0m;
            }));
        }

        // 点击筛选（2026-12-22）：业务员 / 业务类型 / 客户简称，各自独立、AND 组合
        q = q.Where(MatchCustomerTradeFilter);

        if (!IsMobile && !string.IsNullOrWhiteSpace(_customerTradeKeyword))
            q = q.Where(r => OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, _customerTradeKeyword));
        if (_customerTradeSortBy != null)
        {
            var sel = CustomerTradeSortValue(_customerTradeSortBy);
            q = _customerTradeDesc
                ? q.OrderByDescending(sel, StringComparer.OrdinalIgnoreCase)
                : q.OrderBy(sel, StringComparer.OrdinalIgnoreCase);
        }
        return q.ToList();
    }

    /// <summary>身份列排序取值：业务类型取中文显示名（销售/加工），其余取原文</summary>
    private static Func<CustomerProfileDto, string> CustomerTradeSortValue(string sortBy) => sortBy switch
    {
        "businesstype" => r => EnumHelper.GetDisplayName(r.BusinessType),
        "customershortname" => r => r.CustomerShortName,
        _ => r => r.Salesman
    };

    /// <summary>客户往来显示行：过滤排序后按行数设置截取（0=全部；无翻页，显示前 N 条；手机端无「显示行数」→ 显示全部）</summary>
    private List<CustomerProfileDto> CustomerTradeShown()
    {
        var all = CustomerTradeVisible();
        var take = IsMobile ? 0 : _customerTradeTake;
        return take > 0 && all.Count > take
            ? all.Take(take).ToList()
            : all;
    }

    private void SortCustomerTrade(string col)
    {
        if (_customerTradeSortBy == col) _customerTradeDesc = !_customerTradeDesc;
        else { _customerTradeSortBy = col; _customerTradeDesc = false; }
    }

    /// <summary>排序指示类名：被排序列浅蓝背景+加粗（表头不再渲染 ▲/▼ 箭头文字）</summary>
    private string CustomerTradeSortedClass(string col)
        => _customerTradeSortBy == col ? " report-th-sorted" : "";

    /// <summary>客户往来统计格（z单/x吨[/y万] 三色取整；与客户管理列表口径一致，金额受本卡开关控制）。区间模式下未激活列置「—」。</summary>
    private MarkupString CustomerTradeCell(CustomerProfileDto r, string col)
    {
        if (!CustomerTradeColumnActive(col))
            return CustomerTradeDash;
        var v = CustomerTradeValues(r, col);
        return OrderOverviewFormatter.RenderTradeMarkup(v.Count, v.Weight, v.Amount, v.WithCount, _showAmountCustomerTrade);
    }

    /// <summary>单行 8 统计列取值（客户 8 列均含单数成分；与源列表页「客户管理」往来信息列表同源同口径）</summary>
    private static (bool WithCount, int Count, decimal Weight, decimal Amount) CustomerTradeValues(CustomerProfileDto r, string col) => col switch
    {
        "TotalOrder" => (true, r.TotalOrderCount, r.TotalOrderWeight, r.TotalOrderAmount),
        "YearOrder" => (true, r.YearOrderCount, r.YearOrderWeight, r.YearOrderAmount),
        "ShippedDone" => (true, r.ShippedCompletedCount, r.ShippedCompletedWeight, r.ShippedCompletedAmount),
        "ShippedOther" => (true, r.ShippedOtherCount, r.ShippedOtherWeight, r.ShippedOtherAmount),
        "StockDone" => (true, r.StockCompletedCount, r.StockCompletedWeight, r.StockCompletedAmount),
        "StockOther" => (true, r.StockOtherCount, r.StockOtherWeight, r.StockOtherAmount),
        "WipNone" => (true, r.WipNoneCount, r.WipNoneWeight, r.WipNoneAmount),
        "WipPartial" => (true, r.WipPartialCount, r.WipPartialWeight, r.WipPartialAmount),
        _ => (true, 0, 0m, 0m)
    };

    /// <summary>客户往来列合计（按当前显示行汇总，供卡内「合计」行）。区间模式下未激活列置「—」。</summary>
    private MarkupString CustomerTradeSummary(IEnumerable<CustomerProfileDto> rows, string col)
    {
        if (!CustomerTradeColumnActive(col))
            return CustomerTradeDash;
        var c = 0; decimal w = 0m, a = 0m;
        foreach (var r in rows)
        {
            var v = CustomerTradeValues(r, col);
            c += v.Count; w += v.Weight; a += v.Amount;
        }
        return OrderOverviewFormatter.RenderTradeMarkup(c, w, a, true, _showAmountCustomerTrade);
    }

    // ========== Tab1 业务总况·生产投料产出（2026-12 改版：对齐订单进度树简化口径；行=订单完成月） ==========

    /// <summary>生产投料产出（日期范围随 <see cref="_throughputDateFrom"/>/<see cref="_throughputDateTo"/> 切换）</summary>
    private OrderThroughputSummaryDto? _throughput;
    /// <summary>完成日期范围-起（yyyy-MM-dd；与止同时为空 = 默认最近 12 个月）</summary>
    private string _throughputDateFrom = string.Empty;
    /// <summary>完成日期范围-止（yyyy-MM-dd；含当天）</summary>
    private string _throughputDateTo = string.Empty;
    /// <summary>点击筛选：完成月（null=全部；2026-12-22）</summary>
    private string? _filterThroughputMonth;

    /// <summary>是否处于完成日期区间模式（任一端有值）</summary>
    private bool _throughputRangeMode =>
        !string.IsNullOrWhiteSpace(_throughputDateFrom) || !string.IsNullOrWhiteSpace(_throughputDateTo);

    /// <summary>加载生产投料产出（随 Tab1 一并加载 / 日期区间变更）；失败不阻断主表，保留 null 显示「暂无数据」</summary>
    private async Task LoadThroughputAsync()
    {
        try
        {
            var result = await OrderService.GetThroughputSummaryAsync(
                ParseThroughputDate(_throughputDateFrom), ParseThroughputDate(_throughputDateTo));
            if (result.Success && result.Data != null)
                _throughput = result.Data;
        }
        catch { /* 不阻断业务总况主表 */ }
        ResetFilterIfNoMatch(ref _filterThroughputMonth, _throughputRows.Select(r => r.Month));
    }

    /// <summary>应用完成日期区间（重新取数，服务端按「订单真实完成日落入区间」过滤）</summary>
    private async Task ApplyThroughputRangeAsync() => await LoadThroughputAsync();

    /// <summary>清除完成日期区间并回落到默认最近 12 个月</summary>
    private async Task ClearThroughputRangeAsync()
    {
        _throughputDateFrom = string.Empty;
        _throughputDateTo = string.Empty;
        await LoadThroughputAsync();
    }

    /// <summary>解析 yyyy-MM-dd 日期文本（空/非法返回 null，该端不参与过滤）</summary>
    private static DateTime? ParseThroughputDate(string text)
        => DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var d) ? d : null;

    /// <summary>服务端返回的月度行（日期过滤已在服务端完成）</summary>
    private List<OrderThroughputMonthDto> _throughputRows => _throughput?.Months ?? new List<OrderThroughputMonthDto>();

    /// <summary>重量显示：四舍五入取整（本报表口径，不用 DisplayHelper.FormatDecimalAsInt 的截断）</summary>
    private static string FormatThroughputWeight(decimal value)
        => Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>比率显示：0~1 转百分数一位小数；分母 ≤0（null）显示占位符</summary>
    private static string FormatThroughputRate(decimal? ratio)
        => ratio.HasValue ? (ratio.Value * 100m).ToString("0.0") + "%" : "—";

    // ========== Tab1 生产投料产出·「工单数」单元格下钻 ==========

    /// <summary>
    /// 点「工单数」格 → 弹该行口径内的工单平铺列表（点击工单号可查看所属订单进度树）。
    /// ⚠️ 先取后弹（弹窗只渲染）：默认模式传月度行键 month；区间模式整区间聚合为 1 行、由 dateFrom/dateTo 界定
    ///    （row.Month 此时是范围文本、仅供弹窗副标题展示，传 null 由服务端按日期取全部订单）。
    /// </summary>
    private async Task ShowThroughputOrdersAsync(OrderThroughputMonthDto row)
    {
        var resp = await OrderService.GetThroughputOrderDetailsAsync(
            _throughputRangeMode ? null : row.Month,
            ParseThroughputDate(_throughputDateFrom),
            ParseThroughputDate(_throughputDateTo));
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取生产投料产出明细失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(ThroughputOrdersDialog.Title), "生产投料产出明细" },
            { nameof(ThroughputOrdersDialog.PeriodText), row.Month },
            { nameof(ThroughputOrdersDialog.Items), resp.Data ?? new List<OrderThroughputOrderDto>() },
            { nameof(ThroughputOrdersDialog.OnViewProgressTree),
                EventCallback.Factory.Create<string>(this, ShowOrderProgressTreeAsync) }
        };
        await DialogService.ShowAsync<ThroughputOrdersDialog>("生产投料产出明细", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    /// <summary>下钻列表内「查看进度树」：取该订单进度树后**在报表页内就地弹窗**（不跳转订单进度页）</summary>
    private async Task ShowOrderProgressTreeAsync(string salesOrderNo)
    {
        var resp = await OrderProgressSvc.GetAsync(salesOrderNo);
        if (!resp.Success || resp.Data == null)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取订单进度树失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(OrderProgressTreeDialog.Tree), resp.Data }
        };
        await DialogService.ShowAsync<OrderProgressTreeDialog>("订单进度树", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    // ========== Tab2 原料需求：原锁待投料量汇总 ==========

    private RawMaterialLockPendingSummaryDto? _pendingSummary;

    /// <summary>
    /// 矩阵行 Key（与 MatrixRowLabels 同序）——报表 Tab2 用**拆行版 11 行**（2026-12 改版）
    /// （待投料 7 行 = 完善用料单行 + 执行用料 5 阶段 + 质量补料；成购 4 行 = 未购/已购未至/已至在库/已出库未开卡）；
    /// ⚠️ 原锁计划页仍为基础 3 行（工单用料计划总览页亦传 splitRows: true）。
    /// ⚠️ 行号 = 本数组下标，两个矩阵各自按行键**子集**渲染（见 <see cref="PendingMatrixRowIndices"/> /
    /// <see cref="PurchaseMatrixRowIndices"/>），**禁止硬编码下标**。
    /// </summary>
    private static readonly string[] _matrixRemarkKeys = RawMaterialLockMatrixRows.SplitRows;

    /// <summary>
    /// 待投料矩阵渲染的行号（7 行 = <see cref="RawMaterialLockMatrixRows.PendingRows"/> 的行号）。
    /// </summary>
    private static int[] PendingMatrixRowIndices
        => RawMaterialLockMatrixRows.PendingRows
            .Select(k => Array.IndexOf(_matrixRemarkKeys, k))
            .ToArray();

    /// <summary>矩阵列 Key（与 MatrixColumnLabels 同序；列排除 EPaused 暂停档）</summary>
    private static readonly string[] _matrixUrgencyKeys =
        UrgencyLevelKeys.All.Where(k => k != UrgencyLevelKeys.EPaused).ToArray();

    private async Task LoadTab3Async()
    {
        var result = await RawMaterialLockPlanService.GetPendingSummaryAsync(splitRows: true);
        if (result.Success && result.Data != null)
            _pendingSummary = result.Data;
        else
            throw new InvalidOperationException(result.Message ?? "待投料量汇总获取失败");
    }

    // ========== Tab2 原料需求单元格下钻（2026-09-17：点击格 → 该格工单清单弹窗） ==========
    // 2026-12 改版：待投料 7 行**全部可点**（完善用料 / 执行 5 阶段 / 质量补料）；
    // 成购矩阵 4 行（未购 / 已购未至 / 已至在库 / 已出库未开卡）按 purchaseOnly 口径可点。
    // ⚠️ 与服务端矩阵格同源（GetPendingOrderDetailsAsync）：待投料行排除「单一成品采购」、成购行包含。

    /// <summary>原料需求矩阵格是否可点（= 该行属待投料 7 行 = 完善用料 / 执行 5 阶段 / 质量补料，且格内有工单）。</summary>
    private static bool IsPendingCellClickable(int rowIndex, int count)
        => count > 0 && TryGetMatrixRowKey(rowIndex, out var rowKey)
           && RawMaterialLockMatrixRows.PendingRows.Contains(rowKey);

    /// <summary>待投料矩阵格点击（不可点格直接早退，避免满表挂空回调）</summary>
    private Task OnPendingCellClickAsync(int rowIndex, int columnIndex, int count)
        => IsPendingCellClickable(rowIndex, count) && TryGetMatrixRowKey(rowIndex, out var rowKey)
            ? ShowPendingOrdersAsync(rowKey, columnIndex, purchaseOnly: false)
            : Task.CompletedTask;

    /// <summary>成购矩阵（外购成品）格点击：成品 4 阶段行，口径走 purchaseOnly</summary>
    private Task OnPurchaseCellClickAsync(int rowIndex, int columnIndex, int purchaseCount)
        => purchaseCount > 0 && TryGetMatrixRowKey(rowIndex, out var rowKey)
            ? ShowPendingOrdersAsync(rowKey, columnIndex, purchaseOnly: true)
            : Task.CompletedTask;

    /// <summary>矩阵行号 → 行键（越界返回 false，防 <c>@for</c> 局部变量与数组错位）</summary>
    private static bool TryGetMatrixRowKey(int rowIndex, out string rowKey)
    {
        if (rowIndex >= 0 && rowIndex < _matrixRemarkKeys.Length)
        {
            rowKey = _matrixRemarkKeys[rowIndex];
            return true;
        }
        rowKey = "";
        return false;
    }

    private async Task ShowPendingOrdersAsync(string rowKey, int columnIndex, bool purchaseOnly)
    {
        if (columnIndex < 0 || columnIndex >= _matrixUrgencyKeys.Length) return;
        var urgencyKey = _matrixUrgencyKeys[columnIndex];
        // ⚠️ 走 RawMaterialLockMatrixRows.ToLabel 而非直接查字典：拆行伪键（ExecutePlan_FinishUnpurchased / ExecutePlan_PlanUnpurchased 等）
        //    在字典中无条目，直接用字典会落到 `?? remarkKey` 显示英文键
        var rowLabel = RawMaterialLockMatrixRows.ToLabel(rowKey);
        var urgencyLabel = DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, urgencyKey) ?? urgencyKey;
        var title = purchaseOnly ? $"成购（外购成品） · {rowLabel}" : $"原料需求 · {rowLabel}";

        var resp = await RawMaterialLockPlanService.GetPendingOrdersAsync(rowKey, urgencyKey, purchaseOnly);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取工单清单失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(PendingMaterialOrdersDialog.Title), title },
            { nameof(PendingMaterialOrdersDialog.ScopeText), urgencyLabel },
            { nameof(PendingMaterialOrdersDialog.Items), resp.Data ?? new List<PendingMaterialOrderDto>() },
            // 列形态（关键量列 + 吨位口径）由行键 × 成购 解析，页面不再自行判断
            { nameof(PendingMaterialOrdersDialog.Kind), PendingMaterialDialogKindExtensions.Resolve(rowKey) },
            // 「在途量」数值点击 → 弹在途明细（宿主承接，本弹窗不注入对话框服务）
            { nameof(PendingMaterialOrdersDialog.OnViewInTransit),
                EventCallback.Factory.Create<string>(this, ShowInTransitDetailsAsync) },
            // 「工单号」数值点击 → 弹工单进度树（原弹窗保留、进度树叠在上层；与在购/在穿孔下钻同范式）
            { nameof(PendingMaterialOrdersDialog.OnViewProgressTree),
                EventCallback.Factory.Create<PendingMaterialOrderDto>(this, item =>
                    OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressSvc, Snackbar, item.SalesOrderNo, item.WorkOrderNo)) },
        };
        await DialogService.ShowAsync<PendingMaterialOrdersDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    // ========== Tab3「物料执行」：在购 / 在穿孔 二维表单元格下钻（2026-09-17 用户指定） ==========

    /// <summary>二维表合计行名（服务端固定写入，与三张在购/在穿孔表一致）</summary>
    private const string TotalRowName = "合计";

    /// <summary>
    /// 荒管/成品「在购」二维表单元格点击（含合计行/合计列）——
    /// supplierName = 「合计」表示不限供应商维度；urgencyKey = null 表示不限工单紧急性（该行合计列），空串 = 仅未分级。
    /// 数值为 0 的格无数据 → 不响应（无弹窗）。
    /// </summary>
    private Task OnPurchaseInProgressCellClickAsync(bool isFinished, string supplierName, string? urgencyKey, decimal weightKg)
        => weightKg > 0
            ? ShowPurchaseInProgressOrdersAsync(isFinished, supplierName == TotalRowName ? null : supplierName, urgencyKey)
            : Task.CompletedTask;

    /// <summary>圆钢「在穿孔」二维表单元格点击（含合计行/合计列）；urgencyKey = null 表示不限工单紧急性，空串 = 仅未分级</summary>
    private Task OnPiercingInProgressCellClickAsync(string supplierName, string? urgencyKey, decimal weightKg)
        => weightKg > 0
            ? ShowPiercingInProgressOrdersAsync(supplierName == TotalRowName ? null : supplierName, urgencyKey)
            : Task.CompletedTask;

    private async Task ShowPurchaseInProgressOrdersAsync(bool isFinished, string? supplierName, string? urgencyKey)
    {
        var resp = await PurchaseService.GetInProgressOrdersAsync(isFinished, supplierName, null, urgencyKey);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取在途清单失败" : resp.Message, Severity.Error);
            return;
        }
        var tableName = isFinished ? "成品在购实时数据" : "荒管在购实时数据";
        await ShowInProgressOrdersDialogAsync(tableName,
            $"供应商：{supplierName ?? "全部"} · 工单紧急性：{(urgencyKey == null ? "全部" : GetUrgencyLabel(urgencyKey))}",
            resp.Data ?? new List<InProgressOrderDto>());
    }

    private async Task ShowPiercingInProgressOrdersAsync(string? supplierName, string? urgencyKey)
    {
        var resp = await SubcontractService.GetPiercingInProgressOrdersAsync(supplierName, null, urgencyKey);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取在途清单失败" : resp.Message, Severity.Error);
            return;
        }
        await ShowInProgressOrdersDialogAsync("圆钢在穿孔实时数据",
            $"委外单位：{supplierName ?? "全部"} · 工单紧急性：{(urgencyKey == null ? "全部" : GetUrgencyLabel(urgencyKey))}",
            resp.Data ?? new List<InProgressOrderDto>());
    }

    /// <summary>紧急性列标题：空键 = 未分级，其余走字典中文（缺省回落固定映射）</summary>
    private static string GetUrgencyLabel(string key)
    {
        if (string.IsNullOrEmpty(key)) return "未分级";
        return DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, key)
               ?? (UrgencyLevelKeys.KeyToChinese.TryGetValue(key, out var cn) ? cn : key);
    }

    /// <summary>取数后开弹窗（与「原料需求」下钻同范式：先取数再 ShowAsync，弹窗组件零加载态）</summary>
    private async Task ShowInProgressOrdersDialogAsync(string title, string scopeText, List<InProgressOrderDto> items)
    {
        var parameters = new DialogParameters
        {
            { nameof(InProgressOrdersDialog.Title), title },
            { nameof(InProgressOrdersDialog.ScopeText), scopeText },
            { nameof(InProgressOrdersDialog.Items), items },
            { nameof(InProgressOrdersDialog.OnViewProgressTree),
                EventCallback.Factory.Create<InProgressOrderDto>(this, item =>
                    OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressSvc, Snackbar, item.SalesOrderNo, item.WorkOrderNo)) },
        };
        await DialogService.ShowAsync<InProgressOrdersDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    // ========== Tab3「物料执行」：委外制成品未完成二维表单元格下钻 ==========

    /// <summary>
    /// 委外制成品未完成二维表单元格点击（含合计行/合计列）——
    /// supplierName = 「合计」表示不限委外单位；urgencyKey = null 表示不限工单紧急性（该行合计列），空串 = 仅未分级。
    /// 数值为 0 的格无数据 → 不响应（无弹窗）。
    /// </summary>
    private Task OnFinishedOrderInProgressCellClickAsync(string supplierName, string? urgencyKey, decimal weightKg)
        => weightKg > 0
            ? ShowFinishedOrderInProgressOrdersAsync(supplierName == TotalRowName ? null : supplierName, urgencyKey)
            : Task.CompletedTask;

    private async Task ShowFinishedOrderInProgressOrdersAsync(string? supplierName, string? urgencyKey)
    {
        var resp = await SubcontractFinishedSvc.GetInProgressOrdersAsync(supplierName, urgencyKey);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取委外制成品清单失败" : resp.Message, Severity.Error);
            return;
        }
        var title = "委外制成品未完成实时数据";
        var scopeText = $"委外单位：{supplierName ?? "全部"} · 工单紧急性：{(urgencyKey == null ? "全部" : GetUrgencyLabel(urgencyKey))}";
        var parameters = new DialogParameters
        {
            { nameof(SubcontractFinishedInProgressDialog.Title), title },
            { nameof(SubcontractFinishedInProgressDialog.ScopeText), scopeText },
            { nameof(SubcontractFinishedInProgressDialog.Items), resp.Data ?? new List<SubcontractFinishedInProgressOrderDto>() },
            { nameof(SubcontractFinishedInProgressDialog.OnViewProgressTree),
                EventCallback.Factory.Create<SubcontractFinishedInProgressOrderDto>(this, item =>
                    OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressSvc, Snackbar, item.SalesOrderNo, item.WorkOrderNo)) },
        };
        await DialogService.ShowAsync<SubcontractFinishedInProgressDialog>(title, parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    /// <summary>
    /// 在途明细弹窗（2026-09-17 用户指定：下钻弹窗内点「在途量」数值 → 同「工单用料」页的在途明细列表）。
    /// 只列仍有未到货 / 未回收余量的单据（采购单 + 圆棒穿孔委外单），口径见 <c>GetInTransitDetailsAsync</c>。
    /// </summary>
    private async Task ShowInTransitDetailsAsync(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return;
        var resp = await WorkOrderService.GetInTransitDetailsAsync(workOrderNo);
        if (!resp.Success)
        {
            Snackbar.Add(string.IsNullOrWhiteSpace(resp.Message) ? "获取在途明细失败" : resp.Message, Severity.Error);
            return;
        }

        var parameters = new DialogParameters
        {
            { nameof(InTransitDetailDialog.WorkOrderNo), workOrderNo },
            { nameof(InTransitDetailDialog.Items), resp.Data ?? new List<InTransitDetailDto>() },
        };
        await DialogService.ShowAsync<InTransitDetailDialog>($"在途明细 - {workOrderNo}", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true });
    }

    // ========== Tab3 物料执行：采购 6 卡 + 穿孔 3 卡 + 委外制成品 2 卡 + 供应商往来 1 卡 ==========

    private List<PurchasePendingDto> _semiPendingItems = new();
    private PurchaseInProgressResultDto? _semiInProgressData;
    private PurchaseMonthlyResultDto? _semiMonthlyData;
    private List<PurchasePendingDto> _finishedPendingItems = new();
    private PurchaseInProgressResultDto? _finishedInProgressData;
    private PurchaseMonthlyResultDto? _finishedMonthlyData;
    private List<SubcontractPiercingPendingDto> _piercingPendingItems = new();
    private SubcontractPiercingInProgressResultDto? _piercingInProgressData;
    private SubcontractPiercingMonthlyResultDto? _piercingMonthlyData;
    private SubcontractFinishedInProgressResultDto? _finishedOrderInProgressData;
    private SubcontractFinishedMonthlyResultDto? _finishedOrderMonthlyData;
    // 点击筛选（2026-12-22）：物料执行 8 张二维表各 1 字段（首列 供应商 / 委外单位；null=全部）
    private string? _filterSemiInProgressSupplier;
    private string? _filterSemiMonthlySupplier;
    private string? _filterFinishedInProgressSupplier;
    private string? _filterFinishedMonthlySupplier;
    private string? _filterPiercingInProgressSupplier;
    private string? _filterPiercingMonthlySupplier;
    private string? _filterFinishedOrderInProgressSupplier;
    private string? _filterFinishedOrderMonthlySupplier;

    private async Task LoadTab4Async()
    {
        var t1 = PurchaseService.GetPurchasePendingAsync(false);
        var t2 = PurchaseService.GetPurchaseInProgressAsync(false);
        var t3 = PurchaseService.GetPurchaseMonthlyAsync(false);
        var t4 = PurchaseService.GetPurchasePendingAsync(true);
        var t5 = PurchaseService.GetPurchaseInProgressAsync(true);
        var t6 = PurchaseService.GetPurchaseMonthlyAsync(true);
        var t7 = SubcontractService.GetPiercingPendingAsync();
        var t8 = SubcontractService.GetPiercingInProgressAsync();
        var t9 = SubcontractService.GetPiercingMonthlyAsync();
        var t10 = SubcontractFinishedSvc.GetInProgressAsync();
        var t11 = SubcontractFinishedSvc.GetMonthlyAsync();
        await Task.WhenAll(t1, t2, t3, t4, t5, t6, t7, t8, t9, t10, t11);

        _semiPendingItems = OkData(await t1) ?? new();
        _semiInProgressData = OkData(await t2);
        _semiMonthlyData = OkData(await t3);
        _finishedPendingItems = OkData(await t4) ?? new();
        _finishedInProgressData = OkData(await t5);
        _finishedMonthlyData = OkData(await t6);
        _piercingPendingItems = OkData(await t7) ?? new();
        _piercingInProgressData = OkData(await t8);
        _piercingMonthlyData = OkData(await t9);
        _finishedOrderInProgressData = OkData(await t10);
        _finishedOrderMonthlyData = OkData(await t11);
        ResetFilterIfNoMatch(ref _filterSemiInProgressSupplier, _semiInProgressData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterSemiMonthlySupplier, _semiMonthlyData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterFinishedInProgressSupplier, _finishedInProgressData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterFinishedMonthlySupplier, _finishedMonthlyData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterPiercingInProgressSupplier, _piercingInProgressData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterPiercingMonthlySupplier, _piercingMonthlyData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterFinishedOrderInProgressSupplier, _finishedOrderInProgressData?.Rows.Select(r => r.SupplierName));
        ResetFilterIfNoMatch(ref _filterFinishedOrderMonthlySupplier, _finishedOrderMonthlyData?.Rows.Select(r => r.SupplierName));
        await LoadSupplierTradeAsync();
    }

    // ========== Tab3 物料执行·供应商往来数据（同源供应商管理列表：整表加载 + 身份列排序 + 搜索） ==========

    private List<SupplierProfileDto> _supplierTradeRows = new();
    private string _supplierTradeKeyword = "";
    private string? _supplierTradeSortBy;   // null=原序；name / category
    private bool _supplierTradeDesc;
    private int _supplierTradeTake = 10;    // 显示行数：0=全部；默认 10
    private string _supplierTradeOrderFrom = "";     // 出单区间-开始（yyyy-MM-dd，空=不限）
    private string _supplierTradeOrderTo = "";       // 出单区间-结束（yyyy-MM-dd，闭区间含当天）
    private string _supplierTradeArrivalFrom = "";   // 到货区间-开始（yyyy-MM-dd，空=不限）
    private string _supplierTradeArrivalTo = "";     // 到货区间-结束（yyyy-MM-dd，闭区间含当天）
    /// <summary>点击筛选：供应商（档案显示名 MatchName；null=全部；2026-12-22）</summary>
    private string? _filterSupplierTradeName;

    /// <summary>是否处于「出单区间」模式（任一端填写即生效）。生效时把「本年出单」改按采购/委外单 <c>OrderDate</c> 落区间重算。</summary>
    private bool SupplierTradeOrderRangeMode => !string.IsNullOrWhiteSpace(_supplierTradeOrderFrom) || !string.IsNullOrWhiteSpace(_supplierTradeOrderTo);

    /// <summary>是否处于「到货区间」模式（任一端填写即生效）。生效时把「本年到货」「本年退货」改按 <c>InboundDate</c>/<c>OutboundDate</c> 落区间重算。</summary>
    private bool SupplierTradeArrivalRangeMode => !string.IsNullOrWhiteSpace(_supplierTradeArrivalFrom) || !string.IsNullOrWhiteSpace(_supplierTradeArrivalTo);

    /// <summary>任一时间区间生效（两个区间互相独立、可叠加）。生效时只显示「有数据」的供应商行。</summary>
    private bool SupplierTradeAnyRangeMode => SupplierTradeOrderRangeMode || SupplierTradeArrivalRangeMode;

    /// <summary>出单区间生效时唯一有意义的列（服务端口径已切换）</summary>
    private static readonly string[] SupplierTradeOrderColumns = ["YearOrder"];
    /// <summary>到货区间生效时有意义的列（到货 + 退货，两者同源同一区间窗口）</summary>
    private static readonly string[] SupplierTradeArrivalColumns = ["Arrived", "YearReturn"];

    /// <summary>当前区间模式下「有数据」的列集合；返回 null 表示未启用任何区间（5 列全部正常展示、不筛行）</summary>
    private HashSet<string>? SupplierTradeActiveColumns()
    {
        if (!SupplierTradeAnyRangeMode) return null;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (SupplierTradeOrderRangeMode) set.UnionWith(SupplierTradeOrderColumns);
        if (SupplierTradeArrivalRangeMode) set.UnionWith(SupplierTradeArrivalColumns);
        return set;
    }

    /// <summary>该统计列在当前区间模式下是否有数据（无区间模式时恒 true）</summary>
    private bool SupplierTradeColumnActive(string col)
        => SupplierTradeActiveColumns()?.Contains(col) ?? true;

    /// <summary>拉取供应商档案全量（统计随 GetPagedAsync 回填；失败不阻断物料执行卡组）</summary>
    private async Task LoadSupplierTradeAsync()
    {
        try
        {
            var r = await SupplierSvc.GetPagedAsync(new QueryParams
            {
                PageIndex = 1,
                PageSize = 5000,
                SupplierOrderDateFrom = ParseTradeDate(_supplierTradeOrderFrom),
                SupplierOrderDateTo = ParseTradeDate(_supplierTradeOrderTo),
                SupplierArrivalDateFrom = ParseTradeDate(_supplierTradeArrivalFrom),
                SupplierArrivalDateTo = ParseTradeDate(_supplierTradeArrivalTo)
            });
            _supplierTradeRows = OkData(r)?.Items ?? new List<SupplierProfileDto>();
        }
        catch { _supplierTradeRows = new List<SupplierProfileDto>(); }
        ResetFilterIfNoMatch(ref _filterSupplierTradeName, _supplierTradeRows.Select(r => r.MatchName));
    }

    /// <summary>出单区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年出单」口径）</summary>
    private async Task OnSupplierTradeOrderChangedAsync()
    {
        await LoadSupplierTradeAsync();
        StateHasChanged();
    }

    /// <summary>到货区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年到货/本年退货」口径）</summary>
    private async Task OnSupplierTradeArrivalChangedAsync()
    {
        await LoadSupplierTradeAsync();
        StateHasChanged();
    }

    /// <summary>清空全部区间条件（出单 + 到货），回到完全现状口径</summary>
    private async Task ClearSupplierTradeRangeAsync()
    {
        _supplierTradeOrderFrom = _supplierTradeOrderTo = "";
        _supplierTradeArrivalFrom = _supplierTradeArrivalTo = "";
        await LoadSupplierTradeAsync();
        StateHasChanged();
    }

    /// <summary>表头动态文本：各自区间生效时对应列改称「区间出单 / 区间到货 / 区间退货」（口径已切换，防误导）</summary>
    private string SupplierTradeHeader(string col) => col switch
    {
        "YearOrder" => SupplierTradeOrderRangeMode ? "区间出单" : "本年出单",
        "Arrived" => SupplierTradeArrivalRangeMode ? "区间到货[扣除退货]" : "本年到货[扣除退货]",
        "YearReturn" => SupplierTradeArrivalRangeMode ? "区间退货" : "本年退货",
        _ => col
    };

    /// <summary>区间/累计模式下的空值占位（灰色破折号，避免与真实 0 混淆）</summary>
    private static readonly MarkupString SupplierTradeDash = new("<span style=\"color:#9e9e9e\">—</span>");

    private static string SupplierMaterialText(SupplierProfileDto r) => DisplayHelper.GetMaterialFormText(r.MaterialCategory);

    /// <summary>供应商往来可见行：区间生效时先剔除「激活列全为 0」的行，再关键字过滤 + 名称/分类 点击排序（合作类型仅「是」命中）</summary>
    private List<SupplierProfileDto> SupplierTradeVisible()
    {
        IEnumerable<SupplierProfileDto> q = _supplierTradeRows;

        var active = SupplierTradeActiveColumns();
        if (active != null)
        {
            q = q.Where(r => active.Any(col =>
            {
                var v = SupplierTradeValues(r, col);
                return v.Count > 0 || v.Weight > 0m;
            }));
        }

        // 点击筛选（2026-12-22）：供应商（MatchName）
        q = q.Where(r => MatchFilterValue(_filterSupplierTradeName, r.MatchName));

        if (!IsMobile && !string.IsNullOrWhiteSpace(_supplierTradeKeyword))
        {
            var kw = _supplierTradeKeyword.Trim();
            q = q.Where(r => r.MatchName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                          || (r.SupplierFullName?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)
                          || SupplierMaterialText(r).Contains(kw, StringComparison.OrdinalIgnoreCase)
                          || (r.IsOutsourcePiercing && "圆棒穿孔".Contains(kw, StringComparison.OrdinalIgnoreCase))
                          || (r.IsOutsourceFinished && "委外制成品".Contains(kw, StringComparison.OrdinalIgnoreCase)));
        }
        if (_supplierTradeSortBy != null)
        {
            var sel = _supplierTradeSortBy == "category"
                ? (Func<SupplierProfileDto, string>)(SupplierMaterialText)
                : (Func<SupplierProfileDto, string>)(r => r.MatchName);
            q = _supplierTradeDesc
                ? q.OrderByDescending(sel, StringComparer.OrdinalIgnoreCase)
                : q.OrderBy(sel, StringComparer.OrdinalIgnoreCase);
        }
        return q.ToList();
    }

    /// <summary>供应商往来显示行：过滤排序后按行数设置截取（0=全部；无翻页；手机端无「显示行数」→ 显示全部）</summary>
    private List<SupplierProfileDto> SupplierTradeShown()
    {
        var all = SupplierTradeVisible();
        var take = IsMobile ? 0 : _supplierTradeTake;
        return take > 0 && all.Count > take
            ? all.Take(take).ToList()
            : all;
    }

    private void SortSupplierTrade(string col)
    {
        if (_supplierTradeSortBy == col) _supplierTradeDesc = !_supplierTradeDesc;
        else { _supplierTradeSortBy = col; _supplierTradeDesc = false; }
    }

    /// <summary>排序指示类名：被排序列浅蓝背景+加粗（表头不再渲染 ▲/▼ 箭头文字）</summary>
    private string SupplierTradeSortedClass(string col)
        => _supplierTradeSortBy == col ? " report-th-sorted" : "";

    /// <summary>供应商往来统计格（出单列 z单/x吨[/y万]；到货/待收 x吨[/y万]；退货 仅吨；与供应商管理列表口径一致，金额受本卡开关控制）。区间模式下未激活列置「—」。</summary>
    private MarkupString SupplierTradeCell(SupplierProfileDto r, string col)
    {
        if (!SupplierTradeColumnActive(col))
            return SupplierTradeDash;
        var v = SupplierTradeValues(r, col);
        return OrderOverviewFormatter.RenderTradeMarkup(v.Count, v.Weight, v.Amount, v.WithCount, _showAmountSupplierTrade);
    }

    /// <summary>单行 5 统计列取值（出单列含单数；到货/待收 吨+万；退货 仅吨）</summary>
    private static (bool WithCount, int Count, decimal Weight, decimal Amount) SupplierTradeValues(SupplierProfileDto r, string col) => col switch
    {
        "TotalOrder" => (true, r.TotalOrderCount, r.TotalWeight, r.TotalAmount),
        "YearOrder" => (true, r.YearOrderCount, r.YearWeight, r.YearAmount),
        "Arrived" => (false, 0, r.ArrivedWeight, r.ArrivedAmount),
        "Pending" => (false, 0, r.PendingWeight, r.PendingAmount),
        "YearReturn" => (false, 0, r.YearReturnWeight, 0m),
        _ => (false, 0, 0m, 0m)
    };

    /// <summary>供应商往来列合计（按当前显示行汇总，供卡内「合计」行）。区间模式下未激活列置「—」。</summary>
    private MarkupString SupplierTradeSummary(IEnumerable<SupplierProfileDto> rows, string col)
    {
        if (!SupplierTradeColumnActive(col))
            return SupplierTradeDash;
        var c = 0; decimal w = 0m, a = 0m;
        foreach (var r in rows)
        {
            var v = SupplierTradeValues(r, col);
            c += v.Count; w += v.Weight; a += v.Amount;
        }
        var withCount = col is "TotalOrder" or "YearOrder";
        return OrderOverviewFormatter.RenderTradeMarkup(c, w, a, withCount, _showAmountSupplierTrade);
    }

    // ========== Tab4 生产执行：近日/月度生产量 + 实时委外在产 + 月度委外 ==========

    private List<BatchPlanSummaryRowDto> _summaryRows = new();
    private List<BatchPlanMonthlySummaryRowDto> _monthlyProductionRows = new();
    private SectionOutsourcePendingDto _outsourcePendingData = new();
    private List<SectionOutsourceMonthlyRowDto> _monthlyOutsourceRows = new();
    private List<string> _monthlyLabels = new();
    private Dictionary<string, int> _vendorRowspans = new();
    // 点击筛选（2026-12-22）：实时委外在产 / 月度委外数据 各 2 字段
    private string? _filterOutsourcePendingUnit;
    private string? _filterOutsourcePendingSection;
    private string? _filterMonthlyOutsourceVendor;
    private string? _filterMonthlyOutsourceSection;

    private async Task LoadTab5Async()
    {
        var summaryTask = ProductionSummarySvc.GetRecentSummaryAsync();
        var monthlyTask = ProductionSummarySvc.GetMonthlySummaryAsync();
        var outsourcePendingTask = SectionOutsourceSvc.GetPendingSummaryAsync();
        var monthlyOutsourceTask = SectionOutsourceSvc.GetMonthlyOutsourceAsync();
        await Task.WhenAll(summaryTask, monthlyTask, outsourcePendingTask, monthlyOutsourceTask);

        _summaryRows = await summaryTask ?? new();
        _monthlyProductionRows = await monthlyTask ?? new();

        // 实时委外在产：扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序，厂内车间由后端单独成行，末行「合计」
        _outsourcePendingData = (await outsourcePendingTask).Data ?? new SectionOutsourcePendingDto();

        var monthlyResult = await monthlyOutsourceTask;
        _monthlyOutsourceRows = monthlyResult.Success && monthlyResult.Data != null ? monthlyResult.Data : new();
        ResetFilterIfNoMatch(ref _filterOutsourcePendingUnit, _outsourcePendingData.Rows.Select(r => r.OutsourceUnit));
        ResetFilterIfNoMatch(ref _filterOutsourcePendingSection, _outsourcePendingData.Rows.Select(r => r.SectionName));
        ResetFilterIfNoMatch(ref _filterMonthlyOutsourceVendor, _monthlyOutsourceRows.Select(r => r.OutsourceVendor));
        ResetFilterIfNoMatch(ref _filterMonthlyOutsourceSection, _monthlyOutsourceRows.Select(r => r.SectionName));
        BuildVendorRowspans();
        _monthlyLabels = Enumerable.Range(1, 12)
            .Select(m => new DateTime(DateTime.Today.Year, m, 1).ToString("yyyy-MM"))
            .ToList();
        ResetProdSummaryFilterIfNoMatch();
        await LoadOutsourceTradeAsync();
    }

    // ========== Tab4 生产执行：近日/月度生产数据点击筛选（与生产记录页同交互，两卡联动） ==========

    /// <summary>生产执行卡当前筛选的工段（近日/月度两卡共用；null=全部工段）</summary>
    private string? _selectedProdSection;

    /// <summary>生产执行卡当前筛选的生产模式（近日/月度两卡共用；null=全部生产模式）</summary>
    private string? _selectedProdProcess;

    /// <summary>当前筛选下的「近日生产量」可见行（两卡共用；排除后端合计行）</summary>
    private List<BatchPlanSummaryRowDto> GetVisibleProdRecentRows()
        => _summaryRows.Where(r => MatchProdSummaryFilter(r.SectionName, r.ProcessName)).ToList();

    /// <summary>当前筛选下的「月度生产量」可见行（两卡共用；排除后端合计行）</summary>
    private List<BatchPlanMonthlySummaryRowDto> GetVisibleProdMonthlyRows()
        => _monthlyProductionRows.Where(r => MatchProdSummaryFilter(r.SectionName, r.ProcessName)).ToList();

    /// <summary>行是否命中「工段 + 生产模式」筛选（排除后端「合计」行）</summary>
    private bool MatchProdSummaryFilter(string? sectionName, string? processName)
    {
        if (string.Equals(sectionName, "合计", StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedProdSection != null
            && !string.Equals(sectionName ?? string.Empty, _selectedProdSection, StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedProdProcess != null
            && !string.Equals(processName ?? string.Empty, _selectedProdProcess, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>点击工段：筛选该工段的全部生产模式（并清掉生产模式筛选），再点取消</summary>
    private void ToggleProdSectionFilter(string? sectionName)
    {
        var target = sectionName ?? string.Empty;
        var same = _selectedProdSection != null
            && string.Equals(_selectedProdSection, target, StringComparison.OrdinalIgnoreCase);
        _selectedProdSection = same ? null : target;
        _selectedProdProcess = null;
    }

    /// <summary>清除工段与生产模式筛选（返回全部组合行）</summary>
    private void ClearProdSectionFilter()
    {
        _selectedProdSection = null;
        _selectedProdProcess = null;
    }

    /// <summary>点击生产模式：同一模式再次点击=取消，否则筛选该模式（工段筛选保留，可继续下钻）</summary>
    private void ToggleProdProcessFilter(string? processName)
    {
        var target = processName ?? string.Empty;
        _selectedProdProcess = _selectedProdProcess != null
            && string.Equals(_selectedProdProcess, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    /// <summary>清除生产模式筛选（保留工段筛选）</summary>
    private void ClearProdProcessFilter() => _selectedProdProcess = null;

    /// <summary>数据重载后筛选值已不存在则自动清除，避免卡片恒空</summary>
    private void ResetProdSummaryFilterIfNoMatch()
    {
        if (_selectedProdSection != null)
        {
            var anySection = _summaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.SectionName ?? string.Empty, _selectedProdSection, StringComparison.OrdinalIgnoreCase))
                || _monthlyProductionRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.SectionName ?? string.Empty, _selectedProdSection, StringComparison.OrdinalIgnoreCase));
            if (!anySection) _selectedProdSection = null;
        }

        if (_selectedProdProcess != null)
        {
            var anyProcess = _summaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.ProcessName ?? string.Empty, _selectedProdProcess, StringComparison.OrdinalIgnoreCase))
                || _monthlyProductionRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.ProcessName ?? string.Empty, _selectedProdProcess, StringComparison.OrdinalIgnoreCase));
            if (!anyProcess) _selectedProdProcess = null;
        }
    }

    /// <summary>工段单元格样式（点击筛选）</summary>
    private string GetProdSummarySectionCellStyle(string? sectionName)
    {
        var isSelected = _selectedProdSection != null
            && string.Equals(_selectedProdSection, sectionName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    /// <summary>生产模式单元格样式（常态加粗；被筛选的模式加下划线）</summary>
    private string GetProdSummaryModeCellStyle(string? processName)
    {
        var isSelected = _selectedProdProcess != null
            && string.Equals(_selectedProdProcess, processName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:700;";
    }

    // ========== Tab4 生产执行·委外单位往来数据（同源委外单位档案：排除本厂 IsWorkshop，整表加载 + 身份列排序 + 搜索） ==========

    private List<OutsourceVendorProfileDto> _outsourceTradeRows = new();
    private string _outsourceTradeKeyword = "";
    private string? _outsourceTradeSortBy;   // null=原序；vendor / section
    private bool _outsourceTradeDesc;
    private int _outsourceTradeTake = 10;    // 显示行数：0=全部；默认 10
    private string _outsourceTradeSendFrom = "";      // 发出区间-开始（yyyy-MM-dd，空=不限）
    private string _outsourceTradeSendTo = "";        // 发出区间-结束（yyyy-MM-dd，闭区间含当天）
    private string _outsourceTradeRecoveryFrom = "";  // 回收区间-开始（yyyy-MM-dd，空=不限）
    private string _outsourceTradeRecoveryTo = "";    // 回收区间-结束（yyyy-MM-dd，闭区间含当天）
    // 点击筛选（2026-12-22）：委外单位 / 工段（原始 Key）
    private string? _filterOutsourceTradeVendor;
    private string? _filterOutsourceTradeSection;

    /// <summary>是否处于「发出区间」模式（任一端填写即生效）。生效时把「本年委外」改按工段委外单 <c>SendOutDate</c> 落区间重算。</summary>
    private bool OutsourceTradeSendRangeMode => !string.IsNullOrWhiteSpace(_outsourceTradeSendFrom) || !string.IsNullOrWhiteSpace(_outsourceTradeSendTo);

    /// <summary>是否处于「回收区间」模式（任一端填写即生效）。生效时把「本年回收」「本年退回」改按 <c>RecoveryDate</c> 落区间重算。</summary>
    private bool OutsourceTradeRecoveryRangeMode => !string.IsNullOrWhiteSpace(_outsourceTradeRecoveryFrom) || !string.IsNullOrWhiteSpace(_outsourceTradeRecoveryTo);

    /// <summary>任一时间区间生效（两个区间互相独立、可叠加）。生效时只显示「有数据」的委外单位行。</summary>
    private bool OutsourceTradeAnyRangeMode => OutsourceTradeSendRangeMode || OutsourceTradeRecoveryRangeMode;

    /// <summary>发出区间生效时唯一有意义的列（服务端口径已切换）</summary>
    private static readonly string[] OutsourceTradeSendColumns = ["YearOrder"];
    /// <summary>回收区间生效时有意义的列（回收 + 退回，两者同源同一区间窗口）</summary>
    private static readonly string[] OutsourceTradeRecoveryColumns = ["YearRecovered", "YearReturn"];

    /// <summary>当前区间模式下「有数据」的列集合；返回 null 表示未启用任何区间（5 列全部正常展示、不筛行）</summary>
    private HashSet<string>? OutsourceTradeActiveColumns()
    {
        if (!OutsourceTradeAnyRangeMode) return null;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (OutsourceTradeSendRangeMode) set.UnionWith(OutsourceTradeSendColumns);
        if (OutsourceTradeRecoveryRangeMode) set.UnionWith(OutsourceTradeRecoveryColumns);
        return set;
    }

    /// <summary>该统计列在当前区间模式下是否有数据（无区间模式时恒 true）</summary>
    private bool OutsourceTradeColumnActive(string col)
        => OutsourceTradeActiveColumns()?.Contains(col) ?? true;

    /// <summary>拉取委外单位档案全量（仅保留外协行：厂内 IsWorkshop=1 无往来不计，统计随 GetPagedAsync 回填；失败不阻断生产执行卡组）</summary>
    private async Task LoadOutsourceTradeAsync()
    {
        try
        {
            var r = await OutsourceVendorSvc.GetPagedAsync(new QueryParams
            {
                PageIndex = 1,
                PageSize = 5000,
                VendorSendDateFrom = ParseTradeDate(_outsourceTradeSendFrom),
                VendorSendDateTo = ParseTradeDate(_outsourceTradeSendTo),
                VendorRecoveryDateFrom = ParseTradeDate(_outsourceTradeRecoveryFrom),
                VendorRecoveryDateTo = ParseTradeDate(_outsourceTradeRecoveryTo)
            });
            _outsourceTradeRows = (OkData(r)?.Items ?? new List<OutsourceVendorProfileDto>())
                .Where(v => !v.IsWorkshop).ToList();
        }
        catch { _outsourceTradeRows = new List<OutsourceVendorProfileDto>(); }
        ResetFilterIfNoMatch(ref _filterOutsourceTradeVendor, _outsourceTradeRows.Select(r => r.VendorName));
        ResetFilterIfNoMatch(ref _filterOutsourceTradeSection, _outsourceTradeRows.Select(r => r.SectionName));
    }

    /// <summary>发出区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年委外」口径）</summary>
    private async Task OnOutsourceTradeSendChangedAsync()
    {
        await LoadOutsourceTradeAsync();
        StateHasChanged();
    }

    /// <summary>回收区间变更：按新口径重新拉取统计（该区间两端皆空则回到「本年回收/本年退回」口径）</summary>
    private async Task OnOutsourceTradeRecoveryChangedAsync()
    {
        await LoadOutsourceTradeAsync();
        StateHasChanged();
    }

    /// <summary>清空全部区间条件（发出 + 回收），回到完全现状口径</summary>
    private async Task ClearOutsourceTradeRangeAsync()
    {
        _outsourceTradeSendFrom = _outsourceTradeSendTo = "";
        _outsourceTradeRecoveryFrom = _outsourceTradeRecoveryTo = "";
        await LoadOutsourceTradeAsync();
        StateHasChanged();
    }

    /// <summary>表头动态文本：各自区间生效时对应列改称「区间委外 / 区间回收 / 区间退回」（口径已切换，防误导）</summary>
    private string OutsourceTradeHeader(string col) => col switch
    {
        "YearOrder" => OutsourceTradeSendRangeMode ? "区间委外" : "本年委外",
        "YearRecovered" => OutsourceTradeRecoveryRangeMode ? "区间回收" : "本年回收",
        "YearReturn" => OutsourceTradeRecoveryRangeMode ? "区间退回" : "本年退回",
        _ => col
    };

    /// <summary>区间/累计模式下的空值占位（灰色破折号，避免与真实 0 混淆）</summary>
    private static readonly MarkupString OutsourceTradeDash = new("<span style=\"color:#9e9e9e\">—</span>");

    private static string OutsourceSectionText(OutsourceVendorProfileDto r) => SectionDisplayHelper.GetSectionNameText(r.SectionName);

    /// <summary>委外单位往来可见行：区间生效时先剔除「激活列全为 0」的行，再关键字过滤 + 单位名/工段 点击排序</summary>
    private List<OutsourceVendorProfileDto> OutsourceTradeVisible()
    {
        IEnumerable<OutsourceVendorProfileDto> q = _outsourceTradeRows;

        var active = OutsourceTradeActiveColumns();
        if (active != null)
        {
            q = q.Where(r => active.Any(col =>
            {
                var v = OutsourceTradeValues(r, col);
                return v.Count > 0 || v.Weight > 0m;
            }));
        }

        // 点击筛选（2026-12-22）：委外单位 / 工段（原始 Key）
        q = q.Where(r => MatchFilterValue(_filterOutsourceTradeVendor, r.VendorName)
                      && MatchFilterValue(_filterOutsourceTradeSection, r.SectionName));

        if (!IsMobile && !string.IsNullOrWhiteSpace(_outsourceTradeKeyword))
        {
            var kw = _outsourceTradeKeyword.Trim();
            q = q.Where(r => r.VendorName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                          || OutsourceSectionText(r).Contains(kw, StringComparison.OrdinalIgnoreCase));
        }
        if (_outsourceTradeSortBy != null)
        {
            var sel = _outsourceTradeSortBy == "section"
                ? (Func<OutsourceVendorProfileDto, string>)(OutsourceSectionText)
                : (Func<OutsourceVendorProfileDto, string>)(r => r.VendorName);
            q = _outsourceTradeDesc
                ? q.OrderByDescending(sel, StringComparer.OrdinalIgnoreCase)
                : q.OrderBy(sel, StringComparer.OrdinalIgnoreCase);
        }
        return q.ToList();
    }

    /// <summary>委外单位往来显示行：过滤排序后按行数设置截取（0=全部；无翻页；手机端无「显示行数」→ 显示全部）</summary>
    private List<OutsourceVendorProfileDto> OutsourceTradeShown()
    {
        var all = OutsourceTradeVisible();
        var take = IsMobile ? 0 : _outsourceTradeTake;
        return take > 0 && all.Count > take
            ? all.Take(take).ToList()
            : all;
    }

    private void SortOutsourceTrade(string col)
    {
        if (_outsourceTradeSortBy == col) _outsourceTradeDesc = !_outsourceTradeDesc;
        else { _outsourceTradeSortBy = col; _outsourceTradeDesc = false; }
    }

    /// <summary>排序指示类名：被排序列浅蓝背景+加粗（表头不再渲染 ▲/▼ 箭头文字）</summary>
    private string OutsourceTradeSortedClass(string col)
        => _outsourceTradeSortBy == col ? " report-th-sorted" : "";

    /// <summary>委外单位往来统计格（累计/本年 z单/x吨[/y万]；回收/未回收 x吨[/y万]；退回 仅吨；与委外单位档案列表口径一致，金额受本卡开关控制）。区间模式下未激活列置「—」。</summary>
    private MarkupString OutsourceTradeCell(OutsourceVendorProfileDto r, string col)
    {
        if (!OutsourceTradeColumnActive(col))
            return OutsourceTradeDash;
        var v = OutsourceTradeValues(r, col);
        return OrderOverviewFormatter.RenderTradeMarkup(v.Count, v.Weight, v.Amount, v.WithCount, _showAmountOutsourceTrade);
    }

    /// <summary>单行 5 统计列取值（累计/本年含单数；回收/未回收 吨+万；退回 仅吨）</summary>
    private static (bool WithCount, int Count, decimal Weight, decimal Amount) OutsourceTradeValues(OutsourceVendorProfileDto r, string col) => col switch
    {
        "TotalOrder" => (true, r.TotalOrderCount, r.TotalWeight, r.TotalAmount),
        "YearOrder" => (true, r.YearOrderCount, r.YearWeight, r.YearAmount),
        "YearRecovered" => (false, 0, r.YearRecoveredWeight, r.YearRecoveredAmount),
        "Pending" => (false, 0, r.PendingWeight, r.PendingAmount),
        "YearReturn" => (false, 0, r.YearReturnWeight, 0m),
        _ => (false, 0, 0m, 0m)
    };

    /// <summary>委外单位往来列合计（按当前显示行汇总，供卡内「合计」行）。区间模式下未激活列置「—」。</summary>
    private MarkupString OutsourceTradeSummary(IEnumerable<OutsourceVendorProfileDto> rows, string col)
    {
        if (!OutsourceTradeColumnActive(col))
            return OutsourceTradeDash;
        var c = 0; decimal w = 0m, a = 0m;
        foreach (var r in rows)
        {
            var v = OutsourceTradeValues(r, col);
            c += v.Count; w += v.Weight; a += v.Amount;
        }
        var withCount = col is "TotalOrder" or "YearOrder";
        return OrderOverviewFormatter.RenderTradeMarkup(c, w, a, withCount, _showAmountOutsourceTrade);
    }

    /// <summary>预计算同委外单位连续行数（后端已保证同单位相邻；按筛选后可见行计算，2026-12-22），供「委外单位」列合并单元格 rowspan</summary>
    private void BuildVendorRowspans()
    {
        var rows = GetVisibleMonthlyOutsourceRows();
        _vendorRowspans.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var vendor = rows[i].OutsourceVendor;
            var count = 1;
            while (i + count < rows.Count
                   && string.Equals(rows[i + count].OutsourceVendor, vendor, StringComparison.OrdinalIgnoreCase))
                count++;
            _vendorRowspans[vendor] = count;
            i += count - 1;
        }
    }

    // ========== Tab5 质量管理：近日检验数据 + 月度检验数据 ==========

    private List<QualityInspectionRecentSummaryRowDto> _recentInspectionRows = new();
    private List<QualityInspectionMonthlySummaryRowDto> _monthlyInspectionRows = new();
    private List<string> _monthlyInspectionLabels = new();

    /// <summary>生产模式显示名（未登记显示「-」，走配置表映射；与检验记录页口径一致）</summary>
    private static string FormatSummaryProcessDisplay(string? processName)
        => string.IsNullOrWhiteSpace(processName) ? "-" : ProcessDisplayHelper.GetProcessNameText(processName);

    // ========== Tab5 质量管理：近日/月度检验数据点击筛选（与检验记录页同交互，两卡联动） ==========

    /// <summary>质量管理卡当前筛选的检验项目（近日/月度两卡共用；null=全部）</summary>
    private string? _selectedInspectItem;

    /// <summary>质量管理卡当前筛选的生产模式（近日/月度两卡共用；null=全部）</summary>
    private string? _selectedInspectProcess;

    /// <summary>当前筛选下的「近日检验数据」可见行（两卡共用）</summary>
    private List<QualityInspectionRecentSummaryRowDto> GetVisibleInspectRecentRows()
        => _recentInspectionRows.Where(r => MatchInspectSummaryFilter(r.InspectionItem, r.ProcessName)).ToList();

    /// <summary>当前筛选下的「月度检验数据」可见行（两卡共用）</summary>
    private List<QualityInspectionMonthlySummaryRowDto> GetVisibleInspectMonthlyRows()
        => _monthlyInspectionRows.Where(r => MatchInspectSummaryFilter(r.InspectionItem, r.ProcessName)).ToList();

    /// <summary>行是否命中「检验项目 + 生产模式」筛选</summary>
    private bool MatchInspectSummaryFilter(string? inspectionItem, string? processName)
    {
        if (_selectedInspectItem != null
            && !string.Equals(inspectionItem ?? string.Empty, _selectedInspectItem, StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedInspectProcess != null
            && !string.Equals(processName ?? string.Empty, _selectedInspectProcess, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>点击检验项目：筛选该项目的全部生产模式（并清掉生产模式筛选），再点取消</summary>
    private void ToggleInspectItemFilter(string? inspectionItem)
    {
        var target = inspectionItem ?? string.Empty;
        var same = _selectedInspectItem != null
            && string.Equals(_selectedInspectItem, target, StringComparison.OrdinalIgnoreCase);
        _selectedInspectItem = same ? null : target;
        _selectedInspectProcess = null;
    }

    /// <summary>清除检验项目与生产模式筛选（返回全部组合行）</summary>
    private void ClearInspectItemFilter()
    {
        _selectedInspectItem = null;
        _selectedInspectProcess = null;
    }

    /// <summary>点击生产模式：同一模式再次点击=取消，否则筛选该模式（检验项目筛选保留，可继续下钻）</summary>
    private void ToggleInspectProcessFilter(string? processName)
    {
        var target = processName ?? string.Empty;
        _selectedInspectProcess = _selectedInspectProcess != null
            && string.Equals(_selectedInspectProcess, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    /// <summary>清除生产模式筛选（保留检验项目筛选）</summary>
    private void ClearInspectProcessFilter() => _selectedInspectProcess = null;

    /// <summary>数据重载后筛选值已不存在则自动清除，避免卡片恒空</summary>
    private void ResetInspectSummaryFilterIfNoMatch()
    {
        if (_selectedInspectItem != null)
        {
            var anyItem = _recentInspectionRows.Any(r =>
                    string.Equals(r.InspectionItem ?? string.Empty, _selectedInspectItem, StringComparison.OrdinalIgnoreCase))
                || _monthlyInspectionRows.Any(r =>
                    string.Equals(r.InspectionItem ?? string.Empty, _selectedInspectItem, StringComparison.OrdinalIgnoreCase));
            if (!anyItem) _selectedInspectItem = null;
        }

        if (_selectedInspectProcess != null)
        {
            var anyProcess = _recentInspectionRows.Any(r =>
                    string.Equals(r.ProcessName ?? string.Empty, _selectedInspectProcess, StringComparison.OrdinalIgnoreCase))
                || _monthlyInspectionRows.Any(r =>
                    string.Equals(r.ProcessName ?? string.Empty, _selectedInspectProcess, StringComparison.OrdinalIgnoreCase));
            if (!anyProcess) _selectedInspectProcess = null;
        }
    }

    /// <summary>检验项目单元格样式（点击筛选）</summary>
    private string GetInspectSummaryItemCellStyle(string? inspectionItem)
    {
        var isSelected = _selectedInspectItem != null
            && string.Equals(_selectedInspectItem, inspectionItem ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    /// <summary>生产模式单元格样式（常态加粗；被筛选的模式加下划线）</summary>
    private string GetInspectSummaryModeCellStyle(string? processName)
    {
        var isSelected = _selectedInspectProcess != null
            && string.Equals(_selectedInspectProcess, processName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:700;";
    }

    // ========== NCR：不合格品实时待处理 + 不合格品月度汇总 ==========
    private List<NcrPendingCheckDto> _ncrPendingItems = new();

    private NcrMonthlySummaryDto? _ncrMonthlySummary;
    private List<NcrMonthlyRowDto> _ncrMonthlyRows = new();
    private List<int> _ncrSourceRowspans = new();
    private List<int> _ncrCategoryRowspans = new();
    private List<int> _ncrDeptRowspans = new();

    // 点击筛选（2026-12-22）：来源类型 / 责任类别 / 责任单位或工段，各自独立、AND 组合
    private string? _filterNcrSource;
    private string? _filterNcrCategory;
    private string? _filterNcrDept;

    private async Task LoadTab6Async()
    {
        var t2 = FinalInspectionSvc.GetRecentSummaryAsync();
        var t3 = FinalInspectionSvc.GetMonthlySummaryAsync();
        var t4 = NcrSvc.GetPendingChecksAsync();
        var t5 = NcrSvc.GetMonthlySummaryAsync();
        await Task.WhenAll(t2, t3, t4, t5);

        var r2 = await t2;
        _recentInspectionRows = OkData(r2) ?? new();
        var r3 = await t3;
        _monthlyInspectionRows = OkData(r3) ?? new();
        _monthlyInspectionLabels = Enumerable.Range(1, 12)
            .Select(m => new DateTime(DateTime.Today.Year, m, 1).ToString("yyyy-MM"))
            .ToList();
        ResetInspectSummaryFilterIfNoMatch();

        // NCR 两表（不合格品实时待处理 / 月度汇总）：加载失败不阻断质量管理 Tab
        var r4 = await t4;
        _ncrPendingItems = OkData(r4) ?? new();
        var r5 = await t5;
        _ncrMonthlySummary = OkData(r5);
        _ncrMonthlyRows = _ncrMonthlySummary?.Rows ?? new();
        ResetFilterIfNoMatch(ref _filterNcrSource, _ncrMonthlyRows.Select(r => r.SourceTypeDisplay));
        ResetFilterIfNoMatch(ref _filterNcrCategory, _ncrMonthlyRows.Select(r => r.CategoryDisplay));
        ResetFilterIfNoMatch(ref _filterNcrDept, _ncrMonthlyRows.Select(r => r.ResponsibleDept));
        ComputeNcrMonthlyRowspans();
    }

    /// <summary>计算月度汇总 来源类型/责任类别/责任单位或工段 合并 rowspan（按可见行重算；后端已按四级排序，同组相邻）</summary>
    private void ComputeNcrMonthlyRowspans()
    {
        var rows = GetVisibleNcrMonthlyRows();
        _ncrSourceRowspans = new List<int>(new int[rows.Count]);
        _ncrCategoryRowspans = new List<int>(new int[rows.Count]);
        _ncrDeptRowspans = new List<int>(new int[rows.Count]);

        var i = 0;
        while (i < rows.Count)
        {
            var source = rows[i].SourceType;
            var srcCount = 1;
            while (i + srcCount < rows.Count
                   && string.Equals(rows[i + srcCount].SourceType, source, StringComparison.Ordinal))
                srcCount++;
            _ncrSourceRowspans[i] = srcCount;

            var s = i;
            var srcEnd = i + srcCount;
            while (s < srcEnd)
            {
                var category = rows[s].ResponsibilityCategory;
                var catCount = 1;
                while (s + catCount < srcEnd
                       && string.Equals(rows[s + catCount].ResponsibilityCategory, category, StringComparison.Ordinal))
                    catCount++;
                _ncrCategoryRowspans[s] = catCount;

                var j = s;
                var catEnd = s + catCount;
                while (j < catEnd)
                {
                    var dept = rows[j].ResponsibleDept;
                    var deptCount = 1;
                    while (j + deptCount < catEnd
                           && string.Equals(rows[j + deptCount].ResponsibleDept, dept, StringComparison.Ordinal))
                        deptCount++;
                    _ncrDeptRowspans[j] = deptCount;
                    j += deptCount;
                }

                s += catCount;
            }

            i += srcCount;
        }
    }

    // ========== NCR 显示 ==========

    /// <summary>来源显示（枚举中文名）</summary>
    private static string GetNcrPendingSourceText(NcrPendingCheckDto item)
        => string.IsNullOrEmpty(item.SourceType) ? "-" : EnumHelper.GetDisplayName<NcrPendingSourceType>(item.SourceType);

    /// <summary>工段显示（英文 Key → 中文显示名，空值显示「-」）</summary>
    private static string GetNcrPendingSectionText(NcrPendingCheckDto item)
        => string.IsNullOrWhiteSpace(item.SectionName) ? "-" : SectionDisplayHelper.GetSectionNameText(item.SectionName);

    /// <summary>不合格占比显示（自检反馈/巡检不登记支数，总检支数为 0 时显示「-」）</summary>
    private static string FormatNcrPendingPercentage(NcrPendingCheckDto item)
        => item.TotalQuantity > 0 ? $"{item.Percentage:0.0}%" : "-";

    /// <summary>次品支数/重量单元格格式化：80支/565Kg，为 0 的部分省略，全 0 返回空串</summary>
    private static string FormatNcrCell(int quantity, int? weight)
    {
        var parts = new List<string>();
        if (quantity > 0) parts.Add($"{quantity}支");
        if (weight is > 0) parts.Add($"{weight}Kg");
        return string.Join("/", parts);
    }

    /// <summary>按批统计单元格格式化（自检反馈/巡检）：3批；0 返回空串</summary>
    private static string FormatNcrBatchCell(int count) => count > 0 ? $"{count}批" : "";

    // ========== 报表点击筛选（2026-12-22）：各字段独立保存、AND 组合、再点取消、按可见行重算合计/合并 ==========

    private static bool MatchFilterValue(string? filter, string? value)
        => filter == null || string.Equals(value ?? string.Empty, filter, StringComparison.OrdinalIgnoreCase);

    private static string? ToggleFilterValue(string? current, string? value)
    {
        var target = value ?? string.Empty;
        return current != null && string.Equals(current, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    private static void ResetFilterIfNoMatch(ref string? filter, IEnumerable<string>? values)
    {
        if (filter == null) return;
        if (values == null)
        {
            filter = null;
            return;
        }
        var current = filter;
        var matched = false;
        foreach (var v in values)
        {
            if (string.Equals(v ?? string.Empty, current, StringComparison.OrdinalIgnoreCase))
            {
                matched = true;
                break;
            }
        }
        if (!matched) filter = null;
    }

    private static string GetFilterCellStyle(string? selected, string? value)
    {
        var isSelected = selected != null && string.Equals(selected, value ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    // ---- 业务总况：生产投料产出（完成月 1 字段） ----
    private List<OrderThroughputMonthDto> GetVisibleThroughputRows()
        => _throughputRows.Where(r => MatchFilterValue(_filterThroughputMonth, r.Month)).ToList();

    private void ToggleThroughputMonthFilter(string? month)
        => _filterThroughputMonth = ToggleFilterValue(_filterThroughputMonth, month);

    private void ClearThroughputMonthFilter() => _filterThroughputMonth = null;

    // ---- 业务总况：客户往来数据（业务员 / 业务类型 / 客户简称 3 字段） ----
    private bool MatchCustomerTradeFilter(CustomerProfileDto r)
        => MatchFilterValue(_filterCustomerSalesman, r.Salesman)
        && MatchFilterValue(_filterCustomerBusinessType, EnumHelper.GetDisplayName(r.BusinessType))
        && MatchFilterValue(_filterCustomerShortName, r.CustomerShortName);

    private void ToggleCustomerSalesmanFilter(string? v)
        => _filterCustomerSalesman = ToggleFilterValue(_filterCustomerSalesman, v);

    private void ClearCustomerSalesmanFilter() => _filterCustomerSalesman = null;

    private void ToggleCustomerBusinessTypeFilter(string? v)
        => _filterCustomerBusinessType = ToggleFilterValue(_filterCustomerBusinessType, v);

    private void ClearCustomerBusinessTypeFilter() => _filterCustomerBusinessType = null;

    private void ToggleCustomerShortNameFilter(string? v)
        => _filterCustomerShortName = ToggleFilterValue(_filterCustomerShortName, v);

    private void ClearCustomerShortNameFilter() => _filterCustomerShortName = null;

    // ---- 物料执行：8 张供应商/委外单位维度表（供应商 1 字段；筛选后合计行按可见行重算） ----
    private static Dictionary<string, decimal> SumDecimalDicts(IEnumerable<Dictionary<string, decimal>> dicts)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var dict in dicts)
            foreach (var kv in dict)
                result[kv.Key] = result.GetValueOrDefault(kv.Key) + kv.Value;
        return result;
    }

    private static List<PurchaseInProgressRowDto> FilterPurchaseInProgressRows(IEnumerable<PurchaseInProgressRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<PurchaseInProgressRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            var cells = new Dictionary<string, PurchaseInProgressCellDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in matched)
                foreach (var kv in r.Cells)
                {
                    if (!cells.TryGetValue(kv.Key, out var cell))
                    {
                        cell = new PurchaseInProgressCellDto();
                        cells[kv.Key] = cell;
                    }
                    cell.TotalWeight += kv.Value.TotalWeight;
                    cell.UrgentWeight += kv.Value.UrgentWeight;
                }
            matched.Add(new PurchaseInProgressRowDto
            {
                SupplierName = "合计",
                Cells = cells,
                UrgencyCells = SumDecimalDicts(matched.Select(r => r.UrgencyCells)),
                Total = new PurchaseInProgressCellDto
                {
                    TotalWeight = matched.Sum(r => r.Total.TotalWeight),
                    UrgentWeight = matched.Sum(r => r.Total.UrgentWeight)
                }
            });
        }
        return matched;
    }

    private static List<PurchaseMonthlyRowDto> FilterPurchaseMonthlyRows(IEnumerable<PurchaseMonthlyRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<PurchaseMonthlyRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            var monthCount = matched.Max(r => r.Months.Count);
            var months = new List<PurchaseMonthlyValueDto>(monthCount);
            for (var i = 0; i < monthCount; i++)
                months.Add(new PurchaseMonthlyValueDto
                {
                    BuyWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].BuyWeight : 0m),
                    ReturnWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].ReturnWeight : 0m)
                });
            matched.Add(new PurchaseMonthlyRowDto
            {
                SupplierName = "合计",
                Months = months,
                Total = new PurchaseMonthlyValueDto
                {
                    BuyWeight = matched.Sum(r => r.Total.BuyWeight),
                    ReturnWeight = matched.Sum(r => r.Total.ReturnWeight)
                },
                NowInProgress = matched.Sum(r => r.NowInProgress)
            });
        }
        return matched;
    }

    private static List<SubcontractPiercingInProgressRowDto> FilterPiercingInProgressRows(IEnumerable<SubcontractPiercingInProgressRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<SubcontractPiercingInProgressRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            var cells = new Dictionary<string, SubcontractPiercingInProgressCellDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in matched)
                foreach (var kv in r.Cells)
                {
                    if (!cells.TryGetValue(kv.Key, out var cell))
                    {
                        cell = new SubcontractPiercingInProgressCellDto();
                        cells[kv.Key] = cell;
                    }
                    cell.TotalWeight += kv.Value.TotalWeight;
                }
            matched.Add(new SubcontractPiercingInProgressRowDto
            {
                SupplierName = "合计",
                Cells = cells,
                UrgencyCells = SumDecimalDicts(matched.Select(r => r.UrgencyCells)),
                Total = new SubcontractPiercingInProgressCellDto
                {
                    TotalWeight = matched.Sum(r => r.Total.TotalWeight)
                }
            });
        }
        return matched;
    }

    private static List<SubcontractPiercingMonthlyRowDto> FilterPiercingMonthlyRows(IEnumerable<SubcontractPiercingMonthlyRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<SubcontractPiercingMonthlyRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            var monthCount = matched.Max(r => r.Months.Count);
            var months = new List<SubcontractPiercingMonthlyValueDto>(monthCount);
            for (var i = 0; i < monthCount; i++)
                months.Add(new SubcontractPiercingMonthlyValueDto
                {
                    SendWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].SendWeight : 0m),
                    RecoverWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].RecoverWeight : 0m)
                });
            matched.Add(new SubcontractPiercingMonthlyRowDto
            {
                SupplierName = "合计",
                Months = months,
                Total = new SubcontractPiercingMonthlyValueDto
                {
                    SendWeight = matched.Sum(r => r.Total.SendWeight),
                    RecoverWeight = matched.Sum(r => r.Total.RecoverWeight)
                },
                NowPiercing = matched.Sum(r => r.NowPiercing)
            });
        }
        return matched;
    }

    private static List<SubcontractFinishedInProgressRowDto> FilterFinishedOrderInProgressRows(IEnumerable<SubcontractFinishedInProgressRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<SubcontractFinishedInProgressRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            matched.Add(new SubcontractFinishedInProgressRowDto
            {
                SupplierName = "合计",
                UrgencyCells = SumDecimalDicts(matched.Select(r => r.UrgencyCells)),
                TotalWeight = matched.Sum(r => r.TotalWeight)
            });
        }
        return matched;
    }

    private static List<SubcontractFinishedMonthlyRowDto> FilterFinishedOrderMonthlyRows(IEnumerable<SubcontractFinishedMonthlyRowDto>? source, string? filter)
    {
        var rows = source?.ToList() ?? new List<SubcontractFinishedMonthlyRowDto>();
        if (filter == null) return rows;
        var matched = rows.Where(r => r.SupplierName != "合计" && MatchFilterValue(filter, r.SupplierName)).ToList();
        if (matched.Count > 0)
        {
            var monthCount = matched.Max(r => r.Months.Count);
            var months = new List<SubcontractFinishedMonthlyValueDto>(monthCount);
            for (var i = 0; i < monthCount; i++)
                months.Add(new SubcontractFinishedMonthlyValueDto
                {
                    SendWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].SendWeight : 0m),
                    RecoverWeight = matched.Sum(r => i < r.Months.Count ? r.Months[i].RecoverWeight : 0m)
                });
            matched.Add(new SubcontractFinishedMonthlyRowDto
            {
                SupplierName = "合计",
                Months = months,
                Total = new SubcontractFinishedMonthlyValueDto
                {
                    SendWeight = matched.Sum(r => r.Total.SendWeight),
                    RecoverWeight = matched.Sum(r => r.Total.RecoverWeight)
                },
                NowInProgress = matched.Sum(r => r.NowInProgress)
            });
        }
        return matched;
    }

    private List<PurchaseInProgressRowDto> GetVisibleSemiInProgressRows()
        => FilterPurchaseInProgressRows(_semiInProgressData?.Rows, _filterSemiInProgressSupplier);

    private List<PurchaseMonthlyRowDto> GetVisibleSemiMonthlyRows()
        => FilterPurchaseMonthlyRows(_semiMonthlyData?.Rows, _filterSemiMonthlySupplier);

    private List<PurchaseInProgressRowDto> GetVisibleFinishedInProgressRows()
        => FilterPurchaseInProgressRows(_finishedInProgressData?.Rows, _filterFinishedInProgressSupplier);

    private List<PurchaseMonthlyRowDto> GetVisibleFinishedMonthlyRows()
        => FilterPurchaseMonthlyRows(_finishedMonthlyData?.Rows, _filterFinishedMonthlySupplier);

    private List<SubcontractPiercingInProgressRowDto> GetVisiblePiercingInProgressRows()
        => FilterPiercingInProgressRows(_piercingInProgressData?.Rows, _filterPiercingInProgressSupplier);

    private List<SubcontractPiercingMonthlyRowDto> GetVisiblePiercingMonthlyRows()
        => FilterPiercingMonthlyRows(_piercingMonthlyData?.Rows, _filterPiercingMonthlySupplier);

    private List<SubcontractFinishedInProgressRowDto> GetVisibleFinishedOrderInProgressRows()
        => FilterFinishedOrderInProgressRows(_finishedOrderInProgressData?.Rows, _filterFinishedOrderInProgressSupplier);

    private List<SubcontractFinishedMonthlyRowDto> GetVisibleFinishedOrderMonthlyRows()
        => FilterFinishedOrderMonthlyRows(_finishedOrderMonthlyData?.Rows, _filterFinishedOrderMonthlySupplier);

    private void ToggleSemiInProgressSupplierFilter(string? v)
        => _filterSemiInProgressSupplier = ToggleFilterValue(_filterSemiInProgressSupplier, v);
    private void ClearSemiInProgressSupplierFilter() => _filterSemiInProgressSupplier = null;

    private void ToggleSemiMonthlySupplierFilter(string? v)
        => _filterSemiMonthlySupplier = ToggleFilterValue(_filterSemiMonthlySupplier, v);
    private void ClearSemiMonthlySupplierFilter() => _filterSemiMonthlySupplier = null;

    private void ToggleFinishedInProgressSupplierFilter(string? v)
        => _filterFinishedInProgressSupplier = ToggleFilterValue(_filterFinishedInProgressSupplier, v);
    private void ClearFinishedInProgressSupplierFilter() => _filterFinishedInProgressSupplier = null;

    private void ToggleFinishedMonthlySupplierFilter(string? v)
        => _filterFinishedMonthlySupplier = ToggleFilterValue(_filterFinishedMonthlySupplier, v);
    private void ClearFinishedMonthlySupplierFilter() => _filterFinishedMonthlySupplier = null;

    private void TogglePiercingInProgressSupplierFilter(string? v)
        => _filterPiercingInProgressSupplier = ToggleFilterValue(_filterPiercingInProgressSupplier, v);
    private void ClearPiercingInProgressSupplierFilter() => _filterPiercingInProgressSupplier = null;

    private void TogglePiercingMonthlySupplierFilter(string? v)
        => _filterPiercingMonthlySupplier = ToggleFilterValue(_filterPiercingMonthlySupplier, v);
    private void ClearPiercingMonthlySupplierFilter() => _filterPiercingMonthlySupplier = null;

    private void ToggleFinishedOrderInProgressSupplierFilter(string? v)
        => _filterFinishedOrderInProgressSupplier = ToggleFilterValue(_filterFinishedOrderInProgressSupplier, v);
    private void ClearFinishedOrderInProgressSupplierFilter() => _filterFinishedOrderInProgressSupplier = null;

    private void ToggleFinishedOrderMonthlySupplierFilter(string? v)
        => _filterFinishedOrderMonthlySupplier = ToggleFilterValue(_filterFinishedOrderMonthlySupplier, v);
    private void ClearFinishedOrderMonthlySupplierFilter() => _filterFinishedOrderMonthlySupplier = null;

    // ---- 生产执行：实时委外在产（委外单位 / 工段 2 字段，筛选时按可见行重算合计） ----
    private List<SectionOutsourcePendingRowDto> GetVisibleOutsourcePendingRows()
    {
        var rows = _outsourcePendingData.Rows;
        if (_filterOutsourcePendingUnit == null && _filterOutsourcePendingSection == null) return rows;
        var matched = rows.Where(r => r.OutsourceUnit != "合计" && r.SectionName != "合计"
            && MatchFilterValue(_filterOutsourcePendingUnit, r.OutsourceUnit)
            && MatchFilterValue(_filterOutsourcePendingSection, r.SectionName)).ToList();
        if (matched.Count > 0)
            matched.Add(new SectionOutsourcePendingRowDto
            {
                OutsourceUnit = "合计",
                SectionName = "合计",
                NowInProduction = matched.Sum(r => r.NowInProduction)
            });
        return matched;
    }

    private void ToggleOutsourcePendingUnitFilter(string? v)
        => _filterOutsourcePendingUnit = ToggleFilterValue(_filterOutsourcePendingUnit, v);
    private void ClearOutsourcePendingUnitFilter() => _filterOutsourcePendingUnit = null;

    private void ToggleOutsourcePendingSectionFilter(string? v)
        => _filterOutsourcePendingSection = ToggleFilterValue(_filterOutsourcePendingSection, v);
    private void ClearOutsourcePendingSectionFilter() => _filterOutsourcePendingSection = null;

    // ---- 生产执行：月度委外数据（委外单位 / 工段 2 字段，筛选时按可见行重算 rowspan 与合计） ----
    private List<SectionOutsourceMonthlyRowDto> GetVisibleMonthlyOutsourceRows()
    {
        var rows = _monthlyOutsourceRows;
        if (_filterMonthlyOutsourceVendor == null && _filterMonthlyOutsourceSection == null) return rows;
        var matched = rows.Where(r => r.OutsourceVendor != "合计" && r.SectionName != "合计"
            && MatchFilterValue(_filterMonthlyOutsourceVendor, r.OutsourceVendor)
            && MatchFilterValue(_filterMonthlyOutsourceSection, r.SectionName)).ToList();
        if (matched.Count > 0)
        {
            var monthCount = matched.Max(r => r.Months.Count);
            var months = new List<SectionOutsourceMonthValueDto>(monthCount);
            for (var m = 0; m < monthCount; m++)
            {
                decimal send = 0m, recover = 0m, unprocessed = 0m;
                foreach (var r in matched)
                {
                    if (m < r.Months.Count && r.Months[m] != null)
                    {
                        send += r.Months[m].Send;
                        recover += r.Months[m].Recover;
                        unprocessed += r.Months[m].Unprocessed;
                    }
                }
                months.Add(new SectionOutsourceMonthValueDto { Send = send, Recover = recover, Unprocessed = unprocessed });
            }
            matched.Add(new SectionOutsourceMonthlyRowDto
            {
                OutsourceVendor = "合计",
                SectionName = "合计",
                Months = months,
                TotalSend = matched.Sum(r => r.TotalSend),
                TotalRecover = matched.Sum(r => r.TotalRecover),
                TotalUnprocessed = matched.Sum(r => r.TotalUnprocessed),
                NowInProduction = matched.Sum(r => r.NowInProduction)
            });
        }
        return matched;
    }

    private void ToggleMonthlyOutsourceVendorFilter(string? v)
    {
        _filterMonthlyOutsourceVendor = ToggleFilterValue(_filterMonthlyOutsourceVendor, v);
        BuildVendorRowspans();
    }

    private void ClearMonthlyOutsourceVendorFilter()
    {
        _filterMonthlyOutsourceVendor = null;
        BuildVendorRowspans();
    }

    private void ToggleMonthlyOutsourceSectionFilter(string? v)
    {
        _filterMonthlyOutsourceSection = ToggleFilterValue(_filterMonthlyOutsourceSection, v);
        BuildVendorRowspans();
    }

    private void ClearMonthlyOutsourceSectionFilter()
    {
        _filterMonthlyOutsourceSection = null;
        BuildVendorRowspans();
    }

    // ---- 生产执行：委外单位往来数据（委外单位 / 工段 2 字段） ----
    private void ToggleOutsourceTradeVendorFilter(string? v)
        => _filterOutsourceTradeVendor = ToggleFilterValue(_filterOutsourceTradeVendor, v);
    private void ClearOutsourceTradeVendorFilter() => _filterOutsourceTradeVendor = null;

    private void ToggleOutsourceTradeSectionFilter(string? v)
        => _filterOutsourceTradeSection = ToggleFilterValue(_filterOutsourceTradeSection, v);
    private void ClearOutsourceTradeSectionFilter() => _filterOutsourceTradeSection = null;

    // ---- 物料执行：供应商往来数据（供应商 1 字段） ----
    private void ToggleSupplierTradeNameFilter(string? v)
        => _filterSupplierTradeName = ToggleFilterValue(_filterSupplierTradeName, v);
    private void ClearSupplierTradeNameFilter() => _filterSupplierTradeName = null;

    // ---- 质量管理：不合格月度汇总（来源类型 / 责任类别 / 责任单位 3 字段，切换后按可见行重算 rowspan） ----
    private List<NcrMonthlyRowDto> GetVisibleNcrMonthlyRows()
        => _ncrMonthlyRows.Where(r =>
            MatchFilterValue(_filterNcrSource, r.SourceTypeDisplay)
            && MatchFilterValue(_filterNcrCategory, r.CategoryDisplay)
            && MatchFilterValue(_filterNcrDept, r.ResponsibleDept)).ToList();

    private void ToggleNcrSourceFilter(string? v)
    {
        _filterNcrSource = ToggleFilterValue(_filterNcrSource, v);
        ComputeNcrMonthlyRowspans();
    }

    private void ClearNcrSourceFilter()
    {
        _filterNcrSource = null;
        ComputeNcrMonthlyRowspans();
    }

    private void ToggleNcrCategoryFilter(string? v)
    {
        _filterNcrCategory = ToggleFilterValue(_filterNcrCategory, v);
        ComputeNcrMonthlyRowspans();
    }

    private void ClearNcrCategoryFilter()
    {
        _filterNcrCategory = null;
        ComputeNcrMonthlyRowspans();
    }

    private void ToggleNcrDeptFilter(string? v)
    {
        _filterNcrDept = ToggleFilterValue(_filterNcrDept, v);
        ComputeNcrMonthlyRowspans();
    }

    private void ClearNcrDeptFilter()
    {
        _filterNcrDept = null;
        ComputeNcrMonthlyRowspans();
    }

    // ========== 通用数据解包 ==========

    private static T? OkData<T>(ApiResponse<T> r) => r.Success ? r.Data : default;

    // ========== 打印 ==========

    private Task PrintTableAsync(string tableId, string title, string? cardKey = null)
        => PrintMultiTablesAsync(title, cardKey, tableId);

    /// <summary>
    /// 原料需求「待投料量汇总」打印：待投原料矩阵 + 成购（外购成品）矩阵两张表合成一份打印稿。
    /// ⚠️ 两张表同在一个容器内 → getTableHtml 只取首张表会把成购矩阵丢掉，故分别取 HTML 再拼接
    ///    （与工单用料页 MaterialPlanOverview.PrintSummaryTable 同口径）；无成购数据时不输出成购段。
    /// </summary>
    private async Task PrintPendingSummaryAsync()
    {
        try
        {
            var pending = await JS.InvokeAsync<string>("getTableHtml", "#report-pending-summary-pending");
            var purchase = await JS.InvokeAsync<string>("getTableHtml", "#report-pending-summary-purchase");
            if (string.IsNullOrEmpty(pending) && string.IsNullOrEmpty(purchase))
            {
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
                return;
            }
            var html = "";
            if (!string.IsNullOrEmpty(pending))
                html += "<div style=\"font-weight:600; margin-bottom:4px;\">待投原料</div>" + pending;
            if (!string.IsNullOrEmpty(purchase))
                html += "<div style=\"font-weight:600; margin:10px 0 4px;\">成购（外购成品）</div>" + purchase;
            await JS.InvokeVoidAsync("printRawHtml", html, "原料需求-待投料量汇总");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>
    /// 「当前负荷」卡单按钮打印：负荷量小表 + 两张交期预估小表合成一份打印稿。
    /// ⚠️ JS getTableHtml 只取容器内第一张表，故三表须分别取 HTML 再拼接。
    /// </summary>
    private Task PrintCurrentLoadAsync()
        => PrintMultiTablesAsync("业务总况-当前负荷", "report:current-load",
            "#report-current-load-table", "#report-delivery-estimate-0", "#report-delivery-estimate-1");

    /// <summary>多表打印：逐选择器取首张表 outerHTML 拼接（表间留白），一次输出到打印窗口。</summary>
    private async Task PrintMultiTablesAsync(string title, string? cardKey, params string[] selectors)
    {
        // 卡片折叠时表格未渲染：先展开再打印（getTableHtml 依赖 DOM 中的表格）
        if (cardKey != null && IsCardCollapsed(cardKey))
        {
            _cardCollapsed[cardKey] = false;
            try { await LocalStorage.SetItemAsync(CollapsedStorageKey, _cardCollapsed); }
            catch { }
            StateHasChanged();
            await Task.Delay(100);
        }
        try
        {
            var parts = new List<string>();
            foreach (var selector in selectors)
            {
                var html = await JS.InvokeAsync<string>("getTableHtml", selector);
                if (!string.IsNullOrEmpty(html)) parts.Add(html);
            }

            if (parts.Count == 0)
            {
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
                return;
            }
            await JS.InvokeVoidAsync("printRawHtml", string.Join("<div style=\"height:14px;\"></div>", parts), title);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>NCR 月度汇总横向 A4 打印（列宽，与 Ncrs 月度汇总打印口径一致）</summary>
    private async Task PrintNcrMonthlySummaryAsync()
    {
        if (_ncrMonthlyRows.Count == 0)
        {
            Snackbar.Add("暂无数据可打印", Severity.Warning);
            return;
        }
        // 卡片折叠时表格未渲染：先展开再打印（月度卡默认折叠）
        if (IsCardCollapsed("quality:ncr-monthly"))
        {
            _cardCollapsed["quality:ncr-monthly"] = false;
            try { await LocalStorage.SetItemAsync(CollapsedStorageKey, _cardCollapsed); }
            catch { }
            StateHasChanged();
            await Task.Delay(100);
        }
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#report-ncr-monthly-summary");
            if (!string.IsNullOrEmpty(html))
            {
                var printHtml = "<style>" +
                    "table{width:100%!important;table-layout:fixed!important;font-size:12px!important;border-collapse:collapse!important;}" +
                    "th,td{white-space:normal!important;padding:3px 4px!important;text-align:center!important;border:1px solid #333!important;}" +
                    "</style>" + html;
                await JS.InvokeVoidAsync("printRawHtml", printHtml, "不合格品月度汇总", "landscape");
            }
            else
            {
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 格式化 ==========

    /// <summary>
    /// Tab1 流量行「汇总/当前」列（订单级）：重量(kg)/金额(元)按 12 个月求和，单数由调用方给定后按 z单/x吨/y万 渲染。
    /// ⚠️ 单数不在此求和：接单量年度值=各月之和，出库量年度值=本年去重工单数（同工单跨月出库相加会重复计）。
    /// </summary>
    private MarkupString RenderYearTotalCell(int count, decimal[] weightKgByMonth, decimal[] amountYuanByMonth)
        => OrderOverviewFormatter.RenderInOutCell(count, weightKgByMonth.Sum(), amountYuanByMonth.Sum(), _showAmountInOut);

    /// <summary>Tab1 出库量「汇总」列（工单级）：按 （x工单）/y吨[/y万] 渲染。</summary>
    private MarkupString RenderYearTotalWorkOrderCell(int count, decimal[] weightKgByMonth, decimal[] amountYuanByMonth)
        => OrderOverviewFormatter.RenderInOutWorkOrderCell(count, weightKgByMonth.Sum(), amountYuanByMonth.Sum(), _showAmountInOut);

    // Tab3 采购待购（kg 取整，0 空）
    private static string FormatPendingWeight(decimal kg) => kg > 0 ? ((int)kg).ToString() : string.Empty;

    // Tab3 采购月度「购X/回Y」（t）
    private static string FormatPurchaseMonthlyCell(decimal buy, decimal ret)
    {
        if (buy <= 0 && ret <= 0) return string.Empty;
        var parts = new List<string>();
        if (buy > 0) parts.Add("购" + (buy / 1000m).ToString("F1"));
        if (ret > 0) parts.Add("回" + (ret / 1000m).ToString("F1"));
        return string.Join("/", parts);
    }
    private static string FormatNowInProgress(decimal kg) => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;

    // Tab3 穿孔：吨(t)/kg 取整/月度「发X/回Y」
    private static string FormatTon(decimal kg) => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;
    private static string FormatKg(decimal kg) => kg > 0 ? ((int)kg).ToString() : string.Empty;
    private static string FormatSendRecoverText(decimal send, decimal rec)
    {
        if (send <= 0 && rec <= 0) return string.Empty;
        var parts = new List<string>();
        if (send > 0) parts.Add("发" + (send / 1000m).ToString("F1"));
        if (rec > 0) parts.Add("回" + (rec / 1000m).ToString("F1"));
        return string.Join("/", parts);
    }

    // Tab4 近日/月度生产量（t）
    private static string FormatT(decimal kg) => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;

    // Tab4 月度委外「发X/回Y[退Z]」（t）
    private static string FormatSendRecoverText3(decimal send, decimal recover, decimal unprocessed)
    {
        if (send <= 0 && recover <= 0 && unprocessed <= 0) return string.Empty;
        var parts = new List<string>();
        if (send > 0) parts.Add("发" + (send / 1000m).ToString("F1"));
        if (recover > 0) parts.Add("回" + (recover / 1000m).ToString("F1"));
        if (unprocessed > 0) parts.Add("[退" + (unprocessed / 1000m).ToString("F1") + "]");
        return string.Join("/", parts);
    }
    private static string FormatNowInProduction(decimal weight) => weight > 0 ? (weight / 1000m).ToString("F1") : string.Empty;

    // Tab2 待投料矩阵（工单数 + 待投料吨）——⚠️ 计数口径是「工单数」，故文案显式写「工单」
    private static string FormatMatrixPending(int count, decimal weight)
        => count > 0 ? $"{count} 工单 / {weight / 1000m:F1}吨" : "-";
    private static string FormatMatrixPurchase(int count, decimal weight)
        => count > 0 ? $"{count} 工单 / {weight / 1000m:F1}吨" : "-";

    /// <summary>
    /// 成购矩阵渲染的行号（= <see cref="RawMaterialLockMatrixRows.PurchaseRows"/> 的**四行**：
    /// 未购 → 已购未至 → 已至在库 → 已出库未开卡），其余各行恒为 0 不渲染
    /// （2026-09-10 用户决策，防止误读为「成购横跨多档」；行序由 <c>PurchaseRows</c> 决定，不由全行集行序决定）。
    /// ⚠️ 2026-12 用户决策：成购对齐原料侧四档流转 = **四行**（成品未购 / 已购未至 / 已至在库 / 已出库未开卡）；
    ///    已出库未开卡只计生产领用出库 → 「直接销售出库」天然排除。服务端累加处同此（<c>GetPendingSummaryAsync</c> 按量分流分支）。
    /// </summary>
    private static int[] PurchaseMatrixRowIndices
        => RawMaterialLockMatrixRows.PurchaseRows
            .Select(k => Array.IndexOf(_matrixRemarkKeys, k))
            .ToArray();
}
