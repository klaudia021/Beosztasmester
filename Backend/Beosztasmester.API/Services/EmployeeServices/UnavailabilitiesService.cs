using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IUnavailabilitiesService
{
    Task<IReadOnlyList<UnavailabilityDto>> GetUnavailabilitiesAsync(
        Guid? employeeId,
        DateTime? fromDate,
        DateTime? toDate,
        CancellationToken cancellationToken);
    Task<UnavailabilityDto?> GetUnavailabilityByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<UnavailabilityDto> CreateUnavailabilityAsync(CreateUnavailabilityDto dto, CancellationToken cancellationToken);
    Task<UnavailabilityDto?> UpdateUnavailabilityAsync(Guid id, CreateUnavailabilityDto dto, CancellationToken cancellationToken);
    Task<bool> DeleteUnavailabilityAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class UnavailabilitiesService(DataContext dataContext) : IUnavailabilitiesService
{
    public async Task<IReadOnlyList<UnavailabilityDto>> GetUnavailabilitiesAsync(
        Guid? employeeId,
        DateTime? fromDate,
        DateTime? toDate,
        CancellationToken cancellationToken)
    {
        var query = dataContext.Unavailabilities.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(item => item.DeletedAtUtc == null)
            .Include(item => item.Employee).AsQueryable();

        if (employeeId.HasValue)
        {
            query = query.Where(item => item.EmployeeId == employeeId.Value);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(item => item.EndDate >= DateTime.SpecifyKind(fromDate.Value, DateTimeKind.Utc));
        }

        if (toDate.HasValue)
        {
            query = query.Where(item => item.StartDate <= DateTime.SpecifyKind(toDate.Value, DateTimeKind.Utc));
        }

        var items = await query.OrderBy(item => item.StartDate).ToListAsync(cancellationToken);
        return items.Select(ToDto).ToArray();
    }

    public async Task<UnavailabilityDto?> GetUnavailabilityByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await dataContext.Unavailabilities.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(value => value.DeletedAtUtc == null)
            .Include(value => value.Employee)
            .FirstOrDefaultAsync(value => value.Id == id, cancellationToken);
        return item is null ? null : ToDto(item);
    }

    public async Task<UnavailabilityDto> CreateUnavailabilityAsync(
        CreateUnavailabilityDto dto,
        CancellationToken cancellationToken)
    {
        await ValidateAsync(dto, cancellationToken);
        var item = new Unavailability
        {
            EmployeeId = dto.EmployeeId,
            Type = dto.Type,
            StartDate = ToUtcDate(dto.Start),
            EndDate = ToUtcDate(dto.End),
            Reason = dto.Reason
        };
        dataContext.Unavailabilities.Add(item);
        await dataContext.SaveChangesAsync(cancellationToken);
        return (await GetUnavailabilityByIdAsync(item.Id, cancellationToken))!;
    }

    public async Task<UnavailabilityDto?> UpdateUnavailabilityAsync(
        Guid id,
        CreateUnavailabilityDto dto,
        CancellationToken cancellationToken)
    {
        var item = await dataContext.Unavailabilities.FirstOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (item is null) return null;
        await ValidateAsync(dto, cancellationToken);
        item.EmployeeId = dto.EmployeeId;
        item.Type = dto.Type;
        item.StartDate = ToUtcDate(dto.Start);
        item.EndDate = ToUtcDate(dto.End);
        item.Reason = dto.Reason;
        await dataContext.SaveChangesAsync(cancellationToken);
        return await GetUnavailabilityByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteUnavailabilityAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await dataContext.Unavailabilities.FirstOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (item is null) return false;
        item.DeletedAtUtc = DateTime.UtcNow;
        await dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task ValidateAsync(CreateUnavailabilityDto dto, CancellationToken cancellationToken)
    {
        if (dto.EmployeeId == Guid.Empty ||
            !await dataContext.Employees.AnyAsync(item => item.Id == dto.EmployeeId, cancellationToken))
        {
            throw new ArgumentException("The employee does not exist.");
        }

        if (dto.Start == default || dto.Start > dto.End)
        {
            throw new ArgumentException("The unavailability date range is invalid.");
        }

        if (dto.Type is not ("VACATION" or "SICK" or "TRAINING"))
        {
            throw new ArgumentException("Unavailability type must be VACATION, SICK, or TRAINING.");
        }
    }

    private static UnavailabilityDto ToDto(Unavailability item) =>
        new()
        {
            Id = item.Id,
            EmployeeId = item.EmployeeId,
            EmployeeName = item.Employee.Name,
            Type = item.Type.ToUpperInvariant(),
            Start = DateOnly.FromDateTime(item.StartDate),
            End = DateOnly.FromDateTime(item.EndDate),
            Reason = item.Reason
        };

    private static DateTime ToUtcDate(DateOnly date) =>
        DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
}
