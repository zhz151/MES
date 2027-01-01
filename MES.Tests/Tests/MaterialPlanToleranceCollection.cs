namespace MES.Tests;

/// <summary>
/// xUnit 串行集合：凡读写全局可变静态 <see cref="MES.Core.Helpers.MaterialPlanToleranceProvider"/> 的测试类，
/// 必须标注 <c>[Collection(MaterialPlanToleranceCollection.Name)]</c>，使它们彼此串行（不同 Collection 之间仍并行）——
/// 消除「全量测试随机挂 1~2 例、单独跑必过」的跨类静态竞争。
/// 目前成员：WorkOrderServiceTests / WorkOrderExecutionServiceTests / MaterialPlanToleranceProviderTests。
/// </summary>
public static class MaterialPlanToleranceCollection
{
    public const string Name = "MaterialPlanTolerance";
}
