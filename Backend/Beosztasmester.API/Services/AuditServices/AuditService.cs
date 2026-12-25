using System.Text.Json;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IAuditService
{
    /// <summary>
    /// Adds an audit entry to the current unit of work. The caller is responsible for
    /// saving the context so the audit entry is committed atomically with the change.
    /// </summary>
    Task AddEntryAsync(
        string entity,
        Guid entityId,
        string action,
        Guid? userId,
        object? change,
        string? comment = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records and immediately persists an audit entry.
    /// </summary>
    Task RecordAsync(
        string entity,
        Guid entityId,
        string action,
        Guid? userId,
        object? change,
        string? comment = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntryDto>> GetEntriesAsync(
        string? entity,
        Guid? entityId,
        string? action = null,
        DateTime? from = null,
        DateTime? to = null,
        int? limit = null,
        CancellationToken cancellationToken = default);
}

public sealed class AuditService : IAuditService
{
    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

    private readonly DataContext _dataContext;

    public AuditService(DataContext dataContext)
    {
        _dataContext = dataContext;
    }

    public async Task AddEntryAsync(
        string entity,
        Guid entityId,
        string action,
        Guid? userId,
        object? change,
        string? comment = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(entity))
            throw new ArgumentException("An audit entity name is required.");
        if (entityId == Guid.Empty)
            throw new ArgumentException("An audit entity id is required.");
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentException("An audit action is required.");

        var entry = new AuditEntry
        {
            Id = Guid.NewGuid(),
            Entity = entity,
            EntityId = entityId,
            Action = action.Trim().ToUpperInvariant(),
            UserId = userId ?? Guid.Empty,
            Timestamp = DateTime.UtcNow,
            ChangeJson = SerializeChange(change),
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()
        };

        _dataContext.AuditEntries.Add(entry);
        await Task.CompletedTask;
    }

    public async Task RecordAsync(
        string entity,
        Guid entityId,
        string action,
        Guid? userId,
        object? change,
        string? comment = null,
        CancellationToken cancellationToken = default)
    {
        await AddEntryAsync(entity, entityId, action, userId, change, comment, cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditEntryDto>> GetEntriesAsync(
        string? entity,
        Guid? entityId,
        string? action = null,
        DateTime? from = null,
        DateTime? to = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dataContext.AuditEntries.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(entity))
        {
            var normalizedEntity = entity.Trim().ToLowerInvariant();
            query = query.Where(entry => entry.Entity.ToLower() == normalizedEntity);
        }

        if (entityId is Guid id)
        {
            query = query.Where(entry => entry.EntityId == id);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var normalizedAction = action.Trim().ToUpperInvariant();
            query = query.Where(entry => entry.Action == normalizedAction);
        }

        if (from is DateTime fromTime)
        {
            query = query.Where(entry => entry.Timestamp >= fromTime);
        }

        if (to is DateTime toTime)
        {
            query = query.Where(entry => entry.Timestamp <= toTime);
        }

        query = query.OrderBy(entry => entry.Timestamp).ThenBy(entry => entry.Action);

        var entries = limit is int take && take > 0
            ? await query.Take(take).ToListAsync(cancellationToken)
            : await query.ToListAsync(cancellationToken);

        return entries.Select(entry => new AuditEntryDto
        {
            Id = entry.Id,
            Entity = entry.Entity,
            EntityId = entry.EntityId,
            Action = entry.Action,
            UserId = entry.UserId,
            Timestamp = entry.Timestamp,
            ChangeJson = entry.ChangeJson,
            Comment = entry.Comment
        }).ToList();
    }

    private static string SerializeChange(object? change) => change switch
    {
        null => "{}",
        string text when string.IsNullOrWhiteSpace(text) => "{}",
        string text => text,
        JsonElement element => element.GetRawText(),
        _ => JsonSerializer.Serialize(change, SerializerOptions)
    };
}
