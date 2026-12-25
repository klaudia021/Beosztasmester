using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Beosztasmester.Controllers.Planning;

[ApiController]
[Route("api/[controller]")]
public class RostersController : ControllerBase
{
    private readonly IRostersService _rostersService;

    public RostersController(IRostersService rostersService)
    {
        _rostersService = rostersService;
    }

    /// <summary>
    /// Egy horizont összes beosztásverziójának listázása
    /// </summary>
    [HttpGet("horizon/{horizonId:guid}")]
    public async Task<ActionResult<IEnumerable<RosterVersionDto>>> GetRostersByHorizon(Guid horizonId)
    {
        var versions = await _rostersService.GetRostersByHorizonAsync(horizonId);
        return Ok(versions);
    }

    /// <summary>
    /// Egy konkrét beosztásverzió részletei a hozzárendelésekkel együtt (F5)
    /// </summary>
    [HttpGet("{versionId:guid}")]
    public async Task<ActionResult<RosterVersionDto>> GetRosterVersion(Guid versionId)
    {
        var version = await _rostersService.GetRosterVersionByIdAsync(versionId);
        if (version == null) return NotFound(new { error = "not found" });

        return Ok(version);
    }

    [HttpDelete("{versionId:guid}")]
    public async Task<IActionResult> DeleteRosterVersion(
        Guid versionId,
        [FromQuery] Guid? userId = null,
        CancellationToken cancellationToken = default) =>
        await _rostersService.DeleteRosterVersionAsync(
            versionId,
            ResolveUserId(userId),
            cancellationToken)
            ? NoContent()
            : NotFound();

    /// <summary>
    /// Új beosztásverzió létrehozása a horizont alatt
    /// </summary>
    [HttpPost("horizon/{horizonId:guid}")]
    public async Task<ActionResult<RosterVersionDto>> CreateRosterVersion(
        Guid horizonId,
        [FromQuery] string createdBy = "Planner",
        [FromQuery] Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.CreateRosterVersionAsync(
            horizonId,
            createdBy,
            ResolveUserId(userId),
            cancellationToken);
        return CreatedAtAction(nameof(GetRosterVersion), new { versionId = result.Id }, result);
    }

    /// <summary>
    /// F7: Új DRAFT verzió készítése bármely létező verzióból (például
    /// PUBLISHED vagy ARCHIVED verzióból). A hozzárendelések, zárolások és
    /// megjegyzések átmásolódnak.
    /// </summary>
    [HttpPost("{versionId:guid}/new-version")]
    public async Task<ActionResult<RosterVersionDto>> CreateNewVersion(
        Guid versionId,
        [FromQuery] string? createdBy = null,
        [FromQuery] string? comment = null,
        [FromQuery] Guid? userId = null,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] NewRosterVersionRequestDto? dto = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.CreateNewVersionFromAsync(
            versionId,
            dto?.CreatedBy ?? createdBy ?? "Planner",
            ResolveUserId(dto?.UserId ?? userId),
            dto?.Comment ?? comment,
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return CreatedAtAction(nameof(GetRosterVersion), new { versionId = result.Id }, result);
    }

    /// <summary>
    /// F5: Műszakok kézi módosítása / zárolása / törlése és azonnali újravalidációja
    /// </summary>
    [HttpPatch("{versionId:guid}/assignments")]
    public async Task<ActionResult<PatchValidationResultDto>> PatchAssignments(
        Guid versionId,
        [FromBody] List<PatchAssignmentDto> patchDtos,
        [FromQuery] Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        if (patchDtos is null)
        {
            return BadRequest(new { error = "A patch list is required." });
        }

        var effectiveUserId = ResolveUserId(userId);
        if (effectiveUserId == Guid.Empty)
        {
            effectiveUserId = patchDtos
                .Select(dto => dto.UserId)
                .FirstOrDefault(id => id is Guid value && value != Guid.Empty) ?? Guid.Empty;
        }
        var validationResult = await _rostersService.PatchAssignmentsAsync(
            versionId,
            patchDtos,
            effectiveUserId,
            cancellationToken);
        if (validationResult is null)
        {
            return NotFound(new { error = "Roster version not found." });
        }

        return Ok(validationResult);
    }

    /// <summary>
    /// F5: Egy hozzárendelés zárolása vagy feloldása egy DRAFT verzióban
    /// </summary>
    [HttpPatch("{versionId:guid}/assignments/{assignmentId:guid}/lock")]
    public async Task<ActionResult<AssignmentDto>> SetAssignmentLock(
        Guid versionId,
        Guid assignmentId,
        [FromBody] LockAssignmentDto dto,
        [FromQuery] Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var assignment = await _rostersService.SetAssignmentLockAsync(
            versionId,
            assignmentId,
            dto,
            ResolveUserId(userId ?? dto.UserId),
            cancellationToken);
        if (assignment is null)
        {
            return NotFound(new { error = "Roster version or assignment not found." });
        }

        return Ok(assignment);
    }

    /// <summary>
    /// Beosztás kézi újravalidálása (F5)
    /// </summary>
    [HttpPost("{versionId:guid}/validate")]
    public async Task<ActionResult<ValidationResultDto>> ValidateRoster(Guid versionId)
    {
        var result = await _rostersService.ValidateRosterVersionAsync(versionId);
        return Ok(result);
    }

    /// <summary>
    /// F7: Két verzió közötti különbségek lekérdezése (Diff)
    /// </summary>
    [HttpGet("{versionAId:guid}/diff/{versionBId:guid}")]
    public Task<ActionResult<RosterDiffDto>> CompareVersions(Guid versionAId, Guid versionBId) =>
        CompareVersionsCore(versionAId, versionBId);

    [HttpGet("diff")]
    public Task<ActionResult<RosterDiffDto>> CompareVersionsByQuery(
        [FromQuery] Guid versionAId,
        [FromQuery] Guid versionBId) =>
        CompareVersionsCore(versionAId, versionBId);

    private async Task<ActionResult<RosterDiffDto>> CompareVersionsCore(
        Guid versionAId,
        Guid versionBId)
    {
        var diff = await _rostersService.CompareRosterVersionsAsync(versionAId, versionBId);
        if (diff == null) return NotFound(new { error = "Valamelyik verzió nem található!" });

        return Ok(diff);
    }

    /// <summary>
    /// F7: DRAFT -> PENDING_APPROVAL
    /// </summary>
    [HttpPost("{versionId:guid}/submit")]
    [HttpPost("{versionId:guid}/submit-approval")]
    [HttpPost("{versionId:guid}/request-approval")]
    [HttpPost("{versionId:guid}/pending-approval")]
    public async Task<ActionResult<RosterVersionDto>> SubmitForApproval(
        Guid versionId,
        [FromQuery] string? reason = null,
        [FromQuery] string? comment = null,
        [FromQuery] Guid? userId = null,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RosterTransitionRequestDto? dto = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.SubmitForApprovalAsync(
            versionId,
            ResolveUserId(dto?.UserId ?? userId),
            dto?.Reason ?? dto?.Comment ?? reason ?? comment,
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return Ok(result);
    }

    /// <summary>
    /// F7: PENDING_APPROVAL -> DRAFT (visszaküldés javításra)
    /// </summary>
    [HttpPost("{versionId:guid}/return-to-draft")]
    [HttpPost("{versionId:guid}/return")]
    [HttpPost("{versionId:guid}/reject")]
    public async Task<ActionResult<RosterVersionDto>> ReturnToDraft(
        Guid versionId,
        [FromQuery] string? reason = null,
        [FromQuery] string? comment = null,
        [FromQuery] Guid? userId = null,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RosterTransitionRequestDto? dto = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.ReturnToDraftAsync(
            versionId,
            ResolveUserId(dto?.UserId ?? userId),
            dto?.Reason ?? dto?.Comment ?? reason ?? comment,
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return Ok(result);
    }

    /// <summary>
    /// F7: PENDING_APPROVAL -> PUBLISHED. Publikálás előtt az esetleges
    /// kemény szabálysértéseket ellenőrzi; csak explicit force + indoklással
    /// engedi át. A horizont korábbi PUBLISHED verziója ARCHIVED lesz.
    /// </summary>
    [HttpPost("{versionId:guid}/publish")]
    public async Task<ActionResult<RosterVersionDto>> PublishRoster(
        Guid versionId,
        [FromQuery] bool? force = null,
        [FromQuery] string? reason = null,
        [FromQuery] string? comment = null,
        [FromQuery] Guid? userId = null,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PublishRosterRequestDto? dto = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveUserId = ResolveUserId(dto?.UserId ?? userId);
        var request = new PublishRosterRequestDto
        {
            Force = dto?.Force ?? force ?? false,
            Reason = dto?.Reason ?? reason,
            Comment = dto?.Comment ?? comment,
            UserId = effectiveUserId
        };
        var result = await _rostersService.PublishRosterVersionAsync(
            versionId,
            request,
            effectiveUserId,
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return Ok(result);
    }

    /// <summary>
    /// F7: PUBLISHED -> ARCHIVED
    /// </summary>
    [HttpPost("{versionId:guid}/archive")]
    public async Task<ActionResult<RosterVersionDto>> ArchiveRoster(
        Guid versionId,
        [FromQuery] string? reason = null,
        [FromQuery] string? comment = null,
        [FromQuery] Guid? userId = null,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RosterTransitionRequestDto? dto = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.ArchiveRosterVersionAsync(
            versionId,
            ResolveUserId(dto?.UserId ?? userId),
            dto?.Reason ?? dto?.Comment ?? reason ?? comment,
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return Ok(result);
    }

    /// <summary>
    /// F7: Általános állapotátmenet (a központi állapotgép szabályai szerint).
    /// </summary>
    [HttpPost("{versionId:guid}/transition")]
    [HttpPost("{versionId:guid}/status")]
    [HttpPatch("{versionId:guid}/status")]
    public async Task<ActionResult<RosterVersionDto>> TransitionRoster(
        Guid versionId,
        [FromBody] RosterTransitionRequestDto request,
        [FromQuery] Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rostersService.TransitionRosterVersionAsync(
            versionId,
            request,
            ResolveUserId(userId ?? request.UserId),
            cancellationToken);
        if (result is null) return NotFound(new { error = "Roster version not found." });

        return Ok(result);
    }

    private Guid ResolveUserId(Guid? explicitUserId)
    {
        if (explicitUserId is Guid explicitId && explicitId != Guid.Empty)
        {
            return explicitId;
        }

        if (Guid.TryParse(Request.Headers["X-User-Id"].FirstOrDefault(), out var headerId))
        {
            return headerId;
        }

        return Guid.Empty;
    }
}
