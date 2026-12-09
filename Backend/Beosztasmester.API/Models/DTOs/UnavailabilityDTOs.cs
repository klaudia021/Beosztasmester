using System.ComponentModel.DataAnnotations;

namespace Beosztasmester.Models.DTOs;

public class UnavailabilityDto
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public string? Reason { get; set; }
}

public class CreateUnavailabilityDto
{
    [Required]
    public Guid EmployeeId { get; set; }

    [Required, RegularExpression("^(VACATION|SICK|TRAINING)$")]
    public string Type { get; set; } = string.Empty;

    [Required]
    public DateOnly Start { get; set; }

    [Required]
    public DateOnly End { get; set; }
    public string? Reason { get; set; }
}