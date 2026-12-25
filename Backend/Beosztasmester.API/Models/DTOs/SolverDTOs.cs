namespace Beosztasmester.Models.DTOs;

public class StartSolveRequestDto
{
    public int TimeLimitSeconds { get; set; } = 300;
    public string SolverId { get; set; } = "cpsat";
    public bool UseGreedyWarmStart { get; set; } = true;
}

public class SolverRunStatusDto
{
    public Guid RunId { get; set; }
    public Guid HorizonId { get; set; }
    public string Status { get; set; } = "Running"; // Running, Completed, Infeasible, Cancelled
    public double RuntimeSeconds { get; set; }
    public int? BestObjectiveValue { get; set; }
    public int? LowerBound { get; set; }
    public string? QualityMessage { get; set; }
}

public class SolverProgressDto
{
    public Guid RunId { get; set; }
    public double ElapsedSeconds { get; set; }
    public int CurrentObjective { get; set; }
    public int BestBound { get; set; }
}

public class InfeasibilityExplanationDto
{
    public Guid RunId { get; set; }
    public List<string> ConflictingRuleCodes { get; set; } = new();
    public List<string> HumanReadableReasons { get; set; } = new();
    public List<string> SuggestedFixes { get; set; } = new();
}

public class SolverConflictDto
{
    public string Rule { get; set; } = string.Empty;
    public string? Date { get; set; }
    public string? Shift { get; set; }
    public string? Skill { get; set; }
    public int? Minimum { get; set; }
    public int? Maximum { get; set; }
    public string? Details { get; set; }
    public List<string> Employees { get; set; } = new();
    public Guid? DepartmentId { get; set; }
    public Guid? RuleId { get; set; }
    public string? RuleTypeCode { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? SuggestedFix { get; set; }
    public List<SolverUnavailabilityRefDto> Unavailabilities { get; set; } = new();
}

public class SolverUnavailabilityRefDto
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}

public class SolverStatusResponseDto
{
    public string Status { get; set; } = string.Empty; // "RUNNING", "DONE", "FAILED"
    public Guid? HorizonId { get; set; }
    public List<RosterItemDto>? Roster { get; set; }
    public double ElapsedSec { get; set; }
    public double? BestObjective { get; set; }
    public double? LowerBound { get; set; }
    public double? GapPercent { get; set; }
    public Guid? RosterVersionId { get; set; }
    public string Quality { get; set; } = "NONE";
    public bool IsDemo { get; set; }
    public string? Error { get; set; }
    public List<SolverConflictDto> Conflicts { get; set; } = new();
    public List<string> InfeasibilityReasons { get; set; } = new();
    public List<string> SuggestedFixes { get; set; } = new();
}

public class StartSolveResponseDto
{
    public Guid RunId { get; set; }
}