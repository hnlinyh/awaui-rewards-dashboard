using System;

namespace RewardsApp.Views;

/// <summary>视图层共用的纯函数格式化工具（NativeAOT 安全，无反射）。</summary>
public static class UiHelp
{
    static readonly string[] AvatarClasses = { "av-blue", "av-green", "av-orange", "av-purple" };

    public static string Initials(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "?";
        int at = email.IndexOf('@');
        string name = at > 0 ? email.Substring(0, at) : email;
        if (name.Length == 0) return "?";
        return name.Length == 1 ? name.ToUpperInvariant() : name.Substring(0, 2).ToUpperInvariant();
    }

    public static string AvatarClass(int index) => AvatarClasses[((index % AvatarClasses.Length) + AvatarClasses.Length) % AvatarClasses.Length];

    public static double PctNum(double? value, double? total)
    {
        if (value is not { } v || total is not { } t || t <= 0) return 0;
        double p = v / t * 100.0;
        if (p < 0) p = 0;
        if (p > 100) p = 100;
        return p;
    }

    public static int PctInt(double? value, double? total) => (int)Math.Round(PctNum(value, total));

    public static string Pct(double? value, double? total) => PctInt(value, total).ToString() + "%";

    public static string LevelLabel(int? level) => level switch
    {
        1 => "Lv1",
        2 => "Lv2",
        3 => "Lv3",
        null => "—",
        _ => "Lv" + level,
    };

    public static string YesNo(bool value, string yes = "是", string no = "否") => value ? yes : no;

    public static string ShortEmail(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "—";
        int at = email.IndexOf('@');
        return at > 0 ? email.Substring(0, at) : email;
    }

    public static string Or(string? value, string fallback = "—") => string.IsNullOrEmpty(value) ? fallback : value!;

    /// <summary>后端任务标识的中文名（与配置页“执行器”命名一致）；未知标识原样显示。</summary>
    public static string ActivityLabel(string? activity) => activity switch
    {
        "doDailySet" => "每日任务集",
        "doClaimBonusPoints" => "领取奖励分",
        "doMorePromotions" => "更多促销",
        "doPunchCards" => "打卡任务",
        "punchcard-child" => "打卡任务子项",
        "doAppPromotions" => "App 促销",
        "app-data" => "App 数据",
        "app-reward" => "App 奖励",
        "doDesktopSearch" => "桌面搜索",
        "desktop-search-quota" => "桌面搜索配额",
        "doMobileSearch" => "移动搜索",
        "mobile-search-quota" => "移动搜索配额",
        "doBonusSearches" => "奖励搜索",
        "search-on-bing" => "必应探索",
        "doDailyCheckIn" or "daily-check-in" => "每日签到",
        "doReadToEarn" or "read-to-earn" => "阅读赚取",
        "doActivateSearchPerk" => "激活搜索特权",
        "doVisualSearch" or "visual-search" => "视觉搜索",
        "doEnsureStreakProtection" => "连续任务保护",
        "doClaimReward" => "领取打卡奖励",
        "url-reward" => "网站奖励",
        "edge-browsing" => "Edge 浏览",
        null or "" => "—",
        var a => a,
    };

    public static string ActivityOutcome(string? category) => category switch
    {
        "completed" => "已完成",
        "incomplete" => "未完成",
        "unavailable" => "不可用",
        "notApplicable" => "不适用",
        _ => "—",
    };

    public static string ActivityClass(string? category) => category switch
    {
        "completed" => "badge b-green",
        "incomplete" => "badge b-orange",
        _ => "badge b-skip",
    };
}
