using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Auth;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据工具「清空数据」服务：分档删除（4 档）/ 单表删除 / 一键删除（全部四档）。
/// 口径：
/// - 单事务执行；目标表按 EF 模型外键关系动态拓扑排序（子先父后）；
/// - 目标集之外仍被引用的表 → 阻塞（拒绝执行并列出引用方与行数）；
/// - 注册表外的 DB 级联附带子表（附件/定尺工单）与软引用表（理化检验附件/通知）作为级联清理随父表删除；
/// - 档4（业务档）清空后连带清 3 张读模型表 + 内存缓存；
/// - 清空员工时同步删除「用户名=工号」的登录账号（复用 UserManagementService 护栏，跳过项记入报告）。
/// </summary>
public class DataClearService : IDataClearService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IUserManagementService _userManagementService;
    private readonly ILogger<DataClearService> _logger;

    public DataClearService(
        AppDbContext context,
        IMemoryCache cache,
        IUserManagementService userManagementService,
        ILogger<DataClearService> logger)
    {
        _context = context;
        _cache = cache;
        _userManagementService = userManagementService;
        _logger = logger;
    }

    // ========== 预览 ==========

    public async Task<DataClearPreview> PreviewAsync(DataClearRequest request, CancellationToken ct = default)
    {
        var plan = BuildPlan(request);
        var analysis = await AnalyzeAsync(plan, ct);

        var preview = new DataClearPreview
        {
            Mode = plan.Mode,
            Group = plan.Group,
            EntityKey = plan.EntityKey,
            Title = plan.Title,
            Blocks = analysis.Blocks,
            Cascades = BuildCascadeInfos(analysis, plan),
            RelatedAccountCount = plan.IncludeEmployeeAccounts ? await CountRelatedAccountsAsync(ct) : 0,
        };

        foreach (var key in plan.TargetKeys)
        {
            var def = DataExchangeRegistry.Registry[key];
            var count = await CountAllAsync(def.Type, ct);
            preview.Tables.Add(new DataClearTablePreview
            {
                EntityKey = key,
                DisplayName = def.DisplayName,
                ClearGroup = DataClearPolicy.GetGroup(key),
                RowCount = count,
            });
            preview.TotalRows += count;
        }

        if (plan.ClearReadModels)
        {
            preview.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(OrderListSummary),
                DisplayName = "读模型-订单列表汇总",
                RowCount = await _context.OrderListSummaries.AsNoTracking().LongCountAsync(ct),
            });
            preview.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(WorkOrderListSummary),
                DisplayName = "读模型-工单用料计划总览",
                RowCount = await _context.WorkOrderListSummaries.AsNoTracking().LongCountAsync(ct),
            });
            preview.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(WorkOrderExecutionSummary),
                DisplayName = "读模型-工单执行状况汇总",
                RowCount = await _context.WorkOrderExecutionSummaries.AsNoTracking().LongCountAsync(ct),
            });
        }

        if (preview.Blocks.Count > 0)
            preview.Message = $"存在 {preview.Blocks.Count} 项阻塞，无法执行清空";

        return preview;
    }

    // ========== 执行清空 ==========

    public async Task<DataClearResult> ClearAsync(DataClearRequest request, CancellationToken ct = default)
    {
        var plan = BuildPlan(request);
        var analysis = await AnalyzeAsync(plan, ct);
        if (analysis.Blocks.Count > 0)
        {
            var detail = string.Join("；", analysis.Blocks.Select(b => b.Message));
            throw new BusinessException($"存在阻塞项，无法执行清空：{detail}");
        }

        var result = new DataClearResult
        {
            Mode = plan.Mode,
            Group = plan.Group,
            EntityKey = plan.EntityKey,
            Title = plan.Title,
        };

        await using var tx = await _context.Database.BeginTransactionAsync(ct);

        // 1) 员工登录账号联动（用户名=工号；复用 UserManagementService 护栏，跳过项记入报告）
        if (plan.IncludeEmployeeAccounts)
        {
            var (deleted, skipped) = await DeleteEmployeeAccountsAsync(ct);
            result.AccountsDeleted = deleted;
            result.SkippedAccounts = skipped;
        }

        // 2) 级联附带子表（非注册表：附件/定尺工单；先子后父）
        foreach (var (clrType, display, _) in analysis.CascadeTables)
        {
            var n = await DeleteAllAsync(clrType, ct);
            result.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = clrType.Name,
                DisplayName = display,
                RowCount = n,
            });
        }

        // 3) 软引用表：理化检验附件（无 DB 外键）
        if (plan.ClearAllQualityTestAttachments || plan.SingleQualityTestType.HasValue)
        {
            var n = await DeleteQualityTestAttachmentsAsync(
                plan.ClearAllQualityTestAttachments ? null : plan.SingleQualityTestType, ct);
            if (n > 0)
            {
                result.Cascades.Add(new DataClearCascadeInfo
                {
                    TableName = nameof(QualityTestAttachment),
                    DisplayName = DataClearPolicy.QualityTestAttachmentDisplayName,
                    RowCount = n,
                });
            }
        }

        // 4) 软引用表：通知消息（仅档4 / 一键删除）
        if (plan.ClearNotifications)
        {
            var n = await DeleteAllAsync(typeof(Notification), ct);
            if (n > 0)
            {
                result.Cascades.Add(new DataClearCascadeInfo
                {
                    TableName = nameof(Notification),
                    DisplayName = DataClearPolicy.NotificationDisplayName,
                    RowCount = n,
                });
            }
        }

        // 5) 按依赖倒序逐表清空（子先父后）
        foreach (var key in plan.TargetKeys)
        {
            var def = DataExchangeRegistry.Registry[key];
            var n = await DeleteAllAsync(def.Type, ct);
            result.Tables.Add(new DataClearTableResult
            {
                EntityKey = key,
                DisplayName = def.DisplayName,
                DeletedCount = n,
            });
        }
        result.TotalDeleted = result.Tables.Sum(t => t.DeletedCount);

        // 6) 读模型（档4 / 一键 / 单表属档4）：业务表清空后清 3 张读模型
        if (plan.ClearReadModels)
        {
            var n1 = await DeleteAllAsync(typeof(OrderListSummary), ct);
            var n2 = await DeleteAllAsync(typeof(WorkOrderListSummary), ct);
            var n3 = await DeleteAllAsync(typeof(WorkOrderExecutionSummary), ct);
            result.ReadModelsDeleted = n1 + n2 + n3;
            result.ReadModelsCleared = true;
            result.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(OrderListSummary),
                DisplayName = "读模型-订单列表汇总",
                RowCount = n1,
            });
            result.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(WorkOrderListSummary),
                DisplayName = "读模型-工单用料计划总览",
                RowCount = n2,
            });
            result.Cascades.Add(new DataClearCascadeInfo
            {
                TableName = nameof(WorkOrderExecutionSummary),
                DisplayName = "读模型-工单执行状况汇总",
                RowCount = n3,
            });
        }

        await tx.CommitAsync(ct);

        // 7) 读模型清空后清内存缓存
        if (plan.ClearReadModels)
        {
            if (_cache is MemoryCache memoryCache)
            {
                memoryCache.Compact(1.0);
                result.CacheCleared = true;
            }
            else
            {
                result.Warnings.Add("内存缓存未清理（缓存实现不支持全量清理）");
            }
        }

        _logger.LogInformation(
            "数据清空完成：{Title}（模式={Mode}），共删除业务表 {Total} 行，账号 {Accounts} 个，跳过账号 {Skipped} 个",
            result.Title, result.Mode, result.TotalDeleted, result.AccountsDeleted, result.SkippedAccounts.Count);

        return result;
    }

    // ========== 计划与解析 ==========

    private sealed class ClearPlan
    {
        public string Mode { get; init; } = string.Empty;
        public string? Group { get; init; }
        public string? EntityKey { get; init; }
        public string Title { get; init; } = string.Empty;
        public List<string> TargetKeys { get; init; } = new();
        public bool ClearReadModels { get; init; }
        public bool ClearNotifications { get; init; }
        public bool ClearAllQualityTestAttachments { get; init; }
        public QualityTestType? SingleQualityTestType { get; init; }
        public bool IncludeEmployeeAccounts => TargetKeys.Contains("Employee");
    }

    private static string? ResolveEntityKey(string key)
    {
        if (DataExchangeRegistry.Registry.ContainsKey(key)) return key;
        return DataExchangeRegistry.Registry.Keys
            .FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
    }

    private ClearPlan BuildPlan(DataClearRequest request)
    {
        if (request == null)
            throw new BusinessException("请指定要清空的档位或数据表");

        // 模式二：单表清空（优先）
        if (!string.IsNullOrWhiteSpace(request.EntityKey))
        {
            var rawKey = request.EntityKey.Trim();
            var key = ResolveEntityKey(rawKey);
            if (key == null)
                throw new BusinessException($"不支持的实体类型: {rawKey}");

            var def = DataExchangeRegistry.Registry[key];
            var group = DataClearPolicy.GetGroup(key);
            if (group == DataClearGroups.None)
                throw new BusinessException($"「{def.DisplayName}」不允许清空");

            QualityTestType? testType = DataClearPolicy.QualityTestAttachmentTypes.TryGetValue(key, out var t) ? t : null;
            return new ClearPlan
            {
                Mode = "Entity",
                Group = group,
                EntityKey = key,
                Title = def.DisplayName,
                TargetKeys = SortDeleteOrder(new List<string> { key }),
                ClearReadModels = group == DataClearGroups.Business,
                ClearNotifications = false,
                SingleQualityTestType = testType,
            };
        }

        // 模式一：分档清空 / 一键删除
        if (!string.IsNullOrWhiteSpace(request.Group))
        {
            var g = request.Group.Trim();

            if (string.Equals(g, DataClearGroups.All, StringComparison.OrdinalIgnoreCase))
            {
                var keys = DataClearGroups.ExecutionTierOrder
                    .SelectMany(DataClearPolicy.GetEntityKeysInGroup)
                    .ToList();
                return new ClearPlan
                {
                    Mode = "All",
                    Group = DataClearGroups.All,
                    Title = DataClearGroups.GetTierName(DataClearGroups.All),
                    TargetKeys = SortDeleteOrder(keys),
                    ClearReadModels = true,
                    ClearNotifications = true,
                    ClearAllQualityTestAttachments = true,
                };
            }

            var tier = DataClearGroups.Tiers.FirstOrDefault(x =>
                string.Equals(x.Key, g, StringComparison.OrdinalIgnoreCase));
            if (tier.Key == null)
                throw new BusinessException($"未知的清空档位: {request.Group}");

            var isBusiness = tier.Key == DataClearGroups.Business;
            return new ClearPlan
            {
                Mode = "Group",
                Group = tier.Key,
                Title = tier.Name,
                TargetKeys = SortDeleteOrder(DataClearPolicy.GetEntityKeysInGroup(tier.Key)),
                ClearReadModels = isBusiness,
                ClearNotifications = isBusiness,
                ClearAllQualityTestAttachments = isBusiness,
            };
        }

        throw new BusinessException("请指定要清空的档位或数据表");
    }

    /// <summary>
    /// 目标表按 EF 模型外键关系拓扑排序：引用方（子）先删、被引用方（父）后删。
    /// 同层按注册顺序（EntityOrder）稳定输出。
    /// </summary>
    private List<string> SortDeleteOrder(List<string> keys)
    {
        if (keys.Count <= 1) return new List<string>(keys);

        var keyByType = new Dictionary<Type, string>();
        foreach (var k in keys)
        {
            var t = DataExchangeRegistry.Registry[k].Type;
            if (!keyByType.ContainsKey(t)) keyByType[t] = k;
        }

        var dependents = keys.ToDictionary(k => k, _ => new List<string>());
        var inDegree = keys.ToDictionary(k => k, _ => 0);
        var allEntityTypes = _context.Model.GetEntityTypes().ToList();

        foreach (var k in keys)
        {
            var et = allEntityTypes.FirstOrDefault(t => t.ClrType == DataExchangeRegistry.Registry[k].Type);
            if (et == null) continue;
            foreach (var fk in et.GetForeignKeys())
            {
                var principalType = fk.PrincipalEntityType.ClrType;
                if (principalType == et.ClrType) continue;
                if (!keyByType.TryGetValue(principalType, out var pk)) continue;
                // k（引用方）必须先于 pk（被引用方）删除
                dependents[k].Add(pk);
                inDegree[pk]++;
            }
        }

        var order = new List<string>(keys.Count);
        var remaining = new List<string>(keys);
        while (remaining.Count > 0)
        {
            var next = remaining.FirstOrDefault(k => inDegree[k] == 0);
            if (next == null)
            {
                // 业务外键不成环；兜底按注册顺序追加
                order.AddRange(remaining);
                break;
            }
            order.Add(next);
            remaining.Remove(next);
            foreach (var p in dependents[next])
                inDegree[p]--;
        }
        return order;
    }

    // ========== 阻塞 / 级联分析 ==========

    private sealed class ClearAnalysis
    {
        public List<DataClearBlock> Blocks { get; } = new();
        public List<(Type ClrType, string DisplayName, long RowCount)> CascadeTables { get; } = new();
        public long QualityTestAttachmentRows { get; set; }
        public long NotificationRows { get; set; }
    }

    private async Task<ClearAnalysis> AnalyzeAsync(ClearPlan plan, CancellationToken ct)
    {
        var analysis = new ClearAnalysis();
        var targetTypes = plan.TargetKeys
            .Select(k => DataExchangeRegistry.Registry[k].Type)
            .ToHashSet();
        var keyByType = new Dictionary<Type, string>();
        foreach (var kv in DataExchangeRegistry.Registry)
            keyByType[kv.Value.Type] = kv.Key;

        var cascadeRowsByType = new Dictionary<Type, long>();
        var seenBlocks = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entityType in _context.Model.GetEntityTypes())
        {
            var refType = entityType.ClrType;
            if (refType == null || targetTypes.Contains(refType)) continue;

            foreach (var fk in entityType.GetForeignKeys())
            {
                var principalType = fk.PrincipalEntityType.ClrType;
                if (!targetTypes.Contains(principalType)) continue;

                var propNames = fk.Properties.Select(p => p.Name).ToArray();
                var required = fk.Properties.All(p => !p.IsNullable);
                var rowCount = await CountReferencingAsync(refType, propNames, required, ct);
                if (rowCount <= 0) continue;

                if (fk.DeleteBehavior == DeleteBehavior.Cascade)
                {
                    // 非注册的级联附带子表（附件/定尺工单）：随父表一并清理
                    cascadeRowsByType[refType] = cascadeRowsByType.GetValueOrDefault(refType) + rowCount;
                    continue;
                }

                // 引用方不在清空范围内且非级联 → 阻塞
                var principalKey = keyByType[principalType];
                var principalName = DataExchangeRegistry.Registry[principalKey].DisplayName;
                var refKey = keyByType.TryGetValue(refType, out var rk) ? rk : refType.Name;
                var refDisplay = keyByType.TryGetValue(refType, out rk)
                    ? DataExchangeRegistry.Registry[rk].DisplayName
                    : refType.Name;
                if (!seenBlocks.Add($"{principalKey}|{refType.Name}")) continue;

                analysis.Blocks.Add(new DataClearBlock
                {
                    EntityKey = principalKey,
                    EntityDisplayName = principalName,
                    ReferencedByEntityKey = refKey,
                    ReferencedByDisplayName = refDisplay,
                    RowCount = rowCount,
                    Message = $"「{principalName}」被「{refDisplay}」引用（{rowCount} 条），请先清空「{refDisplay}」或改用更高档位/一键删除",
                });
            }
        }

        var cascadeDisplayNames = DataClearPolicy.CascadeChildTables
            .ToDictionary(kv => kv.Value.ClrType, kv => kv.Value.DisplayName);
        foreach (var kv in cascadeRowsByType.OrderBy(kv => kv.Key.Name, StringComparer.Ordinal))
        {
            var display = cascadeDisplayNames.TryGetValue(kv.Key, out var dn) ? dn : kv.Key.Name;
            analysis.CascadeTables.Add((kv.Key, display, kv.Value));
        }

        // 软引用表：理化检验附件（无 DB 外键，按 TestType + RecordId 归属）
        if (plan.ClearAllQualityTestAttachments || plan.SingleQualityTestType.HasValue)
        {
            analysis.QualityTestAttachmentRows = await CountQualityTestAttachmentsAsync(
                plan.ClearAllQualityTestAttachments ? null : plan.SingleQualityTestType, ct);
        }

        // 软引用表：通知消息（仅档4 / 一键删除）
        if (plan.ClearNotifications)
            analysis.NotificationRows = await _context.Notifications.AsNoTracking().LongCountAsync(ct);

        return analysis;
    }

    private static List<DataClearCascadeInfo> BuildCascadeInfos(ClearAnalysis analysis, ClearPlan plan)
    {
        var list = new List<DataClearCascadeInfo>();
        foreach (var (clrType, display, rows) in analysis.CascadeTables)
        {
            list.Add(new DataClearCascadeInfo
            {
                TableName = clrType.Name,
                DisplayName = display,
                RowCount = rows,
            });
        }
        if ((plan.ClearAllQualityTestAttachments || plan.SingleQualityTestType.HasValue)
            && analysis.QualityTestAttachmentRows > 0)
        {
            list.Add(new DataClearCascadeInfo
            {
                TableName = nameof(QualityTestAttachment),
                DisplayName = DataClearPolicy.QualityTestAttachmentDisplayName,
                RowCount = analysis.QualityTestAttachmentRows,
            });
        }
        if (plan.ClearNotifications && analysis.NotificationRows > 0)
        {
            list.Add(new DataClearCascadeInfo
            {
                TableName = nameof(Notification),
                DisplayName = DataClearPolicy.NotificationDisplayName,
                RowCount = analysis.NotificationRows,
            });
        }
        return list;
    }

    // ========== 员工登录账号联动 ==========

    private async Task<int> CountRelatedAccountsAsync(CancellationToken ct)
    {
        var codes = await _context.Employees.AsNoTracking().Select(e => e.Code).ToListAsync(ct);
        var codeSet = codes.Where(c => !string.IsNullOrWhiteSpace(c)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (codeSet.Count == 0) return 0;

        var usernames = await _context.Users.AsNoTracking().Select(u => u.UserName).ToListAsync(ct);
        return usernames.Count(u => !string.IsNullOrWhiteSpace(u) && codeSet.Contains(u!));
    }

    private async Task<(int Deleted, List<string> Skipped)> DeleteEmployeeAccountsAsync(CancellationToken ct)
    {
        var skipped = new List<string>();
        var codes = await _context.Employees.AsNoTracking().Select(e => e.Code).ToListAsync(ct);
        var codeSet = codes.Where(c => !string.IsNullOrWhiteSpace(c)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (codeSet.Count == 0) return (0, skipped);

        var users = await _context.Users.AsNoTracking()
            .Select(u => new { u.Id, u.UserName })
            .ToListAsync(ct);
        var matched = users
            .Where(u => !string.IsNullOrWhiteSpace(u.UserName) && codeSet.Contains(u.UserName!))
            .ToList();

        var deleted = 0;
        foreach (var u in matched)
        {
            try
            {
                var res = await _userManagementService.DeleteAsync(u.Id);
                if (res.Success)
                {
                    deleted++;
                }
                else
                {
                    skipped.Add($"账号「{u.UserName}」未删除：{res.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "清空员工时同步删除登录账号失败：{UserName}", u.UserName);
                skipped.Add($"账号「{u.UserName}」未删除：{ex.Message}");
            }
        }
        return (deleted, skipped);
    }

    // ========== 软引用表（理化检验附件） ==========

    private async Task<long> CountQualityTestAttachmentsAsync(QualityTestType? testType, CancellationToken ct)
    {
        var q = _context.QualityTestAttachments.AsNoTracking();
        if (testType.HasValue) q = q.Where(a => a.TestType == testType.Value);
        return await q.LongCountAsync(ct);
    }

    private async Task<long> DeleteQualityTestAttachmentsAsync(QualityTestType? testType, CancellationToken ct)
    {
        IQueryable<QualityTestAttachment> q = _context.QualityTestAttachments;
        if (testType.HasValue) q = q.Where(a => a.TestType == testType.Value);

        if (_context.Database.IsRelational())
            return await q.ExecuteDeleteAsync(ct);

        var rows = await q.ToListAsync(ct);
        _context.QualityTestAttachments.RemoveRange(rows);
        await _context.SaveChangesAsync(ct);
        return rows.Count;
    }

    // ========== 泛型计数 / 删除（按运行时实体类型反射调用） ==========

    private static readonly MethodInfo CountAllMethod =
        typeof(DataClearService).GetMethod(nameof(CountAllGenericAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo CountReferencingMethod =
        typeof(DataClearService).GetMethod(nameof(CountReferencingGenericAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo DeleteAllMethod =
        typeof(DataClearService).GetMethod(nameof(DeleteAllGenericAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private Task<long> CountAllAsync(Type clrType, CancellationToken ct)
        => (Task<long>)CountAllMethod.MakeGenericMethod(clrType).Invoke(this, new object[] { ct })!;

    private Task<long> CountReferencingAsync(Type clrType, string[] propertyNames, bool required, CancellationToken ct)
    {
        if (required) return CountAllAsync(clrType, ct);
        return (Task<long>)CountReferencingMethod
            .MakeGenericMethod(clrType)
            .Invoke(this, new object[] { propertyNames, ct })!;
    }

    private Task<long> DeleteAllAsync(Type clrType, CancellationToken ct)
        => (Task<long>)DeleteAllMethod.MakeGenericMethod(clrType).Invoke(this, new object[] { ct })!;

    private async Task<long> CountAllGenericAsync<T>(CancellationToken ct) where T : class
        => await _context.Set<T>().LongCountAsync(ct);

    /// <summary>统计引用行数：可空外键按「外键列非空」计数；必填外键直接取全表行数</summary>
    private async Task<long> CountReferencingGenericAsync<T>(string[] propertyNames, CancellationToken ct) where T : class
    {
        IQueryable<T> q = _context.Set<T>();
        var clrProps = propertyNames.Where(n => typeof(T).GetProperty(n) != null).ToArray();
        if (clrProps.Length == 0) return await q.LongCountAsync(ct);

        var param = Expression.Parameter(typeof(T), "x");
        Expression? body = null;
        foreach (var name in clrProps)
        {
            var notNull = Expression.NotEqual(Expression.Property(param, name), Expression.Constant(null));
            body = body == null ? notNull : Expression.AndAlso(body, notNull);
        }
        q = q.Where(Expression.Lambda<Func<T, bool>>(body!, param));
        return await q.LongCountAsync(ct);
    }

    private async Task<long> DeleteAllGenericAsync<T>(CancellationToken ct) where T : class
    {
        var set = _context.Set<T>();
        if (_context.Database.IsRelational())
            return await set.ExecuteDeleteAsync(ct);

        // 非关系型（EF InMemory 测试）：回退逐行删除
        var rows = await set.ToListAsync(ct);
        set.RemoveRange(rows);
        await _context.SaveChangesAsync(ct);
        return rows.Count;
    }
}
