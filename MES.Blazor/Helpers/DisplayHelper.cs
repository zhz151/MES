using System.Text.RegularExpressions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Blazor.Components;
using MES.Blazor.Services;
using MudBlazor;

namespace MES.Blazor.Helpers;

/// <summary>
/// 显示帮助类，提供格式化、颜色映射等通用方法
/// 枚举中文显示统一委托给 EnumHelper（单一事实源）
/// </summary>
/// <remarks>
/// <b>双通道兜底契约（禁止新增分裂点）</b>：
/// <list type="bullet">
///   <item><b>DTO 可空显示属性</b>：数据层无值一律返回 <c>null</c>（前端自行兜底），不得返回 <c>""</c> 或 <c>"-"</c>；业务特判返回值的（如非正式成检 <c>ManufacturingStatusDisplay</c>）除外。</item>
///   <item><b>DisplayHelper 可空重载</b>：表现层占位符统一返回 <c>"-"</c>（如 <c>GetDeliveryStateText(DeliveryState?)</c>/<c>GetMaterialFormText(MaterialForm?)</c>/<c>GetShiftTypeText(ShiftType?)</c>）。</item>
///   <item>新字段三件套纪律不变：int→IntStatusDisplayHelper、枚举→EnumHelper/本类、字典→DictValueDefaults + enabled-values。</item>
/// </list>
/// </remarks>
public static class DisplayHelper
{
    /// <summary>
    /// 格式化 decimal 值，去除末尾无效零
    /// </summary>
    public static string FormatDecimal(decimal value) => value.ToString("G29");

    /// <summary>
    /// 格式化可空 decimal 值，去除末尾无效零
    /// </summary>
    public static string FormatNullableDecimal(decimal? value) => value?.ToString("G29") ?? "";

    /// <summary>
    /// 格式化规格（外径*壁厚），去除数值末尾无效零
    /// </summary>
    public static string FormatSpecification(string? specification)
    {
        if (string.IsNullOrEmpty(specification)) return "";
        var parts = specification.Split('*');
        if (parts.Length != 2) return specification;
        var od = decimal.TryParse(parts[0], out var odValue) ? odValue.ToString("G29") : parts[0];
        var wt = decimal.TryParse(parts[1], out var wtValue) ? wtValue.ToString("G29") : parts[1];
        return $"{od}*{wt}";
    }

    /// <summary>
    /// 格式化可空 int 值
    /// </summary>
    public static string FormatNullableInt(int? value) => value?.ToString() ?? "";

    /// <summary>
    /// 格式化可空 int 值：null 或 0 显示空（业务量字段 0 与未填等价，如合格量/缺陷量/加工量）
    /// </summary>
    public static string FormatNullableIntZeroAsEmpty(int? value) => value is > 0 ? value.Value.ToString() : "";

    /// <summary>
    /// 格式化可空 decimal 值：null 或 0 显示空
    /// </summary>
    public static string FormatNullableDecimalZeroAsEmpty(decimal? value) => value is > 0 ? value.Value.ToString("G29") : "";

    /// <summary>
    /// 列表页整型化：将可空 decimal 强制显示为整数（§10.7 支数/米数/重量/批次数）
    /// </summary>
    public static string FormatDecimalAsInt(decimal value) => ((int)value).ToString();

    /// <summary>
    /// 列表页整型化：将可空 decimal? 强制显示为整数
    /// </summary>
    public static string FormatNullableDecimalAsInt(decimal? value) => value.HasValue ? ((int)value.Value).ToString() : "";

    /// <summary>
    /// 列表页整型化：将可空 decimal? 强制显示为整数，null 或 0 显示空
    /// </summary>
    public static string FormatNullableDecimalAsIntZeroAsEmpty(decimal? value) => value is > 0 ? ((int)value.Value).ToString() : "";

    /// <summary>
    /// 检验数值显示：保留 1 位小数（AwayFromZero，仅显示层，不改写落库值）
    /// </summary>
    public static string FormatDecimal1(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("F1");

    /// <summary>
    /// 检验数值显示（可空版）：保留 1 位小数，null 显示空
    /// </summary>
    public static string FormatDecimal1(decimal? value) => value.HasValue ? FormatDecimal1(value.Value) : "";

    /// <summary>
    /// 检验数值显示：四舍五入取整（AwayFromZero，仅显示层，不改写落库值）
    /// </summary>
    public static string FormatDecimalIntRounded(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("F0");

    /// <summary>
    /// 检验数值显示（可空版）：四舍五入取整，null 显示空
    /// </summary>
    public static string FormatDecimalIntRounded(decimal? value) => value.HasValue ? FormatDecimalIntRounded(value.Value) : "";

    /// <summary>
    /// 数量/重量前端收敛：四舍五入保留≤1位小数并去除尾零（米数/合同重量/理算重量）
    /// </summary>
    public static string FormatWeight1(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("G29");

    /// <summary>
    /// 数量/重量前端收敛（可空版），null 显示空
    /// </summary>
    public static string FormatWeight1(decimal? value) => value.HasValue ? FormatWeight1(value.Value) : "";

    /// <summary>
    /// 数量/重量前端收敛（可空版）：null 或 0 显示空
    /// </summary>
    public static string FormatWeight1ZeroAsEmpty(decimal? value) => value is > 0 ? FormatWeight1(value.Value) : "";

    /// <summary>
    /// 生产量汇总单元格：总量(t) + 其中委外回收量(t)，如「60.0(25.0)」；
    /// 总量为 0 显示空；委外回收为 0 时只显示总量。kg 入参、按 t 保留 1 位小数。
    /// </summary>
    public static string FormatTonWithOutsource(decimal totalKg, decimal outsourceKg)
    {
        if (totalKg <= 0) return "";
        var total = Math.Round(totalKg / 1000m, 1, MidpointRounding.AwayFromZero).ToString("F1");
        return outsourceKg > 0
            ? $"{total}({Math.Round(outsourceKg / 1000m, 1, MidpointRounding.AwayFromZero).ToString("F1")})"
            : total;
    }

    /// <summary>
    /// 金额前端收敛：四舍五入保留≤2位小数并去除尾零（单价/总价）
    /// </summary>
    public static string FormatMoney2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("G29");

    /// <summary>
    /// 金额前端收敛（可空版），null 显示空
    /// </summary>
    public static string FormatMoney2(decimal? value) => value.HasValue ? FormatMoney2(value.Value) : "";

    /// <summary>
    /// 格式化可空日期值
    /// </summary>
    public static string FormatNullableDate(DateTime? value) => value?.ToString("yyyy-MM-dd") ?? "";

    /// <summary>括号片段匹配（不含嵌套括号），供 FormatPersonName 逐段剥离工号用</summary>
    private static readonly Regex PersonParenRegex = new(@"\(([^()]*)\)", RegexOptions.Compiled);

    /// <summary>
    /// 实名串「姓名(编号)」→ 纯姓名（NCR 反馈人/检验员等展示简化，去掉括号工号）。
    /// 支持多段串（多人以「、/，/,」分隔），逐段剥离：「张燕平(YG045)、赵路陈」→「张燕平、赵路陈」。
    /// 工号判定：括号内容全部为 ASCII 字母/数字/_/- 且含数字或大写字母（如 YG044）；不满足则原样保留（如「张三(夜班)」）。
    /// </summary>
    public static string FormatPersonName(string? display)
    {
        if (string.IsNullOrWhiteSpace(display)) return "";
        return PersonParenRegex.Replace(display.Trim(), m => IsEmployeeCode(m.Groups[1].Value) ? "" : m.Value).Trim();
    }

    /// <summary>括号内容是否为工号形态：≥2 位、仅 ASCII 字母/数字/_/- 且含数字或大写字母</summary>
    private static bool IsEmployeeCode(string inner)
        => inner.Length >= 2
           && inner.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-')
           && (inner.Any(char.IsDigit) || inner.Any(c => c is >= 'A' and <= 'Z'));

    // ========== 枚举文本（统一委托给 EnumHelper） ==========

    /// <summary>获取长度状态中文文本</summary>
    public static string GetLengthStatusText(LengthStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取长度状态中文文本（可空版本）</summary>
    public static string GetLengthStatusText(LengthStatus? status) => status.HasValue ? EnumHelper.GetDisplayName(status.Value) : "-";

    /// <summary>获取长度状态中文文本（字符串版本）</summary>
    public static string GetLengthStatusText(string? lengthStatus) => EnumHelper.GetDisplayName<LengthStatus>(lengthStatus);

    /// <summary>
    /// 获取工单长度状态中文文本。
    /// 2026-10-12：原由 (Fixed, 最小长度≠最大长度) 前端派生的「定尺（多）」已落库为独立枚举值
    /// <see cref="LengthStatus.MultiFixed"/>（工单创建时自动生成），故此处直接走枚举显示出口。
    /// </summary>
    public static string GetWorkOrderLengthStatusText(LengthStatus status)
        => GetLengthStatusText(status);

    /// <summary>获取交货状态中文文本</summary>
    public static string GetDeliveryStateText(DeliveryState state) => EnumHelper.GetDisplayName(state);

    /// <summary>获取交货状态中文文本（可空版本）</summary>
    public static string GetDeliveryStateText(DeliveryState? state) => state.HasValue ? EnumHelper.GetDisplayName(state.Value) : "-";

    /// <summary>获取交货状态中文文本（字符串版本）</summary>
    public static string GetDeliveryStateText(string? deliveryState) => EnumHelper.GetDisplayName<DeliveryState>(deliveryState);

    /// <summary>获取壁厚类型中文文本</summary>
    public static string GetWallThicknessTypeText(WallThicknessType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取壁厚类型中文文本（可空版本）</summary>
    public static string GetWallThicknessTypeText(WallThicknessType? type) => type.HasValue ? EnumHelper.GetDisplayName(type.Value) : "-";

    /// <summary>获取壁厚类型中文文本（字符串版本）</summary>
    public static string GetWallThicknessTypeText(string? wallThicknessType) => EnumHelper.GetDisplayName<WallThicknessType>(wallThicknessType);

    /// <summary>获取钢管制造类别中文文本</summary>
    public static string GetPipeManufacturingTypeText(PipeManufacturingType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取钢管制造类别中文文本（字符串版本）</summary>
    public static string GetPipeManufacturingTypeText(string? type) => EnumHelper.GetDisplayName<PipeManufacturingType>(type);

    /// <summary>获取结算方式中文文本</summary>
    public static string GetSettlementMethodText(SettlementMethod method) => EnumHelper.GetDisplayName(method);

    /// <summary>获取结算方式中文文本（可空版本）</summary>
    public static string GetSettlementMethodText(SettlementMethod? method) => method.HasValue ? EnumHelper.GetDisplayName(method.Value) : "-";

    /// <summary>获取结算方式中文文本（字符串版本）</summary>
    public static string GetSettlementMethodText(string? method) => EnumHelper.GetDisplayName<SettlementMethod>(method);

    /// <summary>获取计价单位中文文本（元/Kg·元/米·元/支）</summary>
    public static string GetPriceUnitText(PricingUnit unit) => EnumHelper.GetDisplayName(unit);

    /// <summary>获取计价单位中文文本（可空版本，空显示 -）</summary>
    public static string GetPriceUnitText(PricingUnit? unit) => unit.HasValue ? EnumHelper.GetDisplayName(unit.Value) : "-";

    /// <summary>获取计价单位中文文本（字符串版本）</summary>
    public static string GetPriceUnitText(string? unit) => EnumHelper.GetDisplayName<PricingUnit>(unit);

    /// <summary>获取订单状态中文文本</summary>
    public static string GetSalesOrderStatusText(SalesOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取采购订单状态中文文本</summary>
    public static string GetPurchaseOrderStatusText(PurchaseOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取工单状态中文文本</summary>
    public static string GetWorkOrderStatusText(WorkOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取批次状态中文文本（字符串版本）</summary>
    public static string GetBatchStatusText(string status) => EnumHelper.GetDisplayName<BatchStatus>(status);

    /// <summary>获取批次状态中文文本（枚举版本）</summary>
    public static string GetBatchStatusText(BatchStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取工段委外状态中文文本（字符串版本）</summary>
    public static string GetSectionOutsourceStatusText(string status) => EnumHelper.GetDisplayName<SectionOutsourceStatus>(status);

    /// <summary>获取工段委外状态中文文本（枚举版本）</summary>
    public static string GetSectionOutsourceStatusText(SectionOutsourceStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取生产类型中文文本（字符串版本）</summary>
    public static string GetProductionTypeText(string? productionType) => EnumHelper.GetDisplayName<ProductionType>(productionType);

    /// <summary>获取生产类型中文文本（枚举版本）</summary>
    public static string GetProductionTypeText(ProductionType productionType) => EnumHelper.GetDisplayName(productionType);

    /// <summary>获取生产类型中文文本（可空版本）</summary>
    public static string GetProductionTypeText(ProductionType? productionType) => productionType.HasValue ? EnumHelper.GetDisplayName(productionType.Value) : "-";

    /// <summary>获取成品检验工段中文文本（存入/传入的均为检验工段英文 Key）</summary>
    public static string GetInspectionItemText(string? itemKey)
        => SectionKeys.ToChinese(InspectionItemDefs.ToSectionKey(itemKey)) ?? "-";

    /// <summary>获取成检类型中文文本</summary>
    public static string GetInspectionTypeText(InspectionStage? type) => type.HasValue ? EnumHelper.GetDisplayName(type.Value) : "-";

    /// <summary>获取成检类型中文文本（生产模式名称版本，由名称推导）
    /// ⚠️ 2026-11-01：「预检」已删除 → 非「成检」生产模式显示 "-"</summary>
    public static string GetInspectionTypeText(string? processName)
        => InspectionModeHelper.IsFinalInspectionMode(processName)
            ? EnumHelper.GetDisplayName(InspectionStage.FormalInspection)
            : "-";

    /// <summary>获取设备生命周期状态中文文本（字符串版本）</summary>
    public static string GetLifecycleStatusText(string? status) => EnumHelper.GetDisplayName<LifecycleStatus>(status);

    /// <summary>获取设备生命周期状态中文文本（枚举版本）</summary>
    public static string GetLifecycleStatusText(LifecycleStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取设备作用类型中文文本（字符串版本）</summary>
    public static string GetUsageTypeText(string? usageType) => EnumHelper.GetDisplayName<UsageType>(usageType);

    /// <summary>获取设备作用类型中文文本（枚举版本）</summary>
    public static string GetUsageTypeText(UsageType usageType) => EnumHelper.GetDisplayName(usageType);

    /// <summary>获取设备运行状态中文文本（字符串版本）</summary>
    public static string GetRunningStatusText(string? status) => EnumHelper.GetDisplayName<RunningStatus>(status);

    /// <summary>获取设备运行状态中文文本（枚举版本）</summary>
    public static string GetRunningStatusText(RunningStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取设备任务状态中文文本（字符串版本）</summary>
    public static string GetEquipmentTaskStatusText(string? status) => EnumHelper.GetDisplayName<EquipmentTaskStatus>(status);

    /// <summary>获取设备任务状态中文文本（枚举版本）</summary>
    public static string GetEquipmentTaskStatusText(EquipmentTaskStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取维修工单状态中文文本（字符串版本）</summary>
    public static string GetRepairOrderStatusText(string? status) => EnumHelper.GetDisplayName<RepairOrderStatus>(status);

    /// <summary>获取维修工单状态中文文本（枚举版本）</summary>
    public static string GetRepairOrderStatusText(RepairOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取优先级别中文文本（字符串版本）</summary>
    public static string GetPriorityText(string? priority) => EnumHelper.GetDisplayName<RepairPriority>(priority);

    /// <summary>获取优先级别中文文本（枚举版本）</summary>
    public static string GetPriorityText(RepairPriority priority) => EnumHelper.GetDisplayName(priority);

    /// <summary>获取委外加工明细状态中文文本</summary>
    public static string GetSubcontractProcessStatusText(SubcontractOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取委外加工单状态中文文本</summary>
    public static string GetSubcontractOrderStatusText(SubcontractOrderStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取受托加工登记状态中文文本</summary>
    public static string GetEntrustedProcessingStatusText(EntrustedProcessingStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取出库类型中文文本（枚举版本）</summary>
    public static string GetOutboundTypeText(OutboundType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取出库类型中文文本（字符串版本）</summary>
    public static string GetOutboundTypeText(string? type) => EnumHelper.GetDisplayName<OutboundType>(type);

    /// <summary>获取出库领料类别中文文本（本工单/其它工单/非工单，仅生产领料出库有效）</summary>
    public static string GetOutboundUsageDestinationText(OutboundUsageDestination? destination)
        => destination.HasValue ? EnumHelper.GetDisplayName(destination.Value) : "";

    /// <summary>获取用料计划状态中文文本</summary>
    public static string GetMaterialPlanStatusText(MaterialPlanStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取物料形态中文文本（荒管/半成品/成品管/圆棒）</summary>
    public static string GetMaterialFormText(MaterialForm form) => EnumHelper.GetDisplayName(form);

    /// <summary>获取物料形态中文文本（可空枚举版本）</summary>
    public static string GetMaterialFormText(MaterialForm? form) => form.HasValue ? EnumHelper.GetDisplayName(form.Value) : "-";

    /// <summary>获取物料形态中文文本（字符串版本）</summary>
    public static string GetMaterialFormText(string? form) => EnumHelper.GetDisplayName<MaterialForm>(form);

    /// <summary>获取成品归属中文文本（备料/订单成品/临界成品）</summary>
    public static string GetOrderMatchText(OrderMatch match) => EnumHelper.GetDisplayName(match);

    /// <summary>获取成品归属中文文本（可空枚举版本）</summary>
    public static string GetOrderMatchText(OrderMatch? match) => match.HasValue ? EnumHelper.GetDisplayName(match.Value) : "-";

    /// <summary>获取成品归属中文文本（字符串版本）</summary>
    public static string GetOrderMatchText(string? match) => EnumHelper.GetDisplayName<OrderMatch>(match);

    /// <summary>获取单据编号方式中文文本（只读/编辑）</summary>
    public static string GetNumberingEditModeText(NumberingEditMode mode) => EnumHelper.GetDisplayName(mode);

    /// <summary>获取单据编号方式中文文本（可空版本）</summary>
    public static string GetNumberingEditModeText(NumberingEditMode? mode) => mode.HasValue ? EnumHelper.GetDisplayName(mode.Value) : "-";

    /// <summary>获取单据编号方式中文文本（字符串版本）</summary>
    public static string GetNumberingEditModeText(string? mode) => EnumHelper.GetDisplayName<NumberingEditMode>(mode);

    /// <summary>获取成品包装入库向中文文本（成品库/备料库）</summary>
    public static string GetPackagingDestinationText(PackagingDestination destination) => EnumHelper.GetDisplayName(destination);

    /// <summary>获取成品包装入库向中文文本（字符串版本）</summary>
    public static string GetPackagingDestinationText(string? destination) => EnumHelper.GetDisplayName<PackagingDestination>(destination);

    /// <summary>获取要求类型中文文本</summary>
    public static string GetRequirementTypeText(RequirementType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取不合格流向中文文本（物料实际去向，检验记录带出）</summary>
    public static string GetFlowDirectionText(FlowDirection direction) => EnumHelper.GetDisplayName(direction);

    /// <summary>
    /// 获取处置方式中文文本（字典 NcrDisposalKey，可扩展档位；配置表优先，静态兜底）。
    /// 多选逗号分隔逐项转中文、以「、」拼接。
    /// </summary>
    public static string GetDisposalText(string? disposal)
    {
        if (string.IsNullOrWhiteSpace(disposal)) return "";
        return string.Join("、", disposal
            .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, k) ?? k));
    }

    /// <summary>获取NCR状态中文文本</summary>
    public static string GetNcrStatusText(NcrStatus status) => EnumHelper.GetDisplayName(status);

    /// <summary>获取严重级别中文文本</summary>
    public static string GetSeverityLevelText(SeverityLevel level) => EnumHelper.GetDisplayName(level);

    /// <summary>获取验证结果中文文本</summary>
    public static string GetVerifyResultText(VerifyResult result) => EnumHelper.GetDisplayName(result);

    /// <summary>获取投料类型中文文本</summary>
    public static string GetInputTypeText(BatchInputType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取投料类型中文文本（可空版本）</summary>
    public static string GetInputTypeText(BatchInputType? type) => type.HasValue ? EnumHelper.GetDisplayName(type.Value) : "-";

    /// <summary>获取对外加工入库类型中文文本（客户来料/本厂产检/其它）</summary>
    public static string GetEntrustedInboundTypeText(EntrustedInboundType type) => EnumHelper.GetDisplayName(type);

    /// <summary>获取对外加工入库类型中文文本（可空版本）</summary>
    public static string GetEntrustedInboundTypeText(EntrustedInboundType? type) => type.HasValue ? EnumHelper.GetDisplayName(type.Value) : "-";

    /// <summary>获取对外加工出库类型中文文本（对外料投产/未加工退货/对外品交付）</summary>
    public static string GetEntrustedOutboundTypeText(EntrustedOutboundType type) => EnumHelper.GetDisplayName(type);

    // ========== 非枚举文本（保持独立映射） ==========

    /// <summary>
    /// 获取布尔值中文显示
    /// </summary>
    public static string GetYesNoText(bool value) => value ? "是" : "否";

    /// <summary>布尔列筛选选项统一出口（Value="True"/"False"，Display=是/否），供列定义 EnumOptions 使用</summary>
    public static List<EnumOption> GetBoolOptions() => new()
    {
        new("True", "是"),
        new("False", "否"),
    };

    /// <summary>布尔列筛选上下文选项统一出口：Value="True"/"False"，显示走列参数化标签（BoolTrueLabel/BoolFalseLabel，兜底是/否）</summary>
    public static List<ExcelFilterOption> GetBoolFilterOptions(ColumnDef col) => new()
    {
        new() { Value = "True", Display = col.BoolTrueLabel ?? "是", Count = 0 },
        new() { Value = "False", Display = col.BoolFalseLabel ?? "否", Count = 0 },
    };

    /// <summary>
    /// 获取工段完工状态中文文本
    /// </summary>
    public static string GetSectionCompletedText(bool? completed) => completed switch
    {
        true => "完工",
        false => "生产中",
        null => ""
    };

    /// <summary>
    /// 获取入库来源中文文本（字典字段，2026-11-16 由枚举改为字典，取值见 InboundSourceKeys）
    /// </summary>
    public static string GetInboundSourceText(string? inboundSource)
        => DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, inboundSource) ?? "-";

    /// <summary>
    /// 获取技术要求中文文本（数据库字符串字段）
    /// </summary>
    public static string GetTechnicalRequirementsText(string? technicalRequirements)
        => EnumHelper.GetDisplayName<RequirementType>(technicalRequirements);

    /// <summary>
    /// 获取技术要求中文文本（RequirementType 枚举）
    /// </summary>
    public static string GetTechnicalRequirementsText(RequirementType technicalRequirements)
        => EnumHelper.GetDisplayName(technicalRequirements);

    /// <summary>
    /// 获取有效流转状态中文文本（int 字段）
    /// </summary>
    public static string GetFlowStatusText(int status) => IntStatusDisplayHelper.GetInputStatusText(status);

    /// <summary>
    /// 获取执行阶段中文文本（int 字段，执行阶段 5 档：0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验）
    /// </summary>
    public static string GetScheduleStageText(int stage) => IntStatusDisplayHelper.GetScheduleStageText(stage);

    /// <summary>
    /// 获取排程计划覆盖档位中文文本（WorkOrderPlan.ScheduleStage，5 档：0=工单完成 1=原料锁定 2=生产执行 3=成品检验 4=工单暂停）
    /// </summary>
    public static string GetPlanScheduleStageText(int stage) => IntStatusDisplayHelper.GetPlanScheduleStageText(stage);

    /// <summary>冷轧完工要求中文显示（数据库字符串字段，Model B 层级档位，优先急 > 顺位急 > 待料急）</summary>
    public static string GetCompletionTypeText(string? ct) => ct switch
    {
        "CrOnly" => "优先急",
        "Urgent" or "Partial1" => "优先急/顺位急",
        "Partial2" => "优先急/顺位急/待料急",
        "Partial3" => "优先急/顺位急/待料急/顺",
        "All" => "全量",
        _ => "",
    };

    /// <summary>冷轧排程类型中文显示（数据库字符串字段，Model B 层级档位，优先急 > 顺位急 > 待料急）</summary>
    public static string GetRollTypeText(string? rollType) => rollType switch
    {
        "CrOnly" => "优先急",
        "Urgent" or "Partial1" => "优先急/顺位急",
        "Partial2" => "优先急/顺位急/待料急",
        "Partial3" => "优先急/顺位急/待料急/顺",
        "All" or "Subsequent" => "全量",
        _ => "",
    };

    // ========== 状态筛选选项与颜色 ==========

    /// <summary>原始投料/有效流转/主号投料状态筛选选项（int 字段）</summary>
    public static List<EnumOption> GetFlowStatusOptions()
        => IntStatusDisplayHelper.GetInputStatusOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>执行阶段筛选选项（summary 5 档）</summary>
    public static List<EnumOption> GetScheduleStageOptions()
        => IntStatusDisplayHelper.GetScheduleStageOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>订单执行阶段筛选选项（6 档，简写：未排/原锁/在产/成检/暂停/完成）</summary>
    public static List<EnumOption> GetOrderScheduleStageOptions()
        => IntStatusDisplayHelper.GetOrderScheduleStageOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>计划覆盖档位筛选选项（5 档）</summary>
    public static List<EnumOption> GetPlanScheduleStageOptions()
        => IntStatusDisplayHelper.GetPlanScheduleStageOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>入库状态筛选选项（3 档：工单/订单级）</summary>
    public static List<EnumOption> GetWarehousingStatusOptions()
        => IntStatusDisplayHelper.GetWarehousingStatusOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>用料计划状态筛选选项（int 字段，MaterialPlanStatus 4 档：0=未计划 1=部分 2=满足 3=超量）</summary>
    public static List<EnumOption> GetMaterialPlanStatusOptions()
        => IntStatusDisplayHelper.GetMaterialPlanStatusOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>用料计划执行状况筛选选项（int 字段，G4~G10 七种用料 5 档：0=无计划 1=未执行 2=部分 3=已完成 4=异常）</summary>
    public static List<EnumOption> GetPlanExecutionStatusOptions()
        => IntStatusDisplayHelper.GetPlanExecutionStatusOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>主号计划执行状态筛选选项（int 字段，4 档：0=无计划 1=未执行 2=执行中 3=计划落实）</summary>
    public static List<EnumOption> GetMaterialPlanExecutionStatusOptions()
        => IntStatusDisplayHelper.GetMaterialPlanExecutionStatusOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>用投料核查筛选选项（int 字段，2 档：0=「-」正常 1=疑问）</summary>
    public static List<EnumOption> GetPlanInputConsistencyOptions()
        => IntStatusDisplayHelper.GetPlanInputConsistencyOptions()
                                 .Select(o => new EnumOption(o.Value, o.DisplayName))
                                 .ToList();

    /// <summary>执行阶段颜色（summary 5 档）</summary>
    public static Color GetScheduleStageColor(int stage) => stage switch
    {
        0 => Color.Error,       // 工单暂停
        1 => Color.Success,     // 工单完成（闭环）
        2 => Color.Warning,     // 原料锁定（待料）
        3 => Color.Info,        // 生产执行
        4 => Color.Primary,     // 成品检验
        _ => Color.Default
    };

    /// <summary>原锁类型颜色（三类中性色区分：完善用料/执行用料/质量补料，不表达风险强弱）</summary>
    public static Color GetRawMaterialLockRemarkColor(string? remarkKey) => RawMaterialLockRemarkKeys.ToKey(remarkKey) switch
    {
        RawMaterialLockRemarkKeys.ImprovePlan => Color.Primary,      // 完善用料
        RawMaterialLockRemarkKeys.ExecutePlan => Color.Secondary,    // 执行用料
        RawMaterialLockRemarkKeys.QualityReplenish => Color.Tertiary, // 质量补料
        _ => Color.Default
    };

    /// <summary>紧急性颜色（字典 UrgencyLevelKey，全系统统一出口）</summary>
    public static Color GetUrgencyColor(string? urgency) => urgency switch
    {
        UrgencyLevelKeys.APlusUrgent => Color.Error,     // A+急
        UrgencyLevelKeys.AUrgent => Color.Warning,       // A急
        UrgencyLevelKeys.BOrder => Color.Info,           // B顺
        _ => Color.Default                               // C缓 / D缓 / E停 / 空
    };

    /// <summary>投料状态颜色（int 字段 4 档：0=未投料 1=部分 2=满足 3=超量，超量视为满足）</summary>
    public static Color GetInputStatusColor(int status) => status switch
    {
        0 => Color.Default,
        1 => Color.Warning,
        2 or 3 => Color.Success,
        _ => Color.Default
    };

    /// <summary>冷轧完工要求筛选选项（Model B 层级档位，优先急 > 顺位急 > 待料急）</summary>
    public static List<EnumOption> GetCompletionTypeOptions() => new()
    {
        new("CrOnly", "优先急"), new("Urgent", "优先急/顺位急"), new("Partial2", "优先急/顺位急/待料急"),
        new("Partial3", "优先急/顺位急/待料急/顺"), new("All", "全量"), new("None", "-")
    };

    /// <summary>冷轧排程类型筛选选项（Model B 层级档位，优先急 > 顺位急 > 待料急）</summary>
    public static List<EnumOption> GetRollTypeOptions() => new()
    {
        new("CrOnly", "优先急"), new("Urgent", "优先急/顺位急"), new("Partial2", "优先急/顺位急/待料急"),
        new("Partial3", "优先急/顺位急/待料急/顺"), new("All", "全量"), new("None", "-")
    };

    /// <summary>排程档位筛选选项（批次实际档位，V5.26 档位序 优先急 &gt; 顺位急 &gt; 待料急 &gt; 顺 &gt; 带 &gt; 略，文本统一走 IntStatusDisplayHelper）</summary>
    public static List<EnumOption> GetScheduleTierOptions() =>
        new[] { 1, 2, 3, 4, 5, 6 }
            .Select(t => new EnumOption(IntStatusDisplayHelper.GetScheduleTierText(t), IntStatusDisplayHelper.GetScheduleTierText(t)))
            .ToList();

    /// <summary>批次计划薄表等级筛选选项（档位序：优先急/顺位急/待料急/一般/略，对应 PlanFlowLevelDisplay 五档，文本统一走 IntStatusDisplayHelper）</summary>
    public static List<EnumOption> GetPlanFlowLevelOptions() =>
        new[] { 1, 2, 3, 4, 5 }
            .Select(l => new EnumOption(IntStatusDisplayHelper.GetPlanFlowLevelText(l), IntStatusDisplayHelper.GetPlanFlowLevelText(l)))
            .ToList();

    // ========== 公差格式化 ==========

    /// <summary>
    /// 格式化公差显示（例：-0.5/+0.5）
    /// </summary>
    public static string FormatTolerance(decimal negative, decimal positive)
    {
        return $"-{negative.ToString("G29")}/+{positive.ToString("G29")}";
    }

    // ========== 颜色映射 ==========

    /// <summary>获取订单状态颜色</summary>
    public static Color GetSalesOrderStatusColor(SalesOrderStatus status)
    {
        return status switch
        {
            SalesOrderStatus.Pending => Color.Warning,
            SalesOrderStatus.Confirmed => Color.Success,
            _ => Color.Default
        };
    }

    /// <summary>获取采购订单状态颜色</summary>
    public static Color GetPurchaseOrderStatusColor(PurchaseOrderStatus status)
    {
        return status switch
        {
            PurchaseOrderStatus.Open => Color.Info,
            PurchaseOrderStatus.Partial => Color.Warning,
            PurchaseOrderStatus.Completed => Color.Success,
            PurchaseOrderStatus.OverReceived => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取工单状态对应的颜色</summary>
    public static Color GetWorkOrderStatusColor(WorkOrderStatus status)
    {
        return status switch
        {
            WorkOrderStatus.NotGenerated => Color.Default,
            WorkOrderStatus.Confirmed => Color.Success,
            WorkOrderStatus.Pending => Color.Warning,
            _ => Color.Default
        };
    }

    /// <summary>获取批次状态对应的颜色（字符串版本）</summary>
    public static Color GetBatchStatusColor(string status)
    {
        return status switch
        {
            "None" => Color.Default,
            "InProgress" => Color.Info,
            "InFinalInspection" => Color.Warning,
            "Completed" => Color.Success,
            "Suspended" => Color.Warning,
            _ => Color.Default
        };
    }

    /// <summary>获取批次状态对应的颜色（枚举版本）</summary>
    public static Color GetBatchStatusColor(BatchStatus status)
    {
        return status switch
        {
            BatchStatus.None => Color.Default,
            BatchStatus.InProgress => Color.Info,
            BatchStatus.InFinalInspection => Color.Warning,
            BatchStatus.Completed => Color.Success,
            BatchStatus.Suspended => Color.Warning,
            _ => Color.Default
        };
    }

    /// <summary>获取工段委外状态颜色（字符串版本）</summary>
    public static Color GetSectionOutsourceStatusColor(string status)
    {
        return status switch
        {
            "PendingRecovery" => Color.Warning,
            "Recovered" => Color.Success,
            "PartialRecovery" => Color.Info,
            "Virtual" => Color.Default,
            _ => Color.Default
        };
    }

    /// <summary>获取工段委外状态颜色（枚举版本）</summary>
    public static Color GetSectionOutsourceStatusColor(SectionOutsourceStatus status)
    {
        return status switch
        {
            SectionOutsourceStatus.PendingRecovery => Color.Warning,
            SectionOutsourceStatus.Recovered => Color.Success,
            SectionOutsourceStatus.PartialRecovery => Color.Info,
            SectionOutsourceStatus.Virtual => Color.Default,
            _ => Color.Default
        };
    }

    /// <summary>获取设备生命周期状态颜色（字符串版本）</summary>
    public static Color GetLifecycleStatusColor(string? status)
    {
        return status switch
        {
            "Active" => Color.Success,
            "Standby" => Color.Warning,
            "Scrapped" => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取设备生命周期状态颜色（枚举版本）</summary>
    public static Color GetLifecycleStatusColor(LifecycleStatus status)
    {
        return status switch
        {
            LifecycleStatus.Active => Color.Success,
            LifecycleStatus.Standby => Color.Warning,
            LifecycleStatus.Scrapped => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取设备运行状态颜色（字符串版本）</summary>
    public static Color GetRunningStatusColor(string? status)
    {
        return status switch
        {
            "Normal" => Color.Success,
            "Pending" => Color.Warning,
            "InProgress" => Color.Info,
            _ => Color.Default
        };
    }

    /// <summary>获取设备运行状态颜色（枚举版本）</summary>
    public static Color GetRunningStatusColor(RunningStatus status)
    {
        return status switch
        {
            RunningStatus.Normal => Color.Success,
            RunningStatus.Pending => Color.Warning,
            RunningStatus.InProgress => Color.Info,
            _ => Color.Default
        };
    }

    /// <summary>获取设备任务状态颜色（字符串版本）</summary>
    public static Color GetEquipmentTaskStatusColor(string? status)
    {
        return status switch
        {
            "NotApplicable" => Color.Default,
            "Pending" => Color.Warning,
            "Normal" => Color.Success,
            "Overdue" => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取设备任务状态颜色（枚举版本）</summary>
    public static Color GetEquipmentTaskStatusColor(EquipmentTaskStatus status)
    {
        return status switch
        {
            EquipmentTaskStatus.NotApplicable => Color.Default,
            EquipmentTaskStatus.Pending => Color.Warning,
            EquipmentTaskStatus.Normal => Color.Success,
            EquipmentTaskStatus.Overdue => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取维修工单状态颜色（字符串版本）</summary>
    public static Color GetRepairOrderStatusColor(string? status)
    {
        return status switch
        {
            "Pending" => Color.Warning,
            "InProgress" => Color.Info,
            "Completed" => Color.Success,
            _ => Color.Default
        };
    }

    /// <summary>获取维修工单状态颜色（枚举版本）</summary>
    public static Color GetRepairOrderStatusColor(RepairOrderStatus status)
    {
        return status switch
        {
            RepairOrderStatus.Pending => Color.Warning,
            RepairOrderStatus.InProgress => Color.Info,
            RepairOrderStatus.Completed => Color.Success,
            _ => Color.Default
        };
    }

    /// <summary>获取优先级别颜色（字符串版本）</summary>
    public static Color GetPriorityColor(string? priority)
    {
        return priority switch
        {
            "Emergency" => Color.Error,
            "Urgent" => Color.Warning,
            "Normal" => Color.Default,
            _ => Color.Default
        };
    }

    /// <summary>获取优先级别颜色（枚举版本）</summary>
    public static Color GetPriorityColor(RepairPriority priority)
    {
        return priority switch
        {
            RepairPriority.Emergency => Color.Error,
            RepairPriority.Urgent => Color.Warning,
            RepairPriority.Normal => Color.Default,
            _ => Color.Default
        };
    }

    /// <summary>获取委外加工单状态颜色</summary>
    public static Color GetSubcontractOrderStatusColor(SubcontractOrderStatus status)
    {
        return status switch
        {
            SubcontractOrderStatus.Sent => Color.Info,
            SubcontractOrderStatus.PartialReturned => Color.Warning,
            SubcontractOrderStatus.Completed => Color.Success,
            SubcontractOrderStatus.OverReceived => Color.Error,
            _ => Color.Default
        };
    }

    /// <summary>获取受托加工登记状态颜色</summary>
    public static Color GetEntrustedProcessingStatusColor(EntrustedProcessingStatus status)
    {
        return status switch
        {
            EntrustedProcessingStatus.Registered => Color.Default,
            EntrustedProcessingStatus.Processing => Color.Info,
            EntrustedProcessingStatus.CompletionDoubt => Color.Warning,
            EntrustedProcessingStatus.Completed => Color.Success,
            _ => Color.Default
        };
    }

    // ========== 枚举选项辅助（从 EnumHelper 生成，按 DisplayOrder 排序） ==========

    /// <summary>
    /// 从 EnumHelper 生成列筛选下拉选项列表，确保筛选文本与显示文本一致；
    /// 顺序按配置表 DisplayOrder（未配置则静态注册顺序）
    /// </summary>
    public static List<EnumOption> GetEnumFilterOptions<T>() where T : struct, Enum
        => EnumHelper.GetDisplayOptions<T>()
                     .Select(o => new EnumOption(o.Value, o.DisplayName))
                     .ToList();

    /// <summary>
    /// 表单下拉选项（Value=枚举值名、Display=中文），按 DisplayOrder 排序。
    /// 页面循环：@foreach (var opt in DisplayHelper.GetEnumOptions&lt;MyEnum&gt;())
    /// </summary>
    public static List<EnumOption> GetEnumOptions<T>() where T : struct, Enum
        => EnumHelper.GetDisplayOptions<T>()
                     .Select(o => new EnumOption(o.Value, o.DisplayName))
                     .ToList();

    /// <summary>
    /// 纯录入场景的「长度状态」下拉选项：排除工单层专用的 <see cref="LengthStatus.MultiFixed"/>（多种定尺）。
    /// MultiFixed 由工单创建时「组内均为定尺但各支长度不一致」自动生成，不作为任何录入页的可选值。
    /// ⚠️ 仅用于「值完全由用户选定」的页面；若该字段会从工单带入（如批次创建/编辑、成品计划创建），
    /// 必须继续用 GetEnumOptions（全量），否则带入 MultiFixed 时下拉无匹配项会显示空白。
    /// </summary>
    public static List<EnumOption> GetInputLengthStatusOptions()
        => GetEnumOptions<LengthStatus>()
            .Where(o => o.Value != nameof(LengthStatus.MultiFixed))
            .ToList();

    // ========== string 类型枚举映射（非 C# enum，string 存储） ==========

    /// <summary>
    /// 数据来源类型中文显示：SCAN→扫码, MANUAL→手动；空值按手工处理显示「手动」（委托 Core 统一出口）。
    /// </summary>
    public static string GetDataSourceText(string? dataSource)
        => string.IsNullOrWhiteSpace(dataSource) ? "手动" : StringEnumDisplayHelper.GetDataSourceText(dataSource);

    /// <summary>
    /// 数据来源列筛选下拉选项（SCAN→扫码, MANUAL→手动），统一出口
    /// </summary>
    public static List<EnumOption> GetDataSourceOptions()
        => new() { new("SCAN", "扫码"), new("MANUAL", "手动") };

    // ========== 定尺切割长度匹配标识（CutLengthMatchType） ==========

    /// <summary>
    /// 定尺切割长度匹配标识中文（委托 Core 统一出口）；null（不适用）→ 空串
    /// </summary>
    public static string GetCutLengthMatchText(CutLengthMatchType? match) => CutLengthMatchHelper.GetText(match);

    /// <summary>
    /// 定尺切割长度匹配标识 MudChip 颜色：完全匹配=绿 / 不适用=默认
    /// </summary>
    public static Color GetCutLengthMatchColor(CutLengthMatchType? match) => match switch
    {
        CutLengthMatchType.FullMatch => Color.Success,
        _ => Color.Default
    };

    /// <summary>
    /// 定尺切割长度匹配标识列筛选下拉选项（Value=枚举名、Display=中文）
    /// </summary>
    public static List<EnumOption> GetCutLengthMatchOptions()
        => new() { new(nameof(CutLengthMatchType.FullMatch), "完全匹配") };

    /// <summary>
    /// 报工模板类型中文显示（字符串版本）
    /// </summary>
    public static string GetReportTypeText(string? reportType) => EnumHelper.GetDisplayName<ReportTemplateType>(reportType);

    /// <summary>
    /// 报工模板类型中文显示（枚举版本）
    /// </summary>
    public static string GetReportTypeText(ReportTemplateType type) => EnumHelper.GetDisplayName(type);

    /// <summary>
    /// 班次中文显示（字符串版本）
    /// </summary>
    public static string GetShiftTypeText(string? shift) => EnumHelper.GetDisplayName<ShiftType>(shift);

    /// <summary>
    /// 班次中文显示（枚举版本）
    /// </summary>
    public static string GetShiftTypeText(ShiftType shift) => EnumHelper.GetDisplayName(shift);

    /// <summary>
    /// 班次中文显示（可空枚举版本）
    /// </summary>
    public static string GetShiftTypeText(ShiftType? shift) => shift.HasValue ? EnumHelper.GetDisplayName(shift.Value) : "-";

    /// <summary>
    /// 产类中文显示（数据库字符串字段，存稳定英文 Key）：RoughTube→荒管, InProgress→在制, Finished→成品。
    /// 空值/未知默认显示"在制"（与存量 `?? "在制"` 口径一致）。
    /// </summary>
    public static string GetProductStatusText(string? productStatus)
        => DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, productStatus) ?? "在制";

    /// <summary>产类颜色映射（字符串字段存稳定英文 Key）</summary>
    public static Color GetProductStatusColor(string? productStatus) => productStatus switch
    {
        ProductStatuses.RoughTube => Color.Primary,
        ProductStatuses.Finished => Color.Success,
        _ => Color.Default
    };

    /// <summary>
    /// 段落类别类型中文显示（配置驱动 3 类）：Cold→冷轧, Section→普通工段, Fixed→检验。
    /// 空值/未知默认"-"（存量旧段落由同步机制清理前兜底）。
    /// </summary>
    public static string GetParagraphCategoryTypeText(string? categoryType) => categoryType switch
    {
        ParagraphCategoryTypes.Cold => "冷轧",
        ParagraphCategoryTypes.Section => "普通工段",
        ParagraphCategoryTypes.Fixed => "检验",
        _ => "-"
    };
}
