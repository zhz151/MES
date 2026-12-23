namespace MES.Core.Constants;

/// <summary>
/// 打印模式大类（「系统-打印配置」页面按此分组展示）。
/// 2026-12-20 新增。
/// </summary>
public static class PrintTitleModes
{
    /// <summary>列表打印：批量列表 PDF（TablePrintHelper）</summary>
    public const string ListPdf = "ListPdf";

    /// <summary>单据打印：单据式 PDF（各 *PrintHelper 自建 QuestPDF）</summary>
    public const string DocumentPdf = "DocumentPdf";

    /// <summary>报表打印：前端 HTML 报表/汇总卡片打印</summary>
    public const string ReportHtml = "ReportHtml";

    public sealed record PrintTitleMode(string Key, string DisplayName);

    public static readonly IReadOnlyList<PrintTitleMode> All = new[]
    {
        new PrintTitleMode(ListPdf, "列表打印"),
        new PrintTitleMode(DocumentPdf, "单据打印"),
        new PrintTitleMode(ReportHtml, "报表打印"),
    };

    public static string GetDisplayName(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return string.Empty;
        return All.FirstOrDefault(m => m.Key == mode)?.DisplayName ?? mode;
    }
}

/// <summary>打印标题细类</summary>
public sealed record PrintTitleItem(string Key, string Mode, string DisplayName, string DefaultTitle);

/// <summary>
/// 打印标题细类注册表（「系统-打印配置」细类覆盖的可选项来源）。
/// 只登记默认标题唯一且稳定的细类；动态标题（如「批次执行进度 批号」）不登记，标题原样输出。
/// 标题不再使用统一前缀机制，完全由每个细类的「配置标题」手工设置（留空 = 默认标题）。
/// </summary>
public static class PrintTitleItems
{
    public static readonly IReadOnlyList<PrintTitleItem> All = new List<PrintTitleItem>
    {
        // ===== 列表打印（TablePrintHelper 批量列表 PDF） =====
        new("list.production-batch", PrintTitleModes.ListPdf, "生产批次", "生产批次"),
        new("list.production-record", PrintTitleModes.ListPdf, "生产记录", "生产记录"),
        new("list.quality-inspection-record", PrintTitleModes.ListPdf, "检验记录", "检验记录"),
        new("list.work-order", PrintTitleModes.ListPdf, "工单", "工单"),
        new("list.material-plan", PrintTitleModes.ListPdf, "用料计划-工单", "用料计划-工单"),
        new("list.order", PrintTitleModes.ListPdf, "订单", "订单"),
        new("list.subcontract-piercing", PrintTitleModes.ListPdf, "圆棒穿孔", "圆棒穿孔"),
        new("list.customer", PrintTitleModes.ListPdf, "客户", "客户"),
        new("list.customer-profile", PrintTitleModes.ListPdf, "客户档案", "客户档案"),
        new("list.ncr", PrintTitleModes.ListPdf, "不合格报告", "不合格报告"),
        new("list.supplier", PrintTitleModes.ListPdf, "供应商", "供应商"),
        new("list.supplier-profile", PrintTitleModes.ListPdf, "供应商档案", "供应商档案"),
        new("list.outsource-vendor", PrintTitleModes.ListPdf, "委外单位", "委外单位"),
        new("list.section-outsource", PrintTitleModes.ListPdf, "工段委外", "工段委外"),
        new("list.outsource-recovery", PrintTitleModes.ListPdf, "委外回收", "委外回收"),
        new("list.batch-weighing", PrintTitleModes.ListPdf, "轧拉坯称重", "轧拉坯称重"),
        new("list.purchase-order", PrintTitleModes.ListPdf, "采购订单", "采购订单"),
        new("list.inspection-patrol", PrintTitleModes.ListPdf, "巡检单", "巡检单"),
        new("list.nonconforming-feedback", PrintTitleModes.ListPdf, "自检反馈单", "自检反馈单"),
        new("list.cold-roll-draw-first-inspection", PrintTitleModes.ListPdf, "轧拉首检", "轧拉首检"),
        new("list.equipment", PrintTitleModes.ListPdf, "设备台账", "设备台账"),
        new("list.employee", PrintTitleModes.ListPdf, "员工信息", "员工信息"),
        new("list.workstation", PrintTitleModes.ListPdf, "工位信息", "工位信息"),
        new("list.workshop-area", PrintTitleModes.ListPdf, "区域车间", "区域车间"),
        new("list.inventory-stock", PrintTitleModes.ListPdf, "物料仓库-在库", "物料仓库-在库"),
        new("list.inventory-inbound", PrintTitleModes.ListPdf, "物料仓库-入库", "物料仓库-入库"),
        new("list.inventory-outbound", PrintTitleModes.ListPdf, "物料仓库-出库", "物料仓库-出库"),
        new("list.entrusted-inventory-stock", PrintTitleModes.ListPdf, "受托加工库-库存", "受托加工库-库存"),
        new("list.entrusted-inventory-inbound", PrintTitleModes.ListPdf, "受托加工库-入库", "受托加工库-入库"),
        new("list.entrusted-inventory-outbound", PrintTitleModes.ListPdf, "受托加工库-出库", "受托加工库-出库"),
        new("list.flattening-test", PrintTitleModes.ListPdf, "压扁检验", "压扁检验"),
        new("list.flaring-test", PrintTitleModes.ListPdf, "扩口检验", "扩口检验"),
        new("list.chemical-composition", PrintTitleModes.ListPdf, "工厂牌号化学成分", "工厂牌号化学成分"),
        new("list.chemical-analysis", PrintTitleModes.ListPdf, "化学检验", "化学检验"),
        new("list.finished-packaging", PrintTitleModes.ListPdf, "成品包装记录", "成品包装记录"),
        new("list.ndt-inspection-report", PrintTitleModes.ListPdf, "无损检验报告", "无损检验报告"),
        new("list.furnace-registration", PrintTitleModes.ListPdf, "来料炉号登记", "来料炉号登记"),
        new("list.hardness-test", PrintTitleModes.ListPdf, "硬度检验", "硬度检验"),
        new("list.metallographic-test", PrintTitleModes.ListPdf, "金相检验", "金相检验"),
        new("list.grain-size-test", PrintTitleModes.ListPdf, "晶粒度检验", "晶粒度检验"),
        new("list.intergranular-corrosion-test", PrintTitleModes.ListPdf, "晶间腐蚀检验", "晶间腐蚀检验"),
        new("list.pitting-corrosion-test", PrintTitleModes.ListPdf, "点腐蚀检验", "点腐蚀检验"),
        new("list.tensile-test", PrintTitleModes.ListPdf, "室温拉伸检验", "室温拉伸检验"),
        new("list.grade-physical-property", PrintTitleModes.ListPdf, "牌号物理性能", "牌号物理性能"),
        new("list.grade-chemical-composition", PrintTitleModes.ListPdf, "标准牌号化学成分", "标准牌号化学成分"),
        new("list.chemical-validation-rule", PrintTitleModes.ListPdf, "牌号验证规则", "牌号验证规则"),
        new("list.factory-inspection-requirement", PrintTitleModes.ListPdf, "工厂检验项要求", "工厂检验项要求"),
        new("list.standard-inspection-requirement", PrintTitleModes.ListPdf, "标准号检验项要求", "标准号检验项要求"),
        new("list.standard-register", PrintTitleModes.ListPdf, "标准号", "标准号"),
        new("list.grade-mapping", PrintTitleModes.ListPdf, "工厂牌号对照", "工厂牌号对照"),
        new("list.sub-standard-quick-view", PrintTitleModes.ListPdf, "子标准速览", "子标准速览"),
        new("list.pickling-in", PrintTitleModes.ListPdf, "去油/酸洗入缸记录", "去油/酸洗入缸记录"),
        new("list.pickling-complete", PrintTitleModes.ListPdf, "去油/酸洗完工记录", "去油/酸洗完工记录"),
        new("list.entrusted-processing", PrintTitleModes.ListPdf, "受托加工登记", "受托加工登记"),
        new("list.repair-order", PrintTitleModes.ListPdf, "维修记录", "维修记录"),
        new("list.maintenance-order", PrintTitleModes.ListPdf, "保养记录", "保养记录"),
        new("list.inspection-record", PrintTitleModes.ListPdf, "点检记录", "点检记录"),
        new("list.subcontract-finished-order", PrintTitleModes.ListPdf, "委外制成品", "委外制成品"),
        new("list.subcontract-item-query", PrintTitleModes.ListPdf, "子项查询", "子项查询"),
        new("list.material-plan-semi-purchase", PrintTitleModes.ListPdf, "荒管/半成品采购计划", "荒管/半成品采购计划"),
        new("list.material-plan-finished-purchase", PrintTitleModes.ListPdf, "成品采购计划", "成品采购计划"),
        new("list.material-plan-piercing", PrintTitleModes.ListPdf, "圆棒穿孔计划", "圆棒穿孔计划"),
        new("list.work-order-execution", PrintTitleModes.ListPdf, "工单执行状况", "工单执行状况"),
        new("list.order-demand-adjustment", PrintTitleModes.ListPdf, "工单需求调整", "工单需求调整"),
        new("list.batch-plan", PrintTitleModes.ListPdf, "产检执行计划", "产检执行计划"),
        new("list.cold-roll-plan", PrintTitleModes.ListPdf, "冷轧排程计划", "冷轧排程计划"),
        new("list.work-order-schedule", PrintTitleModes.ListPdf, "工单计划", "工单计划"),
        new("list.fixed-length-record", PrintTitleModes.ListPdf, "定尺数据", "定尺数据"),
        new("list.fixed-length-work-order", PrintTitleModes.ListPdf, "定尺工单定尺", "定尺工单定尺"),
        new("list.certificate", PrintTitleModes.ListPdf, "质量证明书", "质量证明书"),

        // ===== 单据打印（自建 QuestPDF 单据） =====
        // 注：质量证明书（单据）与工艺流转卡保留各自专门的「打印设置」，标题由 CertificatePrintSetting / ProcessCardStyleDefinition 独立维护，不纳入本表；
        // 质量证明书列表打印纳入本表（list.certificate）；销售订单 / 技术要求确认单纳入本表（doc.sales-order / doc.requirement）。
        new("doc.inspection-patrol", PrintTitleModes.DocumentPdf, "巡检单（单据）", "巡检单"),
        new("doc.ncr", PrintTitleModes.DocumentPdf, "不合格报告（单据）", "不合格报告"),
        new("doc.nonconforming-feedback", PrintTitleModes.DocumentPdf, "自检反馈单（单据）", "自检反馈单"),
        new("doc.cold-roll-draw-first-inspection", PrintTitleModes.DocumentPdf, "轧拉首检（单据）", "轧拉首检"),
        new("doc.quality-inspection-record", PrintTitleModes.DocumentPdf, "检验记录（单据）", "检验记录"),
        new("doc.subcontract-piercing-order", PrintTitleModes.DocumentPdf, "委外穿孔单", "委外穿孔单"),
        new("doc.work-order-card", PrintTitleModes.DocumentPdf, "工单详情卡", "工单详情卡"),
        new("doc.ndt-eddy", PrintTitleModes.DocumentPdf, "无损检验报告-涡流探伤", "无损检验报告-涡流探伤"),
        new("doc.ndt-ultrasonic", PrintTitleModes.DocumentPdf, "无损检验报告-超声波探伤", "无损检验报告-超声波探伤"),
        new("doc.sales-order", PrintTitleModes.DocumentPdf, "销售订单确认单", "销售订单"),
        new("doc.requirement", PrintTitleModes.DocumentPdf, "技术要求确认单", "技术要求"),

        // ===== 报表打印（前端 HTML 打印） =====
        new("html.cold-roll-summary", PrintTitleModes.ReportHtml, "冷轧排程汇总", "冷轧排程汇总"),
        new("html.order-progress-tree", PrintTitleModes.ReportHtml, "订单进度树", "订单进度树"),
        new("html.rework-inventory-check", PrintTitleModes.ReportHtml, "库料改制核料单", "库料改制核料单"),
        new("html.inventory-use-check", PrintTitleModes.ReportHtml, "库存使用核料单", "库存使用核料单"),
        new("html.cold-roll-machine-estimate", PrintTitleModes.ReportHtml, "冷轧排程排机估算", "冷轧排程排机估算"),
        new("html.capacity-inspection-load", PrintTitleModes.ReportHtml, "产检负荷总览", "产检负荷总览"),
        new("html.recent-production", PrintTitleModes.ReportHtml, "近日生产数据", "近日生产数据"),
        new("html.recent-inspection", PrintTitleModes.ReportHtml, "近日检验数据", "近日检验数据"),
        new("html.live-outsource", PrintTitleModes.ReportHtml, "实时委外在产", "实时委外在产"),
        new("html.paragraph-flow", PrintTitleModes.ReportHtml, "段落流转分析", "段落流转分析"),
        new("html.monthly-production", PrintTitleModes.ReportHtml, "月度生产数据", "月度生产数据"),
        new("html.monthly-inspection", PrintTitleModes.ReportHtml, "月度检验数据", "月度检验数据"),
        new("html.monthly-outsource", PrintTitleModes.ReportHtml, "月度委外数据", "月度委外数据"),
        new("html.material-plan-pending-summary", PrintTitleModes.ReportHtml, "用料计划-待投料量汇总", "用料计划-待投料量汇总"),
        new("html.raw-material-pending-summary", PrintTitleModes.ReportHtml, "原料需求-待投料量汇总", "原料需求-待投料量汇总"),
        new("html.ncr-monthly-summary", PrintTitleModes.ReportHtml, "不合格品月度汇总", "不合格品月度汇总"),
        new("html.semi-purchase-pending", PrintTitleModes.ReportHtml, "荒管待购实时数据", "荒管待购实时数据"),
        new("html.finished-purchase-pending", PrintTitleModes.ReportHtml, "成品待购实时数据", "成品待购实时数据"),
        new("html.semi-purchase-in-progress", PrintTitleModes.ReportHtml, "荒管在购实时数据", "荒管在购实时数据"),
        new("html.finished-purchase-in-progress", PrintTitleModes.ReportHtml, "成品在购实时数据", "成品在购实时数据"),
        new("html.semi-purchase-monthly", PrintTitleModes.ReportHtml, "荒管月度采购数据", "荒管月度采购数据"),
        new("html.finished-purchase-monthly", PrintTitleModes.ReportHtml, "成品月度采购数据", "成品月度采购数据"),
        new("html.piercing-pending", PrintTitleModes.ReportHtml, "圆钢待穿孔", "圆钢待穿孔"),
        new("html.piercing-in-progress", PrintTitleModes.ReportHtml, "圆钢在穿孔", "圆钢在穿孔"),
        new("html.piercing-monthly", PrintTitleModes.ReportHtml, "圆钢月度委外穿孔", "圆钢月度委外穿孔"),
        new("html.subcontract-finished-in-progress", PrintTitleModes.ReportHtml, "委外制成品未完成", "委外制成品未完成"),
        new("html.subcontract-finished-monthly", PrintTitleModes.ReportHtml, "月度委外制成品", "月度委外制成品"),
    };

    private static readonly Dictionary<string, PrintTitleItem> ByKey =
        All.ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);

    // 2026-12-20 标题去空格后出现跨模式同名默认标题（检验记录 / 巡检单 / 不合格报告 / 自检反馈单：
    // 列表打印与单据打印各有一条）。默认标题匹配取先登记的列表打印项（GroupBy 取首条，避免重复键异常）；
    // 单据打印侧由对应 PrintHelper 用 ResolveByKey("doc.xxx", ...) 显式区分，两套覆盖互不影响。
    private static readonly Dictionary<string, PrintTitleItem> ByDefaultTitle =
        All.GroupBy(i => i.DefaultTitle, StringComparer.OrdinalIgnoreCase)
           .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    /// <summary>按细类 Key 查找（忽略大小写）</summary>
    public static PrintTitleItem? FindByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        return ByKey.TryGetValue(key, out var item) ? item : null;
    }

    /// <summary>按默认标题精确查找（忽略大小写；动态/未登记标题返回 null）</summary>
    public static PrintTitleItem? FindByDefaultTitle(string? defaultTitle)
    {
        if (string.IsNullOrWhiteSpace(defaultTitle)) return null;
        return ByDefaultTitle.TryGetValue(defaultTitle, out var item) ? item : null;
    }
}
