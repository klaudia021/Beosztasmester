namespace Beosztasmester.Models.Validation;

public sealed record RosterAssignment(
    string EmployeeId,
    DateOnly Date,
    string ShiftType,
    string? EmployeeName = null);

public sealed record RuleConfiguration(
    string Type,
    bool IsHard,
    int Weight = 1,
    string ParametersJson = "{}",
    string Scope = "Global",
    string? ScopeRefId = null,
    bool IsActive = true)
{
    public string RuleCode { get; init; } = string.Empty;
}

public sealed record RosterChange(
    string EmployeeId,
    DateOnly Date,
    string? ShiftType);

public sealed record RosterEmployee(
    string Id,
    int ContractHoursPerWeek,
    IReadOnlySet<string> Skills,
    IReadOnlySet<string>? AllowedShiftTypes,
    IReadOnlyList<UnavailableRange> Unavailable);

public sealed record UnavailableRange(DateOnly From, DateOnly To);

public sealed record RosterShiftType(
    string Code,
    TimeOnly Start,
    int DurationMinutes,
    bool IsNight);

public sealed record CoverageDemand(
    DateOnly Date,
    string ShiftType,
    string? Skill,
    int Minimum,
    int? Maximum);

public sealed record EmployeeRequest(
    string EmployeeId,
    DateOnly Date,
    string Type,
    int Priority,
    string? ShiftType = null);

public sealed record RosterValidationContext
{
    public DateOnly HorizonStart { get; init; }
    public DateOnly HorizonEnd { get; init; }
    public string? OrgUnitId { get; init; }
    public TimeZoneInfo TimeZone { get; init; } = TimeZoneInfo.Utc;
    public IReadOnlyDictionary<string, RosterEmployee> Employees { get; init; } =
        new Dictionary<string, RosterEmployee>();
    public IReadOnlyDictionary<string, RosterShiftType> ShiftTypes { get; init; } =
        new Dictionary<string, RosterShiftType>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<CoverageDemand> Demand { get; init; } = [];
    public IReadOnlyList<EmployeeRequest> Requests { get; init; } = [];
    /// <summary>
    /// True when the horizon has an earlier PUBLISHED roster version. S7 deviation
    /// penalties only apply in that case; a draft-only horizon has no baseline.
    /// </summary>
    public bool HasPreviousPublishedRoster { get; init; }
    public IReadOnlyList<RosterAssignment> PreviousPublishedRoster { get; init; } = [];
    public IReadOnlyDictionary<string, IReadOnlySet<string>> EmployeeGroups { get; init; } =
        new Dictionary<string, IReadOnlySet<string>>();
}

public sealed record RosterRuleViolation(
    string RuleCode,
    string RuleKey,
    string Severity,
    string? EmployeeId,
    DateOnly? Date,
    string? Shift,
    string Message,
    decimal Penalty = 0);

public sealed record CoverageGap(
    DateOnly Date,
    string ShiftType,
    string? Skill,
    int Required,
    int Assigned);

public sealed record CoverageStatus(
    DateOnly Date,
    string ShiftType,
    string? Skill,
    int Required,
    int? Maximum,
    int Assigned);

public sealed record SoftRulePenalty(string RuleCode, string RuleKey, decimal Penalty);

public sealed record RosterValidationResult(
    IReadOnlyList<RosterRuleViolation> Violations,
    IReadOnlyList<SoftRulePenalty> SoftPenaltyBreakdown,
    decimal TotalPenalty,
    IReadOnlyList<CoverageGap> CoverageGaps,
    IReadOnlyList<CoverageStatus>? Coverage = null)
{
    public bool IsValid => Violations.All(violation => violation.Severity != "HARD");
}

public sealed record ValidationScope(
    string? EmployeeId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    IReadOnlySet<(DateOnly Date, string ShiftType)>? CoverageCells = null);
