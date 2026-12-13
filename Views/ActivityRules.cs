using System;
using System.Collections.Generic;
using RewardsApp;

namespace RewardsApp.Views;

/// <summary>一条任务结果归属的类别。圆环、待办与任务列表都按它分组，口径只有这一处。</summary>
public enum TaskGroup
{
    /// <summary>真正执行的搜索（search / bonus-search）。</summary>
    Search,
    /// <summary>搜索配额标记（desktop-search-quota / mobile-search-quota）：只说明配额可用，不代表搜过。</summary>
    Quota,
    /// <summary>每日任务类：每日任务集、更多促销、网页活动、阅读赚取等；未知的活动标识也归到这里。</summary>
    Task,
    /// <summary>打卡卡及其子项。</summary>
    Punch,
    /// <summary>签到与连签保护。</summary>
    CheckIn,
    /// <summary>不属于以上任何一类的已知活动（搜索特权等）。</summary>
    Other,
}

/// <summary>一个账号、一路搜索（桌面或移动）在本次运行里的进度。</summary>
public sealed class SearchPool
{
    /// <summary>本次运行开始时还差多少分；null = 未知，或账号没有提供这一路搜索。</summary>
    public double? Target;
    /// <summary>本次运行已得多少分；null = 已经开始但后端还没核对（它每 4 次搜索才核对一次）。</summary>
    public double? Gained;
    public bool Started;
    public bool Finished;
    /// <summary>账号没有提供这一路搜索（如国区账号的移动搜索）。</summary>
    public bool Unavailable;

    public double? Ratio => Target is { } t && Gained is { } g ? (t <= 0 ? null : Math.Clamp(g / t, 0, 1)) : null;

    /// <summary>done | running | pending | unavailable | unknown。</summary>
    public string State
    {
        get
        {
            if (Target is null) return Unavailable ? "unavailable" : "unknown";
            if (Finished || Ratio >= 0.999) return "done";
            if (Started) return "running";
            return "pending";
        }
    }

    public string Text
    {
        get
        {
            if (Target is null) return Unavailable ? "不可用" : "未确认";
            if (Gained is null) return Finished ? "已结束" : "进行中";
            return Fmt.Num(Gained.Value) + " / " + Fmt.Num(Target.Value) + " 分";
        }
    }
}

/// <summary>一个圆环的取值：比例已知时用比例，否则用一句说明。</summary>
public readonly record struct RingValue(double? Ratio, string Note)
{
    public string Text => Ratio is { } r ? ((int)Math.Round(r * 100)).ToString() + "%" : Note;

    public static readonly string Unknown = "未确认 / ?";
}

public static class ActivityRules
{
    public static bool IsMobilePlatform(string? platform) =>
        string.Equals((platform ?? "").Trim(), "mobile", StringComparison.OrdinalIgnoreCase);

    public static TaskGroup GroupOf(string? activity)
    {
        var a = (activity ?? "").Trim().ToLowerInvariant();
        if (a.Length == 0) return TaskGroup.Other;
        if (a is "search" or "bonus-search" or "search-on-bing" or "visual-search") return TaskGroup.Search;
        if (a is "desktop-search-quota" or "mobile-search-quota") return TaskGroup.Quota;
        if (a is "punchcard" or "punchcard-child" or "punchcard-data" or "doclaimreward") return TaskGroup.Punch;
        if (a is "daily-check-in" or "doensurestreakprotection") return TaskGroup.CheckIn;
        if (a is "doactivatesearchperk") return TaskGroup.Other;
        return TaskGroup.Task;
    }

    /// <summary>历史页明细用的三分类。配额标记与搜索特权算作搜索一类（都不计入任务）。</summary>
    public static string CategoryOf(string? activity) => GroupOf(activity) switch
    {
        TaskGroup.CheckIn => "checkin",
        TaskGroup.Task or TaskGroup.Punch => "task",
        _ => "search",
    };

    /// <summary>任务结果里的活动标识 → 中文名。</summary>
    public static string Label(string? activity, string? platform = null)
    {
        string raw = (activity ?? "").Trim();
        var a = raw.ToLowerInvariant();
        if (a is "search" or "bonus-search") return IsMobilePlatform(platform) ? "移动搜索" : "桌面搜索";
        return a switch
        {
            "desktop-search-quota" => "桌面搜索",
            "mobile-search-quota" => "移动搜索",
            "daily-set" => "每日任务集",
            "more-promotions" => "更多促销",
            "url-reward" => "网页活动",
            "punchcard" or "punchcard-child" or "punchcard-data" => "打卡任务",
            "daily-check-in" => "每日签到",
            "read-to-earn" => "阅读赚取",
            "app-promotions" => "App 促销",
            "app-data" => "App 数据",
            "app-reward" => "App 奖励",
            "doactivatesearchperk" => "搜索特权",
            "doensurestreakprotection" => "连签保护",
            "" => "—",
            // 其余（doDailySet 等配置页里的执行器名）沿用配置页的叫法；那边按原始大小写匹配。
            _ => UiHelp.ActivityLabel(raw),
        };
    }

    public static bool IsCategory(ActivityResultDto? activity, string category) =>
        string.Equals(activity?.Category, category, StringComparison.OrdinalIgnoreCase);

    /// <summary>圆环与「完成 / 总数」只统计有过结果的项：已完成与未完成。不可用、不适用不计入分母。</summary>
    public static bool CountsTowardCompletion(ActivityResultDto? activity) =>
        IsCategory(activity, "completed") || IsCategory(activity, "incomplete");

    /// <summary>结果类别的中文说明。</summary>
    public static string OutcomeText(string? category)
    {
        switch ((category ?? "").ToLowerInvariant())
        {
            case "completed": return "已完成";
            case "incomplete": return "未完成";
            case "unavailable": return "不可用";
            case "notapplicable": return "不适用";
            default: return "—";
        }
    }

    /// <summary>后端的 reason → 中文；没有对应说法时返回 null，由调用方回退到后端原话。</summary>
    public static string? ReasonText(string? category, string? reason)
    {
        var r = (reason ?? "").ToLowerInvariant();
        switch ((category ?? "").ToLowerInvariant())
        {
            case "completed":
                if (r == "already-enabled") return "之前已开启";
                return null;
            case "incomplete":
                if (r == "step-incomplete") return "步骤未完成";
                if (r == "quota-incomplete") return "积分没赚满";
                return "结果未确认";
            case "unavailable":
                if (r == "perk-unavailable" || r == "offer-not-present") return "账号未提供";
                if (r == "already-complete") return "今天已经做过";
                if (r == "quota-unavailable") return "额度不可用";
                if (r == "query-source-unavailable") return "搜索词来源不可用";
                return null;
            case "notapplicable":
                return "不适用";
            default:
                return null;
        }
    }

    public static string OutcomeClass(string? category) => (category ?? "").ToLowerInvariant() switch
    {
        "completed" => "badge b-green",
        "incomplete" => "badge b-orange",
        _ => "badge b-skip",
    };

    // ---- 搜索进度（本次运行） ----
    //
    // 后端的 searchSummary 要等整个搜索阶段结束才输出一次，运行中拿不到。运行中能用的只有两处：
    // earnable（开始时还差多少分）和日志（开始时一条 Search points remaining，之后每 4 次搜索一条
    // batch pointsGained=… | remaining=…，由 RunTracker 读成 SearchLiveEntry）。两路各算各的。

    public static SearchLiveEntry? LiveFor(List<SearchLiveEntry>? live, string? email, bool mobile)
    {
        if (live is null || string.IsNullOrEmpty(email)) return null;
        foreach (var x in live)
        {
            if (x.Mobile == mobile && string.Equals(x.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)) return x;
        }
        return null;
    }

    public static SearchPool SearchOf(RunAccountDto? account, bool mobile, List<SearchLiveEntry>? live)
    {
        var pool = new SearchPool();
        if (account is null) return pool;

        var entry = LiveFor(live, account.Email, mobile);
        pool.Target = (mobile ? account.Earnable?.Mobile : account.Earnable?.Browser) ?? entry?.Target;
        pool.Started = entry?.Started == true || HasResult(account, x =>
            GroupOf(x.Activity) == TaskGroup.Search && IsMobilePlatform(x.Platform) == mobile);

        string marker = mobile ? "mobile-search-quota" : "desktop-search-quota";
        pool.Unavailable = HasCategory(account.Completion?.Unavailable, marker);

        // 搜索阶段结束后后端会补一份本次搜索积分：桌面一路记在 Desktop，移动一路记在 Mobile（奖励搜索在移动端做）。
        var summary = account.SearchSummary;
        bool summarized = summary is not null &&
            (summary.Desktop.HasValue || summary.Mobile.HasValue || summary.Bonus.HasValue || summary.Total.HasValue);
        pool.Finished = entry?.Finished == true || summarized;
        double? fromSummary = null;
        if (summarized)
        {
            fromSummary = mobile ? Add(summary!.Mobile, summary.Bonus) : summary!.Desktop;
        }

        pool.Gained = fromSummary ?? entry?.Gained;
        // 还没轮到搜索：进度就是 0，不必等后端核对。
        if (pool.Gained is null && !pool.Started && pool.Target is { }) pool.Gained = 0;
        return pool;
    }

    /// <summary>蓝环「搜索奖励」：各账号各路搜索的本次已得之和 / 开始时剩余之和。</summary>
    public static RingValue SearchRing(List<RunAccountDto>? accounts, List<SearchLiveEntry>? live)
    {
        if (accounts is null || accounts.Count == 0) return new(null, RingValue.Unknown);
        double gained = 0, target = 0;
        bool any = false, started = false;
        foreach (var a in accounts)
        {
            foreach (bool mobile in new[] { false, true })
            {
                var pool = SearchOf(a, mobile, live);
                if (pool.Target is { } t && pool.Gained is { } g) { gained += g; target += t; any = true; }
                started |= pool.Started;
            }
        }
        if (!any) return new(null, started ? "进行中" : RingValue.Unknown);
        if (target <= 0) return new(null, "无待搜积分");
        return new(Math.Clamp(gained / target, 0, 1), "");
    }

    /// <summary>
    /// 一批活动的「全部应做」拆开看：Results = 已有结果的项（已完成 + 未完成），Done = 其中已完成的，
    /// Pending = 日志宣布过计划项数的类别里还没做的。
    /// </summary>
    public readonly record struct TaskScope(int Results, int Done, int Pending)
    {
        /// <summary>全部应做 = 已有结果的项 + 还没做的。</summary>
        public int All => Results + Pending;
    }

    /// <summary>
    /// 按 use 筛出的一批活动（跨账号）的应做 / 已做 / 待做。
    /// 「还没做的」只能按类别逐一算：日志为某一类宣布了计划项数，就拿它减去这一类已有的结果。
    /// 不能拿「全部结果数」去比「某一类的计划数」——别的类别（如连签保护）的结果会把待做的项遮住。
    /// 宣布过的项里不可用的不算应做。
    /// </summary>
    public static TaskScope TaskScopeOf(List<RunAccountDto>? accounts, List<PlanEntry>? plan, Func<string?, bool> use)
    {
        var results = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var skipped = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int done = 0, total = 0;
        foreach (var a in accounts ?? new List<RunAccountDto>())
        {
            foreach (var x in a.Activities ?? new List<ActivityResultDto>())
            {
                if (!use(x.Activity)) continue;
                string key = a.Email.Trim() + "|" + (x.Activity ?? "").Trim();
                if (CountsTowardCompletion(x))
                {
                    total++;
                    if (IsCategory(x, "completed")) done++;
                    results[key] = results.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                else if (IsCategory(x, "unavailable"))
                {
                    skipped[key] = skipped.TryGetValue(key, out int m) ? m + 1 : 1;
                }
            }
        }

        int pending = 0;
        foreach (var p in plan ?? new List<PlanEntry>())
        {
            if (!use(p.Group)) continue;
            string key = p.Account.Trim() + "|" + p.Group.Trim();
            results.TryGetValue(key, out int seen);
            skipped.TryGetValue(key, out int unavailable);
            int gap = p.Remaining - unavailable - seen;
            if (gap > 0) pending += gap;
        }
        return new TaskScope(total, done, pending);
    }

    /// <summary>
    /// 绿环「每日任务」：已完成 / 全部应做（见 TaskScopeOf）。接口只上报做过的活动，
    /// 没有日志里的计划项数时，做到一半会先显示成「2 / 2」。
    /// </summary>
    public static RingValue TaskRing(List<RunAccountDto>? accounts, TaskGroup group, List<PlanEntry>? plan = null)
    {
        var scope = TaskScopeOf(accounts, plan, activity => GroupOf(activity) == group);
        if (scope.All == 0) return new(null, RingValue.Unknown);
        return new((double)scope.Done / scope.All, "");
    }

    /// <summary>一个账号本轮的打卡卡：接手了几张、做完几张、后端计划做几张。</summary>
    public readonly record struct PunchTally(int Taken, int Done, int Planned);

    /// <summary>
    /// 紫环「打卡奖励」：本次做完的卡 / 本次接手的卡，按张数算。
    /// 后端只接手它认为该做的卡（日志：Found N incomplete quest(s)；不计积分的卡按配置不做），
    /// 所以分母是计划做的那几张，不是账号的全部打卡卡——全部卡的步数在运行前后几乎不变，量不出这一次。
    /// 结果记录对不上具体的卡（它的 offerId 是子卡哈希），做没做过只能看日志里出现过步骤的那几张。
    /// </summary>
    public static RingValue PunchRing(List<RunAccountDto>? accounts, List<PlanEntry>? plan = null, List<PunchAttempt>? attempted = null)
    {
        if (accounts is null || accounts.Count == 0) return new(null, RingValue.Unknown);
        int taken = 0, done = 0, planned = 0;
        bool passed = false;
        foreach (var a in accounts)
        {
            var t = PunchTallyOf(a, plan, attempted);
            taken += t.Taken;
            done += t.Done;
            planned += t.Planned;
            passed |= a.Status is not ("running" or "starting") || HasResult(a, x => GroupOf(x.Activity) is TaskGroup.Quota or TaskGroup.Search);
        }
        if (planned == 0) return new(null, passed ? "无" : "未开始");
        return new((double)done / planned, "");
    }

    public static PunchTally PunchTallyOf(RunAccountDto? account, List<PlanEntry>? plan, List<PunchAttempt>? attempted)
    {
        if (account is null) return default;
        int taken = 0, done = 0;
        foreach (var card in account.PunchCards ?? new List<PunchCardDto>())
        {
            if (!PunchAttempted(account.Email, card.OfferId, attempted)) continue;
            taken++;
            if (CardComplete(card)) done++;
        }
        int planned = 0;
        foreach (var p in plan ?? new List<PlanEntry>())
        {
            if (GroupOf(p.Group) == TaskGroup.Punch && SameAccount(p.Account, account.Email)) planned += p.Remaining;
        }
        return new PunchTally(taken, done, Math.Max(planned, taken));
    }

    static bool CardComplete(PunchCardDto card) => card.Complete || (card.TotalSteps > 0 && card.CompletedSteps >= card.TotalSteps);

    static bool SameAccount(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>这张卡本轮有没有出现过步骤或处理记录。</summary>
    public static bool PunchAttempted(string? email, string? offerId, List<PunchAttempt>? attempted) =>
        PunchStepsOf(email, offerId, attempted) is not null;

    /// <summary>这张卡本轮试过的各步；没试过是 null（试过但日志里没说步骤名的是空表）。</summary>
    public static List<PunchStep>? PunchStepsOf(string? email, string? offerId, List<PunchAttempt>? attempted)
    {
        if (attempted is null || string.IsNullOrEmpty(offerId) || string.IsNullOrEmpty(email)) return null;
        foreach (var x in attempted)
        {
            if (string.Equals(x.OfferId, offerId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Account, email.Trim(), StringComparison.OrdinalIgnoreCase)) return x.Steps;
        }
        return null;
    }

    /// <summary>
    /// 一条打卡结果对应的那次尝试。结果记录不带标题，只能按时间找日志里最接近的一步
    /// （同一次尝试的「结果」和「步骤未确认」两行是挨着输出的）。
    /// </summary>
    public static (PunchAttempt Attempt, PunchStep Step)? PunchAttemptAt(List<PunchAttempt>? attempted, string? ts)
    {
        if (attempted is null || string.IsNullOrEmpty(ts) || !DateTimeOffset.TryParse(ts, out var at)) return null;
        (PunchAttempt, PunchStep)? best = null;
        double bestGap = 5;
        foreach (var a in attempted)
        {
            foreach (var step in a.Steps)
            {
                if (!DateTimeOffset.TryParse(step.At, out var stepAt)) continue;
                double gap = Math.Abs((stepAt - at).TotalSeconds);
                if (gap <= bestGap)
                {
                    bestGap = gap;
                    best = (a, step);
                }
            }
        }
        return best;
    }

    static double? Add(double? a, double? b) => a is { } x || b is { } y ? (a ?? 0) + (b ?? 0) : null;

    static bool HasResult(RunAccountDto account, Func<ActivityResultDto, bool> pred)
    {
        foreach (var x in account.Activities ?? new List<ActivityResultDto>())
        {
            if (pred(x)) return true;
        }
        return false;
    }

    static bool HasCategory(List<ActivityResultDto>? list, string activity)
    {
        if (list is null) return false;
        foreach (var x in list)
        {
            if (string.Equals(x.Activity, activity, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
