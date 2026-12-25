namespace Beosztasmester.Models.Data;

public class SolverRun : ISoftDeletable
{
    public Guid Id { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid HorizonId { get; set; }
    public string Status { get; set; } = "QUEUED";
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int TimeLimitSec { get; set; } = 300;
    public double? BestObjective { get; set; }
    public double? LowerBound { get; set; }
    public string? ErrorMessage { get; set; }
    /// <summary>Structured solver conflicts for an infeasible run, stored as JSON.</summary>
    public string? ConflictsJson { get; set; }
    public Guid? RosterVersionId { get; set; }
    public RosterVersion? RosterVersion { get; set; }

    public void TransitionTo(string status)
    {
        var canTransition = status == Status || Status switch
        {
            "QUEUED" => status is "RUNNING" or "FAILED" or "CANCELLED",
            "RUNNING" => status is "DONE" or "FEASIBLE_TIMEOUT" or "INFEASIBLE" or "CANCELLED" or "FAILED",
            _ => false
        };

        if (!canTransition)
        {
            throw new InvalidOperationException($"Solver run cannot transition from {Status} to {status}.");
        }

        Status = status;
    }
}