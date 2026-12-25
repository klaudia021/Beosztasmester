namespace Beosztasmester.Models.DTOs;

public class RosterVersionDto
{
    public Guid Id { get; set; }
    public Guid HorizonId { get; set; }
    public int VersionNumber { get; set; }
    public string Status { get; set; } = "DRAFT"; // DRAFT, PENDING_APPROVAL, PUBLISHED, ARCHIVED
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public double? ObjectiveValue { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? SolverId { get; set; }
    public string? SolutionMetadataJson { get; set; }
    public List<string> AllowedTransitions { get; set; } = new();
    public List<RosterShiftTypeDto> ShiftTypes { get; set; } = new();
    public List<AssignmentDto> Assignments { get; set; } = new();
}

public class RosterShiftTypeDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public TimeSpan Start { get; set; }
    public int DurationMinutes { get; set; }
    public bool IsNight { get; set; }
}

public class RosterDiffDto
{
    public Guid VersionAId { get; set; }
    public Guid VersionBId { get; set; }
    public RosterDiffSummaryDto Summary { get; set; } = new();
    public List<AssignmentChangeDto> Changes { get; set; } = new();
}

public class RosterDiffSummaryDto
{
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Modified { get; set; }
    public int Unchanged { get; set; }
    public int TotalChanges { get; set; }
    public int TotalCells { get; set; }
    public int VersionACells { get; set; }
    public int VersionBCells { get; set; }
}

public class RosterItemDto
{
    public Guid EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public DateOnly Date { get; set; }
    public string ShiftType { get; set; } = string.Empty;
}

public class NewRosterVersionRequestDto
{
    public string? CreatedBy { get; set; }
    public string? Comment { get; set; }
    public Guid? UserId { get; set; }
}

public class RosterTransitionRequestDto
{
    public string? TargetStatus { get; set; }
    public string? Status { get; set; }
    public string? ToStatus { get; set; }
    public string? Reason { get; set; }
    public string? Comment { get; set; }
    public bool Force { get; set; }
    public Guid? UserId { get; set; }
}

public class PublishRosterRequestDto
{
    public bool Force { get; set; }
    public string? Reason { get; set; }
    public string? Comment { get; set; }
    public Guid? UserId { get; set; }
}
