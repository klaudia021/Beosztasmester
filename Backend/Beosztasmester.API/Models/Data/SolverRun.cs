namespace Beosztasmester.Models.Data;

public class SolverRun : ISoftDeletable
{
    public Guid Id { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid HorizonId { get; set; }
    public string Status { get; set; } = "";
}