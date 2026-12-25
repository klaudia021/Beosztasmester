using Beosztasmester.Exceptions;

namespace Beosztasmester.Services;

public static class RosterVersionStatus
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Published = "PUBLISHED";
    public const string Archived = "ARCHIVED";

    public static string Normalize(string? status)
    {
        var normalized = (status ?? string.Empty).Trim().ToUpperInvariant();
        return normalized switch
        {
            "" or "DRAFT" or "DRAFTED" => Draft,
            "PENDING" or "PENDING_APPROVAL" or "PENDINGAPPROVAL" or "PENDING_APPROVAL_REQUIRED" =>
                PendingApproval,
            "PUBLISHED" or "PUBLISH" => Published,
            "ARCHIVED" or "ARCHIVE" => Archived,
            _ => normalized
        };
    }

    public static bool IsEditable(string? status) => Normalize(status) == Draft;

    public static bool IsPublished(string? status) => Normalize(status) == Published;
}

/// <summary>
/// Single source of truth for the roster version lifecycle:
/// DRAFT -> PENDING_APPROVAL -> PUBLISHED -> ARCHIVED.
/// PENDING_APPROVAL can be returned to DRAFT for rework. PUBLISHED and ARCHIVED
/// are immutable and can only be superseded by creating a new DRAFT copy.
/// </summary>
public static class RosterVersionStateMachine
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedTransitions =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [RosterVersionStatus.Draft] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                RosterVersionStatus.PendingApproval
            },
            [RosterVersionStatus.PendingApproval] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                RosterVersionStatus.Published,
                RosterVersionStatus.Draft
            },
            [RosterVersionStatus.Published] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                RosterVersionStatus.Archived
            },
            [RosterVersionStatus.Archived] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };

    public static IReadOnlyCollection<string> GetAllowedTransitions(string? currentStatus)
    {
        var from = RosterVersionStatus.Normalize(currentStatus);
        return AllowedTransitions.TryGetValue(from, out var targets)
            ? targets.OrderBy(target => target).ToArray()
            : [];
    }

    public static bool CanTransition(string? currentStatus, string? targetStatus)
    {
        var from = RosterVersionStatus.Normalize(currentStatus);
        var to = RosterVersionStatus.Normalize(targetStatus);
        return AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);
    }

    public static void EnsureTransition(string? currentStatus, string? targetStatus)
    {
        var from = RosterVersionStatus.Normalize(currentStatus);
        var to = RosterVersionStatus.Normalize(targetStatus);
        if (CanTransition(from, to))
        {
            return;
        }

        var allowed = GetAllowedTransitions(from);
        var allowedText = allowed.Count == 0 ? "none" : string.Join(", ", allowed);
        throw new ResourceConflictException(
            $"Roster version cannot transition from {from} to {to}. Allowed transitions from {from}: {allowedText}.");
    }

    public static void EnsureEditable(string? status, string operation = "modified")
    {
        if (RosterVersionStatus.IsEditable(status))
        {
            return;
        }

        var normalized = RosterVersionStatus.Normalize(status);
        throw new ResourceConflictException(
            $"Roster version is {normalized} and is immutable; it cannot be {operation}. Create a new version instead.");
    }
}
