using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RewardsApp.Views;

/// <summary>账号卡「每日任务」下面的一条明细：本轮运行里的一条每日任务 / 打卡 / 签到类结果。</summary>
public sealed class AccountsActivity
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    /// <summary>右侧文字：已完成是积分（+10），其余是结果（未完成 / 不可用）。</summary>
    public string PointsText { get; init; } = "";
    /// <summary>done | incomplete | unavailable。</summary>
    public string State { get; init; } = "done";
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
    /// <summary>done | inprogress | partial（做过但有没完成的）| notstarted | unavailable。</summary>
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
    public List<AccountsActivity> DailyItems { get; init; } = new();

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
    public static List<AccountsCard> Build(
        List<AccountSlotDto>? accounts, RunSummaryDto? run, List<PointsAccountDto>? points, RunSnapshot? track = null)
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
            list.Add(BuildOne(acc, runAcc, ptsAcc, i, track));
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

    static AccountsCard BuildOne(
        AccountSlotDto acc, RunAccountDto? runAcc, PointsAccountDto? ptsAcc, int position, RunSnapshot? track)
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

        // 搜索进度：接口在搜索阶段不输出进度，运行中只有日志读得出的那一份（Store.RunInfo）。
        var desktopPool = ActivityRules.SearchOf(runAcc, false, track?.Search);
        var mobilePool = ActivityRules.SearchOf(runAcc, true, track?.Search);

        var desktop = BuildRow("桌面搜索", "search", IsDesktopSearch, runAcc, new RowExtra
        {
            IconAvailableColor = "var(--blue)",
            Earned = searchSummary?.Desktop,
            Live = desktopPool,
        });
        var mobile = BuildRow("移动搜索", "search", IsMobileSearch, runAcc, new RowExtra
        {
            IconAvailableColor = "var(--blue)",
            Earned = searchSummary?.Mobile,
            ForceUnavailable = mobileUnavailable,
            Live = mobilePool,
        });
        var daily = BuildDailyRow(runAcc, track, out var dailyItems);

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

        // 搜索总计：两路合计的「本次已得 / 本次开始时还差」。earnable 是开始时的剩余，不能再加到已得上。
        double? earnedTotal = AddNullable(desktopPool.Gained, mobilePool.Gained);
        double? remainTotal = AddNullable(desktopPool.Target, mobilePool.Target);

        string searchTotalText;
        bool searchTotalKnown;
        if (earnedTotal is { } et && remainTotal is { } rt)
        {
            searchTotalText = Num0(et) + " / " + Num0(Math.Max(et, rt));
            searchTotalKnown = true;
        }
        else if (earnedTotal is { } et2)
        {
            searchTotalText = Num0(et2);
            searchTotalKnown = true;
        }
        else if (desktopPool.Started || mobilePool.Started)
        {
            searchTotalText = "进行中";
            searchTotalKnown = false;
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
            DailyItems = dailyItems,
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
        /// <summary>搜索阶段结束后后端补的本次搜索积分，分值拿不到时的退路。</summary>
        public double? Earned { get; init; }
        public bool ForceUnavailable { get; init; }
        /// <summary>这一路搜索的实时进度：状态与进度文字都跟它走。</summary>
        public SearchPool Live { get; init; } = new();
    }

    // 结果从 Activities 取，不从 Completion 的四个分组取：分组里的条目不带时间（两者靠 operationId 对应），
    // 这张表的时间列和打卡结果的名字都要用它。
    static AccountsDetailRow BuildRow(
        string name, string icon, Func<ActivityResultDto, bool> pred, RunAccountDto? runAcc, RowExtra extra)
    {
        var comp = new List<ActivityResultDto>();
        var inc = new List<ActivityResultDto>();
        var unav = new List<ActivityResultDto>();
        foreach (var a in runAcc?.Activities ?? new List<ActivityResultDto>())
        {
            if (!pred(a) || ActivityRules.GroupOf(a.Activity) == TaskGroup.Quota) continue;
            if (ActivityRules.IsCategory(a, "completed")) comp.Add(a);
            else if (ActivityRules.IsCategory(a, "incomplete")) inc.Add(a);
            else if (ActivityRules.IsCategory(a, "unavailable")) unav.Add(a);
        }

        // 状态以这一路搜索的实时进度为准（ActivityRules.SearchOf，和总览同一口径）。
        // 配额标记（desktop-search-quota / mobile-search-quota）只说明这一路搜索能不能做，不是搜索结果：
        // 它一出现就被后端记成 completed，混进 comp 会让搜索还没开始就显示「完成」；而且后端并不把它放进
        // completion.completed，靠它也判断不出搜索是不是已经开始。
        string statusKind = extra.Live.State switch
        {
            "done" => "done",
            "running" => "inprogress",
            "unavailable" => "unavailable",
            _ => "notstarted",
        };

        bool unavailable = extra.ForceUnavailable;
        if (unavailable) statusKind = "unavailable";

        // 分值：已完成活动的 PointsGained 之和；未知时用日志读出的搜索积分，再不行回退到搜索快照。
        double pts = 0;
        bool ptsKnown = false;
        CollectPoints(comp, ref pts, ref ptsKnown);
        if (!ptsKnown && extra.Live is { Gained: { } liveGained })
        {
            pts = liveGained;
            ptsKnown = true;
        }
        if (!ptsKnown && extra.Earned is { } earnedFallback)
        {
            pts = earnedFallback;
            ptsKnown = true;
        }

        // 时间：优先已完成，其次进行中，最后不可用。
        string time = "—";
        var latest = Latest(comp) ?? Latest(inc) ?? Latest(unav);
        if (latest is { } ts) time = FormatTime(ts);

        string pointsText;
        string progress;
        if (unavailable)
        {
            // 「不可用·已跳过」已经说明了这一路没有可做的，不再重复写进度，分值记「—」。
            pointsText = "—";
            ptsKnown = false;
            progress = "";
        }
        else if (extra.Live.State == "unknown")
        {
            // 这一路搜索还什么都不知道（搜索阶段没到，配额也没报）：不写进度和分值，免得三个「未确认」叠在一行。
            pointsText = "—";
            ptsKnown = false;
            progress = "";
        }
        else
        {
            progress = extra.Live.Text;
            pointsText = ptsKnown ? "+" + pts.ToString("N0", CultureInfo.InvariantCulture) : "未确认/?";
        }

        string iconColor = statusKind == "notstarted" || unavailable ? "var(--skip-ink)" : extra.IconAvailableColor;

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

    // 每日任务行 + 它下面的明细，口径同总览（ActivityRules）：任务 = 已完成 / 全部应做（计划项数来自日志），
    // 打卡 = 本次做完的卡 / 本次接手的卡。
    static AccountsDetailRow BuildDailyRow(RunAccountDto? runAcc, RunSnapshot? track, out List<AccountsActivity> items)
    {
        double pts = 0;
        bool any = false;
        var times = new List<string?>();
        items = new List<AccountsActivity>();
        int n = 0;

        foreach (var a in runAcc?.Activities ?? new List<ActivityResultDto>())
        {
            if (runAcc is null || !IsDaily(a)) continue;
            string state = ActivityRules.IsCategory(a, "completed") ? "done"
                : ActivityRules.IsCategory(a, "incomplete") ? "incomplete"
                : ActivityRules.IsCategory(a, "unavailable") ? "unavailable"
                : "notapplicable";
            if (state == "notapplicable") continue;

            items.Add(new AccountsActivity
            {
                Key = "d" + n++,
                Label = DailyLabel(a, runAcc, track),
                PointsText = state switch
                {
                    "done" => a.PointsGained is { } pg ? "+" + pg.ToString("N0", CultureInfo.InvariantCulture) : "+?",
                    "incomplete" => "未完成",
                    _ => "不可用",
                },
                State = state,
            });
            times.Add(a.Ts);
            if (state == "done" && a.PointsGained is { } p) { pts += p; any = true; }
        }

        // 任务的应做 / 已做 / 待做按类别算（ActivityRules.TaskScopeOf）；打卡结果不算在任务的应做里，按张数另算。
        var scope = ActivityRules.TaskScopeOf(
            runAcc is null ? null : new List<RunAccountDto> { runAcc }, track?.Plan,
            activity => ActivityRules.GroupOf(activity) is TaskGroup.Task or TaskGroup.CheckIn);
        var punch = ActivityRules.PunchTallyOf(runAcc, track?.Plan, track?.Attempted);
        int taskAll = scope.All, taskDone = scope.Done, taskPending = scope.Pending;
        bool active = runAcc?.Status is "running" or "starting";

        string statusKind;
        if (taskAll == 0 && punch.Planned == 0) statusKind = "notstarted";
        else if (taskPending > 0 || punch.Planned > punch.Taken) statusKind = active ? "inprogress" : "partial";
        else if (taskDone == taskAll && punch.Done == punch.Planned) statusKind = "done";
        else statusKind = "partial";

        string progress = "";
        if (taskAll > 0) progress = taskDone + " / " + taskAll + " 项";
        if (punch.Planned > 0) progress += (progress.Length > 0 ? " · " : "") + "打卡 " + punch.Done + " / " + punch.Planned + " 张";

        var latest = Latest(times);
        return new AccountsDetailRow
        {
            Name = "每日任务",
            Icon = "zap",
            IconColor = "var(--green-fill)",
            IconStyle = "--od-icon-size:15px;color:var(--green-fill)",
            ProgressText = progress,
            StatusKind = statusKind,
            PointsText = any ? "+" + pts.ToString("N0", CultureInfo.InvariantCulture) : "未确认/?",
            PointsKnown = any,
            TimeText = latest is { } t ? FormatTime(t) : "—",
        };
    }

    /// <summary>一条明细的名字：带标题的用标题；打卡结果不带标题，按时间对上日志里的那次尝试给出「卡名 · 步骤名」。</summary>
    static string DailyLabel(ActivityResultDto a, RunAccountDto runAcc, RunSnapshot? track) =>
        a.Title is { Length: > 0 } title ? title
            : ActivityRules.GroupOf(a.Activity) == TaskGroup.Punch ? OverviewHelp.PunchDetail(runAcc, track?.Attempted, a)
            : ActivityRules.Label(a.Activity, a.Platform);

    static string? Latest(List<ActivityResultDto> list)
    {
        var times = new List<string?>();
        foreach (var a in list) times.Add(a.Ts);
        return Latest(times);
    }

    static string? Latest(List<string?> times)
    {
        DateTimeOffset? best = null;
        string? bestRaw = null;
        foreach (var raw in times)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            if (!DateTimeOffset.TryParse(raw, out var d)) continue;
            if (best is null || d > best) { best = d; bestRaw = raw; }
        }
        return bestRaw;
    }
    static void CollectPoints(List<ActivityResultDto>? list, ref double sum, ref bool any)
    {
        if (list is null) return;
        foreach (var a in list)
        {
            if (a.PointsGained is { } p) { sum += p; any = true; }
        }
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

    // 三行怎么归类：口径在 ActivityRules。搜索行只认真正执行的搜索与它的配额标记；
    // 搜索特权、连签保护这些不算搜索，否则会把桌面搜索误标成完成或不可用。
    static bool IsSearch(ActivityResultDto a) => ActivityRules.GroupOf(a.Activity) == TaskGroup.Search;

    static bool SameActivity(string? activity, string expected) =>
        string.Equals((activity ?? "").Trim(), expected, StringComparison.OrdinalIgnoreCase);

    static bool IsMobileSearch(ActivityResultDto a) =>
        SameActivity(a.Activity, "mobile-search-quota")
        || (IsSearch(a) && ActivityRules.IsMobilePlatform(a.Platform));

    static bool IsDesktopSearch(ActivityResultDto a) =>
        SameActivity(a.Activity, "desktop-search-quota")
        || (IsSearch(a) && !ActivityRules.IsMobilePlatform(a.Platform));

    static bool IsDaily(ActivityResultDto a) =>
        ActivityRules.GroupOf(a.Activity) is TaskGroup.Task or TaskGroup.Punch or TaskGroup.CheckIn;

    static double? AddNullable(double? a, double? b) => a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;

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
