using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Mvc;

namespace Beosztasmester.Controllers.Logging;

[ApiController]
[Route("api/audit")]
public class AuditController : ControllerBase
{
    private readonly IAuditService _auditService;

    public AuditController(IAuditService auditService)
    {
        _auditService = auditService;
    }

    /// <summary>
    /// Audit trail query. Filter by entity, entityId, action and time range.
    /// Example: GET /api/audit?entity=RosterVersion&amp;entityId={versionId}
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> GetAuditEntries(
        [FromQuery] string? entity,
        [FromQuery] Guid? entityId,
        [FromQuery] string? action,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? limit,
        CancellationToken cancellationToken) =>
        Ok(await _auditService.GetEntriesAsync(
            entity,
            entityId,
            action,
            from,
            to,
            limit,
            cancellationToken));
}
