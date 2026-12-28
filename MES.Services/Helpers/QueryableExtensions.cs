using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Models;

namespace MES.Services.Helpers;

/// <summary>
/// IQueryable 通用扩展方法 — 排序与筛选
/// </summary>
public static class QueryableExtensions
{
    /// <summary>
    /// 通用排序：按属性名反射排序，替代手写 switch。
    /// 属性不存在时兜底按 CreatedTime 降序。
    /// </summary>
    public static IQueryable<T> ApplySort<T>(this IQueryable<T> query, string sortBy, bool isDescending)
    {
        if (string.IsNullOrWhiteSpace(sortBy))
            sortBy = "CreatedTime";

        var type = typeof(T);
        var prop = type.GetProperty(sortBy, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
        if (prop == null)
            sortBy = "CreatedTime";

        // 重新获取属性（兜底后）
        if (prop == null)
            prop = type.GetProperty(sortBy, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
        if (prop == null)
            return query;

        var param = Expression.Parameter(type, "e");
        var member = Expression.Property(param, prop);
        var lambda = Expression.Lambda(member, param);

        var methodName = isDescending ? "OrderByDescending" : "OrderBy";
        var resultExpr = Expression.Call(
            typeof(Queryable), methodName,
            [type, prop.PropertyType],
            query.Expression, Expression.Quote(lambda));

        return query.Provider.CreateQuery<T>(resultExpr);
    }

    /// <summary>
    /// 通用筛选：按 FilterDescriptor 列表构建 WHERE 条件（AND 关系）。
    /// 保留 Keyword 模糊搜索的 OR 链不变，本方法仅处理精确筛选。
    /// </summary>
    public static IQueryable<T> ApplyFilters<T>(this IQueryable<T> query, List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0)
            return query;

        var type = typeof(T);
        var param = Expression.Parameter(type, "e");
        Expression? combined = null;

        foreach (var filter in filters)
        {
            if (string.IsNullOrWhiteSpace(filter.Field))
                continue;

            var prop = type.GetProperty(filter.Field, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
            if (prop == null)
                continue;

            var member = Expression.Property(param, prop);
            var propType = prop.PropertyType;
            var underlyingType = Nullable.GetUnderlyingType(propType) ?? propType;

            Expression? condition = filter.Operator.ToLowerInvariant() switch
            {
                "contains" => BuildStringContains(member, filter.Value),
                "equals" => BuildEquals(member, filter.Value, underlyingType, propType),
                "startswith" => BuildStartsWith(member, filter.Value),
                "gt" => BuildComparison(member, filter.Value, underlyingType, propType, Expression.GreaterThan),
                "gte" => BuildComparison(member, filter.Value, underlyingType, propType, Expression.GreaterThanOrEqual),
                "lt" => BuildComparison(member, filter.Value, underlyingType, propType, Expression.LessThan),
                "lte" => BuildComparison(member, filter.Value, underlyingType, propType, Expression.LessThanOrEqual),
                "range" => BuildRange(member, filter.From, filter.To, underlyingType, propType),
                "in" => BuildIn(member, filter.Values, underlyingType),
                "isnull" => null, // 仅查空值，由 IncludeNull 配合 BuildIncludeNull 生成 IS NULL
                _ => null
            };

            // 包含空值：追加 OR field IS NULL
            if (filter.IncludeNull)
                condition = BuildIncludeNull(member, propType, condition);

            if (condition != null)
                combined = combined == null ? condition : Expression.AndAlso(combined, condition);
        }

        if (combined == null)
            return query;

        var lambda = Expression.Lambda<Func<T, bool>>(combined, param);
        return query.Where(lambda);
    }

    /// <summary>
    /// 生产模式类字段筛选：把指定字段（如 ProcessName / EndProcessName）的选中值展开为等价写法集合
    /// （英文 Key / 配置显示名 / 规范中文 / 历史显示名别名）后走通用 ApplyFilters，
    /// 兼容存量记录里 Key 与配置显示名混存导致的「选了却筛不出」。
    /// </summary>
    public static IQueryable<T> ApplyFiltersWithProcessMode<T>(
        this IQueryable<T> query,
        List<FilterDescriptor>? filters,
        params string[] processFields)
    {
        if (filters == null || filters.Count == 0)
            return query;
        if (processFields == null || processFields.Length == 0)
            return query.ApplyFilters(filters);

        var expanded = new List<FilterDescriptor>(filters.Count);
        foreach (var filter in filters)
        {
            if (filter == null) continue;

            var isProcessField = processFields.Any(f =>
                string.Equals(f, filter.Field, StringComparison.OrdinalIgnoreCase));
            if (!isProcessField)
            {
                expanded.Add(filter);
                continue;
            }

            var op = (filter.Operator ?? string.Empty).ToLowerInvariant();
            if (op == "in" || op == "equals")
            {
                IEnumerable<string> source = op == "in"
                    ? (filter.Values ?? new List<string>())
                    : (filter.Value != null ? new[] { filter.Value } : Array.Empty<string>());
                var union = new List<string>();
                foreach (var v in source)
                {
                    foreach (var eq in ProcessKeys.GetEquivalentNames(v))
                    {
                        if (!union.Contains(eq, StringComparer.OrdinalIgnoreCase))
                            union.Add(eq);
                    }
                }
                if (union.Count > 0)
                {
                    expanded.Add(new FilterDescriptor
                    {
                        Field = filter.Field,
                        Operator = "in",
                        Values = union,
                        IncludeNull = filter.IncludeNull
                    });
                }
                continue;
            }
            expanded.Add(filter);
        }

        return query.ApplyFilters(expanded);
    }

    /// <summary>
    /// 多值字段筛选（存储为分隔符拼接串，如英文逗号/「、」）：按分隔符分量匹配（多个选中值为 OR）。
    /// 用于列头 ExcelFilter 的多值字段——通用 <see cref="ApplyFilters{T}"/> 的 in 是整串精确相等，匹配不到组合值。
    /// </summary>
    public static IQueryable<T> ApplyMultiValueInFilter<T>(
        this IQueryable<T> query, string propertyName, IEnumerable<string>? values, string separator = ",")
    {
        var list = (values ?? Enumerable.Empty<string>())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count == 0)
            return query;

        Expression<Func<T, bool>>? pred = null;
        foreach (var raw in list)
        {
            var v = raw;
            var field = propertyName;
            var sep = separator;
            Expression<Func<T, bool>> one = e =>
                EF.Property<string>(e!, field) != null
                && (sep + EF.Property<string>(e!, field) + sep).Contains(sep + v + sep);
            pred = pred == null ? one : OrElse(pred, one);
        }
        return pred == null ? query : query.Where(pred);
    }

    /// <summary>合并两个同参数谓词为 OR（EF 无法翻译 Expression.Invoke，须做参数替换）。</summary>
    private static Expression<Func<T, bool>> OrElse<T>(
        Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var param = left.Parameters[0];
        var body = Expression.OrElse(
            left.Body,
            new ParameterReplaceVisitor(right.Parameters[0], param).Visit(right.Body));
        return Expression.Lambda<Func<T, bool>>(body, param);
    }

    private sealed class ParameterReplaceVisitor : ExpressionVisitor
    {
        private readonly ParameterExpression _from;
        private readonly ParameterExpression _to;

        public ParameterReplaceVisitor(ParameterExpression from, ParameterExpression to)
        {
            _from = from;
            _to = to;
        }

        protected override Expression VisitParameter(ParameterExpression node)
            => node == _from ? _to : base.VisitParameter(node);
    }

    // ==================== 私有帮助方法 ====================

    private static Expression? BuildStringContains(Expression member, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        // 只有字符串类型才能调用 .Contains()
        if (member.Type != typeof(string))
            return null;
        var containsMethod = typeof(string).GetMethod("Contains", [typeof(string)]);
        if (containsMethod == null)
            return null;
        var constant = Expression.Constant(value);
        return Expression.Call(member, containsMethod, constant);
    }

    private static Expression? BuildEquals(Expression member, string? value, Type underlyingType, Type propType)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        var constant = ConvertToConstant(value, underlyingType, propType);
        if (constant == null)
            return null;
        return Expression.Equal(member, constant);
    }

    private static Expression? BuildStartsWith(Expression member, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        // 只有字符串类型才能调用 .StartsWith()
        if (member.Type != typeof(string))
            return null;
        var startsWithMethod = typeof(string).GetMethod("StartsWith", [typeof(string)]);
        if (startsWithMethod == null)
            return null;
        var constant = Expression.Constant(value);
        return Expression.Call(member, startsWithMethod, constant);
    }

    private static Expression? BuildComparison(
        Expression member, string? value, Type underlyingType, Type propType,
        Func<Expression, Expression, BinaryExpression> comparator)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        var constant = ConvertToConstant(value, underlyingType, propType);
        if (constant == null)
            return null;
        return comparator(member, constant);
    }

    private static Expression? BuildRange(Expression member, object? from, object? to, Type underlyingType, Type propType)
    {
        if (from == null && to == null)
            return null;

        // 数字类型范围
        if (underlyingType == typeof(decimal) || underlyingType == typeof(double)
            || underlyingType == typeof(float) || underlyingType == typeof(int)
            || underlyingType == typeof(long))
        {
            return BuildNumericRange(member, from, to, underlyingType, propType);
        }

        // DateTime 范围（from/to 可能是 string，需解析）
        var dtFrom = TryParseDateTime(from);
        var dtTo = TryParseDateTime(to);
        if (dtFrom == null && dtTo == null)
            return null;

        Expression? condition = null;

        if (dtFrom.HasValue)
        {
            var fromConst = Expression.Constant(dtFrom.Value, propType);
            condition = Expression.GreaterThanOrEqual(member, fromConst);
        }

        if (dtTo.HasValue)
        {
            // 加 1 天使边界包含当日全天：<= endDate → < (endDate + 1 day)
            var toValue = dtTo.Value.AddDays(1);
            var toConst = Expression.Constant(toValue, propType);
            var toCondition = Expression.LessThan(member, toConst);
            condition = condition == null ? toCondition : Expression.AndAlso(condition, toCondition);
        }

        return condition;
    }

    private static DateTime? TryParseDateTime(object? val)
    {
        if (val == null) return null;
        if (val is DateTime dt) return dt;
        if (val is string s && DateTime.TryParse(s, out var parsed)) return parsed;
        return null;
    }

    private static Expression? BuildNumericRange(Expression member, object? from, object? to, Type underlyingType, Type propType)
    {
        Expression? condition = null;

        if (from != null && decimal.TryParse(from.ToString(), out var fromVal))
        {
            var fromConst = ConvertToConstant(fromVal.ToString("G29"), underlyingType, propType);
            if (fromConst != null)
                condition = Expression.GreaterThanOrEqual(member, fromConst);
        }

        if (to != null && decimal.TryParse(to.ToString(), out var toVal))
        {
            var toConst = ConvertToConstant(toVal.ToString("G29"), underlyingType, propType);
            if (toConst != null)
            {
                var toCondition = Expression.LessThanOrEqual(member, toConst);
                condition = condition == null ? toCondition : Expression.AndAlso(condition, toCondition);
            }
        }

        return condition;
    }

    private static Expression? BuildIn(Expression member, List<string>? values, Type underlyingType)
    {
        if (values == null || values.Count == 0)
            return null;

        // 对于枚举类型，解析为枚举值
        if (underlyingType.IsEnum)
        {
            var parsedValues = values
                .Select(v =>
                {
                    try { return Enum.Parse(underlyingType, v); }
                    catch { return null; }
                })
                .Where(v => v != null)
                .ToList();
            if (parsedValues.Count == 0)
                return null;

            var listType = typeof(List<>).MakeGenericType(underlyingType);
            var list = Activator.CreateInstance(listType);
            var addMethod = listType.GetMethod("Add")!;
            foreach (var v in parsedValues)
                addMethod.Invoke(list, [v]);

            var containsMethod = typeof(Enumerable)
                .GetMethods()
                .First(m => m.Name == "Contains" && m.GetParameters().Length == 2)
                .MakeGenericMethod(underlyingType);

            // 可空类型 member（Nullable<Enum>）需先判 HasValue 再取 .Value（避免 InMemory 上 Convert(null) 抛异常，SQL 由 NULL 语义短路）
            if (member.Type != underlyingType)
            {
                var hasValue = Expression.Property(member, "HasValue");
                var valueExpr = Expression.Property(member, "Value");
                var containsCall = Expression.Call(containsMethod, Expression.Constant(list), valueExpr);
                return Expression.AndAlso(hasValue, containsCall);
            }
            return Expression.Call(containsMethod, Expression.Constant(list), member);
        }

        // 布尔类型：解析 "True"/"False" 字符串为 bool 后匹配
        if (underlyingType == typeof(bool))
        {
            var parsedValues = values
                .Select(v => bool.TryParse(v, out var b) ? (bool?)b : null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToList();
            if (parsedValues.Count == 0)
                return null;
            var list = Expression.Constant(parsedValues);
            var containsMethod = typeof(List<bool>).GetMethod("Contains", [typeof(bool)]);
            if (containsMethod == null)
                return null;
            // Nullable<bool> 类型需先判 HasValue 再取 .Value（避免 InMemory 上 null 抛异常）
            if (member.Type != typeof(bool))
            {
                var hasValue = Expression.Property(member, "HasValue");
                var valueExpr = Expression.Property(member, "Value");
                var containsCall = Expression.Call(list, containsMethod, valueExpr);
                return Expression.AndAlso(hasValue, containsCall);
            }
            return Expression.Call(list, containsMethod, member);
        }

        // DateTime 类型（含 Nullable<DateTime>）
        if (underlyingType == typeof(DateTime))
        {
            // 解析筛选值为纯日期（去除时间部分），使 "2026-05-23" 匹配带时间的 DateTime
            var parsedDates = values
                .Select(v => DateTime.TryParse(v, out var dt) ? (DateTime?)dt.Date : null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToList();
            if (parsedDates.Count == 0)
                return null;
            var dateList = Expression.Constant(parsedDates);
            var dateContains = typeof(List<DateTime>).GetMethod("Contains", [typeof(DateTime)]);
            if (dateContains == null)
                return null;
            if (member.Type != typeof(DateTime))
            {
                // Nullable<DateTime>：先判 HasValue 再取 .Value（避免 InMemory 上 null 抛异常）
                var hasValue = Expression.Property(member, "HasValue");
                var valueDate = Expression.Property(Expression.Property(member, "Value"), "Date");
                var dateContainsCall = Expression.Call(dateList, dateContains, valueDate);
                return Expression.AndAlso(hasValue, dateContainsCall);
            }
            // 截取 Date 部分：使带时间的 DateTime 也能被纯日期值匹配
            var dateMember = Expression.Property(member, "Date");
            return Expression.Call(dateList, dateContains, dateMember);
        }

        // 整数类型（如 MaterialPlanStatus=0/1/2/3/4 等状态字段）
        if (underlyingType == typeof(int) || underlyingType == typeof(long)
            || underlyingType == typeof(short) || underlyingType == typeof(byte))
        {
            var parsedValues = values
                .Select(v => long.TryParse(v, out var n) ? (long?)n : null)
                .Where(v => v.HasValue)
                .Select(v => Convert.ChangeType(v!.Value, underlyingType))
                .ToList();
            if (parsedValues.Count == 0)
                return null;
            var listType = typeof(List<>).MakeGenericType(underlyingType);
            var list = Activator.CreateInstance(listType);
            var addMethod = listType.GetMethod("Add")!;
            foreach (var v in parsedValues)
                addMethod.Invoke(list, [v]);
            var containsMethod = typeof(Enumerable)
                .GetMethods()
                .First(m => m.Name == "Contains" && m.GetParameters().Length == 2)
                .MakeGenericMethod(underlyingType);
            // 可空整数（int?/long? 等）需先判 HasValue 再取 .Value（避免 InMemory 上 Convert(null,int) 抛异常，SQL 由 NULL 语义短路）
            if (member.Type != underlyingType)
            {
                var hasValue = Expression.Property(member, "HasValue");
                var valueExpr = Expression.Property(member, "Value");
                var intContainsCall = Expression.Call(containsMethod, Expression.Constant(list), valueExpr);
                return Expression.AndAlso(hasValue, intContainsCall);
            }
            return Expression.Call(containsMethod, Expression.Constant(list), member);
        }

        // decimal 类型（含可空 decimal?）— 按精确值匹配
        if (underlyingType == typeof(decimal))
        {
            var parsedValues = values
                .Select(v => decimal.TryParse(v, out var d) ? (decimal?)d : null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToList();
            if (parsedValues.Count == 0)
                return null;
            var decimalList = Expression.Constant(parsedValues);
            var decimalContains = typeof(List<decimal>).GetMethod("Contains", [typeof(decimal)]);
            if (decimalContains == null)
                return null;
            if (member.Type != typeof(decimal))
            {
                // 可空 decimal?：先判 HasValue 再取 .Value（避免 InMemory 上 Convert(null,decimal) 抛异常）
                var hasValue = Expression.Property(member, "HasValue");
                var valueExpr = Expression.Property(member, "Value");
                var decimalContainsCall = Expression.Call(decimalList, decimalContains, valueExpr);
                return Expression.AndAlso(hasValue, decimalContainsCall);
            }
            return Expression.Call(decimalList, decimalContains, member);
        }

        // DateTimeOffset 类型（含 Nullable<DateTimeOffset>）— 审计时间列（CreatedTime/UpdatedTime）
        // 选项值可为 "yyyy-MM-dd"（按日匹配）或 "yyyy-MM-dd HH:mm"（按分钟匹配），按本地时区解释
        if (underlyingType == typeof(DateTimeOffset))
        {
            Expression? offsetCondition = null;
            var valueMember = member.Type == underlyingType
                ? member
                : Expression.Property(member, "Value");
            foreach (var v in values)
            {
                if (string.IsNullOrWhiteSpace(v) || !DateTime.TryParse(v.Trim(), out var dt)) continue;
                var hasTime = v.Contains(':');
                var offset = TimeZoneInfo.Local.GetUtcOffset(dt);
                var start = new DateTimeOffset(DateTime.SpecifyKind(hasTime ? dt : dt.Date, DateTimeKind.Unspecified), offset);
                var end = hasTime ? start.AddMinutes(1) : start.AddDays(1);
                Expression one = Expression.AndAlso(
                    Expression.GreaterThanOrEqual(valueMember, Expression.Constant(start, underlyingType)),
                    Expression.LessThan(valueMember, Expression.Constant(end, underlyingType)));
                if (member.Type != underlyingType)
                    one = Expression.AndAlso(Expression.Property(member, "HasValue"), one);
                offsetCondition = offsetCondition == null ? one : Expression.OrElse(offsetCondition, one);
            }
            if (offsetCondition != null)
                return offsetCondition;
            return null;
        }

        // 字符串列表
        var stringList = Expression.Constant(values);
        var stringContains = typeof(List<string>).GetMethod("Contains", [typeof(string)]);
        if (stringContains == null)
            return null;
        return Expression.Call(stringList, stringContains, member);
    }

    /// <summary>
    /// 追加 OR field IS NULL 条件（仅在字段可为 null 时有效）
    /// </summary>
    private static Expression? BuildIncludeNull(Expression member, Type propType, Expression? existingCondition)
    {
        // 引用类型（string 等）始终可为 null
        // 值类型需要是 Nullable<T> 才可为 null
        var isNullable = !propType.IsValueType || Nullable.GetUnderlyingType(propType) != null;
        if (!isNullable)
            return existingCondition;

        var nullConst = Expression.Constant(null, propType);
        var nullCheck = Expression.Equal(member, nullConst);

        return existingCondition == null
            ? nullCheck
            : Expression.OrElse(existingCondition, nullCheck);
    }

    /// <summary>
    /// 将字符串值转换为目标类型的 ConstantExpression
    /// </summary>
    private static Expression? ConvertToConstant(string value, Type underlyingType, Type propType)
    {
        try
        {
            if (underlyingType == typeof(string))
                return Expression.Constant(value, propType);

            object parsed;
            if (underlyingType == typeof(int))
                parsed = int.Parse(value);
            else if (underlyingType == typeof(decimal))
                parsed = decimal.Parse(value);
            else if (underlyingType == typeof(double))
                parsed = double.Parse(value);
            else if (underlyingType == typeof(bool))
                parsed = value == "是" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
            else if (underlyingType == typeof(DateTime))
                parsed = DateTime.Parse(value);
            else if (underlyingType.IsEnum)
                parsed = Enum.Parse(underlyingType, value);
            else
                parsed = Convert.ChangeType(value, underlyingType);

            // 用 propType（可能为 Nullable<T>）创建常量，确保与 member 类型匹配
            return Expression.Constant(parsed, propType);
        }
        catch
        {
            return null;
        }
    }
}
