using System.Globalization;
using Beosztasmester.Exceptions;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IMasterDataService
{
    Task<IReadOnlyList<DepartmentDto>> GetDepartmentsAsync(CancellationToken cancellationToken);
    Task<DepartmentDto?> GetDepartmentByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<DepartmentDto> CreateDepartmentAsync(CreateDepartmentDto dto, CancellationToken cancellationToken);
    Task<DepartmentDto?> UpdateDepartmentAsync(Guid id, CreateDepartmentDto dto, CancellationToken cancellationToken);
    Task<bool> DeleteDepartmentAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<SkillDto>> GetSkillsAsync(CancellationToken cancellationToken);
    Task<SkillDto?> GetSkillByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<SkillDto> CreateSkillAsync(CreateSkillDto dto, CancellationToken cancellationToken);
    Task<SkillDto?> UpdateSkillAsync(Guid id, CreateSkillDto dto, CancellationToken cancellationToken);
    Task<bool> DeleteSkillAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ShiftTypeDto>> GetShiftTypesAsync(Guid? departmentId, CancellationToken cancellationToken);
    Task<ShiftTypeDto?> GetShiftTypeByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<ShiftTypeDto> CreateShiftTypeAsync(CreateShiftTypeDto dto, CancellationToken cancellationToken);
    Task<ShiftTypeDto?> UpdateShiftTypeAsync(Guid id, CreateShiftTypeDto dto, CancellationToken cancellationToken);
    Task<bool> DeleteShiftTypeAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class MasterDataService(DataContext dataContext) : IMasterDataService
{
    public async Task<IReadOnlyList<DepartmentDto>> GetDepartmentsAsync(CancellationToken cancellationToken)
    {
        var departments = await dataContext.Department.AsNoTracking()
            .Include(item => item.ParentUnit)
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);
        return departments.Select(ToDepartmentDto).ToArray();
    }

    public async Task<DepartmentDto?> GetDepartmentByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var department = await dataContext.Department.AsNoTracking()
            .Include(item => item.ParentUnit)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return department is null ? null : ToDepartmentDto(department);
    }

    public async Task<DepartmentDto> CreateDepartmentAsync(CreateDepartmentDto dto, CancellationToken cancellationToken)
    {
        await ValidateDepartmentAsync(dto, null, cancellationToken);
        var department = new Department { Name = dto.Name.Trim(), ParentId = dto.ParentId };
        dataContext.Department.Add(department);
        await dataContext.SaveChangesAsync(cancellationToken);
        return (await GetDepartmentByIdAsync(department.Id, cancellationToken))!;
    }

    public async Task<DepartmentDto?> UpdateDepartmentAsync(Guid id, CreateDepartmentDto dto, CancellationToken cancellationToken)
    {
        var department = await dataContext.Department.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (department is null) return null;
        await ValidateDepartmentAsync(dto, id, cancellationToken);
        department.Name = dto.Name.Trim();
        department.ParentId = dto.ParentId;
        await dataContext.SaveChangesAsync(cancellationToken);
        return await GetDepartmentByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteDepartmentAsync(Guid id, CancellationToken cancellationToken)
    {
        var department = await dataContext.Department.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (department is null) return false;
        if (await dataContext.Department.AnyAsync(item => item.ParentId == id, cancellationToken) ||
            await dataContext.Employees.AnyAsync(item => item.DepartmentId == id, cancellationToken) ||
            await dataContext.ShiftTypes.AnyAsync(item => item.DepartmentId == id, cancellationToken) ||
            await dataContext.Horizons.AnyAsync(item => item.DepartmentId == id, cancellationToken) ||
            await dataContext.Rules.AnyAsync(item => item.DepartmentId == id, cancellationToken) ||
            await dataContext.Demands.AnyAsync(item => item.DepartmentId == id, cancellationToken) ||
            await dataContext.DemandTemplates.AnyAsync(item => item.DepartmentId == id, cancellationToken))
        {
            throw new ResourceConflictException("Org unit is still referenced.");
        }

        dataContext.Department.Remove(department);
        await dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<SkillDto>> GetSkillsAsync(CancellationToken cancellationToken) =>
        await dataContext.Competencies.AsNoTracking()
            .OrderBy(item => item.Name)
            .Select(item => new SkillDto { Id = item.Id, Code = item.Code, Name = item.Name })
            .ToListAsync(cancellationToken);

    public async Task<SkillDto?> GetSkillByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var skill = await dataContext.Competencies.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return skill is null ? null : ToSkillDto(skill);
    }

    public async Task<SkillDto> CreateSkillAsync(CreateSkillDto dto, CancellationToken cancellationToken)
    {
        await EnsureSkillCodeAvailableAsync(dto.Code, null, cancellationToken);
        var skill = new Competency { Code = dto.Code.Trim(), Name = dto.Name.Trim() };
        dataContext.Competencies.Add(skill);
        await dataContext.SaveChangesAsync(cancellationToken);
        return ToSkillDto(skill);
    }

    public async Task<SkillDto?> UpdateSkillAsync(Guid id, CreateSkillDto dto, CancellationToken cancellationToken)
    {
        var skill = await dataContext.Competencies.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (skill is null) return null;
        await EnsureSkillCodeAvailableAsync(dto.Code, id, cancellationToken);
        skill.Code = dto.Code.Trim();
        skill.Name = dto.Name.Trim();
        await dataContext.SaveChangesAsync(cancellationToken);
        return ToSkillDto(skill);
    }

    public async Task<bool> DeleteSkillAsync(Guid id, CancellationToken cancellationToken)
    {
        var skill = await dataContext.Competencies.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (skill is null) return false;
        if (await dataContext.EmployeeCompetencies.AnyAsync(item => item.CompetencyId == id, cancellationToken) ||
            await dataContext.Demands.AnyAsync(item => item.CompetencyId == id, cancellationToken) ||
            await dataContext.DemandTemplates.AnyAsync(item => item.CompetencyId == id, cancellationToken))
        {
            throw new ResourceConflictException("Competency is still referenced.");
        }

        dataContext.Competencies.Remove(skill);
        await dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ShiftTypeDto>> GetShiftTypesAsync(
        Guid? departmentId,
        CancellationToken cancellationToken)
    {
        var query = dataContext.ShiftTypes.AsNoTracking()
            .Include(item => item.Department).AsQueryable();
        if (departmentId.HasValue)
        {
            query = query.Where(item => item.DepartmentId == departmentId.Value);
        }

        var shiftTypes = await query.OrderBy(item => item.Code).ToListAsync(cancellationToken);
        return shiftTypes.Select(ToShiftTypeDto).ToArray();
    }

    public async Task<ShiftTypeDto?> GetShiftTypeByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var shiftType = await dataContext.ShiftTypes.AsNoTracking()
            .Include(item => item.Department)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return shiftType is null ? null : ToShiftTypeDto(shiftType);
    }

    public async Task<ShiftTypeDto> CreateShiftTypeAsync(CreateShiftTypeDto dto, CancellationToken cancellationToken)
    {
        await ValidateShiftTypeAsync(dto, cancellationToken);
        var shiftType = new ShiftType
        {
            DepartmentId = dto.OrgUnitId,
            Code = dto.Code.Trim(),
            StartTime = ParseTime(dto.Start),
            EndTime = ParseTime(dto.End),
            DurationMinutes = dto.DurationMin,
            IsNightShift = dto.Night
        };
        dataContext.ShiftTypes.Add(shiftType);
        await dataContext.SaveChangesAsync(cancellationToken);
        return (await GetShiftTypeByIdAsync(shiftType.Id, cancellationToken))!;
    }

    public async Task<ShiftTypeDto?> UpdateShiftTypeAsync(Guid id, CreateShiftTypeDto dto, CancellationToken cancellationToken)
    {
        var shiftType = await dataContext.ShiftTypes.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (shiftType is null) return null;
        await ValidateShiftTypeAsync(dto, cancellationToken);
        shiftType.DepartmentId = dto.OrgUnitId;
        shiftType.Code = dto.Code.Trim();
        shiftType.StartTime = ParseTime(dto.Start);
        shiftType.EndTime = ParseTime(dto.End);
        shiftType.DurationMinutes = dto.DurationMin;
        shiftType.IsNightShift = dto.Night;
        await dataContext.SaveChangesAsync(cancellationToken);
        return await GetShiftTypeByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteShiftTypeAsync(Guid id, CancellationToken cancellationToken)
    {
        var shiftType = await dataContext.ShiftTypes.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (shiftType is null) return false;
        if (await dataContext.Assignments.AnyAsync(item => item.ShiftTypeId == id, cancellationToken) ||
            await dataContext.Demands.AnyAsync(item => item.ShiftTypeId == id, cancellationToken) ||
            await dataContext.DemandTemplates.AnyAsync(item => item.ShiftTypeId == id, cancellationToken) ||
            await dataContext.Requests.AnyAsync(item => item.ShiftTypeId == id, cancellationToken))
        {
            throw new ResourceConflictException("Shift type is still referenced.");
        }

        dataContext.ShiftTypes.Remove(shiftType);
        await dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task ValidateDepartmentAsync(CreateDepartmentDto dto, Guid? id, CancellationToken cancellationToken)
    {
        if (dto.ParentId == Guid.Empty || (id.HasValue && dto.ParentId == id.Value))
        {
            throw new ArgumentException("The parent org unit is invalid.");
        }

        if (dto.ParentId is Guid parentId &&
            !await dataContext.Department.AnyAsync(item => item.Id == parentId, cancellationToken))
        {
            throw new ArgumentException("The parent org unit does not exist.");
        }
    }

    private async Task ValidateShiftTypeAsync(CreateShiftTypeDto dto, CancellationToken cancellationToken)
    {
        if (dto.OrgUnitId == Guid.Empty ||
            !await dataContext.Department.AnyAsync(item => item.Id == dto.OrgUnitId, cancellationToken))
        {
            throw new ArgumentException("The org unit does not exist.");
        }

        _ = ParseTime(dto.Start);
        _ = ParseTime(dto.End);
        if (dto.DurationMin is < 1 or > 1440)
        {
            throw new ArgumentException("Duration must be between 1 and 1440 minutes.");
        }
    }

    private async Task EnsureSkillCodeAvailableAsync(string code, Guid? id, CancellationToken cancellationToken)
    {
        var normalizedCode = code.Trim();
        if (await dataContext.Competencies.AnyAsync(
                item => item.Code.ToLower() == normalizedCode.ToLower() && item.Id != id,
                cancellationToken))
        {
            throw new ResourceConflictException("A competency with this code already exists.");
        }
    }

    private static DepartmentDto ToDepartmentDto(Department department) =>
        new()
        {
            Id = department.Id,
            Name = department.Name,
            ParentId = department.ParentId,
            ParentName = department.ParentUnit?.Name
        };

    private static SkillDto ToSkillDto(Competency competency) =>
        new() { Id = competency.Id, Code = competency.Code, Name = competency.Name };

    private static ShiftTypeDto ToShiftTypeDto(ShiftType shiftType) =>
        new()
        {
            Id = shiftType.Id,
            OrgUnitId = shiftType.DepartmentId,
            OrgUnitName = shiftType.Department.Name,
            Code = shiftType.Code,
            Start = shiftType.StartTime.ToString(@"hh\:mm"),
            End = shiftType.EndTime.ToString(@"hh\:mm"),
            DurationMin = shiftType.DurationMinutes,
            Night = shiftType.IsNightShift
        };

    private static TimeSpan ParseTime(string value)
    {
        if (!TimeSpan.TryParseExact(value, @"hh\:mm", CultureInfo.InvariantCulture, out var time))
        {
            throw new ArgumentException("Time values must use HH:mm format.");
        }

        return time;
    }
}
