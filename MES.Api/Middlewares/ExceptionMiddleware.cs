using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MES.Core.Models;
using MES.Core.Exceptions;

namespace MES.Api.Middlewares;

/// <summary>
/// 全局异常处理中间件
/// </summary>
public class ExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionMiddleware> _logger;

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (BusinessException ex)
        {
            await HandleBusinessExceptionAsync(context, ex);
        }
        catch (UnauthorizedAccessException)
        {
            await HandleUnauthorizedExceptionAsync(context);
        }
        catch (Exception ex)
        {
            await HandleSystemExceptionAsync(context, ex);
        }
    }

    private async Task HandleBusinessExceptionAsync(HttpContext context, BusinessException ex)
    {
        context.Response.StatusCode = ex.Code;
        context.Response.ContentType = "application/json";

        var response = new ApiResponse<object>
        {
            Success = false,
            Code = ex.Code,
            Message = ex.Message
        };

        var result = JsonSerializer.Serialize(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        await context.Response.WriteAsync(result);
    }

    private async Task HandleUnauthorizedExceptionAsync(HttpContext context)
    {
        context.Response.StatusCode = 401;
        context.Response.ContentType = "application/json";

        var response = new ApiResponse<object>
        {
            Success = false,
            Code = 401,
            Message = "未授权访问"
        };

        var result = JsonSerializer.Serialize(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        await context.Response.WriteAsync(result);
    }

    private async Task HandleSystemExceptionAsync(HttpContext context, Exception ex)
    {
        _logger.LogError(ex, "系统异常: {Message}", ex.Message);

        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";

        // 前端只展示中文可读提示；完整堆栈已由上方 _logger.LogError 落盘
        var message = BuildChineseMessage(ex);

#if DEBUG
        // 调试环境追加最内层异常详情，便于定位（中文提示在前，技术细节在后）；
        // 截断过长详情（如 QuestPDF 整棵布局调试树），避免响应体与前端提示被超长文本撑爆
        var inner = ex;
        while (inner.InnerException != null)
            inner = inner.InnerException;
        const int maxDebugDetailLength = 500;
        var debugDetail = $"{inner.GetType().Name} - {inner.Message}";
        if (debugDetail.Length > maxDebugDetailLength)
            debugDetail = debugDetail.Substring(0, maxDebugDetailLength) + "…";
        message = $"{message}（技术细节：{debugDetail}）";
#endif

        var response = new ApiResponse<object>
        {
            Success = false,
            Code = 500,
            Message = message
        };

        var result = JsonSerializer.Serialize(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        await context.Response.WriteAsync(result);
    }

    /// <summary>
    /// 把技术异常翻译为中文可读提示（前端 Snackbar / 错误条直接展示这句）。
    /// 完整异常对象由调用方写入日志，此处不再透出英文原文。
    /// </summary>
    private static string BuildChineseMessage(Exception ex)
    {
        var dbUpdate = FindException<DbUpdateException>(ex);
        if (dbUpdate != null)
        {
            var sqlEx = FindException<SqlException>(dbUpdate);
            return sqlEx != null
                ? TranslateSqlError(sqlEx)
                : "数据保存失败：请检查输入内容是否符合要求后重试。";
        }

        if (FindException<TimeoutException>(ex) != null || FindException<TaskCanceledException>(ex) != null)
            return "操作超时：系统处理时间过长，请稍后重试。";

        return "系统内部错误，请稍后重试。";
    }

    /// <summary>按 SQL Server 错误号给出中文提示（错误号含义见 Microsoft 文档）。</summary>
    private static string TranslateSqlError(SqlException ex) => ex.Number switch
    {
        547 => "操作失败：该数据正被其它业务记录引用，无法删除或修改。请先处理相关联的记录后重试。"
               + ExtractConstraintHint(ex.Message),
        2601 or 2627 => "保存失败：已存在相同的记录，请检查唯一字段（如编号）后重试。",
        515 => "保存失败：存在必填字段为空，请补全后重试。",
        8152 or 2628 => "保存失败：输入内容超出字段允许的最大长度，请缩短后重试。",
        8114 or 245 => "保存失败：字段格式不正确，请检查输入内容。",
        -2 => "操作超时：数据库响应时间过长，请稍后重试。",
        _ => $"保存失败：数据写入数据库时出错（错误代码 {ex.Number}），请检查输入内容后重试。"
    };

    /// <summary>从 SQL 报错文本提取约束名，便于用户/运维定位（标识符按原样保留）。</summary>
    private static string ExtractConstraintHint(string sqlMessage)
    {
        var match = Regex.Match(sqlMessage, @"\b(?:FK|UQ|UK|IX|CK)_[A-Za-z0-9_]+\b");
        return match.Success ? $"（关联约束：{match.Value}）" : string.Empty;
    }

    /// <summary>沿 InnerException 链查找指定类型的异常。</summary>
    private static T? FindException<T>(Exception? ex) where T : Exception
    {
        while (ex != null)
        {
            if (ex is T target) return target;
            ex = ex.InnerException;
        }
        return null;
    }
}