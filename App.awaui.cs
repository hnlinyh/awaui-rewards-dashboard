using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AwAUI.Platform;
using AwAUI.UI;
using RewardsApp.Views;

namespace RewardsApp;

/// <summary>应用根组件的代码后台：导航项、运行控制辅助、顶栏账号上下文、会话重生成 / 快照灯箱的开启状态。</summary>
public sealed partial class App
{
    /// <summary>顶部导航项（7 视图）。Glyph 为 <see cref="Icon"/> 的图标名（原稿 symbol id 去掉 "i-"）。</summary>
    public sealed record NavItem(string Id, string Label, string Glyph);

    public static readonly IReadOnlyList<NavItem> NavItems = new List<NavItem>
    {
        new("overview", "总览", "grid"),
        new("accounts", "账号", "users"),
        new("logs", "日志", "terminal"),
        new("history", "历史", "history"),
        new("config", "配置", "sliders"),
        new("diagnostics", "诊断", "activity"),
        new("connections", "连接", "plug"),
    };

    /// <summary>滚动容器引用（切换视图后回到顶部）。</summary>
    readonly Ref<Element> _scroll = new();

    // ---- 动效控制器（纯 UI 层，不影响业务逻辑）----
    readonly SlidingIndicator _navIndicator = new();
    readonly State<bool> _navPlaced = new(false);
    readonly State<string?> _navPreview = new((string?)null);

    readonly Ref<Element> _accountTrigger = new();
    readonly Ref<Element> _accountMenu = new();
    readonly State<string> _accountMenuOx = new("56px");
    readonly ExitGate _accountMenuGate = new();
    readonly State<int> _accountMenuTick = new(0);

    readonly ExitGate _regenGate = new();
    readonly State<int> _regenTick = new(0);
    int _lastRegenIdx;

    readonly ExitGate _lightboxGate = new();
    readonly State<int> _lightboxTick = new(0);
    string _lastLightboxName = "";

    readonly SpinTracker _refreshSpin = new();
    readonly State<int> _refreshSpinTick = new(0);

    sealed class ToastViewItem
    {
        public Guid Id { get; init; }
        public string Text { get; init; } = "";
        public string Variant { get; init; } = "info";
        public bool Leaving;
        public IDisposable? ExitTimer;
    }

    readonly State<List<ToastViewItem>> _toastViews = new(new List<ToastViewItem>());
    IDisposable? _viewWatch;
    IDisposable? _regenWatch;
    IDisposable? _lightboxWatch;
    IDisposable? _toastWatch;

    /// <summary>根组件挂载时（UI 线程、调度器已就绪）再启动 Store 的时钟 / 轮询 / SSE，并挂载动效观察器。</summary>
    protected override void OnMount()
    {
        AppServices.Start();
        _navIndicator.Attach(Root, () => _navPlaced.Value = _navIndicator.IsPlaced);

        _viewWatch = Reactive.Effect(() =>
        {
            _ = AppServices.Store.View.Value;
            _navPreview.Value = null;
            _navIndicator.NotifyActiveChanged(Root);
            _ = ScrollToTopAsync();
        });

        _regenWatch = Reactive.Effect(() =>
        {
            int req = AppServices.Store.RegenRequest.Value;
            if (req != 0) _lastRegenIdx = req;
            _regenGate.Sync(req != 0, Root, 155, () => _regenTick.Value++);
        });

        _lightboxWatch = Reactive.Effect(() =>
        {
            string name = AppServices.Store.LightboxRequest.Value;
            if (!string.IsNullOrEmpty(name)) _lastLightboxName = name;
            _lightboxGate.Sync(!string.IsNullOrEmpty(name), Root, 165, () => _lightboxTick.Value++);
        });

        _toastWatch = Reactive.Effect(() =>
        {
            SyncToasts(AppServices.Store.Toasts.Items.Value);
        });
    }

    protected override void OnUnmount()
    {
        _viewWatch?.Dispose();
        _regenWatch?.Dispose();
        _lightboxWatch?.Dispose();
        _toastWatch?.Dispose();
        _navIndicator.Dispose();
        _accountMenuGate.Dispose();
        _regenGate.Dispose();
        _lightboxGate.Dispose();
        _refreshSpin.Dispose();
        foreach (var item in _toastViews.Value) item.ExitTimer?.Dispose();
    }

    void SyncToasts(List<ToastMsg> storeItems)
    {
        var current = _toastViews.Value;
        var next = new List<ToastViewItem>(current.Count + storeItems.Count);
        var activeIds = new HashSet<Guid>();
        foreach (var s in storeItems) activeIds.Add(s.Id);

        bool changed = false;
        foreach (var item in current)
        {
            if (activeIds.Contains(item.Id))
            {
                if (item.Leaving)
                {
                    item.ExitTimer?.Dispose();
                    item.ExitTimer = null;
                    item.Leaving = false;
                    changed = true;
                }
                next.Add(item);
            }
            else if (item.Leaving)
            {
                next.Add(item);
            }
            else if (Root?.Clock is { } clock)
            {
                item.Leaving = true;
                var id = item.Id;
                item.ExitTimer = clock.Schedule(TimeSpan.FromMilliseconds(185), () => RemoveToastView(id));
                next.Add(item);
                changed = true;
            }
            else
            {
                changed = true;
            }
        }

        foreach (var s in storeItems)
        {
            bool exists = false;
            foreach (var item in next)
            {
                if (item.Id == s.Id) { exists = true; break; }
            }
            if (!exists)
            {
                next.Add(new ToastViewItem { Id = s.Id, Text = s.Text, Variant = s.Variant });
                changed = true;
            }
        }

        if (changed) _toastViews.Value = next;
    }

    void RemoveToastView(Guid id)
    {
        var current = _toastViews.Value;
        var next = new List<ToastViewItem>(current.Count);
        bool removed = false;
        foreach (var item in current)
        {
            if (item.Id == id) { item.ExitTimer?.Dispose(); removed = true; }
            else next.Add(item);
        }
        if (removed) _toastViews.Value = next;
    }

    void OnNavPointerDown(PointerEvent e, string id)
    {
        if (_navIndicator.OnItemPointerDown(e) is not null) _navPreview.Value = id;
    }

    void OnNavPointerLeave(PointerEvent e)
    {
        _navIndicator.OnItemPointerLeave(e);
        if ((e.Buttons & PointerButtons.Left) != 0) _navPreview.Value = null;
    }

    void OnNavPointerCancel()
    {
        _navIndicator.OnItemPointerCancel();
        _navPreview.Value = null;
    }

    void OnNavPointerUp()
    {
        _navIndicator.OnItemPointerUp();
        _navPreview.Value = null;
    }

    void Go(string id)
    {
        _navPreview.Value = null;
        AppServices.Store.View.Value = id;
        _navIndicator.NotifyActiveChanged(Root);
        _ = ScrollToTopAsync();
    }

    string RefreshSpinClass
    {
        get
        {
            _ = _refreshSpinTick.Value;
            return _refreshSpin.Spinning ? "spin-icon" : "";
        }
    }

    void OnRefreshStatus()
    {
        _refreshSpin.Start(() => _refreshSpinTick.Value++);
        _ = RefreshStatusAsync();
    }

    async Task RefreshStatusAsync()
    {
        try { await AppServices.Store.RefreshAllAsync(); }
        finally { _refreshSpin.Stop(Root, () => _refreshSpinTick.Value++); }
    }

    async Task ScrollToTopAsync()
    {
        try
        {
            await Task.Yield();
            _scroll.Current?.ScrollController.ScrollTo(0, 0);
        }
        catch { /* 容器尚未挂载或已销毁，忽略 */ }
    }

    string RunState => AppServices.Store.Status.Value?.State ?? "idle";

    bool CanStart => RunState == "idle" && !(AppServices.Store.Status.Value?.ShuttingDown ?? false);

    bool CanStop => RunState != "idle";

    bool Demo => AppServices.Store.Demo.Value;

    void OnStart()
    {
        if (!CanStart) return;

        // 顶栏账号上下文：all（或空）= 全部账号，无 body 启动；指定邮箱 = 只跑该槽位。
        var ctx = AppServices.Store.AccountContext.Value;
        if (string.IsNullOrEmpty(ctx) || ctx == "all")
        {
            _ = AppServices.Store.StartRunAsync();
            return;
        }

        var acc = Accounts.FirstOrDefault(a => string.Equals(a.Email, ctx, StringComparison.OrdinalIgnoreCase));
        if (acc is null)
        {
            // 账号列表尚未加载 / 槽位已失效：不启动，提示用户。
            AppServices.Store.Toasts.Show("未找到该账号，无法单独启动", "warn");
            return;
        }

        _ = AppServices.Store.StartRunAsync(new JsonObject { ["accountIndex"] = acc.Index });
    }

    void OnStop()
    {
        if (CanStop) _ = AppServices.Store.StopRunAsync();
    }

    string CurrentAccountText
    {
        get
        {
            var s = AppServices.Store.Status.Value;
            var p = AppServices.Store.Points.Value;
            return UiHelp.Or(s?.Run?.Live?.CurrentAccount ?? p?.CurrentAccount, "—");
        }
    }

    string ProgressText
    {
        get
        {
            var s = AppServices.Store.Status.Value;
            int seen = s?.Run?.AccountsSeen ?? AppServices.Store.Points.Value?.AccountsSeen ?? 0;
            int total = ProgressTotal;
            return total <= 0 ? "—" : (seen + " / " + total);
        }
    }

    int ProgressTotal
    {
        get
        {
            var s = AppServices.Store.Status.Value;
            var p = AppServices.Store.Points.Value;
            return p?.AccountsTotal ?? s?.Run?.Accounts?.Count ?? AppServices.Store.Accounts.Value.Count;
        }
    }

    // ---- 运行条「当前任务」 ----
    // 后端没有「此刻在做什么」的字段：活动只在出结果之后才上报，搜索阶段接口更是完全静止。
    // 这一行由 Store 从本轮运行的日志里读出（RunTracker）；「下一次约」是日志里宣告的等待时长的截止时刻。

    string CurrentTaskText
    {
        get
        {
            _ = AppServices.Store.Elapsed.Value; // 每秒重算：「下一次约」到点之后要自己消失
            var task = AppServices.Store.RunInfo.Value.Task;
            string text = task?.Text is { Length: > 0 } t ? t : "等待后端日志…";
            // 多个账号同时在跑时，日志可能交替出现，标出这条属于谁。
            if (task is { Account.Length: > 0 } info && ProgressTotal > 1) text = UiHelp.ShortEmail(info.Account) + " · " + text;

            var wait = AppServices.Store.WaitUntil.Value;
            if (wait is { } until && until > DateTimeOffset.UtcNow)
            {
                text += " · 下一次约 " + until.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return text;
        }
    }

    // ---- 顶栏账号上下文下拉 ----
    List<AccountSlotDto> Accounts => AppServices.Store.Accounts.Value;

    // 开关必须是 State：普通字段改了不会触发重绘，点了菜单也不出现。
    readonly State<bool> _accountMenuOpen = new(false);
    bool AccountMenuDesired => _accountMenuOpen.Value;
    bool AccountMenuMounted { get { _ = _accountMenuTick.Value; return _accountMenuGate.Mounted; } }
    bool AccountMenuLeaving { get { _ = _accountMenuTick.Value; return _accountMenuGate.Leaving; } }

    void ToggleAccountMenu()
    {
        bool open = !_accountMenuOpen.Value;
        _accountMenuOpen.Value = open;
        if (open)
        {
            _accountMenuOx.Value = PopAnchor.FormatTopOrigin(_accountTrigger.Current);
            _accountMenuGate.Open(() => _accountMenuTick.Value++);
            Root?.RequestAfterLayout(() => PopAnchor.ApplyTopOrigin(_accountTrigger.Current, _accountMenu.Current));
        }
        else
        {
            _accountMenuGate.Close(Root, 145, () => _accountMenuTick.Value++);
        }
    }

    void CloseAccountMenu()
    {
        if (!_accountMenuOpen.Value && !_accountMenuGate.Mounted) return;
        _accountMenuOpen.Value = false;
        _accountMenuGate.Close(Root, 145, () => _accountMenuTick.Value++);
    }

    bool IsAccountContext(string ctx) => AppServices.Store.AccountContext.Value == ctx;

    string AccountContextLabel
    {
        get
        {
            var ctx = AppServices.Store.AccountContext.Value;
            if (string.IsNullOrEmpty(ctx) || ctx == "all") return "全部账号 · " + Accounts.Count;
            return ctx;
        }
    }

    void SelectAccount(string ctx)
    {
        AppServices.Store.AccountContext.Value = ctx;
        CloseAccountMenu();
    }

    void SelectAllAccounts() => SelectAccount("all");

    // ---- 运行条冷却倒计时 ----
    bool CooldownActive
    {
        get
        {
            _ = AppServices.Store.Elapsed.Value; // 每秒重算
            return AppServices.Store.WaitUntil.Value is { } t && t > DateTimeOffset.UtcNow;
        }
    }

    string CooldownText
    {
        get
        {
            var w = AppServices.Store.WaitUntil.Value;
            if (w is { } t)
            {
                var s = t - DateTimeOffset.UtcNow;
                if (s < TimeSpan.Zero) s = TimeSpan.Zero;
                return "冷却 " + ((int)s.TotalMinutes).ToString("00") + ":" + s.Seconds.ToString("00");
            }
            return "冷却 00:00";
        }
    }

    // ---- 会话重生成弹窗 ----
    bool RegenMounted { get { _ = _regenTick.Value; return _regenGate.Mounted; } }
    bool RegenLeaving { get { _ = _regenTick.Value; return _regenGate.Leaving; } }

    string RegenTargetText
    {
        get
        {
            int idx = AppServices.Store.RegenRequest.Value;
            if (idx == 0) idx = _lastRegenIdx;
            if (idx < 0) return "全部账号";
            var acc = Accounts.FirstOrDefault(a => a.Index == idx);
            return acc?.Email ?? ("账号 #" + idx);
        }
    }

    void CloseRegen() => AppServices.Store.RegenRequest.Value = 0;

    void ConfirmRegen()
    {
        int idx = AppServices.Store.RegenRequest.Value;
        _ = RegenerateAndCloseAsync(idx);
    }

    async Task RegenerateAndCloseAsync(int idx)
    {
        await AppServices.Store.RegenerateSessionsAsync(idx < 0 ? null : idx);
        AppServices.Store.RegenRequest.Value = 0;
    }

    // ---- 快照灯箱 ----
    bool LightboxMounted { get { _ = _lightboxTick.Value; return _lightboxGate.Mounted; } }
    bool LightboxLeaving { get { _ = _lightboxTick.Value; return _lightboxGate.Leaving; } }

    string ActiveLightboxName
    {
        get
        {
            var name = AppServices.Store.LightboxRequest.Value;
            return string.IsNullOrEmpty(name) ? _lastLightboxName : name;
        }
    }

    DiagnosticEntryDto? LightboxEntry =>
        AppServices.Store.Diagnostics.Value?.Entries?.FirstOrDefault(e => e.Name == ActiveLightboxName);

    string LightboxTime => Fmt.DateShort(LightboxEntry?.CreatedAt);

    bool LbHasShot => LightboxEntry?.HasScreenshot == true;

    bool LbHasHtml => LightboxEntry?.HasHtml == true;

    string LbError => LightboxEntry?.Error ?? "";

    // 地址栏只显示相对路径：完整地址太长会在栏内折行。
    string ScreenshotUrl => ActiveLightboxName + "/screenshot.png";

    // 截图以 data URI 内嵌（见 Store.ShotImages）；还没取到时先不画，取到后状态变化会自动补上。
    string LbShotUri => AppServices.Store.ShotImages.Value.TryGetValue(ActiveLightboxName, out var u) ? u : "";

    bool LbShotReady => LbShotUri.Length > 0;

    void CloseLightbox() => AppServices.Store.LightboxRequest.Value = "";

    // ---- Toast 图标 ----
    static string ToastIcon(string? variant) => variant switch
    {
        "warn" => "alert",
        "info" => "bell",
        _ => "check",
    };
}
