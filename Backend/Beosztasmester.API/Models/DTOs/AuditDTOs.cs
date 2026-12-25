namespace Beosztasmester.Models.DTOs;

public class AuditEntryDto
{
    public Guid Id { get; set; }
    public string Entity { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public string Action { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public DateTime Timestamp { get; set; }
    public string ChangeJson { get; set; } = "{}";
    public string? Comment { get; set; }
}
