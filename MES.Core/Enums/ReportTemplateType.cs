namespace MES.Core.Enums;

/// <summary>
/// 报工模板类型（决定报工写入哪张表以及使用哪个表单模板）。
/// <para>
/// 2026-12-11 由 7 值合并为 6 值：入缸/出缸完工合并为 <see cref="PicklingInOut"/>（扫码时选动作），
/// 工段委外/委外回收合并为 <see cref="SubcontractInOut"/>（扫码时选动作）；
/// 过程检验/成品检验并入 <see cref="ProductionRecord"/>，检验项由工位「工段/检验项」列表达。
/// </para>
/// <para>
/// 2026-12-12 新增 <see cref="FinishedPackaging"/>（成品包装）：扫码端独立表单，
/// 复用既有的成品包装记录/定尺明细/附件体系，字段与普通报工差异较大故单列一类。
/// </para>
/// </summary>
public enum ReportTemplateType
{
    /// <summary>普通报工（生产工段或检验项由工位「工段/检验项」列表达，不再区分报工类型）</summary>
    ProductionRecord,
    /// <summary>入缸出缸（扫一次码，手机上选入缸或出缸）</summary>
    PicklingInOut,
    /// <summary>委外收发（扫一次码，手机上选发出或回收）</summary>
    SubcontractInOut,
    /// <summary>轧拉坯称重</summary>
    BilletWeighing,
    /// <summary>巡检</summary>
    Patrol,
    /// <summary>自检</summary>
    SelfInspection,
    /// <summary>成品包装（扫码端独立表单：一包一条记录 + 定尺明细 + 照片）</summary>
    FinishedPackaging,
    /// <summary>轧拉首检（2026-12-23，扫码端独立表单，仿自检）</summary>
    ColdRollDrawFirstInspection
}
