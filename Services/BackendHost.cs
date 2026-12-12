using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RewardsApp;

/// <summary>
/// 托管 Node 后端：优先复用已在 127.0.0.1:3010 运行的实例；否则以子进程方式启动
/// <c>node dist/control-api/server.js</c>，解析 stdout 的 <c>__API_READY__</c> 判定就绪。
/// </summary>
public sealed class BackendHost : IDisposable
{
    readonly ControlApiClient _api;
    Process? _proc;
    readonly StringBuilder _stdout = new();
    readonly object _gate = new();

    public BackendHost(ControlApiClient api) => _api = api;

    /// <summary>off | external | starting | ready | missing | error | stopped</summary>
    public string State { get; private set; } = "off";

    public event Action<string>? StateChanged;
    public event Action<string>? Log;

    void SetState(string s)
    {
        State = s;
        StateChanged?.Invoke(s);
    }

    void Emit(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        Log?.Invoke(line);
    }

    /// <summary>确保后端可用。返回 true 表示可用（外部或已启动）。</summary>
    public async Task<bool> EnsureStartedAsync(CancellationToken ct = default)
    {
        if (await ProbeAsync(ct).ConfigureAwait(false))
        {
            SetState("external");
            Emit("已连接到外部 Control API：" + AppConfig.BaseUrl);
            return true;
        }

        var dir = AppConfig.ResolveBackendDir();
        if (dir is null)
        {
            SetState("missing");
            Emit("未找到后端目录（需要 backend/dist/control-api/server.js）。回退到演示数据。");
            return false;
        }

        var serverJs = Path.Combine(dir, "dist", "control-api", "server.js");
        var psi = new ProcessStartInfo
        {
            FileName = AppConfig.ResolveNodeExe()!,
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
        };
        psi.ArgumentList.Add(serverJs);
        psi.Environment["API_HOST"] = AppConfig.ApiHost;
        psi.Environment["API_PORT"] = AppConfig.ApiPort.ToString();
        psi.Environment["API_TOKEN"] = AppConfig.Token;
        psi.Environment["API_ALLOW_CONFIG_WRITE"] = "true";
        psi.Environment["API_ALLOW_SCHEDULE_WRITE"] = "true";
        psi.Environment["API_ALLOW_CONFIG_REVEAL"] = "true";

        SetState("starting");
        Emit("启动后端：" + psi.FileName + " " + serverJs);
        try
        {
            _proc = Process.Start(psi);
        }
        catch (Exception ex)
        {
            SetState("error");
            Emit("启动后端失败：" + ex.Message);
            return false;
        }
        if (_proc is null) { SetState("error"); return false; }

        _proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            Emit(e.Data);
            if (e.Data.Contains("__API_READY__", StringComparison.Ordinal)) SetState("ready");
        };
        _proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) Emit("[stderr] " + e.Data); };
        _proc.BeginOutputReadLine();
        _proc.BeginErrorReadLine();

        // 等待就绪：优先 sentinel，其次健康轮询。
        for (int i = 0; i < 60; i++)
        {
            if (ct.IsCancellationRequested) break;
            if (_proc.HasExited) break;
            if (State == "ready") return true;
            if (await ProbeAsync(ct).ConfigureAwait(false)) { SetState("ready"); return true; }
            try { await Task.Delay(500, ct).ConfigureAwait(false); } catch { break; }
        }

        if (State != "ready")
        {
            SetState(_proc.HasExited ? "error" : "ready");
            Emit("后端就绪判定结束，状态=" + State);
        }
        return State == "ready";
    }

    async Task<bool> ProbeAsync(CancellationToken ct)
    {
        try
        {
            var h = await _api.GetHealthAsync(ct).ConfigureAwait(false);
            return h.Ok;
        }
        catch { return false; }
    }

    public async Task StopAsync()
    {
        try { await _api.ShutdownAsync().ConfigureAwait(false); } catch { }
        if (_proc is { HasExited: false })
        {
            try
            {
                if (!_proc.WaitForExit(4000)) _proc.Kill(entireProcessTree: true);
            }
            catch { }
        }
        SetState("stopped");
    }

    /// <summary>
    /// 重启由本应用托管的 Node 后端，使 .env（账号凭据）变更生效。
    /// 外部实例无法安全接管，返回 false（调用方提示用户手动重启）。
    /// </summary>
    public async Task<bool> ReloadAsync(CancellationToken ct = default)
    {
        if (_proc is { HasExited: false })
        {
            try { await _api.ShutdownAsync(ct).ConfigureAwait(false); } catch { }
            try { if (!_proc.WaitForExit(4000)) _proc.Kill(entireProcessTree: true); } catch { }
            try { _proc.Dispose(); } catch { }
            _proc = null;
            SetState("stopped");
            try { await Task.Delay(400, ct).ConfigureAwait(false); } catch { }
            return await EnsureStartedAsync(ct).ConfigureAwait(false);
        }
        if (State == "external") return false;
        return await EnsureStartedAsync(ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { if (_proc is { HasExited: false }) _proc.Kill(entireProcessTree: true); } catch { }
        _proc?.Dispose();
    }
}
