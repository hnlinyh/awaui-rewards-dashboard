using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RewardsApp;

/// <summary>最简 SSE 客户端：读取 Control API 的 /events，按 event/data 帧回调，断线自动重连并携带 Last-Event-ID。</summary>
public sealed class SseClient : IDisposable
{
    readonly string _baseUrl;
    readonly string? _token;
    readonly HttpClient _http;
    CancellationTokenSource? _cts;
    Task? _loop;
    string? _lastId;

    public SseClient(string baseUrl, string? token)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _token = token;
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>(eventName, data)</summary>
    public event Action<string, string>? Event;
    public event Action<bool>? ConnectionChanged;

    public void Start(int replay = 100)
    {
        if (_loop is not null) return;
        _cts = new CancellationTokenSource();
        _loop = RunAsync(replay, _cts.Token);
    }

    async Task RunAsync(int replay, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/events?replay={replay}");
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                if (!string.IsNullOrEmpty(_token))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                    req.Headers.TryAddWithoutValidation("X-API-Key", _token);
                }
                if (!string.IsNullOrEmpty(_lastId))
                    req.Headers.TryAddWithoutValidation("Last-Event-ID", _lastId);

                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                ConnectionChanged?.Invoke(true);

                using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var reader = new System.IO.StreamReader(stream, Encoding.UTF8);
                string? evt = null;
                var data = new StringBuilder();
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null) break;
                    if (line.Length == 0)
                    {
                        if (evt is not null || data.Length > 0)
                            Event?.Invoke(evt ?? "message", data.ToString());
                        evt = null;
                        data.Clear();
                        continue;
                    }
                    if (line[0] == ':') continue; // heartbeat
                    if (line.StartsWith("event:", StringComparison.Ordinal)) evt = line.Substring(6).Trim();
                    else if (line.StartsWith("data:", StringComparison.Ordinal))
                    {
                        if (data.Length > 0) data.Append('\n');
                        data.Append(line.Substring(5).TrimStart());
                    }
                    else if (line.StartsWith("id:", StringComparison.Ordinal)) _lastId = line.Substring(3).Trim();
                }
            }
            catch (OperationCanceledException) { break; }
            catch { /* fall through to reconnect */ }

            ConnectionChanged?.Invoke(false);
            try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch { break; }
        }
        ConnectionChanged?.Invoke(false);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _loop?.Wait(TimeSpan.FromSeconds(1)); } catch { }
        _http.Dispose();
        _cts?.Dispose();
    }
}
