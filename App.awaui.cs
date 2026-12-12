using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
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

    /// <summary>根组件挂载时（UI 线程、调度器已就绪）再启动 Store 的时钟 / 轮询 / SSE。</summary>
    protected override void OnMount() => AppServices.Start();

    void Go(string id)
    {
        AppServices.Store.View.Value = id;
        _ = ScrollToTopAsync();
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
            var p = AppServices.Store.Points.Value;
            int total = p?.AccountsTotal ?? s?.Run?.Accounts?.Count ?? AppServices.Store.Accounts.Value.Count;
            int seen = s?.Run?.AccountsSeen ?? p?.AccountsSeen ?? 0;
            return total <= 0 ? "—" : (seen + " / " + total);
        }
    }

    // ---- 顶栏账号上下文下拉 ----
    List<AccountSlotDto> Accounts => AppServices.Store.Accounts.Value;

    // 开关必须是 State：普通字段改了不会触发重绘，点了菜单也不出现。
    readonly State<bool> _accountMenuOpen = new(false);
    bool AccountMenuOpen => _accountMenuOpen.Value;

    void ToggleAccountMenu() => _accountMenuOpen.Value = !_accountMenuOpen.Value;

    void CloseAccountMenu() => _accountMenuOpen.Value = false;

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
        _accountMenuOpen.Value = false;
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
    bool RegenOpen => AppServices.Store.RegenRequest.Value != 0;

    string RegenTargetText
    {
        get
        {
            int idx = AppServices.Store.RegenRequest.Value;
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
    bool LightboxOpen => !string.IsNullOrEmpty(AppServices.Store.LightboxRequest.Value);

    string LightboxName => AppServices.Store.LightboxRequest.Value;

    DiagnosticEntryDto? LightboxEntry =>
        AppServices.Store.Diagnostics.Value?.Entries?.FirstOrDefault(e => e.Name == LightboxName);

    string LightboxTime => Fmt.DateShort(LightboxEntry?.CreatedAt);

    bool LbHasShot => LightboxEntry?.HasScreenshot == true;

    bool LbHasHtml => LightboxEntry?.HasHtml == true;

    string LbError => LightboxEntry?.Error ?? "";

    // 地址栏只显示相对路径：完整地址太长会在栏内折行。
    string ScreenshotUrl => LightboxName + "/screenshot.png";

    // 截图以 data URI 内嵌（见 Store.ShotImages）；还没取到时先不画，取到后状态变化会自动补上。
    string LbShotUri => AppServices.Store.ShotImages.Value.TryGetValue(LightboxName, out var u) ? u : "";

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
