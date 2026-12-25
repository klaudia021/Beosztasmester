namespace Beosztasmester.Models.DTOs;

public class ValidationResultDto
{
    public bool IsValid { get; set; }
    public List<RuleViolationDto> Violations { get; set; } = new();
    public List<RuleViolationDto> HardViolations { get; set; } = new();
    public List<RuleViolationDto> SoftViolations { get; set; } = new();
    public decimal TotalSoftPenalty { get; set; }
    public decimal PenaltyDelta { get; set; }
    public List<SoftPenaltyDto> SoftPenaltyBreakdown { get; set; } = new();
    public List<CoverageGapDto> CoverageGaps { get; set; } = new();
    public List<CoverageStatusDto> Coverage { get; set; } = new();
    public List<RuleViolationDto> NewViolations { get; set; } = new();
    public List<RuleViolationDto> ResolvedViolations { get; set; } = new();
}

public class PatchValidationResultDto : ValidationResultDto
{
    /// <summary>Full-roster validation after the patch, alongside the scoped delta above.</summary>
    public ValidationResultDto? FullValidation { get; set; }
}

public class CoverageStatusDto
{
    public DateOnly Date { get; set; }
    public string ShiftType { get; set; } = string.Empty;
    public string? Skill { get; set; }
    public int Required { get; set; }
    public int? Maximum { get; set; }
    public int Assigned { get; set; }
}

public class RuleViolationDto
{
    public string RuleCode { get; set; } = string.Empty;
    public string RuleTypeCode { get; set; } = string.Empty;
    public string RuleKey { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public Guid? EmployeeId { get; set; }
    public Guid? AffectedEmployeeId { get; set; }
    public DateOnly? Date { get; set; }
    public DateOnly? AffectedDate { get; set; }
    public string? Shift { get; set; }
    public decimal Penalty { get; set; }
}

public class SoftPenaltyDto
{
    public string RuleCode { get; set; } = string.Empty;
    public string RuleKey { get; set; } = string.Empty;
    public decimal Penalty { get; set; }
}

public class CoverageGapDto
{
    public DateOnly Date { get; set; }
    public string ShiftType { get; set; } = string.Empty;
    public string? Skill { get; set; }
    public int Required { get; set; }
    public int Assigned { get; set; }
}