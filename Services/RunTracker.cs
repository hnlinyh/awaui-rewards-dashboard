using System;
using System.Collections.Generic;
using System.Globalization;
using RewardsApp.Views;

namespace RewardsApp;

/// <summary>运行条「当前任务」那一格：本轮运行此刻在做什么。</summary>
public sealed record RunTaskInfo(string Account, string Text);

/// <summary>一个账号、一路搜索的实时进度，由后端日志推出（接口在搜索阶段不输出这些数据）。</summary>
public sealed record SearchLiveEntry(string Email, bool Mobile, double? Target, double? Remaining, bool Started, bool Finished, int Performed)
{
    /// <summary>本次已得 = 开始时还差 − 最近一次核对时还差。</summary>
    public double? Gained => Target is { } t && Remaining is { } r ? Math.Max(0, t - r) : null;
}

/// <summary>
/// 日志在开始做一类任务时宣布的项数：这个账号的这一类还剩几项要做（`Started solving … | remaining=N`）。
/// 接口只上报做过的活动，这是唯一能知道「一共几项」的地方。
/// </summary>
public sealed record PlanEntry(string Account, string Group, int Remaining);

/// <summary>一张打卡卡里试过的一步。它和这条尝试的结果记录挨着输出，按时间能对上是哪条结果。</summary>
public sealed record PunchStep(string Name, string At);

/// <summary>
/// 本轮运行里试着做过的一张打卡卡。结果记录里的 offerId 是子卡的哈希（card:…），对不上打卡卡的编号，
/// 哪些卡试过只能靠日志（PUNCHCARD-BROWSER 的步骤与处理记录）。
/// </summary>
public sealed record PunchAttempt(string Account, string OfferId, List<PunchStep> Steps);

/// <summary>本轮运行此刻的快照，一起换：在做什么、搜索进度、各类任务还剩几项、试过哪些打卡卡。</summary>
public sealed record RunSnapshot(RunTaskInfo? Task, List<SearchLiveEntry> Search, List<PlanEntry> Plan, List<PunchAttempt> Attempted)
{
    public static readonly RunSnapshot Empty = new(null, new(), new(), new());
}

/// <summary>
/// 从本轮运行的日志里读出接口没有的东西：此刻在做什么、搜索进行到哪了、一类任务一开始还剩几项。
/// 只认日志的标题与消息前缀，按 id 顺序喂入；每条只处理一次。
/// </summary>
public sealed class RunTracker
{
    sealed class SearchState
    {
        public string Email = "";
        public bool Mobile;
        public double? Target;
        public double? Remaining;
        public bool Started;
        public bool Finished;
        public int Performed;
    }

    string? _runId;
    long _lastId;
    RunTaskInfo? _task;
    readonly Dictionary<string, SearchState> _search = new();
    // 一类任务第一次开始做时的剩余项数；同一轮里之后再开始（补做剩下的）不改它。
    readonly Dictionary<string, PlanEntry> _plan = new();
    // 本轮运行里出现过步骤或处理记录的打卡卡：账号|卡编号 → 试过的步骤。
    readonly Dictionary<string, List<PunchStep>> _attempted = new();
    // 本轮运行见过的全部日志。全量刷新只拉最近 300 条，更早读到的进度靠它留着。
    readonly SortedDictionary<long, LogEntryDto> _seen = new();
    bool _replaying;

    public RunTaskInfo? Task => _task;

    public void Reset()
    {
        _runId = null;
        _task = null;
        _search.Clear();
        _plan.Clear();
        _attempted.Clear();
    }

    /// <summary>喂一条日志；返回给人看的内容是否变了。</summary>
    public bool Track(LogEntryDto entry)
    {
        // 同一条日志可能从 SSE 和全量刷新各来一次。
        if (entry.Id > 0 && entry.Id <= _lastId) return false;

        if (entry.Id > 0 && !_replaying) _seen[entry.Id] = entry;

        bool changed = false, searchChanged = false;
        string user = entry.User ?? "";

        // 换了一轮运行：上一轮的状态全部作废，上一轮的日志也不再留（重放时不清：Rebuild 已经清过）。
        if (!string.IsNullOrEmpty(entry.RunId) && !string.Equals(entry.RunId, _runId, StringComparison.Ordinal))
        {
            _task = null;
            _search.Clear();
            _plan.Clear();
            _attempted.Clear();
            _runId = entry.RunId;
            changed = true;
            if (!_replaying) ForgetOtherRuns();
        }

        void Set(string text)
        {
            if (_task is { } t && t.Text == text && t.Account == user) return;
            _task = new RunTaskInfo(user, text);
            changed = true;
        }

        string title = entry.Title ?? "";
        string message = entry.Message ?? "";
        bool mobile = ActivityRules.IsMobilePlatform(entry.Platform);
        string searchName = mobile ? "移动搜索" : "桌面搜索";

        switch (title)
        {
            case "ACCOUNT-START":
                if (message.StartsWith("Starting account", StringComparison.Ordinal)) Set("登录账号");
                break;

            case "LOGIN":
                if (message.StartsWith("Starting login", StringComparison.Ordinal)) Set("登录账号");
                break;

            case "GET-REWARD-SESSION":
                if (message.StartsWith("Bootstrapping", StringComparison.Ordinal)) Set("读取账号数据");
                break;

            case "BROWSER-TASKS":
                if (message.StartsWith("Starting flyout", StringComparison.Ordinal)) Set("任务面板");
                else if (message.StartsWith("Starting /earn", StringComparison.Ordinal)) Set("剩余任务页");
                else if (message.StartsWith("Completed flyout", StringComparison.Ordinal)) Set("网页任务完成");
                break;

            case "DAILY-SET":
            case "MORE-PROMOTIONS":
            case "APP-PROMOTIONS":
                // Started solving "Daily Set" items | remaining=3
                if (message.StartsWith("Started solving", StringComparison.Ordinal))
                {
                    string groupId = title.ToLowerInvariant();
                    string name = ActivityRules.Label(groupId);
                    var left = Int(Field(message, "remaining"));
                    if (left is int planned && Plan(user, groupId, planned)) changed = true;
                    Set(left is int n && n > 0 ? name + "（剩余 " + n + " 项）" : name);
                }
                break;

            case "PUNCHCARD":
            case "PUNCHCARD-BROWSER":
                // Found 2 incomplete quest(s) | apiMatched=…
                if (message.StartsWith("Found ", StringComparison.Ordinal))
                {
                    var n = Int(LeadingDigits(message, 6));
                    if (n is int found && Plan(user, "punchcard", found)) changed = true;
                    Set(n is int c ? "打卡任务（" + c + " 张未完成）" : "打卡任务");
                }
                // Step completion not yet confirmed | quest=… | step="AI个性化礼物" | …
                else if (message.StartsWith("Step completion not yet confirmed", StringComparison.Ordinal))
                {
                    var step = Field(message, "step");
                    if (Attempt(user, Field(message, "quest"), step, entry.Ts)) changed = true;
                    Set(step is { Length: > 0 } s ? "打卡任务 · " + s : "打卡任务");
                }
                // No further available steps | offerId=… | … / Quest processed | offerId=…
                else if (message.StartsWith("No further available steps", StringComparison.Ordinal)
                      || message.StartsWith("Quest processed", StringComparison.Ordinal))
                {
                    if (Attempt(user, Field(message, "offerId"), null, entry.Ts)) changed = true;
                }
                break;

            case "ACTIVITY":
                // Processing activity | title="…" | offerId=… | type=urlreward
                if (message.StartsWith("Processing activity", StringComparison.Ordinal))
                {
                    var cardTitle = Field(message, "title");
                    Set(cardTitle is { Length: > 0 } s ? s : "任务处理中");
                }
                break;

            case "TASK-DELAY":
                // Waiting before next task | activity=daily-set | offerId=… | title="…" | waitMs=26052
                if (message.StartsWith("Waiting before next task", StringComparison.Ordinal))
                {
                    string name = ActivityRules.Label(Field(message, "activity"), entry.Platform);
                    var cardTitle = Field(message, "title");
                    Set(cardTitle is { Length: > 0 } s ? name + " · " + s : name);
                }
                break;

            case "ACTIVITY-RESULT":
                // 一项有了结果，下一项还没点名。
                Set("切换到下一步");
                break;

            case "SEARCH-MANAGER":
                if (message.StartsWith("Starting bonus searches", StringComparison.Ordinal)) Set("奖励搜索");
                break;

            case "SEARCH-BING":
                {
                    var s = Search(user, mobile);
                    if (message.StartsWith("Starting Bing searches", StringComparison.Ordinal))
                    {
                        s.Started = true;
                        searchChanged = true;
                        Set(searchName + " 准备中");
                    }
                    else if (message.StartsWith("Searching |", StringComparison.Ordinal))
                    {
                        // Searching | search=2 | query="…" | language=zh | source=… | progressCheckEvery=4
                        s.Started = true;
                        var n = Int(Field(message, "search"));
                        if (n is { } count && count > s.Performed) s.Performed = count;
                        searchChanged = true;
                        Set(n is { } c ? searchName + " 第 " + c + " 次" : searchName + " 进行中");
                    }
                    else if (message.StartsWith("Search points remaining", StringComparison.Ordinal))
                    {
                        // 搜索阶段开始时的剩余积分；搜索阶段只在结束时才出 searchSummary，所以运行中只能靠它。
                        // Search points remaining | edge=0 | desktop=60 | mobile=0
                        double? total = Add(Num(Field(message, "edge")), Add(Num(Field(message, "desktop")), Num(Field(message, "mobile"))));
                        if (total is { } all)
                        {
                            s.Target ??= all;
                            s.Remaining = all;
                            searchChanged = true;
                        }
                    }
                    else if (message.StartsWith("batch pointsGained=", StringComparison.Ordinal))
                    {
                        // 每 4 次搜索核对一次积分。batch pointsGained=12 | currentBalance=… | lastQuery="…" | remaining=48
                        if (Num(Field(message, "remaining")) is { } left)
                        {
                            s.Remaining = left;
                            searchChanged = true;
                        }
                    }
                    else if (message.StartsWith("Completed Bing searches", StringComparison.Ordinal)
                          || message.StartsWith("Stopped Bing searches", StringComparison.Ordinal))
                    {
                        s.Finished = true;
                        searchChanged = true;
                        Set(message.StartsWith("Completed", StringComparison.Ordinal) ? searchName + " 已完成" : searchName + " 已结束");
                    }
                    break;
                }

            case "SEARCH-DELAY":
                // Waiting before next search | activity=search | waitMs=713368
                if (message.StartsWith("Waiting before next search", StringComparison.Ordinal))
                {
                    var s = Search(user, mobile);
                    if (!s.Started)
                    {
                        s.Started = true;
                        searchChanged = true;
                    }
                    // 日志窗口不够长、没看到 Searching 那一条时，至少说明搜索已经在进行。
                    if (_task is null) Set(searchName + " 进行中");
                }
                break;

            case "READ-DELAY":
                if (message.StartsWith("Waiting before next read report", StringComparison.Ordinal)) Set("阅读赚取 · 等待下一次");
                break;

            case "ACCOUNT-END":
            case "ACCOUNT-SKIP":
                if (message.StartsWith("Finished account", StringComparison.Ordinal)) Set("账号处理完成");
                break;

            case "RUN-END":
                Set(message.StartsWith("Completed all accounts", StringComparison.Ordinal) ? "全部完成" : "运行中断");
                break;
        }

        if (entry.Id > _lastId) _lastId = entry.Id;
        return changed || searchChanged;
    }

    public RunSnapshot Snapshot()
    {
        var search = new List<SearchLiveEntry>(_search.Count);
        foreach (var s in _search.Values)
        {
            search.Add(new SearchLiveEntry(s.Email, s.Mobile, s.Target, s.Remaining, s.Started, s.Finished, s.Performed));
        }
        var attempted = new List<PunchAttempt>();
        foreach (var kv in _attempted)
        {
            int bar = kv.Key.IndexOf('|');
            attempted.Add(new PunchAttempt(kv.Key.Substring(0, bar), kv.Key.Substring(bar + 1), new List<PunchStep>(kv.Value)));
        }
        return new RunSnapshot(_task, search, new List<PlanEntry>(_plan.Values), attempted);
    }

    /// <summary>
    /// 用一批日志从头重放。全量刷新只拉最近 300 条：先把它并进本轮运行见过的全部日志，再按 id 顺序重放，
    /// 这样刷新一下不会把更早读到的进度忘掉。
    /// </summary>
    public void Rebuild(IEnumerable<LogEntryDto> fetched, IEnumerable<LogEntryDto> newer)
    {
        foreach (var e in fetched) if (e.Id > 0) _seen[e.Id] = e;
        foreach (var e in newer) if (e.Id > 0) _seen[e.Id] = e;

        // 最新一条带 runId 的日志说了现在是哪一轮；只留这一轮的。
        foreach (var e in _seen.Values)
        {
            if (!string.IsNullOrEmpty(e.RunId)) _runId = e.RunId;
        }
        ForgetOtherRuns();

        long keepLastId = _lastId;
        Reset();
        _lastId = 0;
        _replaying = true;
        try { foreach (var e in _seen.Values) Track(e); }
        finally { _replaying = false; }
        if (_lastId < keepLastId) _lastId = keepLastId;
    }

    // 记下这类任务第一次开始时还剩几项；返回是不是新记的。
    bool Plan(string email, string group, int remaining)
    {
        string key = email.Trim().ToLowerInvariant() + "|" + group;
        if (_plan.ContainsKey(key)) return false;
        _plan[key] = new PlanEntry(email.Trim(), group, remaining);
        return true;
    }

    // 记下这张卡本轮试过、试的哪一步（一步一条日志）；返回给人看的内容是否变了。
    bool Attempt(string email, string? offerId, string? step, string? at)
    {
        string id = (offerId ?? "").Trim();
        if (id.Length == 0) return false;
        string key = email.Trim() + "|" + id;
        if (!_attempted.TryGetValue(key, out var steps))
        {
            steps = new List<PunchStep>();
            _attempted[key] = steps;
            if (step is not { Length: > 0 }) return true;
        }
        if (step is not { Length: > 0 } name) return false;
        foreach (var x in steps)
        {
            if (x.Name == name && x.At == (at ?? "")) return false;
        }
        steps.Add(new PunchStep(name, at ?? ""));
        return true;
    }

    // 只留本轮运行的日志：别的轮的清掉；没有 runId 的（多半是接口自己的启停信息）只留本轮开始之后的，
    // 免得应用开着不动时它一直攒。重放时它们在先，随后第一条带 runId 的会把状态清掉，所以留着无妨。
    void ForgetOtherRuns()
    {
        if (_runId is null) return;
        var stale = new List<long>();
        long firstOfRun = long.MaxValue;
        foreach (var kv in _seen)
        {
            // 按 id 升序：碰到的第一条本轮日志就是本轮的开始，它之前的一律不留。
            if (string.Equals(kv.Value.RunId, _runId, StringComparison.Ordinal)) { firstOfRun = kv.Key; break; }
            stale.Add(kv.Key);
        }
        foreach (var kv in _seen)
        {
            if (kv.Key > firstOfRun && !string.IsNullOrEmpty(kv.Value.RunId)
                && !string.Equals(kv.Value.RunId, _runId, StringComparison.Ordinal)) stale.Add(kv.Key);
        }
        foreach (long id in stale) _seen.Remove(id);
    }

    SearchState Search(string email, bool mobile)
    {
        string key = email.Trim().ToLowerInvariant() + (mobile ? "|m" : "|d");
        if (!_search.TryGetValue(key, out var s))
        {
            s = new SearchState { Email = email.Trim(), Mobile = mobile };
            _search[key] = s;
        }
        return s;
    }

    /// <summary>取消息里 `key=value` 的值：到下一个 ` | ` 或行尾为止，去掉两侧引号。</summary>
    static string? Field(string message, string key)
    {
        int at = message.IndexOf(key + "=", StringComparison.Ordinal);
        while (at > 0 && message[at - 1] != ' ')
        {
            // 只是某个更长单词的结尾，不是这个字段。
            at = message.IndexOf(key + "=", at + key.Length, StringComparison.Ordinal);
        }
        if (at < 0) return null;
        int start = at + key.Length + 1;
        int end = message.IndexOf(" | ", start, StringComparison.Ordinal);
        if (end < 0) end = message.Length;
        string value = message.Substring(start, end - start).Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value.Substring(1, value.Length - 2);
        return value;
    }

    static string LeadingDigits(string s, int start)
    {
        int end = start;
        while (end < s.Length && char.IsAsciiDigit(s[end])) end++;
        return end > start ? s.Substring(start, end - start) : "";
    }

    static int? Int(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    static double? Num(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    static double? Add(double? a, double? b) => a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;
}
