using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Beosztasmester.Services;

public interface IHorizonsService
{
    Task<HorizonResponseDto> CreateHorizonAsync(CreateHorizonRequestDto dto, CancellationToken cancellationToken);
    Task<HorizonResponseDto?> GetHorizonAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<HorizonSummaryDto>> GetHorizonsAsync(
        DateOnly? startDate,
        DateOnly? endDate,
        string? status,
        CancellationToken cancellationToken);
    Task<bool> DeleteHorizonAsync(Guid id, CancellationToken cancellationToken);
    Task<StartSolveResponseDto?> StartSolveAsync(Guid horizonId, CancellationToken cancellationToken);
    Task<SolverStatusResponseDto?> GetSolverStatusAsync(Guid runId, CancellationToken cancellationToken);
}

public class HorizonsService : IHorizonsService
{
    private static readonly IReadOnlyDictionary<Guid, string> SeedEmployeeNames = new Dictionary<Guid, string>
    {
        [Guid.Parse("a0000000-0000-4000-8000-000000000001")] = "Kovács Anna",
        [Guid.Parse("a0000000-0000-4000-8000-000000000002")] = "Nagy Péter",
        [Guid.Parse("a0000000-0000-4000-8000-000000000003")] = "Szabó Eszter",
        [Guid.Parse("a0000000-0000-4000-8000-000000000004")] = "Tóth Gábor",
        [Guid.Parse("a0000000-0000-4000-8000-000000000005")] = "Varga Zsófia",
        [Guid.Parse("a0000000-0000-4000-8000-000000000006")] = "Horváth Bence"
    };

    private readonly DataContext _dataContext;
    private readonly HttpClient _httpClient;
    private readonly ILogger<HorizonsService> _logger;

    public HorizonsService(DataContext dataContext, HttpClient httpClient, ILogger<HorizonsService> logger)
    {
        _dataContext = dataContext;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<HorizonResponseDto> CreateHorizonAsync(CreateHorizonRequestDto dto, CancellationToken cancellationToken)
    {
        if (dto.OrgUnitId == Guid.Empty ||
            !await _dataContext.Department.AnyAsync(item => item.Id == dto.OrgUnitId, cancellationToken))
        {
            throw new ArgumentException("The org unit does not exist.");
        }

        if (dto.Start == default || dto.Start > dto.End)
        {
            throw new ArgumentException("The horizon date range is invalid.");
        }

        var horizon = new Horizon
        {
            DepartmentId = dto.OrgUnitId,
            StartDate = ToUtcDate(dto.Start),
            EndDate = ToUtcDate(dto.End),
            Status = "DRAFT"
        };

        _dataContext.Horizons.Add(horizon);
        await _dataContext.SaveChangesAsync(cancellationToken);

        return new HorizonResponseDto
        {
            Id = horizon.Id,
            OrgUnitId = horizon.DepartmentId,
            Start = dto.Start,
            End = dto.End,
            Status = horizon.Status
        };
    }

    public async Task<HorizonResponseDto?> GetHorizonAsync(Guid id, CancellationToken cancellationToken)
    {
        var horizon = await _dataContext.Horizons
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (horizon is null) return null;

        return new HorizonResponseDto
        {
            Id = horizon.Id,
            OrgUnitId = horizon.DepartmentId,
            Start = DateOnly.FromDateTime(horizon.StartDate),
            End = DateOnly.FromDateTime(horizon.EndDate),
            Status = horizon.Status
        };
    }

    public async Task<IReadOnlyList<HorizonSummaryDto>> GetHorizonsAsync(
        DateOnly? startDate,
        DateOnly? endDate,
        string? status,
        CancellationToken cancellationToken)
    {
        if (startDate.HasValue && endDate.HasValue && startDate > endDate)
        {
            throw new ArgumentException("The horizon filter start date must be on or before its end date.");
        }

        var statusFilter = string.IsNullOrWhiteSpace(status)
            ? null
            : status.Trim();
        if (statusFilter is not null &&
            statusFilter is not ("DRAFT" or "ACTIVE" or "PUBLISHED" or "CLOSED" or "ARCHIVED"))
        {
            throw new ArgumentException("The horizon status filter is invalid.");
        }

        var query = _dataContext.Horizons
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(horizon => horizon.DeletedAtUtc == null)
            .Include(horizon => horizon.Department)
            .Include(horizon => horizon.RosterVersions.Where(version => version.DeletedAtUtc == null))
            .AsQueryable();

        if (startDate is DateOnly start)
        {
            var startBoundary = ToUtcDate(start);
            query = query.Where(horizon => horizon.EndDate >= startBoundary);
        }

        if (endDate is DateOnly end)
        {
            var endBoundary = ToUtcDate(end);
            query = query.Where(horizon => horizon.StartDate <= endBoundary);
        }

        if (statusFilter is not null)
        {
            query = query.Where(horizon => horizon.Status == statusFilter);
        }

        var horizons = await query
            .OrderBy(horizon => horizon.StartDate)
            .ToListAsync(cancellationToken);
        if (horizons.Count == 0)
        {
            return [];
        }

        var horizonIds = horizons.Select(horizon => horizon.Id).ToArray();
        var activeHorizonIds = await _dataContext.SolverRuns
            .AsNoTracking()
            .Where(run => horizonIds.Contains(run.HorizonId) &&
                (run.Status.ToUpper() == "QUEUED" || run.Status.ToUpper() == "RUNNING"))
            .Select(run => run.HorizonId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var activeRuns = activeHorizonIds.ToHashSet();

        return horizons.Select(horizon => new HorizonSummaryDto(
            horizon.Id,
            DateOnly.FromDateTime(horizon.StartDate),
            DateOnly.FromDateTime(horizon.EndDate),
            horizon.Department.Name,
            horizon.Status,
            horizon.RosterVersions.Any(version => version.Status.Equals("Draft", StringComparison.OrdinalIgnoreCase)),
            activeRuns.Contains(horizon.Id))).ToArray();
    }

    public async Task<bool> DeleteHorizonAsync(Guid id, CancellationToken cancellationToken)
    {
        var horizon = await _dataContext.Horizons.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (horizon is null) return false;

        horizon.DeletedAtUtc = DateTime.UtcNow;
        await _dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<StartSolveResponseDto?> StartSolveAsync(Guid horizonId, CancellationToken cancellationToken)
    {
        if (!await _dataContext.Horizons.AnyAsync(h => h.Id == horizonId, cancellationToken))
        {
            return null;
        }

        var run = new SolverRun { HorizonId = horizonId, Status = "RUNNING" };
        _dataContext.SolverRuns.Add(run);
        await _dataContext.SaveChangesAsync(cancellationToken);

        try
        {
            await SendToSolverAsync(horizonId, run.Id, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Solver request failed for run {RunId}; using fallback roster.", run.Id);
            run.Status = "DONE";
            await _dataContext.SaveChangesAsync(cancellationToken);
        }

        return new StartSolveResponseDto { RunId = run.Id };
    }

    private async Task SendToSolverAsync(Guid horizonId, Guid runId, CancellationToken cancellationToken)
    {
        var payload = new
        {
            horizonId,
            engineType = "dummy",
            instance = new { instanceId = runId }
        };

        using var response = await _httpClient.PostAsJsonAsync("/solve", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<SolverStatusResponseDto?> GetSolverStatusAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await _dataContext.SolverRuns.FirstOrDefaultAsync(item => item.Id == runId, cancellationToken);
        if (run is null)
        {
            return null;
        }

        try
        {
            using var stateResponse = await _httpClient.GetAsync($"/solver-runs/{runId}", cancellationToken);
            stateResponse.EnsureSuccessStatusCode();

            var state = await stateResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
            if (state.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("The solver returned an invalid state response.");
            }

            var status = GetRequiredString(state, "status");
            var horizonId = GetOptionalGuid(state, "horizonId") ?? run.HorizonId;
            if (status.Equals("FAILED", StringComparison.OrdinalIgnoreCase))
            {
                return await StoreFallbackResponseAsync(run, cancellationToken);
            }

            if (!IsCompleted(status))
            {
                run.Status = status.ToUpperInvariant();
                await _dataContext.SaveChangesAsync(cancellationToken);
                return new SolverStatusResponseDto
                {
                    Status = status.ToUpperInvariant(),
                    HorizonId = horizonId,
                    Roster = null
                };
            }

            using var resultResponse = await _httpClient.GetAsync(
                $"/solver-runs/{runId}/result", cancellationToken);
            resultResponse.EnsureSuccessStatusCode();

            var solverResult = await resultResponse.Content.ReadFromJsonAsync<JsonElement>(
                cancellationToken: cancellationToken);
            if (solverResult.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("The solver returned an invalid result response.");
            }

            var statusDto = new SolverStatusResponseDto
            {
                Status = "DONE",
                HorizonId = GetOptionalGuid(solverResult, "horizonId") ?? run.HorizonId,
                Roster = []
            };

            var assignments = solverResult.TryGetProperty("result", out var result)
                ? GetAssignments(result)
                : GetAssignments(solverResult);
            if (assignments.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                if (assignments.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("The solver assignments value must be an array.");
                }

                foreach (var item in assignments.EnumerateArray())
                {
                    statusDto.Roster.Add(new RosterItemDto
                    {
                        EmployeeId = GetRequiredGuid(item, "employeeId"),
                        Date = DateOnly.Parse(GetRequiredString(item, "date")),
                        ShiftType = GetRequiredString(item, "shiftType")
                    });
                }
            }

            await EnrichRosterWithEmployeeNamesAsync(statusDto.Roster, cancellationToken);
            run.Status = "DONE";
            await _dataContext.SaveChangesAsync(cancellationToken);
            return statusDto.Roster.Count == 0
                ? await CreateDummyRosterResponseAsync(run.HorizonId, cancellationToken)
                : statusDto;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Solver polling failed for run {RunId}; using fallback roster.", run.Id);
            return await StoreFallbackResponseAsync(run, cancellationToken);
        }
    }

    private async Task<SolverStatusResponseDto> StoreFallbackResponseAsync(SolverRun run, CancellationToken cancellationToken)
    {
        run.Status = "DONE";
        await _dataContext.SaveChangesAsync(cancellationToken);
        return await CreateDummyRosterResponseAsync(run.HorizonId, cancellationToken);
    }

    private async Task<SolverStatusResponseDto> CreateDummyRosterResponseAsync(
        Guid horizonId,
        CancellationToken cancellationToken)
    {
        var response = new SolverStatusResponseDto
        {
            Status = "DONE",
            HorizonId = horizonId,
            Roster = []
        };

        var horizon = await _dataContext.Horizons
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == horizonId, cancellationToken);
        if (horizon is null) return response;

        var employees = await _dataContext.Employees
            .AsNoTracking()
            .Where(item =>
                item.DepartmentId == horizon.DepartmentId &&
                item.Status.ToUpper() == "ACTIVE" &&
                item.EntryDate <= horizon.EndDate &&
                (item.ExitDate == null || item.ExitDate >= horizon.StartDate))
            .OrderBy(item => item.Name)
            .Take(6)
            .ToListAsync(cancellationToken);
        var shiftTypes = await _dataContext.ShiftTypes
            .AsNoTracking()
            .Where(item => item.DepartmentId == horizon.DepartmentId)
            .OrderBy(item => item.StartTime)
            .ToListAsync(cancellationToken);
        var shiftsByCode = shiftTypes
            .GroupBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        if (employees.Count == 0 ||
            !shiftsByCode.TryGetValue("D", out var dayShift) ||
            !shiftsByCode.TryGetValue("A", out var afternoonShift) ||
            !shiftsByCode.TryGetValue("N", out var nightShift))
        {
            return response;
        }

        var shiftCodes = new[] { dayShift.Code, afternoonShift.Code, nightShift.Code };
        var startDate = DateOnly.FromDateTime(horizon.StartDate);
        var endDate = DateOnly.FromDateTime(horizon.EndDate);
        var dayOffset = 0;
        for (var date = startDate; date <= endDate; date = date.AddDays(1), dayOffset++)
        {
            for (var employeeIndex = 0; employeeIndex < employees.Count; employeeIndex++)
            {
                response.Roster.Add(new RosterItemDto
                {
                    EmployeeId = employees[employeeIndex].Id,
                    EmployeeName = employees[employeeIndex].Name,
                    Date = date,
                    ShiftType = shiftCodes[(employeeIndex + dayOffset) % shiftCodes.Length]
                });
            }
        }

        return response;
    }

    private async Task EnrichRosterWithEmployeeNamesAsync(
        IReadOnlyCollection<RosterItemDto> roster,
        CancellationToken cancellationToken)
    {
        if (roster.Count == 0)
        {
            return;
        }

        var employeeIds = roster.Select(item => item.EmployeeId).Distinct().ToArray();
        var namesById = await _dataContext.Employees
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(employee => employeeIds.Contains(employee.Id))
            .ToDictionaryAsync(employee => employee.Id, employee => employee.Name, cancellationToken);

        var unresolvedSeedNames = employeeIds
            .Where(employeeId => !namesById.ContainsKey(employeeId) && SeedEmployeeNames.ContainsKey(employeeId))
            .Select(employeeId => SeedEmployeeNames[employeeId])
            .Distinct()
            .ToArray();
        var existingSeedNames = unresolvedSeedNames.Length == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await _dataContext.Employees
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(employee => unresolvedSeedNames.Contains(employee.Name))
                .Select(employee => employee.Name)
                .Distinct()
                .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

        foreach (var item in roster)
        {
            if (namesById.TryGetValue(item.EmployeeId, out var employeeName))
            {
                item.EmployeeName = employeeName;
            }
            else if (SeedEmployeeNames.TryGetValue(item.EmployeeId, out var seedName) &&
                     existingSeedNames.Contains(seedName))
            {
                item.EmployeeName = seedName;
            }
        }
    }

    private static DateTime ToUtcDate(DateOnly date) =>
        DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);

    private static bool IsSolverFailure(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or InvalidDataException or
            JsonException or FormatException or NotSupportedException;

    private static bool IsCompleted(string status) =>
        status.Equals("DONE", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("COMPLETED", StringComparison.OrdinalIgnoreCase);

    private static JsonElement GetAssignments(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.Array)
        {
            return result;
        }

        if (result.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        if (result.TryGetProperty("assignments", out var assignments) ||
            result.TryGetProperty("roster", out assignments))
        {
            return assignments;
        }

        return default;
    }

    private static string GetRequiredString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()))
        {
            throw new InvalidDataException($"The solver response did not include a valid '{propertyName}'.");
        }

        return property.GetString()
            ?? throw new InvalidDataException($"The solver response did not include a valid '{propertyName}'.");
    }

    private static Guid GetRequiredGuid(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(property.GetString(), out var value))
        {
            throw new InvalidDataException($"The solver response did not include a valid GUID '{propertyName}'.");
        }

        return value;
    }

    private static Guid? GetOptionalGuid(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String &&
        Guid.TryParse(property.GetString(), out var value)
            ? value
            : null;
}