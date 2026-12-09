using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IEmployeeService
{
    Task<IReadOnlyList<EmployeeDto>> GetEmployeesAsync(Guid? departmentId, string? status, string? search, CancellationToken cancellationToken);
    Task<EmployeeDto?> GetEmployeeByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<EmployeeDto> CreateEmployeeAsync(CreateEmployeeDto dto, CancellationToken cancellationToken);
    Task<EmployeeDto?> UpdateEmployeeAsync(Guid id, UpdateEmployeeDto dto, CancellationToken cancellationToken);
    Task<bool> DeleteEmployeeAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class EmployeeService(DataContext dataContext) : IEmployeeService
{
    public async Task<IReadOnlyList<EmployeeDto>> GetEmployeesAsync(
        Guid? departmentId,
        string? status,
        string? search,
        CancellationToken cancellationToken)
    {
        var query = dataContext.Employees
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(employee => employee.DeletedAtUtc == null)
            .Include(employee => employee.Department)
            .Include(employee => employee.EmployeeCompetencies.Where(item =>
                item.DeletedAtUtc == null && item.Competency.DeletedAtUtc == null))
                .ThenInclude(employeeCompetency => employeeCompetency.Competency)
            .AsQueryable();

        if (departmentId.HasValue)
        {
            query = query.Where(employee => employee.DepartmentId == departmentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(employee => employee.Status.ToLower() == status.ToLower());
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(employee => employee.Name.Contains(search));
        }

        var employees = await query.OrderBy(employee => employee.Name).ToListAsync(cancellationToken);
        return employees.Select(ToEmployeeDto).ToArray();
    }

    public async Task<EmployeeDto?> GetEmployeeByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await dataContext.Employees
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(item => item.DeletedAtUtc == null)
            .Include(item => item.Department)
            .Include(item => item.EmployeeCompetencies.Where(link =>
                link.DeletedAtUtc == null && link.Competency.DeletedAtUtc == null))
                .ThenInclude(item => item.Competency)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return employee is null ? null : ToEmployeeDto(employee);
    }

    public async Task<EmployeeDto> CreateEmployeeAsync(CreateEmployeeDto dto, CancellationToken cancellationToken)
    {
        await ValidateEmployeeAsync(dto.OrgUnitId, dto.Status, dto.StartDate, dto.EndDate, dto.CompetencyIds, cancellationToken);

        var employee = new Employee
        {
            DepartmentId = dto.OrgUnitId,
            Name = dto.Name.Trim(),
            Status = dto.Status,
            ContractHoursPerWeek = dto.ContractHoursPerWeek,
            EntryDate = ToUtcDate(dto.StartDate),
            ExitDate = dto.EndDate is null ? null : ToUtcDate(dto.EndDate.Value)
        };
        employee.EmployeeCompetencies = CreateEmployeeCompetencies(employee, dto.CompetencyIds);

        dataContext.Employees.Add(employee);
        await dataContext.SaveChangesAsync(cancellationToken);
        return (await GetEmployeeByIdAsync(employee.Id, cancellationToken))!;
    }

    public async Task<EmployeeDto?> UpdateEmployeeAsync(Guid id, UpdateEmployeeDto dto, CancellationToken cancellationToken)
    {
        var employee = await dataContext.Employees
            .IgnoreQueryFilters()
            .Include(item => item.EmployeeCompetencies.Where(link => link.DeletedAtUtc == null))
            .FirstOrDefaultAsync(item => item.Id == id && item.DeletedAtUtc == null, cancellationToken);
        if (employee is null) return null;

        await ValidateEmployeeAsync(dto.OrgUnitId, dto.Status, dto.StartDate, dto.EndDate, dto.CompetencyIds, cancellationToken);
        employee.DepartmentId = dto.OrgUnitId;
        employee.Name = dto.Name.Trim();
        employee.Status = dto.Status;
        employee.ContractHoursPerWeek = dto.ContractHoursPerWeek;
        employee.EntryDate = ToUtcDate(dto.StartDate);
        employee.ExitDate = dto.EndDate is null ? null : ToUtcDate(dto.EndDate.Value);

        var endedAt = DateTime.UtcNow;
        foreach (var employeeCompetency in employee.EmployeeCompetencies)
        {
            employeeCompetency.ValidTo = endedAt.Date;
            employeeCompetency.DeletedAtUtc = endedAt;
        }

        employee.EmployeeCompetencies = CreateEmployeeCompetencies(employee, dto.CompetencyIds);
        await dataContext.SaveChangesAsync(cancellationToken);
        return await GetEmployeeByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteEmployeeAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await dataContext.Employees.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (employee is null) return false;
        employee.DeletedAtUtc = DateTime.UtcNow;
        await dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task ValidateEmployeeAsync(
        Guid orgUnitId,
        string status,
        DateOnly startDate,
        DateOnly? endDate,
        IReadOnlyCollection<Guid> competencyIds,
        CancellationToken cancellationToken)
    {
        if (orgUnitId == Guid.Empty ||
            !await dataContext.Department.AnyAsync(item => item.Id == orgUnitId, cancellationToken))
        {
            throw new ArgumentException("The org unit does not exist.");
        }

        if (status is not ("ACTIVE" or "INACTIVE"))
        {
            throw new ArgumentException("Status must be ACTIVE or INACTIVE.");
        }

        if (startDate == default || endDate < startDate)
        {
            throw new ArgumentException("The employee date range is invalid.");
        }

        var distinctIds = competencyIds.Distinct().ToArray();
        if (distinctIds.Length != 0 &&
            await dataContext.Competencies.CountAsync(item => distinctIds.Contains(item.Id), cancellationToken) != distinctIds.Length)
        {
            throw new ArgumentException("One or more competency IDs do not exist.");
        }
    }

    private static List<EmployeeCompetency> CreateEmployeeCompetencies(Employee employee, IReadOnlyCollection<Guid> competencyIds) =>
        competencyIds.Distinct().Select(id => new EmployeeCompetency
        {
            Employee = employee,
            CompetencyId = id,
            ValidFrom = DateTime.UtcNow.Date
        }).ToList();

    private static EmployeeDto ToEmployeeDto(Employee employee) =>
        new()
        {
            Id = employee.Id,
            OrgUnitId = employee.DepartmentId,
            OrgUnitName = employee.Department.Name,
            Name = employee.Name,
            Status = employee.Status.ToUpperInvariant(),
            ContractHoursPerWeek = employee.ContractHoursPerWeek,
            StartDate = DateOnly.FromDateTime(employee.EntryDate),
            EndDate = employee.ExitDate is null ? null : DateOnly.FromDateTime(employee.ExitDate.Value),
            CompetencyIds = employee.EmployeeCompetencies.Select(item => item.CompetencyId).ToList(),
            CompetencyNames = employee.EmployeeCompetencies.Select(item => item.Competency.Name).Order().ToList()
        };

    private static DateTime ToUtcDate(DateOnly date) =>
        DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
}
