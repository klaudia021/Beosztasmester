using Microsoft.AspNetCore.Mvc;
using Beosztasmester.Services;
using Beosztasmester.Models.DTOs;

namespace Beosztasmester.Controllers.Admin
{
    [ApiController]
    [Route("api/[controller]")]
    public class EmployeesController : ControllerBase
    {
        private readonly IEmployeeService _employeeService;
        public EmployeesController(IEmployeeService employeeService)
        {
            _employeeService = employeeService;
        }
        [HttpGet]
        public async Task<ActionResult<IEnumerable<EmployeeDto>>> GetEmployees(
            [FromQuery] Guid? departmentId,
            [FromQuery] string? status,
            [FromQuery] string? search,
            CancellationToken cancellationToken)
        {
            var employees = await _employeeService.GetEmployeesAsync(departmentId, status, search, cancellationToken);
            return Ok(employees);
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<EmployeeDto>> GetEmployee(Guid id, CancellationToken cancellationToken)
        {
            var employee = await _employeeService.GetEmployeeByIdAsync(id, cancellationToken);
            if (employee == null) return NotFound();

            return Ok(employee);
        }

        [HttpPost]
        public async Task<ActionResult<EmployeeDto>> CreateEmployee(
            [FromBody] CreateEmployeeDto dto,
            CancellationToken cancellationToken)
        {
            var result = await _employeeService.CreateEmployeeAsync(dto, cancellationToken);
            return CreatedAtAction(nameof(GetEmployee), new { id = result.Id }, result);
        }

        [HttpPut("{id:guid}")]
        public async Task<ActionResult<EmployeeDto>> UpdateEmployee(
            Guid id,
            [FromBody] UpdateEmployeeDto dto,
            CancellationToken cancellationToken)
        {
            var updated = await _employeeService.UpdateEmployeeAsync(id, dto, cancellationToken);
            return updated is null ? NotFound() : Ok(updated);
        }

        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> DeleteEmployee(Guid id, CancellationToken cancellationToken)
        {
            var deleted = await _employeeService.DeleteEmployeeAsync(id, cancellationToken);
            if (!deleted) return NotFound();

            return NoContent();
        }

    }
}
