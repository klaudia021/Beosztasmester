namespace Beosztasmester.Models.DTOs;

public class HorizonDto
{
    public Guid Id { get; set; }
    public Guid DepartmentId { get; set; }
    public DateTime StartDate { get; set; }
    public int Days { get; set; }
    public string Status { get; set; } = "Draft";
}

public class CreateHorizonRequestDto
{
    public Guid OrgUnitId { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
}

public class HorizonResponseDto
{
    public Guid Id { get; set; }
    public Guid OrgUnitId { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public string Status { get; set; } = "DRAFT";
}

public sealed record HorizonSummaryDto(
    Guid Id,
    Guid DepartmentId,
    DateOnly Start,
    DateOnly End,
    string OrgUnitName,
    string Status,
    bool HasDraftRoster,
    bool HasActiveSolverRun);

