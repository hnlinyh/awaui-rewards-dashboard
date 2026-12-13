using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AwAUI.Svg;
using AwAUI.UI;
using RewardsApp;

namespace RewardsApp.Views;

/// <summary>总览视图的一行账号行进（Store.Accounts 按邮箱合并 Points / Run 的实时结果）。</summary>
public sealed class OverviewAccountRow
{
    public string Email = "—";
    /// <summary>头像循环样式：av1…av4。</summary>
    public string Avatar = "av1";
    /// <summary>头像字母：邮箱首字母大写。</summary>
    public string Letter = "?";
    /// <summary>小字副标题：`{地区} · {状态}`。</summary>
    public string Subtitle = "—";
    /// <summary>搜索进度：`已得 / 目标`，未知为「未确认 / ?」。</summary>
    public string SearchText = "未确认 / ?";
    /// <summary>搜索进度行内颜色（进行中蓝 / 已完成绿 / 空=未知）。</summary>
    public string SearchStyle = "";
    /// <summary>搜索进度未知时的 muted 附加 class。</summary>
    public string SearchCls = "muted";
    /// <summary>今日积分：`+N` 或「未确认 / ?」。</summary>
    public string PointsText = "未确认 / ?";
    public string PointsCls = "muted";
    /// <summary>右侧收益位：执行中… / +N / 待执行 / 异常。</summary>
    public string GainText = "待执行";
    public string GainStyle = "color:var(--ink-3)";
}

/// <summary>总览视图专用纯函数与投影工具（NativeAOT 安全，无反射）。</summary>
public static class OverviewHelp
{
    // ---- 区域 ----

    /// <summary>两字母区域代码 → 中文（US→美区 CN→国区 HK→港区 TW→台区，其他原样）。</summary>
    public static string RegionLabel(string? geo)
    {
        if (string.IsNullOrEmpty(geo) || geo == "auto") return "自动";
        return geo.ToUpperInvariant() switch
        {
            "US" => "美区",
            "CN" => "国区",
            "HK" => "港区",
            "TW" => "台区",
            var c => c,
        };
    }

    /// <summary>区域短名（美 / 国 / 港 / 台，其他原样），用于「来源」列。</summary>
    public static string RegionShort(string? geo)
    {
        if (string.IsNullOrEmpty(geo) || geo == "auto") return "自";
        return geo.ToUpperInvariant() switch
        {
            "US" => "美",
            "CN" => "国",
            "HK" => "港",
            "TW" => "台",
            var c => c,
        };
    }

    /// <summary>该区域是否正是 cap-row 的四地区之一。</summary>
    static bool RegionCode(string? geo, string code) =>
        !string.IsNullOrEmpty(geo) && string.Equals(geo, code, StringComparison.OrdinalIgnoreCase);

    /// <summary>某地区的账号余额之和；无账号「—」，有账号但余额全未知「未确认」。</summary>
    public static string RegionBalanceText(List<AccountSlotDto> slots, List<PointsAccountDto> points, string code)
    {
        var regionSlots = slots.Where(s => RegionCode(s.GeoLocale, code)).ToList();
        if (regionSlots.Count == 0) return "—";
        double sum = 0;
        bool any = false;
        foreach (var s in regionSlots)
        {
            var p = MatchEmail(points, s.Email);
            if (p is { PointsKnown: true, Balance: { } b }) { sum += b; any = true; }
        }
        return any ? Fmt.Num(sum) : "未确认";
    }

    // ---- 头像 ----

    /// <summary>邮箱首字母（大写）；空邮箱「?」。</summary>
    public static string Letter(string? email)
    {
        if (string.IsNullOrEmpty(email)) return "?";
        char c = email[0];
        return char.ToUpperInvariant(c).ToString();
    }

    /// <summary>按序号循环 av1…av4。</summary>
    public static string AvatarClass(int orderIndex)
    {
        int n = ((orderIndex % 4) + 4) % 4 + 1;
        return "av" + n.ToString(CultureInfo.InvariantCulture);
    }

    // ---- 状态 ----

    /// <summary>运行状态 → 中文（与 Fmt.StatusLabel 一致，未开始显示「等待执行」）。</summary>
    public static string StatusText(string? status) => status switch
    {
        "running" => "运行中",
        "starting" => "启动中",
        "stopping" => "停止中",
        "completed" => "已完成",
        "partial" => "部分失败",
        "failed" => "失败",
        "interrupted" => "中断",
        "cancelled" => "已取消",
        "skipped" => "已跳过",
        null or "" => "等待执行",
        var s => s,
    };

    /// <summary>连签伙伴标识 → 中文名（bing→必应搜索连签 / dailyset→每日任务连签 / bingapp→必应 App 连签）。</summary>
    public static string StreakName(StreakDto st) => st.Partner switch
    {
        "bing" => "必应搜索连签",
        "dailyset" => "每日任务连签",
        "bingapp" => "必应 App 连签",
        _ => string.IsNullOrEmpty(st.Label) ? st.Partner : st.Label!,
    };

    // ---- 搜索进度 ----
    // 各环各行的口径都在 ActivityRules 里；这里只做展示层的拼接。

    // ---- 行投影 ----

    static T? MatchEmail<T>(List<T> list, string email) where T : class
    {
        foreach (var item in list)
        {
            string? e = item switch
            {
                PointsAccountDto p => p.Email,
                RunAccountDto r => r.Email,
                AccountSlotDto s => s.Email,
                _ => null,
            };
            if (string.Equals(e, email, StringComparison.OrdinalIgnoreCase)) return item;
        }
        return null;
    }

    /// <summary>按 Store.Accounts 顺序构建账号行进行；无槽位时退回 Points 账号列表。</summary>
    public static List<OverviewAccountRow> BuildRows(
        List<AccountSlotDto> slots, List<PointsAccountDto> points, RunSummaryDto? run, List<SearchLiveEntry>? live = null)
    {
        var rows = new List<OverviewAccountRow>();
        var runAccs = run?.Accounts ?? new List<RunAccountDto>();

        // 账号清单：优先 Store.Accounts；为空则用 Points 账号。
        var ordered = new List<(string email, string? geo, int level)>();
        if (slots.Count > 0)
        {
            foreach (var s in slots.OrderBy(s => s.Index))
                ordered.Add((s.Email, s.GeoLocale, s.Level ?? 0));
        }
        else
        {
            foreach (var p in points)
                ordered.Add((p.Email, null, p.Level ?? 0));
        }

        int order = 0;
        foreach (var (email, geo, _) in ordered)
        {
            var p = MatchEmail(points, email);
            var r = MatchEmail(runAccs, email);

            var row = new OverviewAccountRow
            {
                Email = email,
                Avatar = AvatarClass(order),
                Letter = Letter(email),
                Subtitle = RegionLabel(geo) + " · " + StatusText(r?.Status),
            };

            // 搜索进度：本次已得 / 本次开始时还差（桌面 + 移动两路合计）。
            var search = SearchSummaryOf(r, live);
            row.SearchText = search.text;
            row.SearchCls = "";
            row.SearchStyle = search.style;
            // 没有运行数据时退回积分快照里的搜索积分（只有已得，没有目标）。
            if (r is null && search.text == "未确认 / ?" && p?.SearchSummary?.Total is { } only)
            {
                row.SearchText = Fmt.Num(only);
                row.SearchCls = "";
            }

            // 今日积分
            double? collected = p?.Collected ?? r?.CollectedPoints ?? r?.Live?.Gained;
            if (collected is { } c)
            {
                row.PointsText = Fmt.Signed(c);
                row.PointsCls = "";
            }

            // 右侧收益位
            switch (r?.Status)
            {
                case "running":
                case "starting":
                    row.GainText = "执行中…";
                    row.GainStyle = "";
                    break;
                case "completed":
                    row.GainText = collected is { } c2 ? Fmt.Signed(c2) : "已完成";
                    row.GainStyle = "";
                    break;
                case "failed":
                case "interrupted":
                    row.GainText = "异常";
                    row.GainStyle = "";
                    break;
                default:
                    row.GainText = "待执行";
                    row.GainStyle = "color:var(--ink-3)";
                    break;
            }

            rows.Add(row);
            order++;
        }

        return rows;
    }

    // ---- 搜索进度文字 ----

    /// <summary>一个账号两路搜索合计的「已得 / 目标」；拿不到数字时说明到哪一步了（进行中 / 不可用）。</summary>
    public static (string text, string style) SearchSummaryOf(RunAccountDto? account, List<SearchLiveEntry>? live)
    {
        if (account is null) return ("未确认 / ?", "");
        var desk = ActivityRules.SearchOf(account, false, live);
        var mob = ActivityRules.SearchOf(account, true, live);
        double? target = AddNullable(desk.Target, mob.Target);
        double? gained = AddNullable(desk.Gained, mob.Gained);
        bool started = desk.Started || mob.Started;

        if (target is { } t && gained is { } g)
        {
            if (t <= 0) return ("无需搜索", "");
            bool done = g >= t;
            return (Fmt.Num(g) + " / " + Fmt.Num(t), done ? "color:var(--green-ink)" : started ? "color:var(--blue-ink)" : "");
        }
        if (started) return ("进行中", "color:var(--blue-ink)");
        // 两路都没有可搜的积分，且都明确是账号没提供，才说不可用。
        if (target is null && desk.Unavailable && mob.Unavailable) return ("不可用", "");
        return ("未确认 / ?", "");
    }

    static double? AddNullable(double? a, double? b) => a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;

    // ---- 今日待办 ----

    /// <summary>「今日待办」的一行：一类任务的当前状态。</summary>
    public sealed class TodoRow
    {
        public string Name = "";
        public string Text = "";
        /// <summary>badge b-green（完成）/ b-orange（有未完成）/ b-blue（进行中）/ b-skip（未开始、无、不可用）。</summary>
        public string BadgeClass = "badge b-skip";
    }

    /// <summary>
    /// 按类别各给一行状态。接口只上报做过的活动：没做的既没有记录也没有名字，只有日志在开始做时
    /// 说过「还剩几项」。所以全部应做 = 已有结果的项 + 还没做的（按类别算，ActivityRules.TaskScopeOf），
    /// 没做的只计数；「一行记录都没有」要靠任务阶段是否已经过来区分「无」和「未开始」。
    /// </summary>
    public static List<TodoRow> BuildTodo(
        List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, List<PlanEntry>? plan = null, List<PunchAttempt>? attempted = null)
    {
        var rows = new List<TodoRow>();
        if (accounts is null || accounts.Count == 0) return rows;

        bool passed = WebTasksPassed(accounts);
        bool active = Active(accounts);
        rows.Add(GroupRow("每日任务集",
            CountWhere(accounts, x => SameActivity(x.Activity, "daily-set")),
            ActivityRules.TaskScopeOf(accounts, plan, activity => SameActivity(activity, "daily-set")).Pending,
            active, passed));
        rows.Add(GroupRow("额外活动",
            CountWhere(accounts, x => ActivityRules.GroupOf(x.Activity) == TaskGroup.Task && !SameActivity(x.Activity, "daily-set")),
            ActivityRules.TaskScopeOf(accounts, plan, activity => !SameActivity(activity, "daily-set") && ActivityRules.GroupOf(activity) == TaskGroup.Task).Pending,
            active, passed));
        rows.Add(PunchTodo(accounts, passed, plan, attempted, active));
        rows.Add(SearchTodo(accounts, live, false));
        rows.Add(SearchTodo(accounts, live, true));
        return rows;
    }

    /// <summary>本轮运行是否还在跑：没做完的项算「进行中」还是「未完成」，取决于它。</summary>
    public static bool Active(List<RunAccountDto> accounts)
    {
        foreach (var a in accounts)
        {
            if (a.Status is "running" or "starting") return true;
        }
        return false;
    }

    /// <summary>网页任务阶段是否已经过去：浏览器模式里搜索配额标记在网页任务之后才记录；账号跑完也算。</summary>
    static bool WebTasksPassed(List<RunAccountDto> accounts)
    {
        foreach (var a in accounts)
        {
            if (a.Status is not ("running" or "starting")) return true;
            foreach (var x in a.Activities ?? new List<ActivityResultDto>())
            {
                var group = ActivityRules.GroupOf(x.Activity);
                if (group == TaskGroup.Quota || group == TaskGroup.Search) return true;
            }
        }
        return false;
    }

    static (int done, int incomplete, int unavailable) CountWhere(List<RunAccountDto> accounts, Func<ActivityResultDto, bool> pred)
    {
        int done = 0, incomplete = 0, unavailable = 0;
        foreach (var a in accounts)
        {
            foreach (var x in a.Activities ?? new List<ActivityResultDto>())
            {
                if (!pred(x)) continue;
                if (ActivityRules.IsCategory(x, "completed")) done++;
                else if (ActivityRules.IsCategory(x, "incomplete")) incomplete++;
                else if (ActivityRules.IsCategory(x, "unavailable")) unavailable++;
            }
        }
        return (done, incomplete, unavailable);
    }

    static bool SameActivity(string? activity, string expected) =>
        string.Equals((activity ?? "").Trim(), expected, StringComparison.OrdinalIgnoreCase);

    /// <param name="pending">日志宣布过、这一类还没做的项数（ActivityRules.TaskScopeOf）。</param>
    static TodoRow GroupRow(
        string name, (int done, int incomplete, int unavailable) count, int pending, bool active, bool passed)
    {
        int results = count.done + count.incomplete;
        // 全部应做 = 已有结果的项 + 还没做的：做到一半不会先显示成「2 / 2」。
        int all = results + pending;
        if (all > 0)
        {
            string text = count.done + " / " + all;
            if (pending > 0) text += " · " + pending + " 项待做";
            if (count.unavailable > 0) text += " · " + count.unavailable + " 项不可用";
            return new TodoRow
            {
                Name = name,
                Text = text,
                // 运行已经停了却还有没做的，按未完成算。
                BadgeClass = count.incomplete > 0 || (pending > 0 && !active) ? "badge b-orange"
                    : pending > 0 ? "badge b-blue"
                    : "badge b-green",
            };
        }
        if (count.unavailable > 0) return new TodoRow { Name = name, Text = "不可用" };
        return new TodoRow { Name = name, Text = passed ? "无" : "未开始" };
    }

    static TodoRow PunchTodo(List<RunAccountDto> accounts, bool passed, List<PlanEntry>? plan, List<PunchAttempt>? attempted, bool active)
    {
        int taken = 0, done = 0, planned = 0;
        foreach (var a in accounts)
        {
            var t = ActivityRules.PunchTallyOf(a, plan, attempted);
            taken += t.Taken;
            done += t.Done;
            planned += t.Planned;
        }
        // 口径同紫环：本次做完的卡 / 本次接手的卡。后端只接手它认为该做的卡，账号里其余的卡不算今天的待办。
        if (planned == 0) return new TodoRow { Name = "打卡任务", Text = passed ? "无" : "未开始" };
        string text = done + " / " + planned + " 张";
        if (planned > taken) text += " · " + (planned - taken) + " 张待做";
        return new TodoRow
        {
            Name = "打卡任务",
            Text = text,
            // 计划里的卡都接手过了，这一类就做完了：有没做成的按未完成算，哪怕运行还在跑别的。
            BadgeClass = done == planned ? "badge b-green" : planned > taken && active ? "badge b-blue" : "badge b-orange",
        };
    }

    /// <summary>一路搜索（各账号合计）的「已得 / 开始时剩余」文字与徽章。</summary>
    public static TodoRow SearchTodo(List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, bool mobile)
    {
        string name = mobile ? "移动搜索" : "桌面搜索";
        double? target = null, gained = null;
        bool started = false, offered = false, unavailable = true;
        foreach (var a in accounts ?? new List<RunAccountDto>())
        {
            var pool = ActivityRules.SearchOf(a, mobile, live);
            target = AddNullable(target, pool.Target);
            gained = AddNullable(gained, pool.Gained);
            started |= pool.Started;
            if (pool.Target is null && !pool.Started) continue;
            offered = true;
        }
        // 所有账号都没提供这一路搜索才算不可用。
        unavailable = !offered && accounts is { Count: > 0 } known && AllUnavailable(known, mobile);

        if (target is null) return new TodoRow { Name = name, Text = unavailable ? "不可用" : "未确认" };
        if (gained is null) return new TodoRow { Name = name, Text = "进行中", BadgeClass = "badge b-blue" };
        bool complete = gained.Value >= target.Value;
        string text = Fmt.Num(gained.Value) + " / " + Fmt.Num(target.Value) + " 分";
        return new TodoRow
        {
            Name = name,
            Text = text,
            BadgeClass = complete ? "badge b-green" : started ? "badge b-blue" : "badge b-skip",
        };
    }

    static bool AllUnavailable(List<RunAccountDto> accounts, bool mobile)
    {
        string marker = mobile ? "mobile-search-quota" : "desktop-search-quota";
        foreach (var a in accounts)
        {
            bool found = false;
            foreach (var x in a.Completion?.Unavailable ?? new List<ActivityResultDto>())
            {
                if (SameActivity(x.Activity, marker)) { found = true; break; }
            }
            if (!found) return false;
        }
        return accounts.Count > 0;
    }

    // ---- 任务明细 ----

    /// <summary>任务明细里的一条活动结果。</summary>
    public sealed class TaskRow
    {
        public string Key = "";
        public string Name = "";
        /// <summary>标题（每日任务卡片名）或原因说明。</summary>
        public string Detail = "";
        public string Outcome = "";
        public string BadgeClass = "badge b-skip";
        public string PointsText = "";
        public string TimeText = "";
        /// <summary>多账号时标出归属（邮箱 @ 前的部分）。</summary>
        public string Account = "";
    }

    /// <summary>任务明细里的一张打卡卡。</summary>
    public sealed class PunchRow
    {
        public string Key = "";
        public string Title = "";
        public string Outcome = "";
        public string BadgeClass = "badge b-skip";
        public string StepsText = "";
        /// <summary>进度条宽度（百分比）。</summary>
        public int Pct;
        public string PointsText = "";
        /// <summary>多账号时标出归属。</summary>
        public string Account = "";
    }

    /// <summary>任务明细里的一个连签。</summary>
    public sealed class StreakRow
    {
        public string Key = "";
        public string Name = "";
        public string Today = "";
        public string BadgeClass = "badge b-skip";
        public string Detail = "";
        /// <summary>多账号时标出归属。</summary>
        public string Account = "";
    }

    /// <summary>本次运行的全部活动结果，最新在上。</summary>
    public static List<TaskRow> BuildTaskRows(
        List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, List<PunchAttempt>? attempted = null)
    {
        var rows = new List<TaskRow>();
        if (accounts is null) return rows;
        bool multi = accounts.Count > 1;

        foreach (var a in accounts)
        {
            string owner = multi ? UiHelp.ShortEmail(a.Email) : "";
            foreach (var x in a.Activities ?? new List<ActivityResultDto>())
            {
                string activity = x.Activity ?? "";
                string name = ActivityRules.Label(activity, x.Platform);
                string outcome, badge, detail;

                if (ActivityRules.GroupOf(activity) == TaskGroup.Quota)
                {
                    // 配额标记不是搜索结果：它只说明这一路搜索能不能做，状态跟搜索进度走。
                    bool ok = ActivityRules.IsCategory(x, "completed");
                    var pool = ActivityRules.SearchOf(a, ActivityRules.IsMobilePlatform(activity), live);
                    string state = pool.State;
                    outcome = !ok ? "不可用"
                        : state == "done" ? "已完成"
                        : state == "running" ? "进行中" : "待执行";
                    badge = !ok ? "badge b-skip"
                        : state == "done" ? "badge b-green"
                        : state == "running" ? "badge b-blue" : "badge b-skip";
                    detail = !ok
                        ? ReasonOf(x)
                        : pool.Target is { } left ? "配额可用 · 还差 " + Fmt.Num(left) + " 分" : "配额可用";
                }
                else
                {
                    outcome = ActivityRules.OutcomeText(x.Category);
                    badge = ActivityRules.OutcomeClass(x.Category);
                    detail = ActivityRules.GroupOf(activity) == TaskGroup.Punch
                        ? PunchDetail(a, attempted, x)
                        : x.Title is { Length: > 0 } title ? title : ReasonOf(x);
                }

                rows.Add(new TaskRow
                {
                    Key = x.OperationId is { Length: > 0 } op ? op : activity + "#" + rows.Count + "#" + x.Ts,
                    Name = name,
                    Detail = detail,
                    Outcome = outcome,
                    BadgeClass = badge,
                    PointsText = x.PointsGained is { } p && p > 0 ? "+" + Fmt.Num(p) : "",
                    TimeText = Fmt.TimeShort(x.Ts),
                    Account = owner,
                });
            }
        }

        rows.Reverse();
        return rows;
    }

    /// <summary>一条结果的中文原因；后端没有对应说法时退回它的原话。</summary>
    static string ReasonOf(ActivityResultDto x)
    {
        if (ActivityRules.IsCategory(x, "unavailable") && SameActivity(x.Activity, "mobile-search-quota"))
            return "该地区未提供";
        return ActivityRules.ReasonText(x.Category, x.Reason) ?? x.Message ?? "";
    }

    /// <summary>
    /// 打卡结果的说明。结果记录不带标题：按时间对上日志里的那次尝试，给出「卡名 · 步骤名」；对不上就只有原因。
    /// </summary>
    public static string PunchDetail(RunAccountDto account, List<PunchAttempt>? attempted, ActivityResultDto x)
    {
        if (x.Title is { Length: > 0 } title) return title;
        if (ActivityRules.PunchAttemptAt(attempted, x.Ts) is not { } hit) return ReasonOf(x);
        return PunchCardTitle(account, hit.Attempt.OfferId) + " · " + hit.Step.Name;
    }

    static string PunchCardTitle(RunAccountDto account, string offerId)
    {
        foreach (var card in account.PunchCards ?? new List<PunchCardDto>())
        {
            if (string.Equals(card.OfferId, offerId, StringComparison.OrdinalIgnoreCase) && card.Title is { Length: > 0 } t) return t;
        }
        return "打卡任务";
    }

    /// <param name="plan">日志宣布过的计划做几张。</param>
    /// <param name="attempted">本轮运行里试过的卡（只认得出日志里出现过的）。</param>
    /// <param name="active">本轮运行是否还在跑：没碰过的卡在运行期间是「未开始」，运行结束了（或计划里的卡都接手过了）才是「跳过」。</param>
    public static List<PunchRow> BuildPunchRows(
        List<RunAccountDto>? accounts, List<PlanEntry>? plan = null, List<PunchAttempt>? attempted = null, bool active = false)
    {
        var rows = new List<PunchRow>();
        if (accounts is null) return rows;
        bool multi = accounts.Count > 1;
        foreach (var a in accounts)
        {
            string owner = multi ? UiHelp.ShortEmail(a.Email) : "";
            var scope = ActivityRules.PunchTallyOf(a, plan, attempted);
            // 后端宣布过计划、计划里的卡也都接手过了，或者运行已经结束：这时候还没碰过的卡，就是后端按配置不做的。
            // 计划还不知道时不能这么说——它们多半只是还没轮到。
            bool settled = !active || (scope.Planned > 0 && scope.Taken >= scope.Planned);
            foreach (var card in a.PunchCards ?? new List<PunchCardDto>())
            {
                bool complete = card.Complete || (card.TotalSteps > 0 && card.CompletedSteps >= card.TotalSteps);
                bool tried = ActivityRules.PunchAttempted(a.Email, card.OfferId, attempted);
                var steps = ActivityRules.PunchStepsOf(a.Email, card.OfferId, attempted);
                string lastStep = !complete && steps is { Count: > 0 } ? steps[^1].Name : "";
                int pct = card.TotalSteps > 0 ? (int)Math.Round(100.0 * Math.Min(card.CompletedSteps, card.TotalSteps) / card.TotalSteps) : 0;
                rows.Add(new PunchRow
                {
                    Key = card.OfferId is { Length: > 0 } id ? id : card.Title + "#" + rows.Count,
                    Title = card.Title ?? "未命名打卡卡",
                    Outcome = complete ? "已完成" : tried ? "未完成" : settled ? "跳过" : "未开始",
                    BadgeClass = complete ? "badge b-green" : tried ? "badge b-orange" : "badge b-skip",
                    StepsText = card.TotalSteps > 0
                        ? card.CompletedSteps + " / " + card.TotalSteps + " 步" + (lastStep.Length > 0 ? " · 试过「" + lastStep + "」" : "")
                        : "步数未知",
                    Pct = pct,
                    PointsText = card.PointsGained is { } g && g > 0
                        ? "+" + Fmt.Num(g)
                        : card.PointsAvailable is { } avail && avail > 0 && !complete ? "可赚 " + Fmt.Num(avail) + " 分" : "",
                    Account = owner,
                });
            }
        }
        return rows;
    }

    public static List<StreakRow> BuildStreakRows(List<RunAccountDto>? accounts)
    {
        var rows = new List<StreakRow>();
        if (accounts is null) return rows;
        bool multi = accounts.Count > 1;
        foreach (var a in accounts)
        {
            string owner = multi ? UiHelp.ShortEmail(a.Email) : "";
            foreach (var st in a.Streaks ?? new List<StreakDto>())
            {
                rows.Add(new StreakRow
                {
                    Key = a.Email + "|" + st.Partner,
                    Name = StreakName(st),
                    Today = !st.IsEnabled ? "未启用" : st.CompletedToday ? "今日已完成" : "今日未完成",
                    BadgeClass = !st.IsEnabled || !st.CompletedToday ? "badge b-skip" : "badge b-green",
                    Detail = "活动 " + st.ActivitiesCompleted + " / " + st.ActivitiesTotal
                           + " · 第 " + st.CurrentDay + " / " + st.TotalDays + " 天",
                    Account = owner,
                });
            }
        }
        return rows;
    }

    /// <summary>搜索已经做完的账号数：以搜索这一路的状态为准，配额标记不算做完。</summary>
    public static int SearchDoneCount(List<RunAccountDto>? accounts, List<SearchLiveEntry>? live)
    {
        int n = 0;
        foreach (var a in accounts ?? new List<RunAccountDto>())
        {
            if (ActivityRules.SearchOf(a, false, live).State == "done"
                || ActivityRules.SearchOf(a, true, live).State == "done") n++;
        }
        return n;
    }

    /// <summary>一路搜索（各账号合计）的进度条比例；拿不到数字时 null。</summary>
    public static double? SearchPoolRatio(List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, bool mobile)
    {
        double? target = null, gained = null;
        foreach (var a in accounts ?? new List<RunAccountDto>())
        {
            var pool = ActivityRules.SearchOf(a, mobile, live);
            target = AddNullable(target, pool.Target);
            gained = AddNullable(gained, pool.Gained);
        }
        return target is { } t && t > 0 && gained is { } g ? Math.Clamp(g / t, 0, 1) : null;
    }

    /// <summary>任务明细「搜索」块的一行：一路搜索的状态与进度。</summary>
    public sealed class SearchRow
    {
        public string Name = "";
        /// <summary>状态徽章：已完成 / 进行中 / 未完成 / 未开始 / 不可用 / 未确认。</summary>
        public string Text = "";
        public string BadgeClass = "badge b-skip";
        /// <summary>进度小字：已得 / 剩余，正在做时带上第几次与下一次时间。</summary>
        public string Sub = "";
        public int Pct;
    }

    public static List<SearchRow> BuildSearchRows(
        List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, RunTaskInfo? current, DateTimeOffset? nextAt)
    {
        var rows = new List<SearchRow>();
        foreach (bool mobile in new[] { false, true })
        {
            string name = mobile ? "移动搜索" : "桌面搜索";
            string state = PooledSearchState(accounts, live, mobile);
            var progress = SearchTodo(accounts, live, mobile);
            var row = new SearchRow
            {
                Name = name,
                Sub = progress.Text,
                Pct = (int)Math.Round((SearchPoolRatio(accounts, live, mobile) ?? 0) * 100),
            };
            switch (state)
            {
                case "done": row.Text = "已完成"; row.BadgeClass = "badge b-green"; break;
                case "running": row.Text = "进行中"; row.BadgeClass = "badge b-blue"; break;
                case "partial": row.Text = "未完成"; row.BadgeClass = "badge b-orange"; break;
                case "pending": row.Text = "未开始"; break;
                case "unavailable": row.Text = "不可用"; break;
                default: row.Text = "未确认"; break;
            }

            if (state == "running")
            {
                int performed = 0;
                foreach (var a in accounts ?? new List<RunAccountDto>())
                {
                    var entry = ActivityRules.LiveFor(live, a.Email, mobile);
                    if (entry is { Performed: > 0 } e && e.Performed > performed) performed = e.Performed;
                }
                if (performed > 0) row.Sub += " · 已搜 " + performed + " 次";
                if (current is { Text: { Length: > 0 } } task && task.Text.StartsWith(name, StringComparison.Ordinal)
                    && nextAt is { } at && at > DateTimeOffset.UtcNow)
                {
                    row.Sub += " · 下一次约 " + at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                }
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>一路搜索在各账号上的合计状态。</summary>
    static string PooledSearchState(List<RunAccountDto>? accounts, List<SearchLiveEntry>? live, bool mobile)
    {
        int total = 0, done = 0, running = 0, pending = 0, unavailable = 0;
        bool partial = false;
        foreach (var a in accounts ?? new List<RunAccountDto>())
        {
            var pool = ActivityRules.SearchOf(a, mobile, live);
            total++;
            switch (pool.State)
            {
                case "done": done++; break;
                case "running": running++; break;
                case "pending": pending++; break;
                case "unavailable": unavailable++; break;
            }
            if (pool.Gained is { } g && g > 0 && pool.State is not ("done" or "running")) partial = true;
        }
        if (running > 0) return "running";
        if (total > 0 && done + unavailable == total && done > 0) return "done";
        if (total > 0 && unavailable == total) return "unavailable";
        if (partial || done > 0) return "partial";
        if (pending > 0) return "pending";
        return "unknown";
    }

    // ---- 格式化 ----

    /// <summary>今天的中文日期，如「2026年12月12日 星期六」。</summary>
    public static string TodayLabel()
    {
        var now = DateTime.Now;
        string week = now.DayOfWeek switch
        {
            DayOfWeek.Monday => "星期一",
            DayOfWeek.Tuesday => "星期二",
            DayOfWeek.Wednesday => "星期三",
            DayOfWeek.Thursday => "星期四",
            DayOfWeek.Friday => "星期五",
            DayOfWeek.Saturday => "星期六",
            _ => "星期日",
        };
        return $"{now.Year}年{now.Month}月{now.Day}日 {week}";
    }

    /// <summary>ISO 时间 → 本地 HH:mm；不可解析「—」。</summary>
    public static string TimeHm(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || !DateTimeOffset.TryParse(iso, out var d)) return "—";
        return d.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>比例 → 百分比文字；null「未确认 / ?」。</summary>
    public static string PctText(double? ratio)
    {
        if (ratio is not { } r) return "未确认 / ?";
        return ((int)Math.Round(r * 100)).ToString(CultureInfo.InvariantCulture) + "%";
    }

    // ---- 动态圆环 SVG ----

    const double C86 = 540.4;   // 2π·86
    const double C64 = 402.1;   // 2π·64
    const double C42 = 263.9;   // 2π·42

    /// <summary>一段弧：dasharray 写成「弧长 周长」而不是用 dashoffset——AwAUI.Svg 对 dashoffset 的方向与浏览器相反，
    /// 浏览器写法在这里会让弧从别处起画。比例不足 0.5% 时不画（round 线帽会把零长度的弧画成一个点）。</summary>
    static void AppendArc(StringBuilder sb, string stroke, double circumference, double? ratio)
    {
        double r = ratio ?? 0;
        if (r <= 0.005) return;
        if (r > 1) r = 1;
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"").Append((circumference / (2 * Math.PI)).ToString("0", CultureInfo.InvariantCulture))
          .Append("\" stroke=\"").Append(stroke)
          .Append("\" stroke-dasharray=\"").Append((circumference * r).ToString("0.0", CultureInfo.InvariantCulture))
          .Append(' ').Append(circumference.ToString("0.0", CultureInfo.InvariantCulture)).Append("\"/>");
    }

    /// <summary>
    /// 三环进度图：viewBox 0 0 200 200，rotate(-90) 让弧从 12 点起顺时针画。
    /// 颜色直接写 stroke 属性（SvgDocument 内部节点选不到全局 CSS），夜间用夜间 token 值。
    /// 比例 null 或 0 时只有轨道。
    /// </summary>
    public static SvgDocument BuildRingsDoc(bool dark, double? blue, double? green, double? purple)
    {
        string track = dark ? "#3A3A3C" : "#EDEEF1";
        string cBlue = dark ? "#0A84FF" : "#007AFF";
        string cGreen = dark ? "#30D158" : "#34C759";
        string cPurple = dark ? "#BF5AF2" : "#AF52DE";

        var sb = new StringBuilder(640);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 200\">");
        sb.Append("<g transform=\"rotate(-90 100 100)\" fill=\"none\" stroke-linecap=\"round\" stroke-width=\"14\">");
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"86\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cBlue, C86, blue);
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"64\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cGreen, C64, green);
        sb.Append("<circle cx=\"100\" cy=\"100\" r=\"42\" stroke=\"").Append(track).Append("\"/>");
        AppendArc(sb, cPurple, C42, purple);
        sb.Append("</g></svg>");

        try
        {
            return SvgDocument.Parse(sb.ToString(), ImagingSvgImageResolver.DefaultOptions);
        }
        catch
        {
            // 兜底：一张只有空轨道的文档，绝不返回 null。
            const string empty = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 200\"><g fill=\"none\"></g></svg>";
            return SvgDocument.Parse(empty, ImagingSvgImageResolver.DefaultOptions);
        }
    }
}
