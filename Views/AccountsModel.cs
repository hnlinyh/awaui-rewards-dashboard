using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RewardsApp.Views;

/// <summary>账号卡里「每日任务」子项（一条已完成的非搜索活动）。</summary>
public sealed class AccountsActivity
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string PointsText { get; init; } = "";
}

/// <summary>连签进度里的一天（圆圈）；Off 表示超出已完成天数、置灰。</summary>
public sealed class AccountsStreakDay
{
    public int N { get; init; }
    public bool Off { get; init; }
}

/// <summary>账号卡明细表的一行（桌面搜索 / 移动搜索 / 每日任务）。</summary>
public sealed class AccountsDetailRow
{
    public string Name { get; init; } = "";
    /// <summary>图标名：search / zap。</summary>
    public string Icon { get; init; } = "search";
    /// <summary>图标颜色（CSS 颜色值）。</summary>
    public string IconColor { get; init; } = "var(--blue)";
    /// <summary>直接传给 Icon 的 style 串（尺寸 + 颜色）。</summary>
    public string IconStyle { get; init; } = "";
    /// <summary>名称后的小字（进度，如「50 / 100」或「12 项」）。</summary>
    public string ProgressText { get; init; } = "";
    /// <summary>done | inprogress | notstarted | unavailable。</summary>
    public string StatusKind { get; init; } = "notstarted";
    /// <summary>分值文本，如「+150」或「未确认/?」。</summary>
    public string PointsText { get; init; } = "未确认/?";
    public bool PointsKnown { get; init; }
    public string TimeText { get; init; } = "—";
    /// <summary>移动搜索行：额度不可用时用 chip-skip 取代状态徽章。</summary>
    public bool Unavailable { get; init; }
}

/// <summary>账号视图的单张卡片所需的全部展示字段（由 AccountsBuilder 从真实 DTO 计算）。</summary>
public sealed class AccountsCard
{
    public int Index { get; init; }
    public int Position { get; init; }
    public string Email { get; init; } = "";
    public string EmailPrefix { get; init; } = "";
    public string Initial { get; init; } = "?";
    public string AvatarClass { get; init; } = "av1";
    public string RegionLabel { get; init; } = "自动";

    /// <summary>running | completed | error | idle。</summary>
    public string StatusKind { get; init; } = "idle";
    public string BalanceText { get; init; } = "未确认 / ?";
    public bool BalanceKnown { get; init; }
    public int? Level { get; init; }
    public bool MobileUnavailable { get; init; }

    public bool HasStreak { get; init; }
    public int StreakDone { get; init; }
    public int StreakTotal { get; init; }

    public AccountsDetailRow Desktop { get; init; } = new();
    public AccountsDetailRow Mobile { get; init; } = new();
    public AccountsDetailRow Daily { get; init; } = new();
    public List<AccountsActivity> DailyDone { get; init; } = new();

    public string TodayPointsText { get; init; } = "未确认 / ?";
    public bool TodayPointsKnown { get; init; }
    public string StreakSummaryText { get; init; } = "—";
    public string SearchTotalText { get; init; } = "未确认 / ?";
    public bool SearchTotalKnown { get; init; }
    public string LastActivityText { get; init; } = "—";
}

/// <summary>把账号槽位 + 当前运行 + 积分快照合并成视图卡片（纯函数，无状态）。</summary>
public static class AccountsBuilder
{
    public static List<AccountsCard> Build(List<AccountSlotDto>? accounts, RunSummaryDto? run, List<PointsAccountDto>? points)
    {
        var list = new List<AccountsCard>();
        if (accounts is null) return list;

        var runAccounts = run?.Accounts;
        for (int i = 0; i < accounts.Count; i++)
        {
            var acc = accounts[i];
            RunAccountDto? runAcc = null;
            if (runAccounts is not null)
            {
                foreach (var ra in runAccounts)
                {
                    if (SameEmail(ra.Email, acc.Email)) { runAcc = ra; break; }
                }
            }
            PointsAccountDto? ptsAcc = null;
            if (points is not null)
            {
                foreach (var pa in points)
                {
                    if (SameEmail(pa.Email, acc.Email)) { ptsAcc = pa; break; }
                }
            }
            list.Add(BuildOne(acc, runAcc, ptsAcc, i));
        }
        return list;
    }

    public static bool MatchesFilter(AccountsCard card, string filter) => filter switch
    {
        "running" => card.StatusKind == "running",
        "completed" => card.StatusKind == "completed",
        "error" => card.StatusKind == "error",
        _ => true,
    };

    static AccountsCard BuildOne(AccountSlotDto acc, RunAccountDto? runAcc, PointsAccountDto? ptsAcc, int position)
    {
        string email = acc.Email ?? "";
        int at = email.IndexOf('@');
        string prefix = at > 0 ? email.Substring(0, at) : email;

        string statusKind = StatusOf(acc, runAcc);

        double? balance = ptsAcc?.Balance ?? runAcc?.Live?.Balance ?? runAcc?.FinalPoints;

        int? level = acc.Level ?? runAcc?.Level ?? ptsAcc?.Level;

        var completion = runAcc?.Completion;
        bool mobileUnavailable = HasActivity(completion?.Unavailable, IsMobileSearch);

        // 连签：优先取该账号槽位自带的 Streaks，其次运行/积分快照，选 CompletedDays 最大的一条。
        var streak = BestStreak(acc.Streaks) ?? BestStreak(runAcc?.Streaks) ?? BestStreak(ptsAcc?.Streaks);

        var searchSummary = runAcc?.SearchSummary;
        var earnable = runAcc?.Earnable;

        var desktop = BuildRow("桌面搜索", "search", IsDesktopSearch, completion, new RowExtra
        {
            IconAvailableColor = "var(--blue)",
            Earned = searchSummary?.Desktop,
            Remaining = earnable?.Browser,
        });
        var mobile = BuildRow("移动搜索", "search", IsMobileSearch, completion, new RowExtra
        {
            IconAvailableColor = "var(--blue)",
            Earned = searchSummary?.Mobile,
            Remaining = earnable?.Mobile,
            ForceUnavailable = mobileUnavailable,
        });
        var daily = BuildRow("每日任务", "zap", IsDaily, completion, new RowExtra
        {
            IconAvailableColor = "var(--green-fill)",
            CountStyle = true,
        });

        // 每日任务子项：最近一次运行里已完成的非搜索活动。
        var dailyDone = new List<AccountsActivity>();
        var completed = completion?.Completed;
        if (completed is not null)
        {
            foreach (var a in completed)
            {
                if (!IsDaily(a)) continue;
                dailyDone.Add(new AccountsActivity
                {
                    Key = "d" + dailyDone.Count,
                    Label = UiHelp.ActivityLabel(a.Activity),
                    PointsText = a.PointsGained is { } pg ? "+" + pg.ToString("N0", CultureInfo.InvariantCulture) : "+?",
                });
            }
        }

        // 今日积分
        double? today = ptsAcc?.Collected;
        bool todayKnown = ptsAcc is not null && (ptsAcc.PointsKnown || ptsAcc.Collected is not null);
        if (!todayKnown)
        {
            double sum = 0;
            bool any = false;
            CollectPoints(completion?.Completed, ref sum, ref any);
            if (any) { today = sum; todayKnown = true; }
        }

        // 搜索总计
        double? earnedTotal = searchSummary?.Total;
        if (earnedTotal is null && (searchSummary?.Desktop is not null || searchSummary?.Mobile is not null || searchSummary?.Bonus is not null))
            earnedTotal = (searchSummary?.Desktop ?? 0) + (searchSummary?.Mobile ?? 0) + (searchSummary?.Bonus ?? 0);
        double? remainTotal = null;
        if (earnable is not null && (earnable.Browser is not null || earnable.Mobile is not null || earnable.App is not null))
            remainTotal = (earnable.Browser ?? 0) + (earnable.Mobile ?? 0) + (earnable.App ?? 0);

        string searchTotalText;
        bool searchTotalKnown;
        if (earnedTotal is { } et && remainTotal is { } rt)
        {
            searchTotalText = Num0(et) + " / " + Num0(et + rt);
            searchTotalKnown = true;
        }
        else if (earnedTotal is { } et2)
        {
            searchTotalText = Num0(et2);
            searchTotalKnown = true;
        }
        else
        {
            searchTotalText = "未确认 / ?";
            searchTotalKnown = false;
        }

        return new AccountsCard
        {
            Index = acc.Index,
            Position = position,
            Email = email,
            EmailPrefix = prefix,
            Initial = Initial(email),
            AvatarClass = "av" + (position % 4 + 1),
            RegionLabel = RegionLabel(acc.GeoLocale),
            StatusKind = statusKind,
            BalanceText = balance is { } b ? b.ToString("N0", CultureInfo.InvariantCulture) : "未确认 / ?",
            BalanceKnown = balance is not null,
            Level = level,
            MobileUnavailable = mobileUnavailable,
            HasStreak = streak is not null,
            StreakDone = streak?.CompletedDays ?? 0,
            StreakTotal = streak?.TotalDays ?? 0,
            Desktop = desktop,
            Mobile = mobile,
            Daily = daily,
            DailyDone = dailyDone,
            TodayPointsText = todayKnown && today is { } tv ? "+" + tv.ToString("N0", CultureInfo.InvariantCulture) : "未确认 / ?",
            TodayPointsKnown = todayKnown,
            StreakSummaryText = streak is not null ? streak.CompletedDays + " 天" : "—",
            SearchTotalText = searchTotalText,
            SearchTotalKnown = searchTotalKnown,
            LastActivityText = LastActivity(acc.LastRunAt),
        };
    }

    sealed class RowExtra
    {
        public string IconAvailableColor { get; init; } = "var(--blue)";
        public double? Earned { get; init; }
        public double? Remaining { get; init; }
        public bool CountStyle { get; init; }
        public bool ForceUnavailable { get; init; }
    }

    static AccountsDetailRow BuildRow(string name, string icon, Func<ActivityResultDto, bool> pred, AccountCompletionDto? completion, RowExtra extra)
    {
        var comp = new List<ActivityResultDto>();
        var inc = new List<ActivityResultDto>();
        var unav = new List<ActivityResultDto>();
        if (completion is not null)
        {
            if (completion.Completed is not null) foreach (var a in completion.Completed) if (pred(a)) comp.Add(a);
            if (completion.Incomplete is not null) foreach (var a in completion.Incomplete) if (pred(a)) inc.Add(a);
            if (completion.Unavailable is not null) foreach (var a in completion.Unavailable) if (pred(a)) unav.Add(a);
        }

        string statusKind;
        if (inc.Count > 0) statusKind = "inprogress";
        else if (comp.Count > 0) statusKind = "done";
        else if (unav.Count > 0) statusKind = "unavailable";
        else statusKind = "notstarted";

        bool unavailable = extra.ForceUnavailable;
        if (unavailable) statusKind = "unavailable";

        // 分值：已完成活动的 PointsGained 之和；未知时回退到搜索快照。
        double pts = 0;
        bool ptsKnown = false;
        CollectPoints(comp, ref pts, ref ptsKnown);
        if (!ptsKnown && extra.Earned is { } earnedFallback)
        {
            pts = earnedFallback;
            ptsKnown = true;
        }

        // 时间：优先已完成，其次进行中，最后不可用。
        string time = "—";
        var latest = Latest(comp) ?? Latest(inc) ?? Latest(unav);
        if (latest is { } ts) time = FormatTime(ts);

        // 进度小字。
        string progress = "";
        if (extra.CountStyle)
        {
            int total = comp.Count + inc.Count + unav.Count;
            if (total > 0) progress = total + " 项";
        }
        else
        {
            progress = SearchProgress(extra.Earned, extra.Remaining);
        }

        string iconColor = statusKind == "notstarted" || unavailable ? "var(--skip-ink)" : extra.IconAvailableColor;

        string pointsText;
        if (unavailable)
        {
            pointsText = "未确认/?";
            ptsKnown = false;
            time = "—";
            progress = "";
        }
        else
        {
            pointsText = ptsKnown ? "+" + pts.ToString("N0", CultureInfo.InvariantCulture) : "未确认/?";
        }

        return new AccountsDetailRow
        {
            Name = name,
            Icon = icon,
            IconColor = iconColor,
            IconStyle = "--od-icon-size:15px;color:" + iconColor,
            ProgressText = progress,
            StatusKind = statusKind,
            PointsText = pointsText,
            PointsKnown = ptsKnown,
            TimeText = time,
            Unavailable = unavailable,
        };
    }

    static string SearchProgress(double? earned, double? remaining)
    {
        if (earned is { } e && remaining is { } r) return Num0(e) + " / " + Num0(e + r);
        if (earned is { } e2) return Num0(e2);
        return "";
    }

    static void CollectPoints(List<ActivityResultDto>? list, ref double sum, ref bool any)
    {
        if (list is null) return;
        foreach (var a in list)
        {
            if (a.PointsGained is { } p) { sum += p; any = true; }
        }
    }

    static string? Latest(List<ActivityResultDto> list)
    {
        DateTimeOffset? best = null;
        string? bestRaw = null;
        foreach (var a in list)
        {
            if (string.IsNullOrEmpty(a.Ts)) continue;
            if (!DateTimeOffset.TryParse(a.Ts, out var d)) continue;
            if (best is null || d > best) { best = d; bestRaw = a.Ts; }
        }
        return bestRaw;
    }

    static string FormatTime(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        return d.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    static string LastActivity(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        var local = d.ToLocalTime();
        if (local.Date == DateTimeOffset.Now.Date) return local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        return local.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    static StreakDto? BestStreak(List<StreakDto>? streaks)
    {
        if (streaks is null || streaks.Count == 0) return null;
        StreakDto best = streaks[0];
        foreach (var s in streaks) if (s.CompletedDays > best.CompletedDays) best = s;
        return best;
    }

    static bool HasActivity(List<ActivityResultDto>? list, Func<ActivityResultDto, bool> pred)
    {
        if (list is null) return false;
        foreach (var a in list) if (pred(a)) return true;
        return false;
    }

    static string StatusOf(AccountSlotDto acc, RunAccountDto? runAcc)
    {
        string? runStatus = runAcc?.Status;
        if (Eq(runStatus, "running")) return "running";
        if (acc.LastSuccess == true || Eq(runStatus, "completed")) return "completed";
        if (!string.IsNullOrEmpty(acc.LastError) || Eq(runStatus, "failed") || Eq(runStatus, "cancelled") || Eq(runStatus, "interrupted"))
            return "error";
        if (acc.LastSuccess == false && !string.IsNullOrEmpty(acc.LastRunAt)) return "error";
        return "idle";
    }

    static bool Eq(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool SameEmail(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    static bool IsSearch(ActivityResultDto a)
    {
        var x = (a.Activity ?? "").ToLowerInvariant();
        return x.Contains("search") || x.Contains("bing") || x.Contains("visual");
    }

    static bool IsMobileSearch(ActivityResultDto a)
    {
        var x = (a.Activity ?? "").ToLowerInvariant();
        return IsSearch(a) && x.Contains("mobile");
    }

    static bool IsDesktopSearch(ActivityResultDto a) => IsSearch(a) && !IsMobileSearch(a);

    static bool IsDaily(ActivityResultDto a) => !IsSearch(a);

    static string Num0(double v) => v.ToString("N0", CultureInfo.InvariantCulture);

    static string Initial(string email)
    {
        if (string.IsNullOrEmpty(email)) return "?";
        int at = email.IndexOf('@');
        string name = at > 0 ? email.Substring(0, at) : email;
        return name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?";
    }

    static string RegionLabel(string? geo)
    {
        if (string.IsNullOrWhiteSpace(geo) || geo.Equals("auto", StringComparison.OrdinalIgnoreCase)) return "自动";
        return geo.Trim().ToUpperInvariant() switch
        {
            "US" => "美区",
            "CN" => "国区",
            "HK" => "港区",
            "TW" => "台区",
            "GB" or "UK" => "英区",
            "JP" => "日区",
            "DE" => "德区",
            "FR" => "法区",
            "CA" => "加区",
            "AU" => "澳区",
            "SG" => "新区",
            "IN" => "印区",
            _ => geo.Trim(),
        };
    }
}

/// <summary>账号表 CSV 导出（写到用户的 Downloads 目录）。</summary>
public static class AccountsCsv
{
    public static string Export(List<AccountsCard> cards)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "awaui-accounts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv");

        var sb = new StringBuilder();
        sb.AppendLine("序号,邮箱,区域,等级,积分余额,状态,今日积分,连签,搜索总计,最后活动");
        foreach (var c in cards)
        {
            sb.Append(c.Index).Append(',');
            sb.Append(Escape(c.Email)).Append(',');
            sb.Append(Escape(c.RegionLabel)).Append(',');
            sb.Append(c.Level is { } lv ? "Lv" + lv : "").Append(',');
            sb.Append(Escape(c.BalanceText)).Append(',');
            sb.Append(Escape(StatusLabel(c.StatusKind))).Append(',');
            sb.Append(Escape(c.TodayPointsText)).Append(',');
            sb.Append(Escape(c.StreakSummaryText)).Append(',');
            sb.Append(Escape(c.SearchTotalText)).Append(',');
            sb.Append(Escape(c.LastActivityText));
            sb.Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    static string StatusLabel(string kind) => kind switch
    {
        "running" => "运行中",
        "completed" => "已完成",
        "error" => "异常",
        _ => "未开始",
    };

    static string Escape(string? s)
    {
        s ??= "";
        if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
