namespace MES.Core.Models;

/// <summary>
/// 数据工具「清空数据」档位常量
/// </summary>
public static class DataClearGroups
{
    /// <summary>档1：员工、区域车间</summary>
    public const string Staff = "Staff";

    /// <summary>档2：设备台账 + 设备维修/保养/点检</summary>
    public const string Equipment = "Equipment";

    /// <summary>档3：客户档案、供应商档案、委外单位档案</summary>
    public const string Partner = "Partner";

    /// <summary>档4：业务档（订单/工单/物料/仓库/生产执行/质量/受托加工/计划排程）</summary>
    public const string Business = "Business";

    /// <summary>一键删除（全部四档）</summary>
    public const string All = "All";

    /// <summary>不可清空（工位/系统参数/生产参数/产品标准/用户管理日志/无损检验参数配置）</summary>
    public const string None = "None";

    /// <summary>分档一览（顺序即界面展示顺序）</summary>
    public static readonly (string Key, string Name)[] Tiers =
    {
        (Staff, "档1 · 员工、区域车间"),
        (Equipment, "档2 · 设备台账及维修/保养/点检"),
        (Partner, "档3 · 客户/供应商/委外单位档案"),
        (Business, "档4 · 业务数据（订单/工单/物料/仓库/生产执行/质量/受托加工/计划排程）"),
    };

    /// <summary>清空执行顺序：下游先删（档4→档3→档2→档1）</summary>
    public static readonly string[] ExecutionTierOrder = { Business, Partner, Equipment, Staff };

    public static string GetTierName(string? group) =>
        Tiers.FirstOrDefault(t => t.Key == group).Name ?? (group == All ? "一键删除（全部四档）" : "单表清空");
}

/// <summary>清空数据请求（EntityKey 优先=单表清空；Group=档位键 或 All=一键删除全部四档）</summary>
public class DataClearRequest
{
    /// <summary>档位键：Staff / Equipment / Partner / Business / All</summary>
    public string? Group { get; set; }

    /// <summary>单表实体键（模式二：指定单个数据表清空）</summary>
    public string? EntityKey { get; set; }
}

/// <summary>清空预览（不写入数据库）</summary>
public class DataClearPreview
{
    /// <summary>模式：Entity（单表）/ Group（分档）/ All（一键删除）</summary>
    public string Mode { get; set; } = string.Empty;

    public string? Group { get; set; }
    public string? EntityKey { get; set; }

    /// <summary>标题（如「档4 · 业务数据」「一键删除（全部四档）」「基础资料-员工管理」）</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>将清空的数据表合计行数（不含级联附带表与账号）</summary>
    public long TotalRows { get; set; }

    /// <summary>将清空的数据表（按实际删除顺序：子先父后）</summary>
    public List<DataClearTablePreview> Tables { get; set; } = new();

    /// <summary>阻塞项（非空则拒绝执行）</summary>
    public List<DataClearBlock> Blocks { get; set; } = new();

    /// <summary>将一并清理的级联附带表/软引用表（附件、定尺工单、通知等）</summary>
    public List<DataClearCascadeInfo> Cascades { get; set; } = new();

    /// <summary>将同步删除的员工登录账号数（用户名=工号）</summary>
    public int RelatedAccountCount { get; set; }

    /// <summary>是否可执行（无阻塞项）</summary>
    public bool CanExecute => Blocks.Count == 0;

    /// <summary>提示信息（阻塞说明等）</summary>
    public string? Message { get; set; }
}

/// <summary>预览中的数据表</summary>
public class DataClearTablePreview
{
    public string EntityKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    /// <summary>所属档位键（Staff/Equipment/Partner/Business/None）</summary>
    public string ClearGroup { get; set; } = string.Empty;
}

/// <summary>清空阻塞项（表被未纳入清空范围的表引用）</summary>
public class DataClearBlock
{
    /// <summary>被引用的目标表键（注册表键或表名）</summary>
    public string EntityKey { get; set; } = string.Empty;
    public string EntityDisplayName { get; set; } = string.Empty;

    /// <summary>引用方表键（注册表键或 CLR 类型名）</summary>
    public string ReferencedByEntityKey { get; set; } = string.Empty;
    public string ReferencedByDisplayName { get; set; } = string.Empty;

    /// <summary>引用方行数</summary>
    public long RowCount { get; set; }

    /// <summary>中文说明</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>级联附带清理表（非注册表：各附件表、定尺工单、通知等）</summary>
public class DataClearCascadeInfo
{
    public string TableName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long RowCount { get; set; }
}

/// <summary>清空结果报告</summary>
public class DataClearResult
{
    public string Mode { get; set; } = string.Empty;
    public string? Group { get; set; }
    public string? EntityKey { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>删除的数据表行数合计（不含级联附带表与账号）</summary>
    public long TotalDeleted { get; set; }

    public List<DataClearTableResult> Tables { get; set; } = new();

    /// <summary>级联清理结果</summary>
    public List<DataClearCascadeInfo> Cascades { get; set; } = new();

    /// <summary>同步删除的员工登录账号数</summary>
    public int AccountsDeleted { get; set; }

    /// <summary>跳过未删除的账号（如管理员账号、系统保留的末位管理账号）</summary>
    public List<string> SkippedAccounts { get; set; } = new();

    /// <summary>是否清理了订单/工单读模型</summary>
    public bool ReadModelsCleared { get; set; }

    /// <summary>清除的读模型行数（3 张读模型表合计）</summary>
    public long ReadModelsDeleted { get; set; }

    /// <summary>是否清理了内存缓存</summary>
    public bool CacheCleared { get; set; }

    /// <summary>警告/提示列表</summary>
    public List<string> Warnings { get; set; } = new();
}

/// <summary>清空结果中的数据表</summary>
public class DataClearTableResult
{
    public string EntityKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long DeletedCount { get; set; }
}
