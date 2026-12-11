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
    public List<RunAccountDto>? Accounts { get; set; }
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
    public SearchSummaryDto? SearchSummary { get; set; }
    public List<StreakDto>? Streaks { get; set; }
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

public sealed class ScheduleDto
{
    public bool Enabled { get; set; }
    public string? Cron { get; set; }
    public bool SkipIfRunning { get; set; }
    public List<int>? ExcludedAccountIndexes { get; set; }
    public string? UpdatedAt { get; set; }
    public string? Timezone { get; set; }
    public string? Source { get; set; }
    public bool Supported { get; set; }
    public string? Backend { get; set; }
    public bool Writable { get; set; }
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
[JsonSerializable(typeof(ScheduleDto))]
[JsonSerializable(typeof(DiagnosticsResponseDto))]
[JsonSerializable(typeof(RootInfoDto))]
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(Dictionary<string, JsonNode?>))]
internal sealed partial class AppJson : JsonSerializerContext
{
}
