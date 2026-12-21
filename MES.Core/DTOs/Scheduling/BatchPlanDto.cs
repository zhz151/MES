using System.Text.Json.Serialization;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 在产明细计划 DTO — ProductionBatch LEFT JOIN WorkOrderExecutionSummary + WorkOrderPlan
/// </summary>
public class BatchPlanDto
{
    // ===== 内部字段 =====
    public int BatchId { get; set; }

    // ===== G1：批次信息 =====
    public string ProductionBatchNo { get; set; } = string.Empty;
    public string? TagNo { get; set; }
    public string PlantGrade { get; set; } = string.Empty;
    public int? CurrentValidWeight { get; set; }

    // ===== G2：关联工单信息 =====
    public string WorkOrderNo { get; set; } = string.Empty;
    public string? SalesOrderNo { get; set; }
    public string? CustomerShortName { get; set; }
    public string? Salesman { get; set; }
    public DateTime DeliveryDate { get; set; }
    public DeliveryState? DeliveryState { get; set; }
    public string Specification { get; set; } = string.Empty;
    /// <summary>制造物品（产类判定输入，供荒管检/在制检按产类过滤）</summary>
    public OrderMatch? ManufacturingItem { get; set; }
    /// <summary>生产类型（荒管生产/半成品生产/库料改制/库料成检/外购成检/委外成检/对外加工）</summary>
    public string? ProductionType { get; set; }
    /// <summary>制造状态（批次实际制造状态，与交货状态同枚举）</summary>
    public string? ManufacturingStatus { get; set; }
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }

    // ===== G3：状态跟踪（原始字段，用于计算） =====
    public DateTime? CurrentExecDate { get; set; }
    public bool? CurrentSectionCompleted { get; set; }
    public string? CurrentGroupName { get; set; }
    public string? CurrentSectionName { get; set; }
    public string? CurrentSpec { get; set; }
    public string? CurrentEquipmentName { get; set; }
    public string? CurrentOutsource { get; set; }
    public string? NextSectionName { get; set; }
    public string? NextProcess { get; set; }
    public string? CorrespondingSpec { get; set; }

    /// <summary>执行序（实时：当前生产模式中当前工段的「全局工位号」，跨生产模式连续计数，与 TargetSequence/AttentionProcessSectionSequence 同尺度；
    /// 半档：工段完工=是→N，=否→N-0.5；未产/无当前生产模式保持 null）</summary>
    public decimal? ExecutionSequence { get; set; }

    // ===== G4：工单计划（COALESCE：工单计划薄表优先，无覆盖则回退系统值） =====
    public string? UrgencyLevel { get; set; }
    /// <summary>
    /// 计划状态：0=工单完成 1=原料锁定 2=生产执行 3=成品检验 4=工单暂停（计划覆盖 5 档）；
    /// 哨兵 -1=无此工单（有工单号但摘要表无该工单）、-2=非工单（批次不归属任何工单，WorkOrderNo=「非工单」）。
    /// ⚠️ -2 与 4 不得混用：4 是真实的「工单暂停」档位。
    /// </summary>
    public int ScheduleStage { get; set; }
    public string? AttentionProcess { get; set; }
    /// <summary>相应工段序：关注生产模式 → 配置表「生产模式定义」的主工段 MainSection → 本批次 ProcessGroups 该生产模式行中主工段的「全局工位号」（配置驱动；缺配置/缺行/该行无主工段 → null）</summary>
    public int? AttentionProcessSectionSequence { get; set; }
    public string? ProductionFlowProperty { get; set; }

    // ===== 计算字段（仅前端展示用，不参与 SQL 排序） =====

    /// <summary>待在产执行生产模式：工段未完工→CurrentGroupName，已完工→NextProcess</summary>
    [JsonIgnore]
    public string? PendingProcess =>
        CurrentSectionCompleted == false ? CurrentGroupName : NextProcess;

    /// <summary>执行工段：工段未完工→CurrentSectionName，已完工→NextSectionName</summary>
    [JsonIgnore]
    public string? PendingSectionName =>
        CurrentSectionCompleted == false ? CurrentSectionName : NextSectionName;

    /// <summary>执行规格：工段未完工→CurrentSpec，已完工→CorrespondingSpec</summary>
    [JsonIgnore]
    public string? PendingSpec =>
        CurrentSectionCompleted == false ? CurrentSpec : CorrespondingSpec;

    /// <summary>在产单位：工段未完工→CurrentOutsource（当前委外），已完工→null</summary>
    public string? PendingUnit =>
        CurrentSectionCompleted == false
            ? CurrentOutsource
            : null;

    /// <summary>在产设备：工段未完工→CurrentEquipmentName（当前设备），已完工→null</summary>
    public string? PendingEquipment =>
        CurrentSectionCompleted == false
            ? CurrentEquipmentName
            : null;

    /// <summary>是否在轧（在产单位或在产设备任一非空），仅后端排程判定用，前端不显示</summary>
    [JsonIgnore]
    public bool IsProducing =>
        CurrentSectionCompleted == false
            && (!string.IsNullOrEmpty(CurrentEquipmentName) || !string.IsNullOrEmpty(CurrentOutsource));

    /// <summary>
    /// 重点生产批次（Service 计算字段，工单计划 G4 列显示 + 冷轧排程 Model B 重点兜底共用）：
    /// 前置条件：UrgencyLevel==A+急/A急 + ProductionFlowProperty==正常 + AttentionProcess 非空；
    /// 序号比较（未产批次 ExecutionSequence 视为 0；无当前工段号/无相应工段序 → 否）：
    ///   冷轧类(配置 IsColdRoll/IsColdDraw，含三辊冷轧/冷拔)：ExecutionSequence &lt; AttentionProcessSectionSequence + 1
    ///   其他(荒管处理/在制检/附加成检等)：ExecutionSequence &lt; AttentionProcessSectionSequence
    /// 语义：当前进度尚未到达关注生产模式的主工段。判定实现见 BatchPlanService.ComputeIsKeyBatch。
    /// </summary>
    public bool IsKeyBatch { get; set; }

    /// <summary>
    /// 关注生产模式==当前冷轧排程行（Service 计算字段，Model B 优先急档判定输入）：
    /// 关注生产模式（AttentionProcess）与批次命中的冷轧排程行 ProcessType（ProcessKeys 归一）相等
    /// </summary>
    public bool AttentionMatchesCurrentCR { get; set; }

    // ===== G6：工单需求调整（来自 WorkOrderExecutionSummary 实体） =====
    public bool IsUrging { get; set; }
    public bool IsBatchDelivery { get; set; }
    public bool IsPaused { get; set; }
    public string? AdjustmentRemark { get; set; }

    // ===== G7：关联冷轧排程（计算字段，依赖冷轧排程匹配结果 + 紧急级别） =====

    private enum FlowTrigger { None, CompletionType, RollType }

    /// <summary>判定流转触发来源（仅与冷轧排程档位关联；无档位匹配 → 不流转）</summary>
    private FlowTrigger _trigger
    {
        get
        {
            var isUrgent = UrgencyLevelKeys.IsUrgent(UrgencyLevel);
            var isNormal = ProductionFlowProperty == ProductionFlowKeys.Normal;
            var isPartial3 = isUrgent || UrgencyLevel == UrgencyLevelKeys.BOrder;

            // 在轧要求判定（档位语义与冷轧排程 MatchesScheduleType 一致，Model B；
            // ⚠️ Subsequent=All 全量、Partial1=Urgent 为 V5.25 历史档位，存量数据可能存有，须兼容）
            if (!string.IsNullOrEmpty(CR_CompletionType) && CR_CompletionType != "None")
            {
                if (CR_CompletionType == "All" || CR_CompletionType == "Subsequent")
                    return FlowTrigger.CompletionType;
                if (CR_CompletionType == "CrOnly" && isUrgent && isNormal && AttentionMatchesCurrentCR)
                    return FlowTrigger.CompletionType;
                if ((CR_CompletionType == "Urgent" || CR_CompletionType == "Partial1") && isUrgent && isNormal)
                    return FlowTrigger.CompletionType;
                if (CR_CompletionType == "Partial2" && isUrgent)
                    return FlowTrigger.CompletionType;
                if (CR_CompletionType == "Partial3" && isPartial3)
                    return FlowTrigger.CompletionType;
            }

            // 待轧要求判定
            if (!string.IsNullOrEmpty(CR_RollType) && CR_RollType != "None")
            {
                if (CR_RollType == "All" || CR_RollType == "Subsequent")
                    return FlowTrigger.RollType;
                if (CR_RollType == "CrOnly" && isUrgent && isNormal && AttentionMatchesCurrentCR)
                    return FlowTrigger.RollType;
                if ((CR_RollType == "Urgent" || CR_RollType == "Partial1") && isUrgent && isNormal)
                    return FlowTrigger.RollType;
                if (CR_RollType == "Partial2" && isUrgent)
                    return FlowTrigger.RollType;
                if (CR_RollType == "Partial3" && isPartial3)
                    return FlowTrigger.RollType;
            }

            return FlowTrigger.None;
        }
    }

    /// <summary>
    /// 流转标注（仅与冷轧排程档位关联，与冷轧计划「排程选中」口径一致，二值 是/否，Model B）：
    /// 在轧要求=All → true；在轧要求=CrOnly → true 仅当 优先急(正常流转∧关注==当前冷轧)
    /// 在轧要求=Urgent → true 仅当 优先急/顺位急(正常流转)；在轧要求=Partial2 → true 仅当 A+急/A急
    /// 在轧要求=Partial3 → true 仅当 A+急/A急/B顺
    /// 待轧要求=All → true；待轧要求=CrOnly → true 仅当 优先急(正常流转∧关注==当前冷轧)
    /// 待轧要求=Urgent → true 仅当 优先急/顺位急(正常流转)；待轧要求=Partial2 → true 仅当 A+急/A急
    /// 待轧要求=Partial3 → true 仅当 A+急/A急/B顺
    /// 重点兜底（V5.35）：重点生产批次且冷轧排程未命中 → 按关注生产模式兜底流转（IsFlow=true）
    /// G11 薄表（BatchColdRollPlan）有行 → 优先取快照值，无行实时算兜底（2026-12-21）。
    /// </summary>
    [JsonIgnore]
    public bool IsFlow => ColdPlanHasSnapshot ? ColdPlanIsFlow : (_trigger != FlowTrigger.None || KeyBatchFallback);

    /// <summary>重点兜底判定（V5.35 用户决策：实时也加重点兜底，与薄表规则(2) 一致）：重点生产批次且冷轧排程未命中 → 按关注生产模式兜底流转</summary>
    [JsonIgnore]
    public bool KeyBatchFallback => IsKeyBatch && _trigger == FlowTrigger.None;

    /// <summary>
    /// 兜底时「后续是否仍有冷轧/冷拔工段」（Service 计算字段，2026-12-03 用户决策）：
    /// 兜底等级判定输入 —— 有（仍需排队冷轧排程）→ 顺位急(2)；无（已脱离冷轧约束，可直推成检等）→ 优先急(1)。
    /// 判定实现见 <c>BatchPlanService.ApplyKeyBatchFallback</c>：全局工位号 &gt; 执行序，仅冷轧/冷拔两类工段。
    /// ⚠️ 不得加 [JsonIgnore]：ScheduleTier 本身是 [JsonIgnore] 的前端本地计算属性，
    /// 该值是前端重算档位的必需输入，必须随 JSON 下发（否则前端恒按 false 算成优先急，
    /// 与「计划安排」服务端写入的薄表档位不一致 —— 2026-12-03 实测双路径分叉）。
    /// </summary>
    public bool FallbackHasDeformationAhead { get; set; }

    /// <summary>
    /// 排程档位（批次实际档位，V5.26 细化，与 _trigger/冷轧排程口径一致，档位序 优先急&gt;顺位急&gt;待料急&gt;顺&gt;带&gt;略）：
    /// 1=优先急（正常流转∧关注==当前冷轧）、2=顺位急（正常流转∧关注≠当前冷轧）、3=待料急（非正常流转）
    /// 4=顺（非急但流转，B顺）、5=带（All 档下非急非顺的普通批次）、6=略（不在排程内：无排程行/被要求档排除，IsFlow=false）
    /// 重点兜底（2026-12-03）：后续仍有冷轧/冷拔 → 2 顺位急；已无 → 1 优先急。
    /// </summary>
    [JsonIgnore]
    public int ScheduleTier
    {
        get
        {
            if (ColdPlanHasSnapshot) return ColdPlanScheduleTier;
            if (!IsFlow) return 6;
            var isUrgent = UrgencyLevelKeys.IsUrgent(UrgencyLevel);
            var isNormal = ProductionFlowProperty == ProductionFlowKeys.Normal;
            // 2026-12-03：兜底分两档（后续仍有冷轧/冷拔 → 顺位急；已无 → 优先急）。
            // 现实兜底恒为「急单+正常流转」（IsKeyBatch 前置）；带上该守卫，非急/非正常输入仍走通用公式。
            if (KeyBatchFallback && isUrgent && isNormal)
                return FallbackHasDeformationAhead ? 2 : 1;
            if (isUrgent && isNormal && AttentionMatchesCurrentCR) return 1;
            if (isUrgent && isNormal) return 2;
            if (isUrgent) return 3;
            if (UrgencyLevel == UrgencyLevelKeys.BOrder) return 4;
            return 5;
        }
    }

    /// <summary>排程档位显示文本：优先急/顺位急/待料急/顺/带/略（统一走 IntStatusDisplayHelper）</summary>
    [JsonIgnore]
    public string ScheduleTierDisplay => IntStatusDisplayHelper.GetScheduleTierText(ScheduleTier);

    /// <summary>
    /// 流转目标（仅内部用于推导目标序 <see cref="TargetSequence"/>，不再对外展示）：
    /// 展示层已改为「目标生产模式 + 工段 + 执行规格」，均由目标序反套（见 BatchPlanService.FillTargetDisplay）。
    /// </summary>
    [JsonIgnore]
    public string? FlowTarget => _trigger switch
    {
        FlowTrigger.CompletionType => FlowTargetKeys.CompletionColdRoll,
        FlowTrigger.RollType => FlowTargetKeys.ColdRoll,
        // 重点兜底（与薄表规则(2) 一致）：按关注生产模式映射；关注为空 → null
        _ => KeyBatchFallback
            ? MapFlowTargetByCRType(AttentionProcess)
            : null,
    };

    /// <summary>
    /// 待轧要求场景对应的层级冷轧生产模式类型（V5.33 用户决策：优先=「冷轧排程(实时)」物理下一冷轧拔层，
    /// 回退=本层→下层→下下层）。排程匹配层不再作为显示层，仅用于 IsFlow/机台判断（匹配层可通过 CR_RollType/CR_SchedMachineNo 识别）。
    /// V5.35 在轧对齐：本层冷轧拔已完工且本层检验/酸洗在轧时也走待轧匹配（_trigger=RollType）——不再以 PendingEquipment 判断，
    /// 因 FlowCRType 的 _trigger switch 已保证仅在 RollType 分支调用本属性（在轧匹配走 CompletionType 分支、不调用）。
    /// </summary>
    private string? _rollTypeProcessType
    {
        get
        {
            if (!string.IsNullOrEmpty(RealTimeCR_ProcessType))
                return RealTimeCR_ProcessType;
            // 回退（防御）：实时组未计算的边界场景，回退本层→下层→下下层
            if (!string.IsNullOrEmpty(CurrentCR_ProcessType))
                return CurrentCR_ProcessType;
            if (!string.IsNullOrEmpty(NextCR_ProcessType))
                return NextCR_ProcessType;
            if (!string.IsNullOrEmpty(NextNextCR_ProcessType))
                return NextNextCR_ProcessType;
            return null;
        }
    }

    /// <summary>待轧要求场景对应的层级轧制规格（优先=「冷轧排程(实时)」物理下一冷轧拔层，回退=本层→下层→下下层）</summary>
    private string? _rollTypeRollingSpec
    {
        get
        {
            if (!string.IsNullOrEmpty(RealTimeCR_RollingSpec))
                return RealTimeCR_RollingSpec;
            if (!string.IsNullOrEmpty(CurrentCR_ProcessType))
                return CurrentCR_RollingSpec;
            if (!string.IsNullOrEmpty(NextCR_ProcessType))
                return NextCR_RollingSpec;
            if (!string.IsNullOrEmpty(NextNextCR_ProcessType))
                return NextNextCR_RollingSpec;
            return null;
        }
    }

    /// <summary>待轧要求场景对应的层级坯料规格（优先=「冷轧排程(实时)」物理下一冷轧拔层，回退=本层→下层→下下层）</summary>
    private string? _rollTypeBilletSpec
    {
        get
        {
            if (!string.IsNullOrEmpty(RealTimeCR_BilletSpec))
                return RealTimeCR_BilletSpec;
            if (!string.IsNullOrEmpty(CurrentCR_ProcessType))
                return CurrentCR_BilletSpec;
            if (!string.IsNullOrEmpty(NextCR_ProcessType))
                return NextCR_BilletSpec;
            if (!string.IsNullOrEmpty(NextNextCR_ProcessType))
                return NextNextCR_BilletSpec;
            return null;
        }
    }

    /// <summary>冷轧类型（仅内部用于推导目标序 <see cref="TargetSequence"/>，不再对外展示）</summary>
    [JsonIgnore]
    public string? FlowCRType => _trigger switch
    {
        FlowTrigger.CompletionType => PendingProcess,
        FlowTrigger.RollType => _rollTypeProcessType,
        _ => KeyBatchFallback ? AttentionProcess : null, // V5.35 重点兜底（与薄表规则(2) planFlowCRType 一致）
    };

    /// <summary>外径跨度 — 坯料外径-轧制外径，如"110-89"（重点兜底无外径跨度，与薄表规则(2) planOuterDiameterSpan=null 一致）</summary>
    public string? OuterDiameterSpan => ColdPlanHasSnapshot
        ? ColdPlanOuterDiameterSpan
        : _trigger switch
        {
            FlowTrigger.CompletionType => GetShortDisplay(CurrentCR_BilletSpec, CurrentCR_RollingSpec),
            FlowTrigger.RollType => GetShortDisplay(_rollTypeBilletSpec, _rollTypeRollingSpec),
            _ => null,
        };

    /// <summary>目标序（实时：根据 FlowTarget 从 ProcessGroups 推导；展示层目标生产模式/工段/执行规格均由它反套；
    /// 半档：完工目标=完工→N，=生产中→N-0.5）</summary>
    public decimal? TargetSequence { get; set; }

    /// <summary>
    /// 完工目标（实时，G11，2026-12-03 新增）：待轧（RollType）→ 生产中(false)；
    /// 完工冷轧（CompletionType）/ 重点兜底（KeyBatchFallback）→ 完工(true)；不流转 → null。
    /// 与批次「工段完工」同型 bool?（true=完工 / false=生产中 / null=不适用）。
    /// G11 薄表有行 → 优先取快照值。
    /// </summary>
    [JsonIgnore]
    public bool? CompletionGoal => ColdPlanHasSnapshot
        ? ColdPlanCompletionGoal
        : (!IsFlow ? null : (KeyBatchFallback || _trigger == FlowTrigger.CompletionType));

    // ===== G11「关联冷轧排程」薄表快照（BatchColdRollPlan，2026-12-21） =====
    // 列表加载时若薄表有行 → ColdPlanHasSnapshot=true，G11 展示字段优先取快照（无行实时算兜底）。
    // 须可序列化：GetAllByTabsAsync 下发给 Blazor WASM 后由原始字段本地重算 [JsonIgnore] getter。
    /// <summary>G11 薄表是否有快照行（有 → 优先取快照，无 → 实时计算兜底）</summary>
    public bool ColdPlanHasSnapshot { get; set; }
    /// <summary>G11 薄表快照：流转</summary>
    public bool ColdPlanIsFlow { get; set; }
    /// <summary>G11 薄表快照：排程档位（1 优先急 ~ 6 略）</summary>
    public int ColdPlanScheduleTier { get; set; }
    /// <summary>G11 薄表快照：目标生产模式</summary>
    public string? ColdPlanTargetProcessType { get; set; }
    /// <summary>G11 薄表快照：目标工段</summary>
    public string? ColdPlanTargetSection { get; set; }
    /// <summary>G11 薄表快照：执行规格</summary>
    public string? ColdPlanTargetExecSpec { get; set; }
    /// <summary>G11 薄表快照：目标序</summary>
    public decimal? ColdPlanTargetSequence { get; set; }
    /// <summary>G11 薄表快照：完工目标</summary>
    public bool? ColdPlanCompletionGoal { get; set; }
    /// <summary>G11 薄表快照：外径跨度</summary>
    public string? ColdPlanOuterDiameterSpan { get; set; }
    /// <summary>G11 薄表投影是否命中（加载期用；派生后再置 ColdPlanHasSnapshot，避免实时推导读快照）</summary>
    [JsonIgnore]
    public bool ColdPlanRowLoaded { get; set; }

    /// <summary>G13「生产计划」薄表（BatchPlanSchedule）投影是否命中（加载期用；无行 → 实时兜底填充 Plan* 字段）</summary>
    [JsonIgnore]
    public bool PlanHasRecord { get; set; }

    /// <summary>目标生产模式（Service 由 <see cref="TargetSequence"/> 反套：命中的生产模式名）</summary>
    public string? TargetProcessType { get; set; }

    /// <summary>工段（Service 由 <see cref="TargetSequence"/> 反套：命中工位的工段 Key）</summary>
    public string? TargetSection { get; set; }

    /// <summary>执行规格（Service 由 <see cref="TargetSequence"/> 反套：命中生产模式的制造规格）</summary>
    public string? TargetExecSpec { get; set; }

    // ===== G5：冷轧排程（后端从 ProcessGroups 推导 + 匹配冷轧小表） =====
    // G5-1：冷轧维度（由 ProcessGroups 推导）
    public string? CurrentCR_ProcessType { get; set; }   // 本层冷轧生产模式类型
    public string? CurrentCR_BilletSpec { get; set; }    // 本层冷轧坯料规格
    public string? CurrentCR_RollingSpec { get; set; }   // 本层冷轧轧制规格
    public string? CurrentCR_ProductStatus { get; set; } // 本层冷轧产类（ProductStatuses 英文 Key）
    /// <summary>
    /// 变形序完成（本层冷轧拔工段是否已轧过，V5.32 用户决策）：
    /// true=完成（本层冷轧拔已轧过/本层无冷轧拔默认完成）、false=否（未轧过）、null=本层非冷轧（视为完成）。
    /// 与 V5.31 IsColdRollPassDone / 排程侧 BuildAllocationsAsync 同口径（跨组：层在当前生产模式之前=已过，之后=未到）。
    /// </summary>
    public bool? CurrentCR_DeformedSeqCompleted { get; set; }
    public string? NextCR_ProcessType { get; set; }      // 下层冷轧生产模式类型
    public string? NextCR_BilletSpec { get; set; }       // 下层冷轧坯料规格
    public string? NextCR_RollingSpec { get; set; }      // 下层冷轧轧制规格
    public string? NextCR_ProductStatus { get; set; }    // 下层冷轧产类（ProductStatuses 英文 Key）
    public string? NextNextCR_ProcessType { get; set; }  // 下下层冷轧生产模式类型
    public string? NextNextCR_BilletSpec { get; set; }   // 下下层冷轧坯料规格
    public string? NextNextCR_RollingSpec { get; set; }  // 下下层冷轧轧制规格
    public string? NextNextCR_ProductStatus { get; set; } // 下下层冷轧产类（ProductStatuses 英文 Key）

    // G5-4：冷轧排程(实时)（批次的「下一个冷轧拔层」规格信息，V5.32 用户决策）
    // 取值：本层变形序未完成（或本层非冷轧/无冷轧拔=默认完成）→ 本层；已完成 → 下层（有数据）→ 否则下下层。
    // 与 V5.31 待轧分支「找到第一个冷轧拔未完成的层」/ 排程侧 BuildAllocationsAsync 口径一致。
    public string? RealTimeCR_ProcessType { get; set; }  // 实时冷轧生产模式
    public string? RealTimeCR_BilletSpec { get; set; }   // 实时来料规格
    public string? RealTimeCR_RollingSpec { get; set; }  // 实时在轧规格
    public string? RealTimeCR_ProductStatus { get; set; } // 实时产类（ProductStatuses 英文 Key）

    // G5-2：本层排程匹配结果（本层维度匹配冷轧小表）
    public string? CR_CompletionType { get; set; }       // 在轧要求

    // G5-3：下层排程匹配结果（下层维度匹配冷轧小表）
    public string? CR_RollType { get; set; }             // 待轧要求
    public string? CR_SchedMachineNo { get; set; }       // 待轧设备号

    // ===== 批次计划薄表（来自 BatchPlanSchedule 小表，持久化） =====
    /// <summary>暂停（控制开关）：=是 时流转字段读时覆盖为非流转（PlanIsFlow=false/PlanFlowLevel=5/流转位等=null），DB 保留原值，切回"否"自动恢复</summary>
    public bool PlanIsPaused { get; set; }
    public bool PlanIsFlow { get; set; }
    public int PlanFlowLevel { get; set; }

    /// <summary>
    /// PlanFlowLevel 显示文本（V5.28 五档，与实时排程档位映射：优先急→优先急/顺位急→顺位急/待料急→待料急/顺·带→一般/略→略）：
    /// 1=优先急 / 2=顺位急 / 3=待料急 / 4=一般 / 5=略（特急A/B 手工档已删除，优先急 直接透传实时档位）
    /// </summary>
    [JsonIgnore]
    public string PlanFlowLevelDisplay => IntStatusDisplayHelper.GetPlanFlowLevelText(PlanFlowLevel);
    /// <summary>薄表工段（原「流转位」，2026-12-03 整组统一：由目标序反套的工段 Key）</summary>
    public string? PlanFlowSection { get; set; }
    /// <summary>薄表目标生产模式（原「冷轧类型」，由目标序反套的生产模式名）</summary>
    public string? PlanFlowCRType { get; set; }
    public string? PlanOuterDiameterSpan { get; set; }
    public string? PlanFlowExecSpec { get; set; }
    public decimal? PlanExecutionSequence { get; set; }
    public decimal? PlanTargetSequence { get; set; }

    /// <summary>薄表完工目标（G13 快照，2026-12-03 新增）：true=完工目标 / false=生产中目标 / null=不流转。</summary>
    public bool? PlanCompletionGoal { get; set; }

    public bool IsGrabOrder { get; set; }
    public string? PlanRemark { get; set; }

    /// <summary>手工调整标记：目标道次/目标工段/完工目标/暂停/抢单 与系统自动值比对得出（备注不计入）</summary>
    public bool PlanIsManualAdjusted { get; set; }

    /// <summary>目标道次下拉候选（该批次生产模式 ProcessName，按 SequenceNumber 顺序去重；仅列表加载时填充）</summary>
    public List<string> PlanTargetProcessOptions { get; set; } = new();

    /// <summary>目标工段下拉候选（Key=生产模式 ProcessName，Value=该模式非空工段 Key 列表；仅列表加载时填充）</summary>
    public Dictionary<string, List<string>> PlanTargetSectionOptionsByProcess { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ===== 执行反馈（达标：基于薄表计划快照 vs 实际推进） =====

    /// <summary>
    /// 达标状态（基于「生产计划」薄表快照对比实际推进）：
    /// 计划不流转 / 无计划目标（含降级 0）/ 暂停（PlanTargetSequence 读时置空） → null("-")；
    /// 执行序（未产按 0）>= 目标序 → 达标；否则未达标。
    /// </summary>
    public string? IsCompliant
    {
        get
        {
            if (!PlanIsFlow) return null;
            if (PlanTargetSequence is not decimal target || target <= 0) return null;
            var exec = ExecutionSequence ?? 0m;
            return exec >= target ? "达标" : "未达标";
        }
    }

    /// <summary>
    /// 序位差：计划目标序（G13 薄表快照 PlanTargetSequence）− 实时执行序（ExecutionSequence，未产按 0）。
    /// 计划不流转 / 无计划目标（含降级 0）/ 暂停 → null("-")。
    /// </summary>
    public decimal? SequenceDiff
    {
        get
        {
            if (!PlanIsFlow) return null;
            if (PlanTargetSequence is not decimal target || target <= 0) return null;
            return target - (ExecutionSequence ?? 0m);
        }
    }

    /// <summary>
    /// 延迟时间基准：4 表（生产记录 ExecDate / 工段委外 SendOutDate / 检验记录 InspectionDate / 称重 WeighDate）
    /// 中与该批次相关记录的最大时间；无记录为 null（列表页与急批跟踪看板「延迟时间」共用）。
    /// </summary>
    public DateTime? LastRecordTime { get; set; }

    /// <summary>
    /// 外径跨度计算：坯料规格外径-轧制规格外径，如"110-89"
    /// </summary>
    private static string? GetShortDisplay(string? billetSpec, string? rollingSpec)
    {
        var outer1 = billetSpec?.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        var outer2 = rollingSpec?.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        return string.IsNullOrEmpty(outer1) || string.IsNullOrEmpty(outer2) ? null : $"{outer1}-{outer2}";
    }

    /// <summary>重点兜底流转目标（V5.35，与薄表 BatchPlanScheduleService.MapFlowTargetByCRType 同源）：
    /// 荒管处理→荒管检、在制检→在制检、空→null、剩余（冷轧类生产模式）→冷轧。</summary>
    private static string? MapFlowTargetByCRType(string? crType)
    {
        if (string.IsNullOrEmpty(crType)) return null;
        var key = ProcessKeys.ToKey(crType) ?? crType;
        if (key == ProcessKeys.RoughTubeProcessing) return FlowTargetKeys.RoughTubeCheck;
        if (key == ProcessKeys.InProcessRepair) return FlowTargetKeys.InProcessCheck;
        return FlowTargetKeys.ColdRoll;
    }
}
