// 文件路径: MES.Blazor/Services/AuthHttpClient.cs
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MES.Core.Models;
using MES.Core.DTOs.Auth;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 带认证功能的 HTTP 客户端，支持 401 自动刷新 Token
/// </summary>
public class AuthHttpClient
{
    private readonly HttpClient _http;
    private readonly ILocalStorageService _localStorage;
    private readonly NavigationManager _navigation;
    private readonly AuthenticationStateProvider? _authStateProvider;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public AuthHttpClient(HttpClient http, ILocalStorageService localStorage, NavigationManager navigation, AuthenticationStateProvider? authStateProvider = null)
    {
        _http = http;
        _localStorage = localStorage;
        _navigation = navigation;
        _authStateProvider = authStateProvider;
    }

    /// <summary>
    /// 添加认证 Token 到请求头
    /// </summary>
    private async Task AddAuthHeaderAsync()
    {
        var token = await _localStorage.GetItemAsync<string>("authToken");
        if (!string.IsNullOrEmpty(token))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    /// <summary>
    /// 尝试刷新 Token，返回 true 表示刷新成功
    /// </summary>
    private async Task<bool> TryRefreshTokenAsync()
    {
        var refreshToken = await _localStorage.GetItemAsync<string>("refreshToken");
        if (string.IsNullOrEmpty(refreshToken))
            return false;

        // 清除旧的 Authorization header，避免干扰刷新请求
        _http.DefaultRequestHeaders.Authorization = null;

        try
        {
            var response = await _http.PostAsJsonAsync(ApiEndpoints.AuthRefreshToken, new { refreshToken });
            if (!response.IsSuccessStatusCode)
                return false;

            var json = await response.Content.ReadAsStringAsync();
            var authResponse = JsonSerializer.Deserialize<ApiResponse<LoginResponse>>(json, JsonOptions);
            if (authResponse?.Success != true || authResponse.Data == null)
                return false;

            // 存储新的 Token 和 RefreshToken
            await _localStorage.SetItemAsync("authToken", authResponse.Data.Token);
            await _localStorage.SetItemAsync("refreshToken", authResponse.Data.RefreshToken);
            await _localStorage.SetItemAsync("userEmail", authResponse.Data.Email);
            await _localStorage.SetItemAsync("userName", authResponse.Data.UserName);
            await _localStorage.SetItemAsync("userFullName", authResponse.Data.FullName);
            await _localStorage.SetItemAsync("userRoles", authResponse.Data.Roles);

            // 更新当前请求的 Authorization header
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authResponse.Data.Token);

            // 新 token 里可能带最新角色/unit_routes（单位授权在刷新令牌时重签），
            // 必须同步通知认证状态，否则内存 ClaimsPrincipal 还是旧 token 的，菜单要 F5 才变。
            if (_authStateProvider is CustomAuthStateProvider custom)
                custom.MarkUserAsLoggedIn(authResponse.Data.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 清除认证信息并跳转到登录页
    /// </summary>
    private async Task ClearAuthAndRedirectAsync()
    {
        await _localStorage.RemoveItemAsync("authToken");
        await _localStorage.RemoveItemAsync("refreshToken");
        await _localStorage.RemoveItemAsync("userEmail");
        await _localStorage.RemoveItemAsync("userName");
        await _localStorage.RemoveItemAsync("userFullName");
        await _localStorage.RemoveItemAsync("userRoles");
        _http.DefaultRequestHeaders.Authorization = null;
        _navigation.NavigateTo("/login", true);
    }

    /// <summary>
    /// 执行请求并在 401 时自动刷新 Token 重试
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRefreshAsync(Func<Task<HttpResponseMessage>> sendFunc)
    {
        await AddAuthHeaderAsync();
        var response = await sendFunc();

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            var refreshed = await TryRefreshTokenAsync();
            if (refreshed)
            {
                response = await sendFunc();
            }
            else
            {
                await ClearAuthAndRedirectAsync();
            }
        }

        return response;
    }

    /// <summary>
    /// 执行请求，反序列化响应，并在 401 时自动刷新 Token 重试
    /// </summary>
    private async Task<T?> SendAndDeserializeAsync<T>(Func<Task<HttpResponseMessage>> sendFunc)
    {
        var response = await SendWithRefreshAsync(sendFunc);
        return await DeserializeResponseAsync<T>(response);
    }

    /// <summary>
    /// 反序列化响应内容
    /// </summary>
    private static async Task<T?> DeserializeResponseAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(json))
            return default;

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            if (response.IsSuccessStatusCode)
                throw;
            return default;
        }
    }

    /// <summary>
    /// GET 请求并反序列化为 T
    /// </summary>
    public Task<T?> GetFromJsonAsync<T>(string url)
        => SendAndDeserializeAsync<T>(() => _http.GetAsync(url));

    /// <summary>
    /// POST 请求
    /// </summary>
    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string url, T data)
        => SendWithRefreshAsync(() => _http.PostAsJsonAsync(url, data));

    /// <summary>
    /// POST 请求并反序列化响应
    /// </summary>
    public Task<TResponse?> PostAsJsonAsync<TRequest, TResponse>(string url, TRequest data)
        => SendAndDeserializeAsync<TResponse>(() => _http.PostAsJsonAsync(url, data));

    /// <summary>
    /// POST 请求并反序列化响应（长耗时操作专用：独立 HttpClient，超时 300 秒，不受全局 60 秒限制）
    /// </summary>
    public async Task<TResponse?> PostAsJsonWithLongTimeoutAsync<TRequest, TResponse>(
        string url, TRequest data, int timeoutSeconds = 300)
    {
        await AddAuthHeaderAsync();
        using var longHttp = new HttpClient
        {
            BaseAddress = _http.BaseAddress,
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
        if (_http.DefaultRequestHeaders.Authorization != null)
            longHttp.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;

        var response = await longHttp.PostAsJsonAsync(url, data);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            var refreshed = await TryRefreshTokenAsync();
            if (refreshed)
            {
                longHttp.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;
                response = await longHttp.PostAsJsonAsync(url, data);
            }
            else
            {
                await ClearAuthAndRedirectAsync();
            }
        }

        return await DeserializeResponseAsync<TResponse>(response);
    }

    /// <summary>
    /// PUT 请求
    /// </summary>
    public Task<HttpResponseMessage> PutAsJsonAsync<T>(string url, T data)
        => SendWithRefreshAsync(() => _http.PutAsJsonAsync(url, data));

    /// <summary>
    /// PUT 请求并反序列化响应
    /// </summary>
    public Task<TResponse?> PutAsJsonAsync<TRequest, TResponse>(string url, TRequest data)
        => SendAndDeserializeAsync<TResponse>(() => _http.PutAsJsonAsync(url, data));

    /// <summary>
    /// DELETE 请求并反序列化响应
    /// </summary>
    public Task<T?> DeleteFromJsonAsync<T>(string url)
        => SendAndDeserializeAsync<T>(() => _http.DeleteAsync(url));

    /// <summary>
    /// GET 请求并返回字节数组
    /// </summary>
    public async Task<byte[]> GetByteArrayAsync(string url)
    {
        var response = await SendWithRefreshAsync(() => _http.GetAsync(url));
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            var trimmed = errorBody?.Length > 200 ? errorBody[..200] + "..." : errorBody;
            throw new HttpRequestException($"服务器错误 ({(int)response.StatusCode}): {trimmed}");
        }
        return await response.Content.ReadAsByteArrayAsync();
    }

    /// <summary>
    /// POST multipart/form-data 请求并反序列化响应
    /// </summary>
    public Task<TResponse?> PostMultipartAsync<TResponse>(string url, MultipartFormDataContent content)
        => SendAndDeserializeAsync<TResponse>(() => _http.PostAsync(url, content));
}