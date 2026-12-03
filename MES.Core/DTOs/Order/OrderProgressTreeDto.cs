namespace MES.Core.DTOs.Order;

/// <summary>
/// 订单进度树 DTO（一级=订单号）。只读树：
/// 二级=订单号+工单号（含完结工单）；
/// 三级固定三块（2026-12 拍板，恒显）：原料锁定 / 产检执行 / 工单完成；
/// 工单完成块内含 生产投料 / 余次备产 / 订单成品入库 三子分支（仅完结工单出投料与余次备产）。
/// 四级=叶子重量(kg)。零值叶省略、空分支为 null（前端不显示该分支）。
/// 完结工单口径（2026-11 重构）：
/// 「投料」= 生产批次工艺卡领料重 Σ InputWeight（排除委外成检/对外加工，不限制造物品）
///   + 「非批次投料」叶（委外制成品-生产侧实发重 + 备料成品区直接发货的销售出库）；
/// 「余次备产」= 全库（排除订单成品区 FG）**有生产批号**的入库（有生产批次才是真正经过生产检验过程的产出），
///   按质量状态拆「合格 / 非合格」两叶，非合格叶附退货出库量；
/// 「订单成品入库」= 订单成品区（FG）合格成品，按 OrderMatchHelper 拆「订单成品 / 临界成品」，
///   另加「非正规入库」（备料成品区 FG_STOCK / 外来成品待检区 EXTERNAL_FG 直接销售出库，未走 FG 正规入库）。
/// 非完结工单的原料锁定取自 WorkOrderExecutionSummary 快照，生产执行/成品检验/成品入库为实时口径
/// （生产执行由 ProductionPendingNodeHelper 实时重算，不再取快照 PendingSection*；叶下另带批次名单，
/// 重量与名单同源同批）；工单头的标准牌号/产品标准与整单含项次数为 OrderItem 实时口径，其余头部字段取快照。
/// </summary>
public class OrderProgressTreeDto
{
    /// <summary>订单号</summary>
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>客户名称（快照）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>业务员（快照）</summary>
    public string? Salesman { get; set; }

    /// <summary>签订日期（快照，同订单各工单一致取代表行）</summary>
    public DateTime? SignDate { get; set; }

    /// <summary>交期截止（快照，= 该订单各工单交货日期最大值）</summary>
    public DateTime? DeliveryDate { get; set; }

    /// <summary>是否延期罚款（快照，任一工单有即 true）</summary>
    public bool DelayPenalty { get; set; }

    /// <summary>订单总重量(kg) = Σ 全部工单 TotalWeight（快照）</summary>
    public decimal OrderTotalWeightKg { get; set; }

    /// <summary>含项次数 = 该订单被工单引用的去重项次 Sequence 数（OrderItem 实时）</summary>
    public int ItemCount { get; set; }

    /// <summary>工单进度（排序：一律按工单号升序，混排含完结工单）</summary>
    public List<OrderWorkOrderProgressDto> WorkOrders { get; set; } = new();
}

/// <summary>
/// 二级：订单号+工单号
/// </summary>
public class OrderWorkOrderProgressDto
{
    /// <summary>工单号（`{订单号}:{合项次}`；根节点已含订单号，前端仍显示完整工单号以便与工单列表对照）</summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>工单关注档位（0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验）</summary>
    public int ScheduleStage { get; set; }

    /// <summary>是否完结工单（ScheduleStage==1，前端灰显「工单完成/已完结」并仅显示成品入库分支）</summary>
    public bool IsCompleted => ScheduleStage == 1;

    /// <summary>紧急程度（英文 Key）</summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>标准牌号（该工单下首个被引用项次的 StandardGrade，OrderItem 实时）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>产品标准（该工单下首个被引用项次的 StandardNo，OrderItem 实时）</summary>
    public string? ProductStandard { get; set; }

    /// <summary>尺寸/规格（快照，工单级代表行）</summary>
    public string? Specification { get; set; }

    /// <summary>长度状态（快照，存枚举名，前端经 EnumHelper 转中文）</summary>
    public string? LengthStatus { get; set; }

    /// <summary>交货状态（快照，存枚举名，前端经 EnumHelper 转中文）</summary>
    public string? DeliveryState { get; set; }

    /// <summary>支数 = Σ 工单 TotalQuantity（快照）</summary>
    public int QuantitySum { get; set; }

    /// <summary>预计完成日（快照，= Σ 工单 EstimatedProcessCompletionDate 最大值）</summary>
    public DateTime? EstimatedCompletionDate { get; set; }

    /// <summary>合同重量(kg) = Σ 工单 TotalWeight（快照）</summary>
    public decimal TotalWeightKg { get; set; }

    /// <summary>
    /// 原料锁定分支（四块恒显其一，全部工单均出）：「投料执行实况」13 字段拆 3 子组
    /// （总料/已投/待投，见 <see cref="ProgressLeafDto.GroupName"/>）+ 原锁类型叶（仅 ScheduleStage=2 且备注为四类之一时附）。
    /// </summary>
    public ProgressBranchDto? RawMaterialLock { get; set; }

    /// <summary>
    /// 产检执行分支（2026-12 由「生产执行 + 成品检验」合并）：
    /// 头部 = 生产关注 / 投料总批 / 投料总重 / 产检成支 / 产检成重 / 现次成支 / 现次成重（工单执行读模型快照）；
    /// 叶子 = 按生产模式折叠（配置 DisplayOrder 排序，「成检」恒置末；未投产批次单列首折「未产」），
    /// 每折 = 该生产模式下**非完结**批次的批次数与 CurrentValidWeight 合计，展开显示批次名单。
    /// 已完结工单仅出头部（历史汇总数据），无折叠。
    /// </summary>
    public ProgressBranchDto? ProductionInspection { get; set; }

    /// <summary>
    /// 生产投料分支（仅完结工单）：
    /// 叶1「投料」= Σ 该工单生产批次 InputWeight（排除委外成检/对外加工）；
    /// 叶2「非批次投料」= 委外制成品-生产侧实发重 + 备料成品区直接发货的销售出库。
    /// </summary>
    public ProgressBranchDto? ProductionInput { get; set; }

    /// <summary>
    /// 余次备产分支（仅完结工单）：全库（排除订单成品区 FG）**有生产批号**的入库重，经生产批号反查订单+工单聚合；
    /// 按质量状态拆「合格 / 非合格」两叶，非合格叶附退货出库量（ReturnOut）。
    /// </summary>
    public ProgressBranchDto? OtherInbound { get; set; }

    /// <summary>
    /// 订单成品入库分支：「订单成品 / 临界成品」（订单成品区 FG 合格成品按 OrderMatchHelper 拆分）+
    /// 「非正规入库」（FG_STOCK / EXTERNAL_FG 直接销售出库）+「出库 / 库存」。实时。
    /// </summary>
    public ProgressBranchDto? Warehousing { get; set; }
}

/// <summary>
/// 三级：阶段分支（原料锁定/产检执行/工单完成）
/// </summary>
public class ProgressBranchDto
{
    /// <summary>分支英文 Key</summary>
    public string Key { get; set; } = null!;

    /// <summary>分支标题（中文）</summary>
    public string Title { get; set; } = null!;

    /// <summary>
    /// 分支头部内联摘要（渲染在块标题同一行）：
    /// 原料锁定 = 原锁类型 / 原锁缺口 / 总料状态 / 总料满足率；产检执行 = 7 项工单级指标。
    /// 空集合 = 无头部摘要。
    /// </summary>
    public List<ProgressHeaderItemDto> Header { get; set; } = new();

    /// <summary>四级叶子（重量 &gt; 0 才入列；原料锁定按「已投 / 待投」两组）</summary>
    public List<ProgressLeafDto> Leaves { get; set; } = new();
}

/// <summary>分支头部内联摘要项（标签 + 值文本 + 是否高亮）</summary>
public class ProgressHeaderItemDto
{
    /// <summary>标签（中文，如「投料总批」）</summary>
    public string Label { get; set; } = null!;

    /// <summary>值文本（服务端拼好，含单位）</summary>
    public string Value { get; set; } = null!;

    /// <summary>是否高亮（现次成支/成重 &gt; 0 时高亮）</summary>
    public bool Highlight { get; set; }
}

/// <summary>
/// 四级：叶子（仅重量，kg，前端整数化显示）
/// </summary>
public class ProgressLeafDto
{
    /// <summary>叶子英文/稳定 Key</summary>
    public string Key { get; set; } = null!;

    /// <summary>叶子标签（中文）</summary>
    public string Text { get; set; } = null!;

    /// <summary>
    /// 子分组 Key（仅「原料锁定」分支使用：Total=总料 / Input=已投 / Pending=待投；null=无子分组）。
    /// 前端在相邻叶子 GroupName 变化处渲染子分组小标题。
    /// </summary>
    public string? GroupKey { get; set; }

    /// <summary>子分组中文名（仅「原料锁定」使用：「总料」「已投」「待投」；null=无子分组）</summary>
    public string? GroupName { get; set; }

    /// <summary>
    /// 非重量展示文本（比率如「120.5%」/状态如「满足」）。非空时前端用它替代重量渲染（WeightKg 不使用）；
    /// 为空时按重量「FmtKg kg」渲染。
    /// </summary>
    public string? ValueText { get; set; }

    /// <summary>重量(kg)</summary>
    public decimal WeightKg { get; set; }

    /// <summary>叶内批次数（产检执行：该生产模式的在产批次数；0 = 不显示）</summary>
    public int BatchCount { get; set; }

    /// <summary>退货出库量(kg)。仅「余次备产」非合格叶填（非合格批次 ReturnOut 出库，与 WeightKg 同叶对照入库/退货）；其余恒 0 不渲染</summary>
    public decimal ReturnWeightKg { get; set; }

    /// <summary>
    /// 叶子下的批次名单分段（产检执行叶=单段「在产」）。空集合 = 无名单可展示（前端不渲染折叠控件）。
    /// 段 WeightKg 恒等于本叶 WeightKg。
    /// </summary>
    public List<LeafBatchSegmentDto> BatchSegments { get; set; } = new();
}

/// <summary>
/// 五行：叶子下的批次名单分段。生产执行叶按「在产/在途」两段（固定序，空段不建）；
/// 成品检验叶单段（Key=Batches，Label=检验档位）。
/// </summary>
public class LeafBatchSegmentDto
{
    /// <summary>分段英文 Key：InProgress=在产 / InTransit=在途 / Batches=单段</summary>
    public string Key { get; set; } = null!;

    /// <summary>分段中文标签（服务端拼好，前端只做拼接，不做中文判断）</summary>
    public string Label { get; set; } = null!;

    /// <summary>分段重量合计(kg) = Σ Batches.WeightKg</summary>
    public decimal WeightKg { get; set; }

    /// <summary>分段批次数 = Batches.Count</summary>
    public int BatchCount { get; set; }

    /// <summary>分段内批次（按生产批号 Ordinal 升序）</summary>
    public List<LeafBatchItemDto> Batches { get; set; } = new();
}

/// <summary>六行：批次名单中的单条批次（点击可弹「批次执行进度」）</summary>
public class LeafBatchItemDto
{
    /// <summary>生产批次 Id（= ProductionBatch.Id，与 BatchProgressDialog.BatchId / GET api/batch/{id}/tracking 同源）</summary>
    public int BatchId { get; set; }

    /// <summary>生产批号（展示 + 弹窗标题）</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>重量(kg)，仅供 tooltip 对照，不在行内渲染</summary>
    public decimal WeightKg { get; set; }
}
