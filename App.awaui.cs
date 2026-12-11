using System.Collections.Generic;
using RewardsApp.Views;

namespace RewardsApp;

/// <summary>应用根组件的代码后台：导航项、运行控制辅助与顶栏上下文。</summary>
public sealed partial class App
{
    /// <summary>顶部导航项（8 视图）。</summary>
    public sealed record NavItem(string Id, string Label, string Glyph);

    public static readonly IReadOnlyList<NavItem> NavItems = new List<NavItem>
    {
        new("overview", "总览", "◧"),
        new("accounts", "账号", "◎"),
        new("logs", "日志", "≡"),
        new("history", "历史", "↺"),
        new("config", "配置", "⚙"),
        new("schedule", "定时", "◷"),
        new("diagnostics", "诊断", "⚕"),
        new("connections", "连接", "⇄"),
    };

    void Go(string id) => AppServices.Store.View.Value = id;

    string RunState => AppServices.Store.Status.Value?.State ?? "idle";

    bool CanStart => RunState == "idle" && !(AppServices.Store.Status.Value?.ShuttingDown ?? false);

    bool CanStop => RunState != "idle";

    string CurrentAccountText
    {
        get
        {
            var s = AppServices.Store.Status.Value;
            var p = AppServices.Store.Points.Value;
            return UiHelp.Or(s?.Run?.Live?.CurrentAccount ?? p?.CurrentAccount, "—");
        }
    }

    string AccountContextText
    {
        get
        {
            int n = AppServices.Store.Accounts.Value.Count;
            return n > 0 ? ("账号上下文 · " + n + " 个") : "账号上下文";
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

    string OperationText => AppServices.Store.Status.Value?.Operation switch
    {
        "rewards" => "积分任务",
        "session-regeneration" => "会话重生成",
        null or "" => "—",
        var o => o,
    };

    void OnStart()
    {
        if (CanStart) _ = AppServices.Store.StartRunAsync();
    }

    void OnStop()
    {
        if (CanStop) _ = AppServices.Store.StopRunAsync();
    }

    void OnRestart()
    {
        if (CanStart) _ = AppServices.Store.RestartRunAsync();
    }
}
