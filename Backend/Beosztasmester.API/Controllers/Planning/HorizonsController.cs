using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Mvc;

namespace Beosztasmester.Controllers.Planning;

[ApiController]
[Route("api/horizons")]
public class HorizonsController : ControllerBase
{
    private readonly IHorizonsService _horizonsService;

    public HorizonsController(IHorizonsService horizonsService)
    {
        _horizonsService = horizonsService;
    }

    /// <summary>
    /// POST /api/horizons — Új horizont létrehozása
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<HorizonResponseDto>> CreateHorizon(
        [FromBody] CreateHorizonRequestDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _horizonsService.CreateHorizonAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetHorizon), new { id = result.Id }, result);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<HorizonSummaryDto>>> GetHorizons(
        [FromQuery] DateOnly? startDate,
        [FromQuery] DateOnly? endDate,
        [FromQuery] string? status,
        CancellationToken cancellationToken) =>
        Ok(await _horizonsService.GetHorizonsAsync(startDate, endDate, status, cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<HorizonResponseDto>> GetHorizon(Guid id, CancellationToken cancellationToken)
    {
        var result = await _horizonsService.GetHorizonAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteHorizon(Guid id, CancellationToken cancellationToken) =>
        await _horizonsService.DeleteHorizonAsync(id, cancellationToken) ? NoContent() : NotFound();

    /// <summary>
    /// POST /api/horizons/{id}/solve — Solver indítása (202 Accepted)
    /// </summary>
    [HttpPost("{id:guid}/solve")]
    public async Task<ActionResult<StartSolveResponseDto>> StartSolve(
        Guid id,
        [FromBody] StartSolveRequestDto? request,
        CancellationToken cancellationToken)
    {
        var result = await _horizonsService.StartSolveAsync(
            id,
            request ?? new StartSolveRequestDto(),
            cancellationToken);
        if (result == null)
        {
            return NotFound(new { error = $"Entity not found with id '{id}' - StartSolve function" });
        }

        return Accepted(result);
    }

    /// <summary>
    /// GET /api/solver-runs/{runId} — Solver state polling.
    /// </summary>
    [HttpGet("~/api/solver-runs/{runId:guid}")]
    public async Task<ActionResult<SolverStatusResponseDto>> GetStatus(Guid runId, CancellationToken cancellationToken)
    {
        var result = await _horizonsService.GetSolverStatusAsync(runId, cancellationToken);

        if (result == null)
        {
            return NotFound(new
            {
                error = $"Solver run process not found with runId '{runId}' - GetStatus function"
            });
        }

        return Ok(result);
    }

    [HttpDelete("~/api/solver-runs/{runId:guid}")]
    public async Task<ActionResult<SolverStatusResponseDto>> CancelRun(
        Guid runId,
        CancellationToken cancellationToken)
    {
        var result = await _horizonsService.CancelSolveAsync(runId, cancellationToken);
        if (result is null)
        {
            return NotFound(new { error = $"Solver run '{runId}' was not found." });
        }

        if (result.Status == "FAILED")
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = result.Error });
        }

        return Ok(result);
    }
}