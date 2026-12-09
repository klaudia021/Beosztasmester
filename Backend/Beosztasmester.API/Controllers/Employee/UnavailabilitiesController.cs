
using Microsoft.AspNetCore.Mvc;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;

namespace Beosztasmester.Controllers.Employee;

[ApiController]
[Route("api/[controller]")]
public class UnavailabilitiesController : ControllerBase
{
    private readonly IUnavailabilitiesService _unavailabilitiesService;

    public UnavailabilitiesController(IUnavailabilitiesService unavailabilitiesService)
    {
        _unavailabilitiesService = unavailabilitiesService;
    }

    /// <summary>
    /// Elérhetetlenségek listázása (szűrhető dolgozóra és dátumtartományra)
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UnavailabilityDto>>> GetUnavailabilities(
        [FromQuery] Guid? employeeId,
        [FromQuery] DateTime? fromDate,
        [FromQuery] DateTime? toDate,
        CancellationToken cancellationToken)
    {
        var results = await _unavailabilitiesService.GetUnavailabilitiesAsync(
            employeeId, fromDate, toDate, cancellationToken);
        return Ok(results);
    }

    /// <summary>
    /// Konkrét elérhetetlenség lekérdezése ID alapján
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UnavailabilityDto>> GetUnavailability(Guid id, CancellationToken cancellationToken)
    {
        var result = await _unavailabilitiesService.GetUnavailabilityByIdAsync(id, cancellationToken);
        if (result == null) return NotFound();

        return Ok(result);
    }

    /// <summary>
    /// Új elérhetetlenség (szabadság, betegség stb.) rögzítése
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<UnavailabilityDto>> CreateUnavailability(
        [FromBody] CreateUnavailabilityDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _unavailabilitiesService.CreateUnavailabilityAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetUnavailability), new { id = result.Id }, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UnavailabilityDto>> UpdateUnavailability(
        Guid id,
        [FromBody] CreateUnavailabilityDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _unavailabilitiesService.UpdateUnavailabilityAsync(id, dto, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Elérhetetlenség törlése
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteUnavailability(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _unavailabilitiesService.DeleteUnavailabilityAsync(id, cancellationToken);
        if (!deleted) return NotFound();

        return NoContent();
    }
}
