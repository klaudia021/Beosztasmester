using System.ComponentModel.DataAnnotations;

namespace Beosztasmester.Models.DTOs;

public class ShiftTypeDto
{
    public Guid Id { get; set; }
    public Guid OrgUnitId { get; set; }
    public string OrgUnitName { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Start { get; set; } = string.Empty;
    public string End { get; set; } = string.Empty;
    public int DurationMin { get; set; }
    public bool Night { get; set; }
}

public class CreateShiftTypeDto
{
    [Required]
    public Guid OrgUnitId { get; set; }

    [Required, StringLength(10)]
    public string Code { get; set; } = string.Empty;

    [Required, RegularExpression("^([01][0-9]|2[0-3]):[0-5][0-9]$")]
    public string Start { get; set; } = string.Empty;

    [Required, RegularExpression("^([01][0-9]|2[0-3]):[0-5][0-9]$")]
    public string End { get; set; } = string.Empty;

    [Range(1, 1440)]
    public int DurationMin { get; set; }
    public bool Night { get; set; }
}