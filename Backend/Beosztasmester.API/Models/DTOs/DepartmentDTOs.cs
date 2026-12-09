using System.ComponentModel.DataAnnotations;

namespace Beosztasmester.Models.DTOs;

public class DepartmentDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public string? ParentName { get; set; }
}

public class CreateDepartmentDto
{
    [Required, StringLength(200)]
    public string Name { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
}

