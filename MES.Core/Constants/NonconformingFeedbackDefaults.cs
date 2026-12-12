namespace MES.Core.Constants;

/// <summary>
/// 自检反馈单录入默认值（前后端共用单一出口，避免 PC 表单与扫码链路口径漂移）。
/// </summary>
public static class NonconformingFeedbackDefaults
{
    /// <summary>「现场处理」新建时的默认文本（可手动修改）。</summary>
    public const string DefaultOnSiteAction = "暂停生产";
}
