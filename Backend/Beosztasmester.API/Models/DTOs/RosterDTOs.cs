namespace Beosztasmester.Models.DTOs;

public class RosterVersionDto
{
    public Guid Id { get; set; }
    public Guid HorizonId { get; set; }
    public int VersionNumber { get; set; }
    public string Status { get; set; } = "Draft"; // Draft, Pending, Published, Archived
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public double? ObjectiveValue { get; set; }
    public string Source { get; set; } = string.Empty;
    public string? SolutionMetadataJson { get; set; }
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
    public List<AssignmentChangeDto> Changes { get; set; } = new();
}

public class RosterItemDto
{
    public Guid EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public DateOnly Date { get; set; }
    public string ShiftType { get; set; } = string.Empty;
}