using Beosztasmester.Models.DTOs;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Mvc;

namespace Beosztasmester.Controllers.Admin;

[ApiController]
[Route("api/masterdata")]
public sealed class MasterDataController(IMasterDataService masterDataService) : ControllerBase
{
    [HttpGet("departments")]
    [HttpGet("~/api/org-units")]
    public async Task<ActionResult<IReadOnlyList<DepartmentDto>>> GetDepartments(CancellationToken cancellationToken) =>
        Ok(await masterDataService.GetDepartmentsAsync(cancellationToken));

    [HttpGet("departments/{id:guid}")]
    [HttpGet("~/api/org-units/{id:guid}")]
    public async Task<ActionResult<DepartmentDto>> GetDepartment(Guid id, CancellationToken cancellationToken)
    {
        var department = await masterDataService.GetDepartmentByIdAsync(id, cancellationToken);
        return department is null ? NotFound() : Ok(department);
    }

    [HttpPost("departments")]
    [HttpPost("~/api/org-units")]
    public async Task<ActionResult<DepartmentDto>> CreateDepartment(
        CreateDepartmentDto dto,
        CancellationToken cancellationToken)
    {
        var department = await masterDataService.CreateDepartmentAsync(dto, cancellationToken);
        return Created($"/api/org-units/{department.Id}", department);
    }

    [HttpPut("departments/{id:guid}")]
    [HttpPut("~/api/org-units/{id:guid}")]
    public async Task<ActionResult<DepartmentDto>> UpdateDepartment(
        Guid id,
        CreateDepartmentDto dto,
        CancellationToken cancellationToken)
    {
        var department = await masterDataService.UpdateDepartmentAsync(id, dto, cancellationToken);
        return department is null ? NotFound() : Ok(department);
    }

    [HttpDelete("departments/{id:guid}")]
    [HttpDelete("~/api/org-units/{id:guid}")]
    public async Task<IActionResult> DeleteDepartment(Guid id, CancellationToken cancellationToken) =>
        await masterDataService.DeleteDepartmentAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpGet("skills")]
    [HttpGet("~/api/competencies")]
    public async Task<ActionResult<IReadOnlyList<SkillDto>>> GetSkills(CancellationToken cancellationToken) =>
        Ok(await masterDataService.GetSkillsAsync(cancellationToken));

    [HttpGet("skills/{id:guid}")]
    [HttpGet("~/api/competencies/{id:guid}")]
    public async Task<ActionResult<SkillDto>> GetSkill(Guid id, CancellationToken cancellationToken)
    {
        var skill = await masterDataService.GetSkillByIdAsync(id, cancellationToken);
        return skill is null ? NotFound() : Ok(skill);
    }

    [HttpPost("skills")]
    [HttpPost("~/api/competencies")]
    public async Task<ActionResult<SkillDto>> CreateSkill(CreateSkillDto dto, CancellationToken cancellationToken)
    {
        var skill = await masterDataService.CreateSkillAsync(dto, cancellationToken);
        return Created($"/api/competencies/{skill.Id}", skill);
    }

    [HttpPut("skills/{id:guid}")]
    [HttpPut("~/api/competencies/{id:guid}")]
    public async Task<ActionResult<SkillDto>> UpdateSkill(
        Guid id,
        CreateSkillDto dto,
        CancellationToken cancellationToken)
    {
        var skill = await masterDataService.UpdateSkillAsync(id, dto, cancellationToken);
        return skill is null ? NotFound() : Ok(skill);
    }

    [HttpDelete("skills/{id:guid}")]
    [HttpDelete("~/api/competencies/{id:guid}")]
    public async Task<IActionResult> DeleteSkill(Guid id, CancellationToken cancellationToken) =>
        await masterDataService.DeleteSkillAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpGet("shift-types")]
    [HttpGet("~/api/shift-types")]
    public async Task<ActionResult<IReadOnlyList<ShiftTypeDto>>> GetShiftTypes(
        [FromQuery] Guid? orgUnitId,
        CancellationToken cancellationToken) =>
        Ok(await masterDataService.GetShiftTypesAsync(orgUnitId, cancellationToken));

    [HttpGet("shift-types/{id:guid}")]
    [HttpGet("~/api/shift-types/{id:guid}")]
    public async Task<ActionResult<ShiftTypeDto>> GetShiftType(Guid id, CancellationToken cancellationToken)
    {
        var shiftType = await masterDataService.GetShiftTypeByIdAsync(id, cancellationToken);
        return shiftType is null ? NotFound() : Ok(shiftType);
    }

    [HttpPost("shift-types")]
    [HttpPost("~/api/shift-types")]
    public async Task<ActionResult<ShiftTypeDto>> CreateShiftType(
        CreateShiftTypeDto dto,
        CancellationToken cancellationToken)
    {
        var shiftType = await masterDataService.CreateShiftTypeAsync(dto, cancellationToken);
        return Created($"/api/shift-types/{shiftType.Id}", shiftType);
    }

    [HttpPut("shift-types/{id:guid}")]
    [HttpPut("~/api/shift-types/{id:guid}")]
    public async Task<ActionResult<ShiftTypeDto>> UpdateShiftType(
        Guid id,
        CreateShiftTypeDto dto,
        CancellationToken cancellationToken)
    {
        var shiftType = await masterDataService.UpdateShiftTypeAsync(id, dto, cancellationToken);
        return shiftType is null ? NotFound() : Ok(shiftType);
    }

    [HttpDelete("shift-types/{id:guid}")]
    [HttpDelete("~/api/shift-types/{id:guid}")]
    public async Task<IActionResult> DeleteShiftType(Guid id, CancellationToken cancellationToken) =>
        await masterDataService.DeleteShiftTypeAsync(id, cancellationToken) ? NoContent() : NotFound();
}
