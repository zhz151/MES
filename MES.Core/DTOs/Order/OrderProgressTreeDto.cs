namespace MES.Core.DTOs.Order;

/// <summary>
/// 订单进度树 DTO（一级=订单号）。只读树：
/// 二级=订单号+工单号（含完结工单）；
/// 三级块（2026-12 拍板）：原料锁定 / 产检执行 / 成品入库 三块恒显；
/// 另在「产检执行」上/下按需各挂一块委外制成品（生产侧在上、检验侧在下，**仅未完结工单**，无该侧委外单则不出）。
/// 成品入库块（2026-12 六点拍板；2026-12-06 A/B 组均按入库来源拆分）对所有工单实时显示 A~F：
///   A 临界成品（FG 中判 Critical，不能直接发货、需再加工；检验入库/免检转入入库二分）/
///   B 订单成品（检验入库=FG 且来源≠免检转入；免检转入入库=FG 且来源=免检转入；两者均需 OrderMatch=Order）/
///   C 备料成品 / D 余料 / E 次品·报废（形态×质量 8 叶）/ F 已完工未入成品（入备料区·失联）。
/// 两处「生产投料产出」汇总行（工单级 / 订单全完结级）由下列标量在服务端拼装（仅完结工单有值）：
///   投料量 = Σ「荒管生产 + 半成品生产 + 库料改制」三类生产批次的批次侧领料重 InputWeight（null/其它类型排除）；
///   产出归属按库存批主批号（或附加批号）命中三类生产批次判定，整包归其工单，不扣除源批来自成品区/余料库部分；
///   产出成品 = 订单成品区合格成品（OrderMatch=Order → 订，其余 → 临）；备料 = 备料成品区合格成品；
///   余料 = 余料库合格；次品/报废 = 荒管/半成品/余料/成品四库中质量等级 Defect/Scrap 的重量（分 4 叶 × 2 质量）；
///   比率（4 项）= 总产出率（成品+备料+余料+次品+报废）÷ 投料量、正品率 = 成品 ÷ 投料量、
///                  余备率 =（余料+备料）÷ 投料量、次废率 =（次品+报废）÷ 投料量。
/// 另在「生产投料产出」上方新增「批次开卡投料」行（工单级 / 订单级恒显，**不等完结**）：
///   合计 = 该工单下全部生产批次 InputWeight 合计（不限生产类型、null 计 0）；
///   按生产类型分 7 类：荒产 RoughTube / 半产 SemiFinished / 改产 InProcess / 库检 Inventory /
///   购检 OutsourcedPurchased / 委检 Subcontract / 其它（对外加工 ExternalProcessing + 空/未知类型）。
/// 四级=叶子（重量 kg / 非重量文本 ValueText）。零值叶省略、空分支为 null（前端不显示该分支）。
/// 非完结工单的原料锁定取自 WorkOrderExecutionSummary 快照，产检执行/成品入库为实时口径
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

    /// <summary>
    /// 订单成品收发存（订单级汇总，只统计「订单成品」= FG 合格成品且 OrderMatch=Order，含检验入库+免检转入入库；
    /// 临界成品/备料成品/余料/次品不计）。已入库/已出库日期区间为整单合并后的最早/最晚。
    /// </summary>
    public OrderFinishedGoodsStatsDto OrderFinishedGoods { get; set; } = new();
}

/// <summary>
/// 订单成品收发存统计（订单级 / 工单级共用）：
/// 已入库 = Σ 订单成品库存批 InitialWeight；现库存 = Σ RemainingWeight；
/// 已出库 = Σ 这些库存批的 FG 正规销售出库（OutboundType.SalesOut）OutboundWeight。
/// 日期区间取对应记录日期的最小/最大值（无数据为 null）。
/// </summary>
public class OrderFinishedGoodsStatsDto
{
    /// <summary>已入库重量(kg)</summary>
    public decimal InboundWeightKg { get; set; }

    /// <summary>首次入库日期</summary>
    public DateTime? FirstInboundDate { get; set; }

    /// <summary>截止入库日期（最后入库日期）</summary>
    public DateTime? LastInboundDate { get; set; }

    /// <summary>现库存重量(kg) = Σ RemainingWeight</summary>
    public decimal StockWeightKg { get; set; }

    /// <summary>已出库重量(kg) = Σ SalesOut 出库重量</summary>
    public decimal OutboundWeightKg { get; set; }

    /// <summary>首次出库日期</summary>
    public DateTime? FirstOutboundDate { get; set; }

    /// <summary>截止出库日期（最后出库日期）</summary>
    public DateTime? LastOutboundDate { get; set; }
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

    /// <summary>壁厚类型（实时取 WorkOrder，存枚举名，前端经 EnumHelper 转中文）</summary>
    public string? WallThicknessType { get; set; }

    /// <summary>交货日期（快照，工单级 DeliveryDate）</summary>
    public DateTime? DeliveryDate { get; set; }

    /// <summary>明细（实时取 WorkOrder.ItemDetails；单项次/非定尺无值为 null，前端空则不渲染）</summary>
    public string? ItemDetails { get; set; }

    /// <summary>尺寸/规格（快照，工单级代表行）</summary>
    public string? Specification { get; set; }

    /// <summary>长度状态（快照，存枚举名，前端经 EnumHelper 转中文）</summary>
    public string? LengthStatus { get; set; }

    /// <summary>最小长度(mm)（快照；多种定尺显示「最小-最大」）</summary>
    public decimal? MinLength { get; set; }

    /// <summary>最大长度(mm)（快照；定尺显示该值，缺则回退最小长度）</summary>
    public decimal? MaxLength { get; set; }

    /// <summary>交货状态（快照，存枚举名，前端经 EnumHelper 转中文）</summary>
    public string? DeliveryState { get; set; }

    /// <summary>交态附录（实时取 WorkOrder；中文原文，空 = 无附录）</summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>
    /// 原锁类型（快照，英文 Key：ImprovePlan/ExecutePlan/QualityReplenish）。
    /// 仅 ScheduleStage=2（原料锁定档）且为上述三类之一时，前端在「执行阶段」文本后追加「（执行用料）」等。
    /// </summary>
    public string? RawMaterialLockRemark { get; set; }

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
    /// 头部 = 投料总批 / 投料总重 / 产检成支 / 产检成重 / 现次成支 / 现次成重（工单执行读模型快照，无数据的整项不出）；
    /// 叶子 = 按生产模式折叠（配置 DisplayOrder 排序，「成检」恒置末；未投产批次单列首折「未产」），
    /// 每折 = 该生产模式下**非完结**批次的批次数与 CurrentValidWeight 合计，展开显示批次名单。
    /// 已完结工单仅出头部（历史汇总数据），无折叠。
    /// </summary>
    public ProgressBranchDto? ProductionInspection { get; set; }

    /// <summary>
    /// 委外制成品-生产侧（**仅未完结工单**；目标规格 ≠ 发出规格的 WZ 单）。
    /// 头部 = 回收状态 / 制成比 / 委外起始 / 要求回收 / 回收截止；
    /// 叶 = 发出原料 / 目标成品 / 已回收（均「支 · kg」对照）。无该侧委外单 = null（前端不出块）。
    /// </summary>
    public ProgressBranchDto? SubcontractProduction { get; set; }

    /// <summary>
    /// 委外制成品-检验侧（**仅未完结工单**；目标规格 = 发出规格的 WZ 单），结构同生产侧。无该侧委外单 = null。
    /// </summary>
    public ProgressBranchDto? SubcontractInspection { get; set; }

    /// <summary>
    /// 成品入库分支（所有工单实时显示，A~F 按 GroupName 分组）：
    /// A 临界成品（检验入库+免检转入入库）/ B 订单成品（检验入库+免检转入入库）/ C 备料成品 / D 余料 / E 次品·报废（形态×质量 8 叶）/
    /// F 已完工未入成品（折 2 段：入备料区 / 失联）。单分支 + 子分组，块 Key=Warehousing（复用绿色样式）。
    /// </summary>
    public ProgressBranchDto? FinishedGoods { get; set; }

    /// <summary>批次开卡投料 · 合计(kg) = 该工单下全部生产批次 InputWeight 合计（不限类型、null 计 0；所有工单均填，不等完结）</summary>
    public decimal BatchOpenInputWeightKg { get; set; }

    /// <summary>批次开卡投料 · 荒产(kg)（ProductionType=RoughTube）</summary>
    public decimal BatchOpenInputRoughWeightKg { get; set; }

    /// <summary>批次开卡投料 · 半产(kg)（ProductionType=SemiFinished）</summary>
    public decimal BatchOpenInputSemiFinishedWeightKg { get; set; }

    /// <summary>批次开卡投料 · 改产(kg)（ProductionType=InProcess）</summary>
    public decimal BatchOpenInputInProcessWeightKg { get; set; }

    /// <summary>批次开卡投料 · 库检(kg)（ProductionType=Inventory）</summary>
    public decimal BatchOpenInputInventoryWeightKg { get; set; }

    /// <summary>批次开卡投料 · 购检(kg)（ProductionType=OutsourcedPurchased）</summary>
    public decimal BatchOpenInputOutsourcedPurchasedWeightKg { get; set; }

    /// <summary>批次开卡投料 · 委检(kg)（ProductionType=Subcontract）</summary>
    public decimal BatchOpenInputSubcontractWeightKg { get; set; }

    /// <summary>批次开卡投料 · 其它(kg)（对外加工 ExternalProcessing + 空/未知类型）</summary>
    public decimal BatchOpenInputOtherWeightKg { get; set; }

    /// <summary>投料总量(kg) = 荒管生产 + 半成品生产 + 库料改制 三类生产批次 InputWeight 合计（null/其它类型排除）。仅完结工单有值</summary>
    public decimal InputWeightKg { get; set; }

    /// <summary>投料 · 荒管生产(kg)</summary>
    public decimal InputRoughTubeWeightKg { get; set; }

    /// <summary>投料 · 半成品生产(kg)</summary>
    public decimal InputSemiFinishedWeightKg { get; set; }

    /// <summary>投料 · 库料改制(kg)</summary>
    public decimal InputInProcessWeightKg { get; set; }

    /// <summary>产出成品 · 订单成品(kg)（订单成品区合格成品，OrderMatch=Order）</summary>
    public decimal FinishedOrderWeightKg { get; set; }

    /// <summary>产出成品 · 临界成品(kg)（订单成品区合格成品，OrderMatch≠Order）</summary>
    public decimal FinishedCriticalWeightKg { get; set; }

    /// <summary>产出备料(kg)（备料成品区合格成品）</summary>
    public decimal StockWeightKg { get; set; }

    /// <summary>产出余料(kg)（余料库合格）</summary>
    public decimal SurplusWeightKg { get; set; }

    /// <summary>次品 · 荒管(kg)（荒管库 Defect）</summary>
    public decimal DefectRawWeightKg { get; set; }

    /// <summary>次品 · 半成品(kg)（半成品库 Defect）</summary>
    public decimal DefectSemiFinishedWeightKg { get; set; }

    /// <summary>次品 · 余料(kg)（余料库 Defect）</summary>
    public decimal DefectWipWeightKg { get; set; }

    /// <summary>次品 · 成品(kg)（成品相关库 Defect）</summary>
    public decimal DefectFinishedWeightKg { get; set; }

    /// <summary>报废 · 荒管(kg)（荒管库 Scrap）</summary>
    public decimal ScrapRawWeightKg { get; set; }

    /// <summary>报废 · 半成品(kg)（半成品库 Scrap）</summary>
    public decimal ScrapSemiFinishedWeightKg { get; set; }

    /// <summary>报废 · 余料(kg)（余料库 Scrap）</summary>
    public decimal ScrapWipWeightKg { get; set; }

    /// <summary>报废 · 成品(kg)（成品相关库 Scrap）</summary>
    public decimal ScrapFinishedWeightKg { get; set; }

    /// <summary>订单成品收发存（工单级，口径同 <see cref="OrderFinishedGoodsStatsDto"/>；无数据为全 0）</summary>
    public OrderFinishedGoodsStatsDto OrderFinishedGoods { get; set; } = new();
}

/// <summary>
/// 三级：阶段分支（原料锁定 / 委外制成品-生产侧 / 产检执行 / 委外制成品-检验侧 / 成品入库）
/// </summary>
public class ProgressBranchDto
{
    /// <summary>分支英文 Key</summary>
    public string Key { get; set; } = null!;

    /// <summary>分支标题（中文）</summary>
    public string Title { get; set; } = null!;

    /// <summary>
    /// 分支头部内联摘要（渲染在块标题同一行）：
    /// 原料锁定 = 原锁类型 / 估算用料状态 / 估算投料总比；产检执行 = 有数据的工单级指标；
    /// 委外制成品 = 回收状态 / 制成比 / 委外起始 / 要求回收 / 回收截止。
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

    /// <summary>叶内批次数（产检执行：该生产模式的在产批次数；成品入库 A/B/F：批次名单条数；0 = 不显示）</summary>
    public int BatchCount { get; set; }

    /// <summary>
    /// 叶子下的批次名单分段（产检执行叶=单段「在产」；成品入库 A/B=单段批次、F=入备料区/转余料/转次品报废/失联多段）。
    /// 空集合 = 无名单可展示（前端不渲染折叠控件）。段 WeightKg 恒等于本叶 WeightKg。
    /// </summary>
    public List<LeafBatchSegmentDto> BatchSegments { get; set; } = new();
}

/// <summary>
/// 五行：叶子下的批次名单分段。产检执行叶单段「在产」；成品入库 F 按「入备料区/转余料/转次品报废/失联」
/// 多段（固定序，空段不建）；成品入库 A/B 单段。
/// </summary>
public class LeafBatchSegmentDto
{
    /// <summary>分段英文 Key：InProgress=在产 / InStock=入备料区 / ToSurplus=转余料 / ToDefect=转次品报废 / Lost=失联 / Batches=单段</summary>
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
