using System.ComponentModel.DataAnnotations;

namespace Beosztasmester.Models.DTOs;

    public class EmployeeDto
    {
        public Guid Id { get; set; }
        public Guid OrgUnitId { get; set; }
        public string OrgUnitName { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Status { get; set; } = "ACTIVE";
        public int ContractHoursPerWeek { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public List<Guid> CompetencyIds { get; set; } = new();
        public List<string> CompetencyNames { get; set; } = new();
    }

    public class CreateEmployeeDto
    {
        [Required]
        public Guid OrgUnitId { get; set; }

        [Required]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, RegularExpression("^(ACTIVE|INACTIVE)$")]
        public string Status { get; set; } = "ACTIVE";

        [Range(1, 168)]
        public int ContractHoursPerWeek { get; set; } = 40;

        [Required]
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }

        public List<Guid> CompetencyIds { get; set; } = new();
    }

    public class UpdateEmployeeDto
    {
        [Required, StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required, RegularExpression("^(ACTIVE|INACTIVE)$")]
        public string Status { get; set; } = "ACTIVE";

        [Required]
        public Guid OrgUnitId { get; set; }

        [Range(1, 168)]
        public int ContractHoursPerWeek { get; set; }

        [Required]
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public List<Guid> CompetencyIds { get; set; } = new();
    }

//import
public class EmployeeImportRowDto
{
    public int RowNumber { get; set; }
    public string Name { get; set; } = string.Empty;
    public int ContractHours { get; set; }
    public string SkillsCsv { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public List<string> ValidationErrors { get; set; } = new();
}

public class EmployeeImportPreviewDto
{
    public int TotalRows { get; set; }
    public int ValidRowsCount { get; set; }
    public int InvalidRowsCount { get; set; }
    public List<EmployeeImportRowDto> Rows { get; set; } = new();
}