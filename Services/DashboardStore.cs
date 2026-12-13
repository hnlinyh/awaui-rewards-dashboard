using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.UI;

namespace RewardsApp;

/// <summary>极简 Toast（自定义，避免额外依赖）。</summary>
public sealed class ToastMsg
{
    public Guid Id { get; init; }
    public string Text { get; init; } = "";
    public string Variant { get; init; } = "info";
}

public sealed class ToastStore
{
    public State<List<ToastMsg>> Items { get; } = new(new List<ToastMsg>());

    public void Show(string text, string variant = "info")
    {
        var msg = new ToastMsg { Id = Guid.NewGuid(), Text = text, Variant = variant };
        Items.Update(list => [.. list, msg]);
        _ = DismissLaterAsync(msg.Id);
    }

    async Task DismissLaterAsync(Guid id)
    {
        try { await Task.Delay(3200).ConfigureAwait(false); } catch { return; }
        Items.Update(list => list.Where(x => x.Id != id).ToList());
    }
}

/// <summary>集中式仪表盘状态：拉取 Control API、消费 SSE、封装运行控制动作。</summary>
public sealed class DashboardStore : IDisposable
{
    readonly ControlApiClient _api;
    readonly BackendHost _backend;
    readonly SseClient _sse;
    readonly SemaphoreSlim _refreshGate = new(1, 1);
    readonly object _refreshSync = new();
    bool _refreshLoopActive;
    TaskCompletionSource? _refreshFollowUp;
    /// <summary>后端可达时是否还需要一次全量刷新：某轮全量刷新拿到 status 与 accounts 后清零，否则保持。</summary>
    volatile bool _needsFullRefresh = true;
    /// <summary>演示回退标记的本地镜像（State 跨线程写入会 post 到 dispatcher，不能立刻读回）。</summary>
    volatile bool _demo;
    Timer? _pollTimer;
    Timer? _clockTimer;

    public DashboardStore(ControlApiClient api, BackendHost backend, SseClient sse)
    {
        _api = api;
        _backend = backend;
        _sse = sse;

        _backend.StateChanged += s => BackendState.Value = s;
        _sse.ConnectionChanged += c => Connected.Value = c;
        _sse.Event += OnSseEvent;
    }

    public ToastStore Toasts { get; } = new();

    // ---- UI 状态 ----
    /// <summary>当前视图（overview / accounts / logs / history / config / diagnostics / connections）。</summary>
    public State<string> View { get; } = new(InitialView());
    /// <summary>夜间模式（默认日间；见 InitialDark）。</summary>
    public State<bool> Dark { get; } = new(InitialDark());
    public State<bool> Connected { get; } = new(false);
    public State<string> BackendState { get; } = new("off");
    public State<string> AccountContext { get; } = new("all");
    public State<string> Elapsed { get; } = new("00:00:00");
    /// <summary>是否处于后端不可用的演示数据回退状态。</summary>
    public State<bool> Demo { get; } = new(false);

    // ---- 数据状态 ----
    public State<StatusDto?> Status { get; } = new((StatusDto?)null);
    public State<PointsDto?> Points { get; } = new((PointsDto?)null);
    public State<HealthDto?> Health { get; } = new((HealthDto?)null);
    public State<RootInfoDto?> Root { get; } = new((RootInfoDto?)null);
    public State<List<AccountSlotDto>> Accounts { get; } = new(new List<AccountSlotDto>());
    public State<List<LogEntryDto>> Logs { get; } = new(new List<LogEntryDto>());
    public State<List<RunHistoryDto>> History { get; } = new(new List<RunHistoryDto>());
    public State<List<LogEntryDto>> Errors { get; } = new(new List<LogEntryDto>());
    public State<SessionsResponseDto?> Sessions { get; } = new((SessionsResponseDto?)null);
    public State<JsonNode?> Config { get; } = new((JsonNode?)null);
    public State<JsonNode?> Plan { get; } = new((JsonNode?)null);
    public State<DiagnosticsResponseDto?> Diagnostics { get; } = new((DiagnosticsResponseDto?)null);
    public State<string?> ConfigEtag { get; } = new((string?)null);
    public State<long> LatestLogId { get; } = new(0);
    /// <summary>最新一条日志的时间（ISO），用于显示“最近活动 N 前”。</summary>
    public State<string?> LastLogAt { get; } = new((string?)null);
    /// <summary>后端日志宣告的等待截止时间与说明（搜索 / 阅读 / 任务 / 账号之间的间隔）；null 表示当前没有已知等待。</summary>
    public State<DateTimeOffset?> WaitUntil { get; } = new((DateTimeOffset?)null);
    public State<string> WaitLabel { get; } = new("");
    /// <summary>本轮运行的实时快照（由日志推出）：此刻在做什么、搜索进度、各类任务一开始还剩几项。</summary>
    public State<RunSnapshot> RunInfo { get; } = new(RunSnapshot.Empty);
    readonly RunTracker _tracker = new();
    readonly object _trackerSync = new();
    /// <summary>最近一次“测试延迟”实测的 GET /health 往返毫秒数（null 表示尚未测量）。</summary>
    public State<double?> LatencyMs { get; } = new((double?)null);
    /// <summary>诊断页请求为某个账号槽位打开“会话重生成”弹窗（弹窗由根组件渲染）；-1 表示全部账号，0 表示没有待处理的请求。</summary>
    public State<int> RegenRequest { get; } = new(0);
    /// <summary>诊断页请求在灯箱里查看的快照目录名（灯箱由根组件渲染）；空串表示关闭。</summary>
    public State<string> LightboxRequest { get; } = new("");

    /// <summary>起始视图：环境变量 REWARDS_VIEW 指定（用于直接打开到某一页核对排版），缺省总览。</summary>
    static string InitialView()
    {
        var v = Environment.GetEnvironmentVariable("REWARDS_VIEW");
        return v is "accounts" or "logs" or "history" or "config" or "diagnostics" or "connections" ? v! : "overview";
    }

    /// <summary>初始主题：环境变量 REWARDS_THEME=dark 时为夜间，其余一律日间。</summary>
    static bool InitialDark() =>
        string.Equals(Environment.GetEnvironmentVariable("REWARDS_THEME"), "dark", StringComparison.OrdinalIgnoreCase);

    public string RunState => Status.Value?.State ?? "idle";
    public bool IsRunning => RunState is "running" or "starting" or "stopping";

    public void Start() => _clockTimer = new Timer(_ => TickClock(), null, 0, 1000);

    /// <summary>轮询在首次全量刷新（或演示回退）之后再启动，不和首屏抢刷新锁。</summary>
    void StartPolling() => _pollTimer ??= new Timer(async _ => await SafeRefreshLiveAsync().ConfigureAwait(false), null, 3000, 5000);

    public async Task InitializeAsync()
    {
        Start();

        // GET / 不在这里请求：本应用自己拉起后端时，此刻端口还没人监听，失败后不会再重试。
        // 根信息随下面的全量刷新一起取（RefreshCoreAsync）。
        await _backend.EnsureStartedAsync().ConfigureAwait(false);
        try
        {
            if (_backend.State is "ready" or "external")
            {
                _sse.Start(100);
                await RefreshAllAsync().ConfigureAwait(false);
            }
            else
            {
                LoadDemoData();
                _demo = true;
                Demo.Value = true;
                Toasts.Show("后端不可用：已回退到演示数据", "warn");
            }
        }
        finally { StartPolling(); }
    }

    /// <summary>后端不可用时填充有代表性的演示数据，使 7 个视图仍可浏览。</summary>
    void LoadDemoData()
    {
        var now = DateTimeOffset.UtcNow;
        Status.Value = new StatusDto
        {
            Name = "Microsoft Rewards Control API",
            Version = "demo",
            State = "idle",
            Operation = "rewards",
            StartedAt = now.AddMinutes(-42).ToString("o"),
            LogCount = 6,
            LatestLogId = 6,
            Run = new RunSummaryDto
            {
                RunId = "demo-run",
                Operation = "rewards",
                AccountsSeen = 2,
                Collected = 186,
                PointsKnown = true,
                Finished = false,
                Status = "running",
                Live = new RunLiveDto { CurrentAccount = "alex@example.com", CurrentBalance = 12480, Gained = 96, UpdatedAt = now.ToString("o") },
                Totals = new RunTotalsDto { AccountsProcessed = 1, Collected = 186, PointsKnown = true, OldTotal = 12294, NewTotal = 12480, RuntimeMinutes = 42 },
                Accounts = new List<RunAccountDto>(),
            },
        };
        Points.Value = new PointsDto
        {
            State = "idle",
            Running = false,
            Balance = 12480,
            Collected = 186,
            PointsKnown = true,
            AccountsTotal = 2,
            AccountsSeen = 2,
            Totals = new RunTotalsDto { AccountsProcessed = 2, Collected = 186, PointsKnown = true, OldTotal = 12294, NewTotal = 12480, RuntimeMinutes = 42 },
            Accounts = new List<PointsAccountDto>
            {
                new() { Email = "alex@example.com", Level = 2, Collected = 96, PointsKnown = true, Balance = 7820, Status = "completed", Done = true, Success = true },
                new() { Email = "bella@example.com", Level = 2, Collected = 90, PointsKnown = true, Balance = 4660, Status = "completed", Done = true, Success = true },
            },
        };
        Health.Value = new HealthDto { Ok = true, Name = "Microsoft Rewards Control API", Version = "demo", State = "idle", UptimeSec = 2530, AuthRequired = true };
        Root.Value = new RootInfoDto
        {
            Name = "Microsoft Rewards Control API",
            Version = "demo",
            AuthRequired = true,
            Endpoints = new List<string> { "GET /health", "GET /status", "GET /points", "GET /accounts", "GET /logs", "GET /events", "POST /start", "POST /stop", "PATCH /config", "PUT /schedule" },
        };
        Accounts.Value = new List<AccountSlotDto>
        {
            new()
            {
                Index = 1, Email = "alex@example.com", GeoLocale = "US", Level = 2,
                PointsProgress = 780, PointsRemaining = 220, LifetimeEarn = 18540, Runs = 12,
                TotalCollected = 3260, PointsKnown = true, VerifiedCollected = 3200, SuccessStreak = 5,
                LastRunAt = now.AddHours(-2).ToString("o"), LastCollected = 96, LastSuccess = true,
                Streaks = new List<StreakDto> { new() { Partner = "bing", Label = "必应搜索", CompletedToday = true, CompletedDays = 5, CurrentDay = 5, TotalDays = 7 } },
            },
            new()
            {
                Index = 2, Email = "bella@example.com", GeoLocale = "US", Level = 1,
                PointsProgress = 430, PointsRemaining = 570, LifetimeEarn = 6120, Runs = 8,
                TotalCollected = 1980, PointsKnown = true, VerifiedCollected = 1980, SuccessStreak = 2,
                LastRunAt = now.AddHours(-2).ToString("o"), LastCollected = 90, LastSuccess = true,
                Streaks = new List<StreakDto> { new() { Partner = "bing", Label = "必应搜索", CompletedToday = true, CompletedDays = 2, CurrentDay = 2, TotalDays = 7 } },
            },
        };
        History.Value = new List<RunHistoryDto>
        {
            new() { RunId = "run-3", Operation = "rewards", StartedAt = now.AddHours(-2).ToString("o"), EndedAt = now.AddHours(-1.3).ToString("o"), Status = "completed", Collected = 186, PointsKnown = true, Accounts = new List<HistoryAccountDto> { new() { Email = "alex@example.com", Status = "completed", DurationSeconds = 1900, Collected = 96, PointsKnown = true, Success = true }, new() { Email = "bella@example.com", Status = "completed", DurationSeconds = 1680, Collected = 90, PointsKnown = true, Success = true } } },
            new() { RunId = "run-2", Operation = "rewards", StartedAt = now.AddDays(-1).ToString("o"), EndedAt = now.AddDays(-1).AddHours(0.6).ToString("o"), Status = "partial", Collected = 142, PointsKnown = true, Accounts = new List<HistoryAccountDto> { new() { Email = "alex@example.com", Status = "completed", DurationSeconds = 1750, Collected = 96, PointsKnown = true, Success = true }, new() { Email = "bella@example.com", Status = "failed", DurationSeconds = 300, Collected = 46, PointsKnown = true, Success = false, Error = "Session expired" } } },
            new() { RunId = "run-1", Operation = "rewards", StartedAt = now.AddDays(-2).ToString("o"), EndedAt = now.AddDays(-2).AddHours(0.7).ToString("o"), Status = "completed", Collected = 201, PointsKnown = true, Accounts = new List<HistoryAccountDto>() },
        };
        Errors.Value = new List<LogEntryDto>
        {
            new() { Id = 101, Ts = now.AddMinutes(-90).ToString("o"), Level = "error", User = "bella@example.com", Source = "search", Message = "搜索配额 API 返回 429，稍后重试。" },
            new() { Id = 102, Ts = now.AddMinutes(-45).ToString("o"), Level = "warn", User = "alex@example.com", Source = "daily-set", Message = "每日任务部分不可用。" },
        };
        Logs.Value = new List<LogEntryDto>
        {
            new() { Id = 1, Ts = now.AddMinutes(-40).ToString("o"), Level = "info", User = "alex@example.com", Platform = "desktop", Title = "开始运行", Message = "开始处理账号 alex@example.com" },
            new() { Id = 2, Ts = now.AddMinutes(-38).ToString("o"), Level = "info", User = "alex@example.com", Platform = "desktop", Message = "完成桌面搜索 90 分" },
            new() { Id = 3, Ts = now.AddMinutes(-30).ToString("o"), Level = "info", User = "alex@example.com", Platform = "desktop", Message = "完成每日任务集" },
            new() { Id = 4, Ts = now.AddMinutes(-22).ToString("o"), Level = "warn", User = "bella@example.com", Platform = "mobile", Message = "移动搜索额度不足" },
            new() { Id = 5, Ts = now.AddMinutes(-15).ToString("o"), Level = "info", User = "bella@example.com", Platform = "mobile", Message = "完成移动搜索 90 分" },
            new() { Id = 6, Ts = now.AddMinutes(-8).ToString("o"), Level = "error", User = "bella@example.com", Platform = "mobile", Message = "领取奖励分失败：HTTP 403" },
        };
        LatestLogId.Value = 6;
        Sessions.Value = new SessionsResponseDto
        {
            DatabaseExists = true,
            Count = 2,
            Accounts = 1,
            Sessions = new List<SessionRowDto>
            {
                new() { Email = "alex@example.com", Platform = "desktop", UpdatedAt = now.AddHours(-3).ToString("o"), HasStorageState = true, HasFingerprint = true, CookieCount = 42 },
                new() { Email = "alex@example.com", Platform = "mobile", UpdatedAt = now.AddHours(-3).ToString("o"), HasStorageState = true, HasFingerprint = true, CookieCount = 38 },
            },
        };
        var cfg = new JsonObject
        {
            ["clusters"] = 1,
            ["rewardsMode"] = "browser",
            ["headless"] = false,
            ["debugLogs"] = false,
            ["globalTimeout"] = "50sec",
            ["accountDelay"] = new JsonObject { ["min"] = "1min", ["max"] = "3min" },
            ["taskDelay"] = new JsonObject { ["min"] = "15sec", ["max"] = "30sec" },
            ["workers"] = new JsonObject
            {
                ["doDailySet"] = true, ["doClaimBonusPoints"] = true, ["doMorePromotions"] = true, ["doPunchCards"] = true,
                ["doAppPromotions"] = true, ["doDesktopSearch"] = true, ["doMobileSearch"] = true, ["doBonusSearches"] = false,
                ["doDailyCheckIn"] = true, ["doReadToEarn"] = true, ["doActivateSearchPerk"] = true, ["doVisualSearch"] = false,
            },
            ["searchSettings"] = new JsonObject
            {
                ["maxSearchOnBingAttempts"] = 3, ["maxBonusSearches"] = 110, ["searchResultVisitTime"] = "20sec", ["useAccountLocale"] = true, ["runOnZeroPoints"] = false,
                ["searchDelay"] = new JsonObject { ["min"] = "6min", ["max"] = "12min" },
                ["readDelay"] = new JsonObject { ["min"] = "6min", ["max"] = "11min" },
            },
            ["experimental"] = new JsonObject { ["edgeBrowsing"] = false },
        };
        Config.Value = new JsonObject { ["path"] = "config/config.json", ["redacted"] = true, ["config"] = cfg, ["revision"] = "demo-rev-1" };
        Plan.Value = new JsonObject { ["version"] = 1, ["mode"] = "browser" };
        Diagnostics.Value = new DiagnosticsResponseDto
        {
            Dir = "diagnostics",
            Count = 2,
            Entries = new List<DiagnosticEntryDto>
            {
                new() { Name = "2025-12-11_0920_alex", CreatedAt = now.AddHours(-2).ToString("o"), HasScreenshot = true, HasHtml = true, HasError = false },
                new() { Name = "2025-12-10_2140_bella", CreatedAt = now.AddDays(-1).ToString("o"), HasScreenshot = true, HasHtml = false, HasError = true, Error = "选择账号时超时" },
            },
        };
    }

    void TickClock()
    {
        var started = Status.Value?.StartedAt;
        if (string.IsNullOrEmpty(started) || !DateTimeOffset.TryParse(started, out var s))
        {
            Elapsed.Value = "00:00:00";
            return;
        }
        var span = DateTimeOffset.UtcNow - s;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        Elapsed.Value = $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
    }

    async Task SafeRefreshLiveAsync()
    {
        // 轮询只试探：拿不到刷新锁就放弃这一拍（5 秒后再来），绝不排队。
        // 这样正在等锁的全量刷新一定排在轮询前面，不会被轮询饿死。
        if (!await _refreshGate.WaitAsync(0).ConfigureAwait(false)) return;
        bool reachable = false;
        try
        {
            try { Status.Value = await _api.GetStatusAsync().ConfigureAwait(false); reachable = true; } catch { }
            try { Points.Value = await _api.GetPointsAsync().ConfigureAwait(false); } catch { }
            try { Health.Value = await _api.GetHealthAsync().ConfigureAwait(false); } catch { }
        }
        finally { _refreshGate.Release(); }

        // 轮询不拉账号等全量数据：后端可达但全量刷新还没成功过（首刷被拖垮 / 演示回退后恢复）就补一次。
        if (reachable && _needsFullRefresh) await RefreshAllAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 全量刷新，绝不静默丢弃：刷新锁被轮询占用时异步排队等待（不阻塞 UI 线程）；
    /// 刷新进行中到达的多次请求合并为其后的一轮。返回的任务在满足本次请求的那一轮刷新结束后完成。
    /// </summary>
    public Task RefreshAllAsync()
    {
        lock (_refreshSync)
        {
            if (_refreshLoopActive)
            {
                _refreshFollowUp ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return _refreshFollowUp.Task;
            }
            _refreshLoopActive = true;
        }
        return RefreshLoopAsync();
    }

    async Task RefreshLoopAsync()
    {
        try
        {
            while (true)
            {
                TaskCompletionSource? followUp;
                lock (_refreshSync) { followUp = _refreshFollowUp; _refreshFollowUp = null; }
                await RefreshCoreAsync().ConfigureAwait(false);
                followUp?.TrySetResult();

                // 全量数据真正拿到后才退出演示模式，而不是后端刚能应答 status 就退出。
                if (!_needsFullRefresh && _demo)
                {
                    _demo = false;
                    Demo.Value = false;
                    Toasts.Show("已连接到 Control API，切换为实时数据", "ok");
                }

                lock (_refreshSync)
                {
                    if (_refreshFollowUp is null) { _refreshLoopActive = false; return; }
                }
            }
        }
        catch (ObjectDisposedException) { /* 应用正在退出 */ }
        finally
        {
            // 兜底：刷新意外中断时也不要让后续请求永远挂起
            TaskCompletionSource? orphan;
            lock (_refreshSync) { orphan = _refreshFollowUp; _refreshFollowUp = null; _refreshLoopActive = false; }
            orphan?.TrySetResult();
        }
    }

    /// <summary>等轮询释放刷新锁后依次拉取全部端点；status 与 accounts 都拿到才算成功。</summary>
    async Task RefreshCoreAsync()
    {
        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            bool statusOk = await Run("status", async () => Status.Value = await _api.GetStatusAsync());
            await Run("root", async () => Root.Value = await _api.GetRootAsync());
            await Run("points", async () => Points.Value = await _api.GetPointsAsync());
            await Run("health", async () => Health.Value = await _api.GetHealthAsync());
            bool accountsOk = await Run("accounts", async () => Accounts.Value = (await _api.GetAccountsAsync()).Accounts ?? new());
            await Run("history", async () => History.Value = (await _api.GetHistoryAsync()).Runs ?? new());
            await Run("errors", async () => Errors.Value = (await _api.GetErrorsAsync()).Errors ?? new());
            await Run("sessions", async () => Sessions.Value = await _api.GetSessionsAsync());
            await Run("config", async () =>
            {
                Config.Value = await _api.GetConfigAsync();
                ConfigEtag.Value = _api.LastConfigEtag;
            });
            await Run("plan", async () => Plan.Value = await _api.GetPlanAsync());
            await Run("diagnostics", async () => Diagnostics.Value = await _api.GetDiagnosticsAsync());
            await Run("logs", async () =>
            {
                var r = await _api.GetLogsAsync(300);
                var logs = r.Logs ?? new();
                // 请求在途时 SSE 已经送到、比这批更新的条目要留下：日志列表不断档，跟踪器也不漏一条。
                long last = logs.Count > 0 ? logs[^1].Id : 0;
                var newer = new List<LogEntryDto>();
                foreach (var e in Logs.Value) if (e.Id > last) newer.Add(e);
                if (newer.Count == 0) Logs.Value = logs;
                else
                {
                    var merged = new List<LogEntryDto>(logs);
                    merged.AddRange(newer);
                    merged.Sort((x, y) => x.Id.CompareTo(y.Id));
                    Logs.Value = merged;
                }
                LatestLogId.Value = r.LatestLogId;
                // 等待状态只看最新一条日志：要用合并后最新的那条，不能被这批里较旧的一条盖回去。
                TrackLatest(Logs.Value.Count > 0 ? Logs.Value[^1] : null);
                lock (_trackerSync)
                {
                    // 这批只有最近 300 条：跟踪器把它并进本轮运行见过的全部日志后重放。
                    _tracker.Rebuild(logs, newer);
                    PublishRunTracking();
                }
            });
            _needsFullRefresh = !(statusOk && accountsOk);
        }
        finally { _refreshGate.Release(); }
    }

    static async Task<bool> Run(string _, Func<Task> action)
    {
        try { await action().ConfigureAwait(false); return true; } catch { return false; }
    }

    void OnSseEvent(string name, string data)
    {
        try
        {
            switch (name)
            {
                case "hello":
                case "status":
                    Status.Value = JsonSerializer.Deserialize(data, AppJson.Default.StatusDto);
                    break;
                case "log":
                    {
                        var entry = JsonSerializer.Deserialize(data, AppJson.Default.LogEntryDto);
                        if (entry is null) break;
                        Logs.Update(list =>
                        {
                            if (list.Any(x => x.Id == entry.Id)) return list;
                            var next = new List<LogEntryDto>(list) { entry };
                            if (next.Count > 600) next.RemoveRange(0, next.Count - 600);
                            return next;
                        });
                        if (entry.Id > LatestLogId.Value) LatestLogId.Value = entry.Id;
                        TrackLatest(entry);
                        lock (_trackerSync)
                        {
                            if (_tracker.Track(entry)) PublishRunTracking();
                        }
                        break;
                    }
                case "exit":
                    Toasts.Show("运行已结束", "info");
                    _ = SafeRefreshLiveAsync();
                    break;
                case "reset":
                    Toasts.Show("日志游标失效，已重新拉取状态", "warn");
                    _ = RefreshAllAsync();
                    break;
            }
        }
        catch { }
    }

    // ---- 运行跟踪：此刻在做什么 / 搜索进度 / 计划项数 ----
    //
    // 接口在搜索阶段是静止的（没有当前任务，searchSummary 要等搜索全部结束才出，没做的任务也没有记录），
    // 这些只能从日志读。调用方必须持有 _trackerSync。

    void PublishRunTracking()
    {
        RunInfo.Value = _tracker.Snapshot();
    }

    // ---- 等待跟踪 ----

    /// <summary>用最新一条日志更新“最近活动时间”和等待状态。</summary>
    void TrackLatest(LogEntryDto? entry)
    {
        if (entry is null) return;
        LastLogAt.Value = entry.Ts;
        TrackWait(entry);
    }

    /// <summary>
    /// 后端在每次搜索 / 阅读 / 任务 / 账号之间会主动等待（由 searchDelay 等配置决定，可达十几分钟），期间不再输出日志。
    /// 日志里的 waitMs=N 宣告了一次 N 毫秒的等待；等待状态只取决于最新一条日志——
    /// 后续日志要么重新宣告一次等待，要么说明上一轮等待已经结束。
    /// </summary>
    void TrackWait(LogEntryDto entry)
    {
        if (TryGetWaitMs(entry.Message, out double ms) && ms > 0)
        {
            var start = DateTimeOffset.TryParse(entry.Ts, out var ts) ? ts : DateTimeOffset.UtcNow;
            WaitLabel.Value = WaitName(entry);
            WaitUntil.Value = start.AddMilliseconds(ms);
            return;
        }
        if (WaitUntil.Value is not null)
        {
            WaitLabel.Value = "";
            WaitUntil.Value = null;
        }
    }

    /// <summary>取日志消息里 waitMs= 后的毫秒数。</summary>
    static bool TryGetWaitMs(string? message, out double ms)
    {
        ms = 0;
        const string key = "waitMs=";
        if (message is null) return false;
        int start = message.IndexOf(key, StringComparison.Ordinal);
        if (start < 0) return false;
        start += key.Length;
        int end = start;
        while (end < message.Length && char.IsAsciiDigit(message[end])) end++;
        return end > start
            && double.TryParse(message.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out ms);
    }

    static string WaitName(LogEntryDto entry)
    {
        var m = entry.Message ?? "";
        if (m.StartsWith("Waiting before next search", StringComparison.Ordinal)) return "等待下次搜索";
        if (m.StartsWith("Waiting before next read report", StringComparison.Ordinal)) return "等待下次阅读";
        if (m.StartsWith("Reading article", StringComparison.Ordinal)) return "阅读文章中";
        if (m.StartsWith("Waiting before next task", StringComparison.Ordinal)) return "等待下个任务";
        if (m.Contains("before starting the next account", StringComparison.Ordinal)) return "等待下个账号";
        return entry.Title is { Length: > 0 } t ? "等待中 · " + t : "等待中";
    }

    // ---- 运行控制 ----
    public async Task StartRunAsync(JsonObject? body = null)
    {
        try
        {
            await _api.StartAsync(body).ConfigureAwait(false);
            Toasts.Show("已请求启动运行", "ok");
            await SafeRefreshLiveAsync().ConfigureAwait(false);
        }
        catch (ControlApiException ex) when (ex.Status == 409) { Toasts.Show("运行已在进行中", "info"); }
        catch (Exception ex) { Toasts.Show("启动失败：" + ex.Message, "warn"); }
    }

    public async Task StopRunAsync()
    {
        try
        {
            await _api.StopAsync().ConfigureAwait(false);
            Toasts.Show("已请求停止运行", "ok");
            await SafeRefreshLiveAsync().ConfigureAwait(false);
        }
        catch (ControlApiException ex) when (ex.Status == 409) { Toasts.Show("当前未在运行", "warn"); }
        catch (Exception ex) { Toasts.Show("停止失败：" + ex.Message, "warn"); }
    }

    public async Task RestartRunAsync(JsonObject? body = null)
    {
        try
        {
            await _api.RestartAsync(body).ConfigureAwait(false);
            Toasts.Show("已请求重启运行", "ok");
            await SafeRefreshLiveAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { Toasts.Show("重启失败：" + ex.Message, "warn"); }
    }

    public async Task RegenerateSessionsAsync(int? accountIndex = null)
    {
        try
        {
            var body = new JsonObject();
            if (accountIndex is { } idx) body["accountIndex"] = idx;
            await _api.RegenerateSessionsAsync(body).ConfigureAwait(false);
            Toasts.Show("已请求重新生成会话", "ok");
            await RefreshSessionsAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { Toasts.Show("重生成失败：" + ex.Message, "warn"); }
    }

    public async Task RefreshSessionsAsync()
    {
        try { Sessions.Value = await _api.GetSessionsAsync().ConfigureAwait(false); } catch { }
    }

    /// <summary>实测一次 GET /health 的往返延迟，结果写入 <see cref="LatencyMs"/>；失败时 Toast 提示。</summary>
    public async Task MeasureLatencyAsync()
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var health = await _api.GetHealthAsync().ConfigureAwait(false);
            sw.Stop();
            LatencyMs.Value = sw.Elapsed.TotalMilliseconds;
            Health.Value = health;
            Toasts.Show("延迟 " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms", "ok");
        }
        catch (Exception ex) { Toasts.Show("测延迟失败：" + ex.Message, "warn"); }
    }

    // ---- 诊断快照截图 ----
    /// <summary>快照截图，键为快照名，值为 data URI；空串表示没有截图或取不到。
    /// AwAUI 的图片只认 data: / 本地文件，直接给后端的 http 地址不会显示（带 Token 时也过不了鉴权），
    /// 所以经接口取回字节后内嵌。</summary>
    public State<Dictionary<string, string>> ShotImages { get; } = new(new Dictionary<string, string>());
    readonly HashSet<string> _shotLoading = new();

    /// <summary>取某张快照截图（已取过则不动）；缩略图与灯箱共用。</summary>
    public async Task EnsureShotAsync(string name)
    {
        if (string.IsNullOrEmpty(name) || ShotImages.Value.ContainsKey(name)) return;
        lock (_shotLoading) { if (!_shotLoading.Add(name)) return; }
        try
        {
            var bytes = await _api.GetFileBytesAsync("diagnostics/" + Uri.EscapeDataString(name) + "/screenshot.png").ConfigureAwait(false);
            SetShot(name, bytes is { Length: > 0 } b ? "data:image/png;base64," + Convert.ToBase64String(b) : "");
        }
        catch { SetShot(name, ""); }
        finally { lock (_shotLoading) _shotLoading.Remove(name); }
    }

    void SetShot(string name, string uri)
    {
        var next = new Dictionary<string, string>(ShotImages.Value) { [name] = uri };
        ShotImages.Value = next;
    }

    /// <summary>是否可管理账号（后端 .env 可达）。外部后端或演示模式也可能为 true，但写入后需其自行重启。</summary>
    public bool CanManageAccounts => AccountEnv.EnvPath() is not null;

    public async Task<bool> SaveAccountAsync(AccountInput input)
    {
        var (ok, message, _) = AccountEnv.Save(input);
        if (!ok) { Toasts.Show(message, "warn"); return false; }
        Toasts.Show(message, "ok");
        await ApplyAccountChangeAsync().ConfigureAwait(false);
        return true;
    }

    public async Task<bool> DeleteAccountAsync(int index)
    {
        var (ok, message) = AccountEnv.Delete(index);
        if (!ok) { Toasts.Show(message, "warn"); return false; }
        Toasts.Show(message, "ok");
        await ApplyAccountChangeAsync().ConfigureAwait(false);
        return true;
    }

    async Task ApplyAccountChangeAsync()
    {
        if (IsRunning)
        {
            Toasts.Show("运行进行中：账号已写入 .env，停止运行并重启后端后生效", "warn");
            return;
        }
        if (await _backend.ReloadAsync().ConfigureAwait(false))
        {
            await RefreshAllAsync().ConfigureAwait(false);
            Toasts.Show("后端已重启，账号列表已刷新", "ok");
        }
        else
        {
            Toasts.Show("账号已写入 .env；请重启 Control API 后生效", "warn");
        }
    }

    public async Task<bool> SaveConfigAsync(JsonObject patch)
    {
        try
        {
            var (ok, body) = await _api.PatchConfigAsync(patch, ConfigEtag.Value).ConfigureAwait(false);
            if (ok)
            {
                Toasts.Show("配置已保存（下次运行生效）", "ok");
                Config.Value = await _api.GetConfigAsync().ConfigureAwait(false);
                return true;
            }
            Toasts.Show("保存失败：" + Shorten(body), "warn");
            return false;
        }
        catch (Exception ex) { Toasts.Show("保存失败：" + ex.Message, "warn"); return false; }
    }

    public async Task DeleteSessionAsync(string email)
    {
        try
        {
            await _api.DeleteSessionAsync(email).ConfigureAwait(false);
            Toasts.Show("已删除会话：" + email, "ok");
            await RefreshSessionsAsync().ConfigureAwait(false);
        }
        catch (Exception ex) { Toasts.Show("删除失败：" + ex.Message, "warn"); }
    }

    static string Shorten(string s) => s.Length <= 160 ? s : s.Substring(0, 160) + "…";

    public void Dispose()
    {
        _pollTimer?.Dispose();
        _clockTimer?.Dispose();
        _refreshGate.Dispose();
    }
}

/// <summary>应用级服务定位（组合根初始化一次）。</summary>
public static class AppServices
{
    public static ControlApiClient Api { get; private set; } = null!;
    public static BackendHost Backend { get; private set; } = null!;
    public static SseClient Sse { get; private set; } = null!;
    public static DashboardStore Store { get; private set; } = null!;

    public static void Initialize()
    {
        Api = new ControlApiClient(AppConfig.BaseUrl, AppConfig.Token);
        Backend = new BackendHost(Api);
        Sse = new SseClient(AppConfig.BaseUrl, AppConfig.Token);
        Store = new DashboardStore(Api, Backend, Sse);
    }

    /// <summary>
    /// 在 UI 线程上启动 Store（由根组件 OnMount 调用）。
    /// State 只有在拿得到 dispatcher 时才会把跨线程写入切回 UI 线程；Initialize() 先于 UI 调度器执行，
    /// Store 的 State 没有绑定 dispatcher，框架的 Reactive.DefaultDispatcher 也默认为空。不先补上它，
    /// 时钟 / 轮询 / SSE 线程就会直接在后台线程传播状态并把组件塞进 UIRoot 的重建队列，
    /// 与 UI 线程竞争后组件可能永久停在“已排队”——表现为界面定格在旧帧、点击无反应。
    /// </summary>
    public static void Start()
    {
        Reactive.DefaultDispatcher ??= Reactive.CurrentThreadDispatcher;
        _ = Store.InitializeAsync();
    }

    public static void Shutdown()
    {
        try { Sse.Dispose(); } catch { }
        try { Store.Dispose(); } catch { }
        try { Api.Dispose(); } catch { }
        try { Backend.Dispose(); } catch { }
    }
}

/// <summary>显示格式化工具（供 .awaui 视图调用）。</summary>
public static class Fmt
{
    public static string Num(double? n) => n is { } v ? v.ToString("N0") : "—";
    public static string Signed(double? n) => n is { } v ? (v >= 0 ? "+" : "") + v.ToString("N0") : "—";
    public static string Int(int? n) => n is { } v ? v.ToString() : "—";

    public static string Dur(double? seconds)
    {
        if (seconds is not { } s || s < 0) return "—";
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    public static string Ago(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        var span = DateTimeOffset.UtcNow - d;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalSeconds < 5) return "刚刚";
        if (span.TotalMinutes < 1) return (int)span.TotalSeconds + " 秒前";
        if (span.TotalHours < 1) return (int)span.TotalMinutes + " 分钟前";
        return (int)span.TotalHours + " 小时前";
    }

    public static string StateLabel(string? state) => state switch
    {
        "starting" => "启动中…",
        "running" => "运行中",
        "stopping" => "停止中…",
        _ => "已空闲",
    };

    public static string StateClass(string? state) => state switch
    {
        "starting" => "state-badge state-starting",
        "running" => "state-badge state-running",
        "stopping" => "state-badge state-stopping",
        _ => "state-badge state-idle",
    };

    public static string LevelClass(string? level) => level switch
    {
        "warn" => "lvl lvl-warn",
        "error" => "lvl lvl-error",
        "debug" => "lvl lvl-debug",
        _ => "lvl lvl-info",
    };

    public static string RowClass(string? level) => level switch
    {
        "warn" => "log-row warn",
        "error" => "log-row error",
        _ => "log-row",
    };

    public static string DateShort(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        return d.ToLocalTime().ToString("MM-dd HH:mm");
    }

    public static string TimeShort(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        return d.ToLocalTime().ToString("HH:mm:ss");
    }

    public static string StatusBadgeClass(string? status) => status switch
    {
        "completed" => "badge b-green",
        "partial" => "badge b-orange",
        "failed" or "interrupted" => "badge b-red",
        "cancelled" => "badge b-skip",
        "running" => "badge b-blue",
        _ => "badge b-skip",
    };

    public static string StatusLabel(string? status) => status switch
    {
        "completed" => "成功",
        "partial" => "部分失败",
        "failed" => "失败",
        "interrupted" => "中断",
        "cancelled" => "已取消",
        "skipped" => "已跳过",
        "running" => "运行中",
        _ => "未知",
    };

    public static string Region(string? geo) => string.IsNullOrEmpty(geo) || geo == "auto" ? "自动" : geo!;

    public static string Str(JsonNode? node, string key)
    {
        var v = node?[key];
        if (v is null) return "";
        try { return v.GetValue<object?>()?.ToString() ?? v.ToJsonString(); }
        catch { return v.ToJsonString(); }
    }
}
