using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RewardsApp;

// ===== Control API DTOs (camelCase JSON, tolerant of missing/null fields) =====

public sealed class StatusDto
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string State { get; set; } = "idle";
    public bool ShuttingDown { get; set; }
    public string? RunId { get; set; }
    public int? Pid { get; set; }
    public string? StartedAt { get; set; }
    public string? Operation { get; set; }
    public string? Command { get; set; }
    public LastExitDto? LastExit { get; set; }
    public int LogCount { get; set; }
    public int LogBufferSize { get; set; }
    public long LatestLogId { get; set; }
    public RunSummaryDto? Run { get; set; }
}

public sealed class RunSummaryDto
{
    public string? RunId { get; set; }
    public string? Operation { get; set; }
    public int AccountsSeen { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public RunTotalsDto? Totals { get; set; }
    public bool Finished { get; set; }
    public bool ExecutionComplete { get; set; }
    public string? Status { get; set; }
    public RunLiveDto? Live { get; set; }
    public int? AccountsTotal { get; set; }
    public RunCompletionDto? Completion { get; set; }
    public List<RunAccountDto>? Accounts { get; set; }
}

/// <summary>一次运行的整体完成统计。</summary>
public sealed class RunCompletionDto
{
    public AccountCountsDto? Accounts { get; set; }
    public ActivityCountsDto? Activities { get; set; }
}

public sealed class AccountCountsDto
{
    public int Completed { get; set; }
    public int Partial { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public int Cancelled { get; set; }
    public int Running { get; set; }
}

/// <summary>任务完成统计；Total = completed + incomplete + unavailable + notApplicable。</summary>
public sealed class ActivityCountsDto
{
    public int Completed { get; set; }
    public int Incomplete { get; set; }
    public int Unavailable { get; set; }
    public int NotApplicable { get; set; }
    public int Total => Completed + Incomplete + Unavailable + NotApplicable;
}

/// <summary>一条任务结果；category: completed | incomplete | unavailable | notApplicable。</summary>
public sealed class ActivityResultDto
{
    public string? OperationId { get; set; }
    public string? Activity { get; set; }
    public string? Label { get; set; }
    public string? Platform { get; set; }
    public string? Status { get; set; }
    public string? Category { get; set; }
    public string? Reason { get; set; }
    public string? Message { get; set; }
    public string? Summary { get; set; }
    /// <summary>任务标题（每日任务卡片名等）；后端没给出时为 null。</summary>
    public string? Title { get; set; }
    public string? OfferId { get; set; }
    public double? PointsGained { get; set; }
    public bool? PointsKnown { get; set; }
    public string? Ts { get; set; }
}

/// <summary>单个账号的任务完成情况（按结果分组）。</summary>
public sealed class AccountCompletionDto
{
    public ActivityCountsDto? Counts { get; set; }
    public List<ActivityResultDto>? Completed { get; set; }
    public List<ActivityResultDto>? Incomplete { get; set; }
    public List<ActivityResultDto>? Unavailable { get; set; }
    public List<ActivityResultDto>? NotApplicable { get; set; }
}

/// <summary>今天在各端还能赚的积分（browser 即桌面搜索池）；null 表示后端未知 / 不适用。</summary>
public sealed class EarnableDto
{
    public double? Mobile { get; set; }
    public double? Browser { get; set; }
    public double? App { get; set; }
}

public sealed class RunLiveDto
{
    public string? CurrentAccount { get; set; }
    public double? CurrentBalance { get; set; }
    public double? Gained { get; set; }
    public string? UpdatedAt { get; set; }
}

public sealed class RunAccountDto
{
    public string Email { get; set; } = "";
    public string? GeoLocale { get; set; }
    public int? Level { get; set; }
    public double? CollectedPoints { get; set; }
    public bool PointsKnown { get; set; }
    public double? FinalPoints { get; set; }
    public double? DurationSeconds { get; set; }
    public string? Status { get; set; }
    public bool? Success { get; set; }
    public string? Error { get; set; }
    public EarnableDto? Earnable { get; set; }
    /// <summary>App 任务额度状态：pending | available | unavailable | disabled。</summary>
    public string? AppQuotaState { get; set; }
    public RunAccountLiveDto? Live { get; set; }
    public AccountCompletionDto? Completion { get; set; }
    public List<ActivityResultDto>? Activities { get; set; }
    public SearchSummaryDto? SearchSummary { get; set; }
    public List<StreakDto>? Streaks { get; set; }
    /// <summary>打卡卡进度；登录后读到账号数据时就有，运行中持续刷新。</summary>
    public List<PunchCardDto>? PunchCards { get; set; }
}

public sealed class RunAccountLiveDto
{
    public double? Balance { get; set; }
    public double? Gained { get; set; }
    /// <summary>按活动归因的本次积分（键为活动标识，如 daily-set）。搜索阶段的积分在搜索结束前不归因。</summary>
    public Dictionary<string, double>? BySource { get; set; }
    /// <summary>涨了但没法归到具体活动的积分（如打卡卡）。</summary>
    public double? Unattributed { get; set; }
    public string? LastUpdateTs { get; set; }
}

/// <summary>一张打卡卡的进度；TotalSteps ≤ 0 表示后端不知道步数。</summary>
public sealed class PunchCardDto
{
    public string? OfferId { get; set; }
    public string? Title { get; set; }
    public int CompletedSteps { get; set; }
    public int TotalSteps { get; set; }
    public int LockedSteps { get; set; }
    public double? PointsGained { get; set; }
    public double? PointsAvailable { get; set; }
    public bool PointsKnown { get; set; }
    public bool Complete { get; set; }
}

public sealed class SearchSummaryDto
{
    public double? Mobile { get; set; }
    public double? Desktop { get; set; }
    public double? Bonus { get; set; }
    public double? ApiReport { get; set; }
    public double? Total { get; set; }
}

public sealed class RunTotalsDto
{
    public int AccountsProcessed { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public double OldTotal { get; set; }
    public double NewTotal { get; set; }
    public double RuntimeMinutes { get; set; }
}

public sealed class LastExitDto
{
    public string? RunId { get; set; }
    public string? Operation { get; set; }
    public int? Code { get; set; }
    public string? Signal { get; set; }
    public string? At { get; set; }
    public string? Status { get; set; }
    public bool? ExecutionComplete { get; set; }
    public string? Error { get; set; }
}

public sealed class HealthDto
{
    public bool Ok { get; set; }
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? State { get; set; }
    public int UptimeSec { get; set; }
    public bool AuthRequired { get; set; }
}

public sealed class PointsDto
{
    public string State { get; set; } = "idle";
    public string? Operation { get; set; }
    public bool Running { get; set; }
    public bool Live { get; set; }
    public string? StartedAt { get; set; }
    public string? CurrentAccount { get; set; }
    public double? Balance { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public string? UpdatedAt { get; set; }
    public bool Finished { get; set; }
    public RunTotalsDto? Totals { get; set; }
    public int? AccountsTotal { get; set; }
    public int AccountsSeen { get; set; }
    public List<PointsAccountDto>? Accounts { get; set; }
    public LastExitDto? LastExit { get; set; }
}

public sealed class PointsAccountDto
{
    public string Email { get; set; } = "";
    public int? Level { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public double? Balance { get; set; }
    public double? InitialPoints { get; set; }
    public string? Status { get; set; }
    public bool Done { get; set; }
    public bool? Success { get; set; }
    public string? Error { get; set; }
    public SearchSummaryDto? SearchSummary { get; set; }
    public List<StreakDto>? Streaks { get; set; }
}

public sealed class AccountSlotDto
{
    public int Index { get; set; }
    public string Email { get; set; } = "";
    public string? GeoLocale { get; set; }
    public string? LangCode { get; set; }
    public bool HasRecoveryEmail { get; set; }
    public bool HasTotp { get; set; }
    public int? Level { get; set; }
    public double? PointsProgress { get; set; }
    public double? PointsRemaining { get; set; }
    public double? LifetimeEarn { get; set; }
    public int Runs { get; set; }
    public double? TotalCollected { get; set; }
    public bool PointsKnown { get; set; }
    public double VerifiedCollected { get; set; }
    public int SuccessStreak { get; set; }
    public string? LastRunAt { get; set; }
    public double? LastCollected { get; set; }
    public bool? LastSuccess { get; set; }
    public string? LastError { get; set; }
    public List<StreakDto>? Streaks { get; set; }
}

public sealed class StreakDto
{
    public string Partner { get; set; } = "";
    public string? Label { get; set; }
    public bool CompletedToday { get; set; }
    public int CompletedDays { get; set; }
    public int CurrentDay { get; set; }
    public int TotalDays { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int ActivitiesCompleted { get; set; }
    public int ActivitiesTotal { get; set; }
    public string? ResetAt { get; set; }
}

public sealed class LogEntryDto
{
    public long Id { get; set; }
    public string? RunId { get; set; }
    public string? Ts { get; set; }
    public string? ReceivedAt { get; set; }
    public string Level { get; set; } = "info";
    public string? User { get; set; }
    public string? Platform { get; set; }
    public string? Title { get; set; }
    public string Message { get; set; } = "";
    public string? Source { get; set; }
    public bool Parsed { get; set; }
    public string? Raw { get; set; }
}

public sealed class LogsResponseDto
{
    public List<LogEntryDto>? Logs { get; set; }
    public long LatestLogId { get; set; }
    public int Count { get; set; }
}

public sealed class AccountErrorDto
{
    public string Email { get; set; } = "";
    public string Error { get; set; } = "";
}

public sealed class ErrorsResponseDto
{
    public List<LogEntryDto>? Errors { get; set; }
    public List<AccountErrorDto>? AccountErrors { get; set; }
    public int Count { get; set; }
}

public sealed class HistoryResponseDto
{
    public List<RunHistoryDto>? Runs { get; set; }
    public int Count { get; set; }
    public bool InMemoryOnly { get; set; }
}

public sealed class RunHistoryDto
{
    public string? RunId { get; set; }
    public string? Operation { get; set; }
    public string? StartedAt { get; set; }
    public string? EndedAt { get; set; }
    public LastExitDto? Exit { get; set; }
    public string? Status { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public List<HistoryAccountDto>? Accounts { get; set; }
}

public sealed class HistoryAccountDto
{
    public string Email { get; set; } = "";
    public string? Status { get; set; }
    public double? DurationSeconds { get; set; }
    public double? Collected { get; set; }
    public bool PointsKnown { get; set; }
    public bool? Success { get; set; }
    public string? Error { get; set; }
    /// <summary>该次运行的搜索积分 / 仍可赚积分 / 任务结果（历史页展开明细用）。</summary>
    public SearchSummaryDto? SearchSummary { get; set; }
    public EarnableDto? Earnable { get; set; }
    public List<ActivityResultDto>? Activities { get; set; }
}

public sealed class AccountsResponseDto
{
    public List<AccountSlotDto>? Accounts { get; set; }
    public int Count { get; set; }
}

public sealed class SessionsResponseDto
{
    public bool DatabaseExists { get; set; }
    public List<SessionRowDto>? Sessions { get; set; }
    public int Count { get; set; }
    public int Accounts { get; set; }
}

public sealed class SessionRowDto
{
    public string Email { get; set; } = "";
    public string Platform { get; set; } = "desktop";
    public string? UpdatedAt { get; set; }
    public bool HasStorageState { get; set; }
    public bool HasFingerprint { get; set; }
    public int? CookieCount { get; set; }
}

public sealed class DiagnosticsResponseDto
{
    public string? Dir { get; set; }
    public int Count { get; set; }
    public List<DiagnosticEntryDto>? Entries { get; set; }
}

public sealed class DiagnosticEntryDto
{
    public string Name { get; set; } = "";
    public string? CreatedAt { get; set; }
    public bool HasScreenshot { get; set; }
    public bool HasHtml { get; set; }
    public bool HasError { get; set; }
    public string? Error { get; set; }
}

public sealed class RootInfoDto
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Message { get; set; }
    public bool AuthRequired { get; set; }
    public List<string>? Endpoints { get; set; }
}

// ===== Source-generated JSON (NativeAOT-safe; no runtime reflection) =====
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(StatusDto))]
[JsonSerializable(typeof(RunSummaryDto))]
[JsonSerializable(typeof(HealthDto))]
[JsonSerializable(typeof(PointsDto))]
[JsonSerializable(typeof(LogsResponseDto))]
[JsonSerializable(typeof(ErrorsResponseDto))]
[JsonSerializable(typeof(HistoryResponseDto))]
[JsonSerializable(typeof(AccountsResponseDto))]
[JsonSerializable(typeof(SessionsResponseDto))]
[JsonSerializable(typeof(DiagnosticsResponseDto))]
[JsonSerializable(typeof(RootInfoDto))]
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(Dictionary<string, JsonNode?>))]
internal sealed partial class AppJson : JsonSerializerContext
{
}
