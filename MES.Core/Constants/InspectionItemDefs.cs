namespace MES.Core.Constants;

/// <summary>
/// 检验工段定义（路线检验点层，共 8 项）。
/// 检验项与生产工段共用同一键空间与序号空间（格值 = 执行顺序号，空 = 本生产模式不做该项），
/// 在批次编辑页与工艺卡上恒排在全部生产工段之后。
/// <para>
/// ⚠️ 2026-11-02 起检验项与生产工段彻底并级：原 <c>InspectionItem</c> 枚举已删除，
/// 检验项一律以 <see cref="SectionKeys"/> 的英文 Key 表达（「表检」= <see cref="SectionKeys.Inspection"/>）。
/// 本类是「某 Key 是否为检验工段」的唯一判定出口，禁止在业务代码里散落键集合比较。
/// 2026-10-18 起「尺寸」不再作为独立检验项存在；2026-11-01 起原「中途检」
/// （InterProcessInspection）亦并入「表检」。
/// </para>
/// </summary>
public static class InspectionItemDefs
{
    /// <summary>
    /// 「表检」对应的 ProcessGroup 属性名 / 工艺卡配置表 FieldKey。
    /// 成检生产模式的该格 = 成品表检；非成检生产模式的该格 = 过程表检（原「中途检」）。
    /// </summary>
    public const string VisualInspectionFieldKey = "Inspection";

    /// <summary>8 个路线检验项（字段 Key + 中文列名），顺序 = 工艺卡渲染顺序</summary>
    public static readonly (string Key, string Label)[] Ordered =
    [
        ("PMIInspection", SectionDefs.PMIInspection),
        (VisualInspectionFieldKey, SectionDefs.Inspection),
        ("Endoscopy", SectionDefs.Endoscopy),
        ("HydrostaticPressure", SectionDefs.HydrostaticPressure),
        ("UnderwaterPneumatic", SectionDefs.UnderwaterPneumatic),
        ("EddyCurrent", SectionDefs.EddyCurrent),
        ("Ultrasonic", SectionDefs.Ultrasonic),
        ("PortColoring", SectionDefs.PortColoring),
    ];

    /// <summary>检验项字段 Key 列表（顺序同 <see cref="Ordered"/>）</summary>
    public static readonly string[] Keys = Ordered.Select(x => x.Key).ToArray();

    /// <summary>
    /// 检验项默认中文列名（仅作默认值，工艺卡配置表可覆盖）。
    /// 优先取工段显示名（<see cref="SectionDefs.PropertyToName"/>，与配置表 StandardWorkDays 同源），
    /// 未命中再回退字段 Key。
    /// </summary>
    public static string GetFieldLabel(string fieldKey)
    {
        if (SectionDefs.PropertyToName.TryGetValue(fieldKey, out var sectionName))
            return sectionName;
        foreach (var (key, label) in Ordered)
        {
            if (string.Equals(key, fieldKey, StringComparison.Ordinal))
                return label;
        }
        return fieldKey;
    }

    /// <summary>判断字段 Key 是否为检验工段（含「表检」）</summary>
    public static bool IsInspectionItemField(string? fieldKey)
        => fieldKey != null && Keys.Contains(fieldKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 历史值归一为规范工段 Key：
    /// ① 存量枚举名 <c>VisualInspection</c> → <see cref="SectionKeys.Inspection"/>；
    /// ② 工段 Key 大小写不一致（如历史枚举名 <c>PmiInspection</c>）→ 规范 Key；
    /// ③ 其余值（中文/未知）原样返回，便于显示层兜底。
    /// 2026-11-02 起为存量迁移期兼容出口，新数据一律直接存工段 Key。
    /// </summary>
    public static string? ToSectionKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (string.Equals(value, "VisualInspection", StringComparison.OrdinalIgnoreCase))
            return SectionKeys.Inspection;
        if (SectionKeys.IsKey(value)) return value;
        var canonical = SectionKeys.All.FirstOrDefault(
            k => string.Equals(k, value, StringComparison.OrdinalIgnoreCase));
        return canonical ?? value;
    }
}
