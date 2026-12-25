namespace Beosztasmester.Models.DTOs;

public class AssignmentDto
{
    public Guid Id { get; set; }
    public Guid RosterVersionId { get; set; }
    public Guid EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public DateTime Date { get; set; }
    public Guid ShiftTypeId { get; set; }
    public string? ShiftTypeCode { get; set; }
    public bool IsLocked { get; set; }
    public string? Comment { get; set; }
    public string Source { get; set; } = string.Empty;
}

public class PatchAssignmentDto
{
    public Guid EmployeeId { get; set; }
    public DateTime Date { get; set; }
    public Guid? ShiftTypeId { get; set; } // null = törlés
    public bool? IsLocked { get; set; } // null = keep existing lock state
    public bool? Locked { get; set; } // alias accepted alongside isLocked
    public string? Comment { get; set; }
    public Guid? UserId { get; set; }
}

public class LockAssignmentDto
{
    public bool? Locked { get; set; }
    public bool? IsLocked { get; set; }
    public string? Comment { get; set; }
    public Guid? UserId { get; set; }
}

/// <summary>
/// A changed cell between two roster versions. Assignment identity across versions is
/// (EmployeeId, Date): created versions receive fresh Assignment row ids, and the H2
/// invariant allows at most one active shift per employee and date. The Assignment.Id
/// is therefore a row identifier, not a stable cross-version identity.
/// </summary>
public class AssignmentChangeDto
{
    public Guid EmployeeId { get; set; }
    public string? EmployeeName { get; set; }
    public DateTime Date { get; set; }
    public Guid? OldShiftTypeId { get; set; }
    public Guid? NewShiftTypeId { get; set; }
    public string? Before { get; set; } // shift type code in version A (null = no assignment)
    public string? After { get; set; } // shift type code in version B (null = no assignment)
    public string ChangeType { get; set; } = "Modified"; // Added, Removed, Modified
}
