namespace MES.Core.Constants;

/// <summary>
/// 工段名称常量定义及映射。所有涉及工段名称的代码必须引用此处定义的常量，禁止直接使用字符串字面量。
/// <para>
/// 键空间 = 39 项：前 32 个为生产工段（26 预置 + 6 库内自定义），后 7 个为「检验项」中除「表检」外的 7 项
/// （「表检」复用既有的 <see cref="Inspection"/> 常量，其值已由「检验」更名为「表检」）。
/// 检验项与生产工段共用同一键空间、同一序号空间，由 <see cref="InspectionItemDefs"/> 统一判定归属。
/// </para>
/// <para>
/// ⚠️ 2026-11-01：「中途检」（原 Dimension/尺寸）概念并入「表检」——8 个检验项收敛为 7 个 +
/// 原有「表检」= 共 8 个检验项，键空间 40 → 39。原 <c>InterProcessInspection</c> 常量与
/// 各生产模式表的同名列一并删除，存量值搬迁到「表检」列/键。
/// </para>
/// <para>
/// ⚠️ 2026-10-18：6 个「英文 Key 与中文名不统一」的槽位已按中文名重命名（只改 Key 层，
/// <c>ProcessGroup</c> 等实体的属性名/数据库列名一律保持不变）：
/// ColdRollDraw→ColdRolling、Cut→CutToLength、Cut2→EndCutting、
/// Printing→InspectionSpare1、ColorMark→InspectionSpare2、Dimension→InterProcessInspection。
/// </para>
/// </summary>
public static class SectionDefs
{
    // ========== 26 个标准工段名称常量 ==========
    // ⚠️ 中文值必须与配置表 StandardWorkDays.SectionName 保持一致（显示契约），
    //    Key（SectionKeys）与 ProcessGroup 属性名是程序契约，两者不要求字面一致。
    /// <summary>冷轧（原「冷轧拔」；Key 由 ColdRollDraw 改为 ColdRolling，2026-10-18）</summary>
    public const string ColdRolling = "冷轧";
    public const string OilPipeCut = "断切";
    public const string Degrease = "去油";
    public const string EmulsionWash = "乳液浸洗";
    public const string UltrasonicWash = "超声浸洗";
    public const string ClothPolish = "清洁";
    public const string BrightAnnealing = "光亮退火";
    public const string Solution = "固溶";
    public const string Straighten = "矫直";
    public const string CutToLength = "定尺";
    public const string ThicknessMeasure = "测壁厚";
    public const string Pickle = "酸洗";
    public const string OuterPolish = "外抛";
    public const string InnerPolish = "内抛";
    public const string InnerGrinding = "内修";
    public const string OuterSpotGrinding = "修磨";
    public const string SandBlasting = "喷砂";
    public const string ShotBlasting = "喷丸";
    /// <summary>表检（原「检验」，2026-09-26 更名；承载 SectionKeys.Inspection）</summary>
    public const string Inspection = "表检";
    public const string WeldingHead = "焊头";
    public const string Welding = "打头";
    public const string Lubrication = "润滑";
    public const string Packing = "包装";
    public const string Warehouse = "入库";
    public const string Extra1 = "备用1";
    /// <summary>
    /// 烘烤（原「备用2」槽位，2026-12-11 按业务要求转用）。
    /// ⚠️ 内部稳定 Key 仍为 <c>Extra2</c>，3 张生产模式表的物理列名/实体属性名一律不变。
    /// </summary>
    public const string Extra2 = "烘烤";

    // ========== 6 个「库内自定义工段」名称常量（2026-09-27 由配置表 StandardWorkDays 提升为一等工段） ==========
    // 中文名取自配置表 SectionName（严禁改名，否则与库内配置表显示名脱钩）；
    // 顺序 = 库内 DisplayOrder。
    public const string ColdDraw = "冷拔";
    public const string EndCutting = "切头尾";
    /// <summary>检验备用1（原「喷印」，2026-10-18 槽位改作检验备用）</summary>
    public const string InspectionSpare1 = "备用3";
    /// <summary>检验备用2（原「色标」，2026-10-18 槽位改作检验备用）</summary>
    public const string InspectionSpare2 = "备用4";
    public const string Chamfering = "倒角";

    // ========== 其他变形名称常量（2026-10-14 新增；原「弯管/打波/打翅」三工段已转为生产模式，不再占工段位） ==========
    public const string OtherDeformation = "其他变形";

    // ========== 7 个检验项工段名称常量（第 8 项「表检」= Inspection；顺序同 InspectionItemDefs.Ordered） ==========
    // ⚠️ 2026-11-01：「中途检」已并入「表检」，原 InterProcessInspection 常量删除；
    //    沿用「中途检」字样的历史数据由 Aliases 归一为 Inspection。
    public const string PMIInspection = "PMI";
    public const string Endoscopy = "内窥";
    public const string HydrostaticPressure = "水压";
    public const string UnderwaterPneumatic = "气压";
    public const string EddyCurrent = "涡流";
    public const string Ultrasonic = "超声波";
    public const string PortColoring = "渗透";

    /// <summary>所有工段名称的有序列表（32 生产工段 + 7 检验项 = 39；生产工段恒在前、检验项恒在后）</summary>
    public static readonly string[] All =
    [
        ColdRolling, OilPipeCut, Degrease, EmulsionWash, UltrasonicWash, ClothPolish, BrightAnnealing,
        Solution, Straighten, CutToLength, ThicknessMeasure, Pickle, OuterPolish, InnerPolish, InnerGrinding,
        OuterSpotGrinding, SandBlasting, ShotBlasting, Inspection, WeldingHead, Welding, Lubrication,
        Packing, Warehouse, Extra1, Extra2,
        ColdDraw, EndCutting, InspectionSpare1, InspectionSpare2, Chamfering, OtherDeformation,
        PMIInspection, Endoscopy, HydrostaticPressure, UnderwaterPneumatic, EddyCurrent,
        Ultrasonic, PortColoring
    ];

    // ========== 稳定 Key → 中文名映射（key 与 SectionKeys 值一一对应） ==========
    /// <summary>key=稳定 Key（SectionKey）, value=工段中文名</summary>
    public static readonly Dictionary<string, string> PropertyToName = new()
    {
        ["ColdRolling"] = ColdRolling,
        ["OilPipeCut"] = OilPipeCut,
        ["Degrease"] = Degrease,
        ["EmulsionWash"] = EmulsionWash,
        ["UltrasonicWash"] = UltrasonicWash,
        ["ClothPolish"] = ClothPolish,
        ["BrightAnnealing"] = BrightAnnealing,
        ["Solution"] = Solution,
        ["Straighten"] = Straighten,
        ["CutToLength"] = CutToLength,
        ["ThicknessMeasure"] = ThicknessMeasure,
        ["Pickle"] = Pickle,
        ["OuterPolish"] = OuterPolish,
        ["InnerPolish"] = InnerPolish,
        ["InnerGrinding"] = InnerGrinding,
        ["OuterSpotGrinding"] = OuterSpotGrinding,
        ["SandBlasting"] = SandBlasting,
        ["ShotBlasting"] = ShotBlasting,
        ["Inspection"] = Inspection,
        ["WeldingHead"] = WeldingHead,
        ["Welding"] = Welding,
        ["Lubrication"] = Lubrication,
        ["Packing"] = Packing,
        ["Warehouse"] = Warehouse,
        ["Extra1"] = Extra1,
        ["Extra2"] = Extra2,
        ["ColdDraw"] = ColdDraw,
        ["EndCutting"] = EndCutting,
        ["InspectionSpare1"] = InspectionSpare1,
        ["InspectionSpare2"] = InspectionSpare2,
        ["Chamfering"] = Chamfering,
        ["OtherDeformation"] = OtherDeformation,
        ["PMIInspection"] = PMIInspection,
        ["Endoscopy"] = Endoscopy,
        ["HydrostaticPressure"] = HydrostaticPressure,
        ["UnderwaterPneumatic"] = UnderwaterPneumatic,
        ["EddyCurrent"] = EddyCurrent,
        ["Ultrasonic"] = Ultrasonic,
        ["PortColoring"] = PortColoring,
    };

    /// <summary>工段稳定 Key 有序列表（顺序同 <see cref="All"/>）</summary>
    public static readonly string[] PropertyNames =
    [
        "ColdRolling", "OilPipeCut", "Degrease", "EmulsionWash", "UltrasonicWash", "ClothPolish",
        "BrightAnnealing", "Solution", "Straighten", "CutToLength", "ThicknessMeasure", "Pickle", "OuterPolish",
        "InnerPolish", "InnerGrinding", "OuterSpotGrinding", "SandBlasting", "ShotBlasting", "Inspection",
        "WeldingHead", "Welding", "Lubrication", "Packing", "Warehouse", "Extra1", "Extra2",
        "ColdDraw", "EndCutting", "InspectionSpare1", "InspectionSpare2", "Chamfering", "OtherDeformation",
        "PMIInspection", "Endoscopy", "HydrostaticPressure", "UnderwaterPneumatic",
        "EddyCurrent", "Ultrasonic", "PortColoring"
    ];

    // ========== 别名映射（数据导入/修复时匹配变体名称） ==========
    /// <summary>key=别名, value=标准工段名</summary>
    public static readonly Dictionary<string, string> Aliases = new()
    {
        ["切管"] = OilPipeCut,
        ["油管断"] = OilPipeCut,          // 「断切」的旧名
        ["脱脂"] = Degrease,
        ["打布"] = ClothPolish,           // 「清洁」的旧名
        ["测厚"] = ThicknessMeasure,
        ["外抛光"] = OuterPolish,          // 「外抛」的旧名
        ["内磨"] = InnerGrinding,
        ["内修磨"] = InnerGrinding,        // 「内修」的旧名
        ["外点磨"] = OuterSpotGrinding,     // 「修磨」的旧名
        ["冷轧拔"] = ColdRolling,          // 「冷轧」的旧名，兼容存量中文输入/比较
        ["检验"] = Inspection,             // 「表检」的旧名，兼容存量中文输入/比较
        ["探伤"] = Inspection,
        ["中途检"] = Inspection,            // 2026-11-01「中途检」并入「表检」，兼容历史数据/模板输入
        ["尺寸"] = Inspection,              // 「中途检」的旧名，同上
        ["焊头"] = WeldingHead,
        ["打焊头"] = WeldingHead,
        ["喷砂丸"] = SandBlasting,
        ["水下气压"] = UnderwaterPneumatic, // 「气压」的旧名
        ["PMI检验"] = PMIInspection,        // 「PMI」的旧名
        ["其它变形"] = OtherDeformation,     // 「其他变形」的旧名
        ["备用2"] = Extra2,                // 「烘烤」的旧名（原备用槽位，兼容历史数据/旧模板输入）
        ["喷印"] = InspectionSpare1,        // 「备用3」槽位的旧名
        ["色标"] = InspectionSpare2,        // 「备用4」槽位的旧名
    };

}
