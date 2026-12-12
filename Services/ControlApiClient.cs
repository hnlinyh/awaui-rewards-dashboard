using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace RewardsApp;

/// <summary>Control API 的强类型 HTTP 客户端（Token 鉴权，camelCase JSON，源生成反序列化）。</summary>
public sealed class ControlApiClient : IDisposable
{
    readonly HttpClient _http;

    public ControlApiClient(string baseUrl, string? token)
    {
        BaseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl + "/"), Timeout = TimeSpan.FromSeconds(30) };
        if (!string.IsNullOrEmpty(token))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("X-API-Key", token);
        }
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public string BaseUrl { get; }

    internal HttpClient Http => _http;

    /// <summary>最近一次 GET /config 返回的 ETag（用于 PATCH 的 If-Match）。</summary>
    public string? LastConfigEtag { get; private set; }

    async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> ti, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(path, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new ControlApiException((int)resp.StatusCode, body);
        return JsonSerializer.Deserialize(body, ti) ?? throw new ControlApiException(0, "empty response");
    }

    async Task<string> SendAsync(string method, string path, JsonNode? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null)
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new ControlApiException((int)resp.StatusCode, text);
        return text;
    }

    public Task<RootInfoDto> GetRootAsync(CancellationToken ct = default) => GetAsync("", AppJson.Default.RootInfoDto, ct);
    public Task<HealthDto> GetHealthAsync(CancellationToken ct = default) => GetAsync("health", AppJson.Default.HealthDto, ct);
    public Task<StatusDto> GetStatusAsync(CancellationToken ct = default) => GetAsync("status", AppJson.Default.StatusDto, ct);
    public Task<PointsDto> GetPointsAsync(CancellationToken ct = default) => GetAsync("points", AppJson.Default.PointsDto, ct);
    public Task<AccountsResponseDto> GetAccountsAsync(CancellationToken ct = default) => GetAsync("accounts", AppJson.Default.AccountsResponseDto, ct);
    public Task<HistoryResponseDto> GetHistoryAsync(int limit = 20, CancellationToken ct = default) => GetAsync($"history?limit={limit}", AppJson.Default.HistoryResponseDto, ct);
    public Task<SessionsResponseDto> GetSessionsAsync(CancellationToken ct = default) => GetAsync("sessions", AppJson.Default.SessionsResponseDto, ct);
    public Task<DiagnosticsResponseDto> GetDiagnosticsAsync(CancellationToken ct = default) => GetAsync("diagnostics", AppJson.Default.DiagnosticsResponseDto, ct);
    public Task<ErrorsResponseDto> GetErrorsAsync(int limit = 100, bool warnings = true, CancellationToken ct = default)
        => GetAsync($"errors?limit={limit}&warnings={(warnings ? "true" : "false")}", AppJson.Default.ErrorsResponseDto, ct);

    public Task<LogsResponseDto> GetLogsAsync(int limit = 300, long? afterId = null, string? level = null, CancellationToken ct = default)
    {
        var q = $"logs?limit={limit}";
        if (afterId is { } a) q += $"&afterId={a}";
        if (!string.IsNullOrEmpty(level) && level != "all") q += $"&level={level}";
        return GetAsync(q, AppJson.Default.LogsResponseDto, ct);
    }

    public async Task<JsonNode?> GetConfigAsync(CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync("config", ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new ControlApiException((int)resp.StatusCode, text);
        LastConfigEtag = resp.Headers.ETag?.ToString();
        return JsonNode.Parse(text);
    }

    public async Task<JsonNode?> GetPlanAsync(CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync("plan", ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new ControlApiException((int)resp.StatusCode, text);
        return JsonNode.Parse(text);
    }

    /// <summary>取一个文件的原始字节（诊断快照的截图 / 错误 / 元数据 / HTML）；文件不存在返回 null，其他失败抛异常。</summary>
    public async Task<byte[]?> GetFileBytesAsync(string path, CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(path, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        var body = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new ControlApiException((int)resp.StatusCode, Encoding.UTF8.GetString(body));
        return body;
    }

    public async Task<(bool ok, string body)> PatchConfigAsync(JsonObject patch, string? etag, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Patch, "config")
        { Content = new StringContent(patch.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-Match", etag);
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        return (resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public Task<string> StartAsync(JsonObject? body = null, CancellationToken ct = default) => SendAsync("POST", "start", body ?? new JsonObject(), ct);
    public Task<string> StopAsync(JsonObject? body = null, CancellationToken ct = default) => SendAsync("POST", "stop", body ?? new JsonObject(), ct);
    public Task<string> RestartAsync(JsonObject? body = null, CancellationToken ct = default) => SendAsync("POST", "restart", body ?? new JsonObject(), ct);
    public Task<string> ShutdownAsync(CancellationToken ct = default) => SendAsync("POST", "shutdown", new JsonObject(), ct);
    public Task<string> RegenerateSessionsAsync(JsonObject? body = null, CancellationToken ct = default) => SendAsync("POST", "sessions/regenerate", body ?? new JsonObject(), ct);
    public Task<string> DeleteSessionAsync(string email, CancellationToken ct = default) => SendAsync("DELETE", "sessions/" + Uri.EscapeDataString(email), null, ct);

    public void Dispose() => _http.Dispose();
}

public sealed class ControlApiException : Exception
{
    public ControlApiException(int status, string body) : base($"HTTP {status}: {Trim(body)}")
    {
        Status = status;
        Body = body;
    }

    public int Status { get; }
    public string Body { get; }

    static string Trim(string s) => s.Length <= 300 ? s : s.Substring(0, 300) + "…";
}
