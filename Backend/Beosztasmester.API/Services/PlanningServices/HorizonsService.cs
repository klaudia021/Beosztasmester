using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;
using Rule = Beosztasmester.Models.Data.Rule;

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
    Task<StartSolveResponseDto?> StartSolveAsync(
        Guid horizonId,
        StartSolveRequestDto request,
        CancellationToken cancellationToken);
    Task<SolverStatusResponseDto?> GetSolverStatusAsync(Guid runId, CancellationToken cancellationToken);
    Task<SolverStatusResponseDto?> CancelSolveAsync(Guid runId, CancellationToken cancellationToken);
    Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken);
}

public class HorizonsService : IHorizonsService
{
    private readonly DataContext _dataContext;
    private readonly HttpClient _httpClient;
    private readonly ILogger<HorizonsService> _logger;
    private readonly IAuditService _auditService;

    public HorizonsService(
        DataContext dataContext,
        HttpClient httpClient,
        ILogger<HorizonsService> logger,
        IAuditService auditService)
    {
        _dataContext = dataContext;
        _httpClient = httpClient;
        _logger = logger;
        _auditService = auditService;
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

        var statusFilter = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
        if (statusFilter is not null &&
            statusFilter is not ("DRAFT" or "ACTIVE" or "PUBLISHED" or "CLOSED" or "ARCHIVED"))
        {
            throw new ArgumentException("The horizon status filter is invalid.");
        }

        var query = _dataContext.Horizons
            .AsNoTracking()
            .Where(horizon => horizon.DeletedAtUtc == null)
            .Include(horizon => horizon.Department)
            .Include(horizon => horizon.RosterVersions.Where(version => version.DeletedAtUtc == null))
            .AsQueryable();

        if (startDate is DateOnly start)
        {
            query = query.Where(horizon => horizon.EndDate >= ToUtcDate(start));
        }

        if (endDate is DateOnly end)
        {
            query = query.Where(horizon => horizon.StartDate <= ToUtcDate(end));
        }

        if (statusFilter is not null)
        {
            query = query.Where(horizon => horizon.Status == statusFilter);
        }

        var horizons = await query.OrderBy(horizon => horizon.StartDate).ToListAsync(cancellationToken);
        if (horizons.Count == 0) return [];

        var horizonIds = horizons.Select(horizon => horizon.Id).ToArray();
        var activeHorizonIds = await _dataContext.SolverRuns
            .AsNoTracking()
            .Where(run => horizonIds.Contains(run.HorizonId) &&
                (run.Status == "QUEUED" || run.Status == "RUNNING"))
            .Select(run => run.HorizonId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var activeRuns = activeHorizonIds.ToHashSet();

        return horizons.Select(horizon => new HorizonSummaryDto(
            horizon.Id,
            horizon.DepartmentId,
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

    public async Task<StartSolveResponseDto?> StartSolveAsync(
        Guid horizonId,
        StartSolveRequestDto request,
        CancellationToken cancellationToken)
    {
        var horizonExists = await _dataContext.Horizons.AnyAsync(h => h.Id == horizonId, cancellationToken);
        if (!horizonExists) return null;
        if (request.TimeLimitSeconds <= 0)
        {
            throw new ArgumentException("The solver time limit must be greater than zero.");
        }

        var run = new SolverRun
        {
            HorizonId = horizonId,
            Status = "QUEUED",
            TimeLimitSec = request.TimeLimitSeconds
        };
        _dataContext.SolverRuns.Add(run);
        await _dataContext.SaveChangesAsync(cancellationToken);

        try
        {
            await SendToSolverAsync(horizonId, run.Id, request, cancellationToken);
            await _dataContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Solver request failed for run {RunId}.", run.Id);
            SetFailed(run, $"The solver could not start the run: {exception.Message}");
            await _dataContext.SaveChangesAsync(CancellationToken.None);
        }

        return new StartSolveResponseDto { RunId = run.Id };
    }

    private async Task SendToSolverAsync(
        Guid horizonId,
        Guid runId,
        StartSolveRequestDto request,
        CancellationToken cancellationToken)
    {
        var horizon = await _dataContext.Horizons
            .AsNoTracking()
            .Where(item => item.Id == horizonId)
            .Select(item => new { item.DepartmentId, item.StartDate, item.EndDate })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidDataException("The horizon no longer exists.");
        var horizonStart = DateOnly.FromDateTime(horizon.StartDate);
        var horizonEnd = DateOnly.FromDateTime(horizon.EndDate);
        var employees = await _dataContext.Employees
            .Where(employee =>
                employee.DepartmentId == horizon.DepartmentId &&
                employee.Status.ToUpper() == "ACTIVE")
            .Include(employee => employee.EmployeeCompetencies)
                .ThenInclude(item => item.Competency)
            .Include(employee => employee.Unavailabilities)
            .ToListAsync(cancellationToken);
        var shiftTypes = await _dataContext.ShiftTypes
            .Where(shift => shift.DepartmentId == horizon.DepartmentId)
            .ToListAsync(cancellationToken);
        var demands = await _dataContext.Demands
            .Where(demand => demand.DepartmentId == horizon.DepartmentId &&
                demand.Date >= horizon.StartDate && demand.Date <= horizon.EndDate)
            .Include(demand => demand.ShiftType)
            .Include(demand => demand.Competency)
            .ToListAsync(cancellationToken);
        var requests = await _dataContext.Requests
            .Where(item => employees.Select(employee => employee.Id).Contains(item.EmployeeId) &&
                item.Date >= horizon.StartDate && item.Date <= horizon.EndDate &&
                (item.Status.ToUpper() == "PENDING" || item.Status.ToUpper() == "ACCEPTED"))
            .Include(item => item.ShiftType)
            .ToListAsync(cancellationToken);
        var rules = await _dataContext.Rules
            .Where(rule => rule.DepartmentId == horizon.DepartmentId && rule.IsActive)
            .ToListAsync(cancellationToken);

        var draftVersionId = await _dataContext.RosterVersions
            .Where(version => version.HorizonId == horizonId &&
                version.Status.ToUpper() == RosterVersionStatus.Draft)
            .OrderByDescending(version => version.VersionNumber)
            .Select(version => (Guid?)version.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var lockedAssignments = draftVersionId is Guid draftId
            ? await _dataContext.Assignments
                .Where(assignment => assignment.RosterVersionId == draftId && assignment.IsLocked)
                .Include(assignment => assignment.ShiftType)
                .ToListAsync(cancellationToken)
            : [];
        var previousVersionId = await _dataContext.RosterVersions
            .Where(version => version.HorizonId == horizonId && version.Status.ToUpper() == "PUBLISHED")
            .OrderByDescending(version => version.VersionNumber)
            .Select(version => (Guid?)version.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var previousAssignments = previousVersionId is Guid publishedId
            ? await _dataContext.Assignments
                .Where(assignment => assignment.RosterVersionId == publishedId)
                .Include(assignment => assignment.ShiftType)
                .ToListAsync(cancellationToken)
            : [];

        var payload = new
        {
            horizonId,
            solverId = request.SolverId,
            timeLimitSec = request.TimeLimitSeconds,
            warmStart = request.UseGreedyWarmStart,
            instance = new
            {
                instanceId = runId,
                horizon = new
                {
                    start = horizonStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    days = horizonEnd.DayNumber - horizonStart.DayNumber + 1
                },
                shiftTypes = shiftTypes.Select(shift => new
                {
                    code = shift.Code,
                    start = shift.StartTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                    durationMin = shift.DurationMinutes,
                    night = shift.IsNightShift
                }),
                skills = employees.SelectMany(employee => employee.EmployeeCompetencies)
                    .Where(item => item.ValidFrom <= horizon.EndDate &&
                        (item.ValidTo == null || item.ValidTo >= horizon.StartDate))
                    .Select(item => item.Competency.Code)
                    .Distinct(),
                employees = employees.Select(employee => new
                {
                    id = employee.Id.ToString(),
                    contractHoursPerWeek = employee.ContractHoursPerWeek,
                    skills = employee.EmployeeCompetencies
                        .Where(item => item.ValidFrom <= horizon.EndDate &&
                            (item.ValidTo == null || item.ValidTo >= horizon.StartDate))
                        .Select(item => item.Competency.Code)
                        .Distinct(),
                    allowedShiftTypes = Array.Empty<string>(),
                    unavailable = employee.Unavailabilities
                        .Where(item => item.StartDate <= horizon.EndDate && item.EndDate >= horizon.StartDate)
                        .Select(item => new
                        {
                            from = DateOnly.FromDateTime(item.StartDate < horizon.StartDate
                                ? horizon.StartDate : item.StartDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            to = DateOnly.FromDateTime(item.EndDate > horizon.EndDate
                                ? horizon.EndDate : item.EndDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        })
                }),
                demand = demands.Select(demand => new
                {
                    date = DateOnly.FromDateTime(demand.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    shiftType = demand.ShiftType.Code,
                    skill = demand.Competency?.Code,
                    min = demand.MinHeadcount,
                    max = demand.MaxHeadcount
                }),
                requests = requests.Select(item => new
                {
                    employeeId = item.EmployeeId.ToString(),
                    date = DateOnly.FromDateTime(item.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    type = item.ShiftTypeId.HasValue ? "PREFERRED_SHIFT" : item.Type,
                    shiftType = item.ShiftType?.Code,
                    priority = item.Priority
                }),
                rules = rules.Select(rule => new
                {
                    type = rule.TypeCode,
                    hard = rule.IsHard,
                    weight = rule.Weight,
                    @params = ParseRuleParameters(rule.ParametersJson)
                }),
                lockedAssignments = lockedAssignments.Select(assignment => new
                {
                    employeeId = assignment.EmployeeId.ToString(),
                    date = DateOnly.FromDateTime(assignment.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    shiftType = assignment.ShiftType.Code
                }),
                previousAssignments = previousAssignments.Select(assignment => new
                {
                    employeeId = assignment.EmployeeId.ToString(),
                    date = DateOnly.FromDateTime(assignment.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    shiftType = assignment.ShiftType.Code
                })
            }
        };

        using var response = await _httpClient.PostAsJsonAsync("/solve", payload, cancellationToken);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        if (body.ValueKind != JsonValueKind.Object ||
            !body.TryGetProperty("runId", out var returnedRunId) ||
            returnedRunId.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(returnedRunId.GetString(), out var parsedRunId) ||
            parsedRunId != runId)
        {
            throw new InvalidDataException("The solver returned an invalid run id.");
        }
    }

    private static JsonElement ParseRuleParameters(string parametersJson)
    {
        using var document = JsonDocument.Parse(parametersJson);
        return document.RootElement.Clone();
    }

    public async Task<SolverStatusResponseDto?> GetSolverStatusAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await _dataContext.SolverRuns.FirstOrDefaultAsync(item => item.Id == runId, cancellationToken);
        if (run is null) return null;

        if (IsTerminal(run.Status))
        {
            return await CreateStatusResponseAsync(run, cancellationToken);
        }

        try
        {
            using var stateResponse = await _httpClient.GetAsync($"/solver-runs/{runId}", cancellationToken);
            stateResponse.EnsureSuccessStatusCode();
            var state = await stateResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
            var solverStatus = GetRequiredString(state, "status");
            ApplySolverTimes(run, state);

            switch (NormalizeSolverStatus(solverStatus))
            {
                case "QUEUED":
                case "RUNNING":
                    var activeStatus = NormalizeSolverStatus(solverStatus);
                    run.TransitionTo(run.Status == "RUNNING" ? "RUNNING" : activeStatus);
                    await _dataContext.SaveChangesAsync(cancellationToken);
                    break;
                case "DONE":
                case "FEASIBLE_TIMEOUT":
                case "CANCELLED":
                    var result = await GetSolverResultAsync(runId, cancellationToken);
                    if (result is not null)
                    {
                        var finalStatus = NormalizeSolverStatus(solverStatus);
                        if (TryReadSolution(result.Value, out var solution))
                        {
                            var assignments = ParseAssignments(solution.Assignments);
                            await PersistSolverRosterAsync(run, assignments, solution, finalStatus, cancellationToken);
                        }
                        else if (finalStatus == "DONE")
                        {
                            throw new InvalidDataException("The solver completed without a usable roster.");
                        }
                        else
                        {
                            TransitionToFinalStatus(run, finalStatus);
                            run.FinishedAt ??= DateTime.UtcNow;
                            await _dataContext.SaveChangesAsync(cancellationToken);
                        }
                    }
                    else
                    {
                        TransitionToFinalStatus(run, NormalizeSolverStatus(solverStatus));
                        run.FinishedAt ??= DateTime.UtcNow;
                        await _dataContext.SaveChangesAsync(cancellationToken);
                    }
                    break;
                case "INFEASIBLE":
                    await PersistInfeasibilityAsync(run, runId, cancellationToken);
                    TransitionToFinalStatus(run, "INFEASIBLE");
                    run.FinishedAt ??= DateTime.UtcNow;
                    await _dataContext.SaveChangesAsync(cancellationToken);
                    break;
                case "FAILED":
                    SetFailed(run, GetOptionalString(state, "error") ?? "The solver reported a failure.");
                    await _dataContext.SaveChangesAsync(cancellationToken);
                    break;
                default:
                    throw new InvalidDataException($"The solver returned unsupported status '{solverStatus}'.");
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Solver polling failed for run {RunId}.", run.Id);
            SetFailed(run, $"The solver failed: {exception.Message}");
            await _dataContext.SaveChangesAsync(CancellationToken.None);
        }

        return await CreateStatusResponseAsync(run, cancellationToken);
    }

    public async Task<SolverStatusResponseDto?> CancelSolveAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await _dataContext.SolverRuns.FirstOrDefaultAsync(item => item.Id == runId, cancellationToken);
        if (run is null) return null;
        if (run.Status == "CANCELLED") return await CreateStatusResponseAsync(run, cancellationToken);
        if (IsTerminal(run.Status)) return await CreateStatusResponseAsync(run, cancellationToken);

        try
        {
            using var cancelResponse = await _httpClient.DeleteAsync($"/solver-runs/{runId}", cancellationToken);
            if (cancelResponse.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.NoContent or HttpStatusCode.OK))
            {
                cancelResponse.EnsureSuccessStatusCode();
            }

            var result = await GetSolverResultAsync(runId, cancellationToken, allowNotFound: true);
            if (result is not null && TryReadSolution(result.Value, out var solution))
            {
                var assignments = ParseAssignments(solution.Assignments);
                await PersistSolverRosterAsync(run, assignments, solution, "CANCELLED", cancellationToken);
            }
            else
            {
                TransitionToFinalStatus(run, "CANCELLED");
                run.FinishedAt ??= DateTime.UtcNow;
                await _dataContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Solver cancellation failed for run {RunId}.", run.Id);
            SetFailed(run, $"The solver cancellation failed: {exception.Message}");
            await _dataContext.SaveChangesAsync(CancellationToken.None);
        }

        return await CreateStatusResponseAsync(run, cancellationToken);
    }

    public async Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        var activeRuns = await _dataContext.SolverRuns
            .Where(run => run.Status == "QUEUED" || run.Status == "RUNNING")
            .ToListAsync(cancellationToken);

        foreach (var run in activeRuns)
        {
            try
            {
                using var response = await _httpClient.GetAsync(
                    $"/solver-runs/{run.Id}",
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    SetFailed(run, "interrupted");
                    continue;
                }

                var state = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
                var status = NormalizeSolverStatus(GetRequiredString(state, "status"));
                if (status is "QUEUED" or "RUNNING")
                {
                    ApplySolverTimes(run, state);
                    run.TransitionTo(run.Status == "RUNNING" ? "RUNNING" : status);
                }
                else
                {
                    await GetSolverStatusAsync(run.Id, cancellationToken);
                }
            }
            catch (Exception exception) when (IsSolverFailure(exception))
            {
                _logger.LogWarning(exception, "Run {RunId} was interrupted by a backend restart.", run.Id);
                SetFailed(run, "interrupted");
            }
        }

        await _dataContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<JsonElement?> GetSolverResultAsync(
        Guid runId,
        CancellationToken cancellationToken,
        bool allowNotFound = false)
    {
        using var response = await _httpClient.GetAsync(
            $"/solver-runs/{runId}/result",
            cancellationToken);
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        if (result.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The solver returned an invalid result response.");
        }

        return result;
    }

    private async Task PersistInfeasibilityAsync(
        SolverRun run,
        Guid runId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await GetSolverResultAsync(runId, cancellationToken, allowNotFound: true);
            if (result is not null && TryReadConflicts(result.Value, out var conflicts))
            {
                run.ConflictsJson = conflicts.GetRawText();
            }
        }
        catch (Exception exception) when (IsSolverFailure(exception))
        {
            _logger.LogWarning(exception, "Could not read solver conflicts for run {RunId}.", runId);
        }
    }

    private static bool TryReadConflicts(JsonElement response, out JsonElement conflicts)
    {
        var solution = response.ValueKind == JsonValueKind.Object &&
            response.TryGetProperty("result", out var nested) &&
            nested.ValueKind == JsonValueKind.Object
                ? nested
                : response;

        if (solution.ValueKind == JsonValueKind.Object &&
            solution.TryGetProperty("conflicts", out conflicts) &&
            conflicts.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        conflicts = default;
        return false;
    }

    private async Task PersistSolverRosterAsync(
        SolverRun run,
        IReadOnlyList<ParsedAssignment> assignments,
        SolverSolution solution,
        string finalStatus,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _dataContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var horizon = await _dataContext.Horizons
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == run.HorizonId, cancellationToken)
            ?? throw new InvalidDataException("The run's horizon no longer exists.");

        var employeeIds = assignments.Select(assignment => assignment.EmployeeId).Distinct().ToArray();
        var employees = await _dataContext.Employees
            .Where(employee =>
                employeeIds.Contains(employee.Id) &&
                employee.DepartmentId == horizon.DepartmentId &&
                employee.Status.ToUpper() == "ACTIVE")
            .ToDictionaryAsync(employee => employee.Id, cancellationToken);
        if (employees.Count != employeeIds.Length)
        {
            throw new InvalidDataException("The solver result contains an unknown, inactive, or out-of-unit employee.");
        }

        var shiftCodes = assignments.Select(assignment => assignment.ShiftTypeCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var shifts = await _dataContext.ShiftTypes
            .Where(shift => shift.DepartmentId == horizon.DepartmentId && shiftCodes.Contains(shift.Code))
            .ToListAsync(cancellationToken);
        var shiftsByCode = shifts.ToDictionary(shift => shift.Code, StringComparer.OrdinalIgnoreCase);
        if (shiftsByCode.Count != shiftCodes.Length)
        {
            throw new InvalidDataException("The solver result contains a shift code that does not exist for the horizon's org unit.");
        }

        var startDate = DateOnly.FromDateTime(horizon.StartDate);
        var endDate = DateOnly.FromDateTime(horizon.EndDate);
        if (assignments.Any(assignment => assignment.Date < startDate || assignment.Date > endDate))
        {
            throw new InvalidDataException("The solver result contains an assignment outside the horizon.");
        }

        if (assignments.GroupBy(assignment => new { assignment.EmployeeId, assignment.Date }).Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("The solver result contains multiple assignments for one employee on the same date.");
        }

        var maxVersionNumber = await _dataContext.RosterVersions
            .IgnoreQueryFilters()
            .Where(version => version.HorizonId == run.HorizonId)
            .MaxAsync(version => (int?)version.VersionNumber, cancellationToken) ?? 0;
        var quality = finalStatus == "DONE" &&
            solution.Status.Equals("OPTIMAL", StringComparison.OrdinalIgnoreCase)
                ? "OPTIMAL"
                : "FEASIBLE";
        using var solutionMetadata = JsonDocument.Parse(solution.RawSolution);
        var metadata = JsonSerializer.Serialize(new
        {
            quality,
            solverId = solution.SolverId,
            solverStatus = solution.Status,
            bestObjective = solution.BestObjective,
            lowerBound = solution.LowerBound,
            timeLimitSec = run.TimeLimitSec,
            solverResult = solutionMetadata.RootElement.Clone()
        });
        var rosterVersion = new RosterVersion
        {
            Id = Guid.NewGuid(),
            HorizonId = run.HorizonId,
            VersionNumber = maxVersionNumber + 1,
            Status = RosterVersionStatus.Draft,
            CreatedBy = SolverDisplayName(solution.SolverId),
            CreatedDate = DateTime.UtcNow,
            ObjectiveValue = solution.BestObjective,
            Source = solution.SolverId,
            SolutionMetadataJson = metadata
        };
        _dataContext.RosterVersions.Add(rosterVersion);
        await _dataContext.SaveChangesAsync(cancellationToken);
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            rosterVersion.Id,
            "CREATE_VERSION",
            null,
            new
            {
                horizonId = rosterVersion.HorizonId,
                versionNumber = rosterVersion.VersionNumber,
                status = rosterVersion.Status,
                source = rosterVersion.Source,
                solverId = solution.SolverId,
                runId = run.Id,
                assignmentCount = assignments.Count
            },
            "Created from solver run",
            cancellationToken);

        // Preserve locks from the latest previous draft so locked cells stay
        // locked on the resulting version.
        var previousDraftId = await _dataContext.RosterVersions
            .Where(version => version.HorizonId == run.HorizonId &&
                version.Id != rosterVersion.Id &&
                version.Status.ToUpper() == "DRAFT")
            .OrderByDescending(version => version.VersionNumber)
            .Select(version => (Guid?)version.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var lockedAssignments = previousDraftId is Guid previousDraft
            ? await _dataContext.Assignments
                .Where(assignment => assignment.RosterVersionId == previousDraft && assignment.IsLocked)
                .Include(assignment => assignment.ShiftType)
                .ToListAsync(cancellationToken)
            : new List<Assignment>();
        var lockedByCell = lockedAssignments
            .GroupBy(assignment => (
                assignment.EmployeeId,
                DateOnly.FromDateTime(assignment.Date)))
            .ToDictionary(group => group.Key, group => group.First());
        var writtenLockedCells = new HashSet<(Guid EmployeeId, DateOnly Date)>();

        foreach (var assignment in assignments)
        {
            var cell = (assignment.EmployeeId, assignment.Date);
            if (lockedByCell.TryGetValue(cell, out var locked))
            {
                writtenLockedCells.Add(cell);
                _dataContext.Assignments.Add(new Assignment
                {
                    RosterVersionId = rosterVersion.Id,
                    EmployeeId = assignment.EmployeeId,
                    Date = ToUtcDate(assignment.Date),
                    ShiftTypeId = locked.ShiftTypeId,
                    IsLocked = true,
                    Comment = locked.Comment,
                    Source = "solver"
                });
                continue;
            }

            _dataContext.Assignments.Add(new Assignment
            {
                RosterVersionId = rosterVersion.Id,
                EmployeeId = assignment.EmployeeId,
                Date = ToUtcDate(assignment.Date),
                ShiftTypeId = shiftsByCode[assignment.ShiftTypeCode].Id,
                IsLocked = false,
                Comment = null,
                Source = "solver"
            });
        }

        // A locked cell is fixed: even if the solver omitted it, keep it on the
        // resulting draft version.
        foreach (var locked in lockedAssignments)
        {
            var cell = (locked.EmployeeId, DateOnly.FromDateTime(locked.Date));
            if (writtenLockedCells.Contains(cell)) continue;
            _dataContext.Assignments.Add(new Assignment
            {
                RosterVersionId = rosterVersion.Id,
                EmployeeId = locked.EmployeeId,
                Date = ToUtcDate(DateOnly.FromDateTime(locked.Date)),
                ShiftTypeId = locked.ShiftTypeId,
                IsLocked = true,
                Comment = locked.Comment,
                Source = "solver"
            });
        }

        TransitionToFinalStatus(run, finalStatus);
        run.FinishedAt ??= DateTime.UtcNow;
        run.BestObjective = solution.BestObjective;
        run.LowerBound = solution.LowerBound;
        run.RosterVersionId = rosterVersion.Id;
        await _dataContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static IReadOnlyList<ParsedAssignment> ParseAssignments(JsonElement assignments)
    {
        if (assignments.ValueKind != JsonValueKind.Array || assignments.GetArrayLength() == 0)
        {
            throw new InvalidDataException("The solver result must contain at least one assignment.");
        }

        var parsed = new List<ParsedAssignment>();
        foreach (var item in assignments.EnumerateArray())
        {
            var employeeId = GetRequiredGuid(item, "employeeId");
            var dateText = GetRequiredString(item, "date");
            if (!DateOnly.TryParseExact(
                    dateText,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
            {
                throw new InvalidDataException($"The solver returned invalid assignment date '{dateText}'.");
            }

            parsed.Add(new ParsedAssignment(employeeId, date, GetRequiredString(item, "shiftType")));
        }

        return parsed;
    }

    private static bool TryReadSolution(JsonElement response, out SolverSolution solution)
    {
        var solutionElement = response.TryGetProperty("result", out var result) ? result : response;
        var assignments = GetAssignments(solutionElement);
        if (assignments.ValueKind != JsonValueKind.Array || assignments.GetArrayLength() == 0)
        {
            solution = null!;
            return false;
        }

        solution = new SolverSolution(
            assignments,
            GetOptionalString(solutionElement, "status") ??
                GetOptionalString(response, "status") ??
                "FEASIBLE",
            GetOptionalDouble(solutionElement, "bestObjective") ??
                GetOptionalDouble(solutionElement, "objective") ??
                GetOptionalDouble(response, "bestObjective") ??
                GetOptionalDouble(response, "objective"),
            GetOptionalDouble(solutionElement, "lowerBound") ??
                GetOptionalDouble(solutionElement, "bestBound") ??
                GetOptionalDouble(response, "lowerBound") ??
                GetOptionalDouble(response, "bestBound"),
            solutionElement.GetRawText(),
            NormalizeSolverId(
                GetOptionalString(solutionElement, "solverId") ??
                GetOptionalString(response, "solverId") ??
                GetOptionalString(response, "engineType") ??
                "cpsat"));
        return true;
    }

    private static JsonElement GetAssignments(JsonElement solution)
    {
        if (solution.ValueKind == JsonValueKind.Array) return solution;
        if (solution.ValueKind != JsonValueKind.Object) return default;

        if (solution.TryGetProperty("assignments", out var assignments) ||
            solution.TryGetProperty("roster", out assignments))
        {
            return assignments;
        }

        if (solution.TryGetProperty("result", out var nestedResult))
        {
            return GetAssignments(nestedResult);
        }

        return default;
    }

    private async Task<SolverStatusResponseDto> CreateStatusResponseAsync(
        SolverRun run,
        CancellationToken cancellationToken)
    {
        List<RosterItemDto>? roster = null;
        var quality = "NONE";
        if (run.RosterVersionId is Guid versionId)
        {
            var metadataJson = await _dataContext.RosterVersions
                .Where(version => version.Id == versionId)
                .Select(version => version.SolutionMetadataJson)
                .FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(metadataJson))
            {
                using var metadata = JsonDocument.Parse(metadataJson);
                quality = GetOptionalString(metadata.RootElement, "quality") ?? "FEASIBLE";
            }

            roster = await _dataContext.Assignments
                .Where(assignment => assignment.RosterVersionId == versionId)
                .Include(assignment => assignment.Employee)
                .Include(assignment => assignment.ShiftType)
                .OrderBy(assignment => assignment.Date)
                .ThenBy(assignment => assignment.Employee.Name)
                .Select(assignment => new RosterItemDto
                {
                    EmployeeId = assignment.EmployeeId,
                    EmployeeName = assignment.Employee.Name,
                    Date = DateOnly.FromDateTime(assignment.Date),
                    ShiftType = assignment.ShiftType.Code
                })
                .ToListAsync(cancellationToken);
        }

        var elapsedEnd = run.FinishedAt ?? DateTime.UtcNow;
        var elapsed = run.StartedAt is DateTime startedAt
            ? Math.Max(0, (elapsedEnd - startedAt).TotalSeconds)
            : 0;
        double? gapPercent = run.BestObjective is double objective &&
            run.LowerBound is double lowerBound &&
            Math.Abs(objective) > double.Epsilon
                ? (objective - lowerBound) / Math.Abs(objective) * 100
                : null;

        var conflicts = new List<SolverConflictDto>();
        var infeasibilityReasons = new List<string>();
        var suggestedFixes = new List<string>();
        if (run.Status == "INFEASIBLE" && !string.IsNullOrWhiteSpace(run.ConflictsJson))
        {
            conflicts = ParseConflicts(run.ConflictsJson);
            if (conflicts.Count > 0)
            {
                (infeasibilityReasons, suggestedFixes) = await EnrichInfeasibilityAsync(
                    run,
                    conflicts,
                    cancellationToken);
            }
        }

        return new SolverStatusResponseDto
        {
            Status = run.Status,
            HorizonId = run.HorizonId,
            Roster = roster,
            ElapsedSec = elapsed,
            BestObjective = run.BestObjective,
            LowerBound = run.LowerBound,
            GapPercent = gapPercent,
            RosterVersionId = run.RosterVersionId,
            Quality = quality,
            IsDemo = false,
            Error = run.ErrorMessage,
            Conflicts = conflicts,
            InfeasibilityReasons = infeasibilityReasons,
            SuggestedFixes = suggestedFixes
        };
    }

    private static string NormalizeSolverStatus(string status) =>
        status.Trim().ToLowerInvariant() switch
        {
            "accepted" or "queued" => "QUEUED",
            "running" => "RUNNING",
            "done" or "completed" => "DONE",
            "timed_out" or "timeout" or "feasible_timeout" => "FEASIBLE_TIMEOUT",
            "infeasible" => "INFEASIBLE",
            "cancelled" or "canceled" => "CANCELLED",
            "failed" => "FAILED",
            _ => throw new InvalidDataException($"The solver returned unsupported status '{status}'.")
        };

    private static bool IsTerminal(string status) =>
        status is "DONE" or "FEASIBLE_TIMEOUT" or "INFEASIBLE" or "CANCELLED" or "FAILED";

    private static void ApplySolverTimes(SolverRun run, JsonElement state)
    {
        if (run.StartedAt is null &&
            state.TryGetProperty("startedAt", out var startedAt) &&
            startedAt.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(startedAt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            run.StartedAt = parsed.ToUniversalTime();
        }

        if (run.StartedAt is null && NormalizeSolverStatus(GetOptionalString(state, "status") ?? "") == "RUNNING")
        {
            run.StartedAt = DateTime.UtcNow;
        }

        if (state.TryGetProperty("finishedAt", out var finishedAt) &&
            finishedAt.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(finishedAt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedFinished))
        {
            run.FinishedAt = parsedFinished.ToUniversalTime();
        }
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

        return property.GetString()!;
    }

    private static Guid GetRequiredGuid(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(property.GetString(), out var value) ||
            value == Guid.Empty)
        {
            throw new InvalidDataException($"The solver response did not include a valid GUID '{propertyName}'.");
        }

        return value;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static double? GetOptionalDouble(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value)) return value;
        return property.ValueKind == JsonValueKind.String &&
            double.TryParse(property.GetString(), CultureInfo.InvariantCulture, out value)
                ? value
                : null;
    }

    private static List<SolverConflictDto> ParseConflicts(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];

            var result = new List<SolverConflictDto>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                result.Add(new SolverConflictDto
                {
                    Rule = GetOptionalString(item, "rule") ?? "HARD_CONSTRAINTS",
                    Date = GetOptionalString(item, "date"),
                    Shift = GetOptionalString(item, "shift"),
                    Skill = GetOptionalString(item, "skill"),
                    Minimum = item.TryGetProperty("minimum", out var minimum) &&
                        minimum.ValueKind == JsonValueKind.Number &&
                        minimum.TryGetInt32(out var minimumValue)
                            ? minimumValue
                            : null,
                    Maximum = item.TryGetProperty("maximum", out var maximum) &&
                        maximum.ValueKind == JsonValueKind.Number &&
                        maximum.TryGetInt32(out var maximumValue)
                            ? maximumValue
                            : null,
                    Details = GetOptionalString(item, "details"),
                    Employees = item.TryGetProperty("employees", out var employees) &&
                        employees.ValueKind == JsonValueKind.Array
                            ? employees.EnumerateArray()
                                .Where(employee => employee.ValueKind == JsonValueKind.String)
                                .Select(employee => employee.GetString()!)
                                .ToList()
                            : new List<string>()
                });
            }

            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<(List<string> Reasons, List<string> Fixes)> EnrichInfeasibilityAsync(
        SolverRun run,
        IReadOnlyList<SolverConflictDto> conflicts,
        CancellationToken cancellationToken)
    {
        var departmentId = await _dataContext.Horizons
            .Where(horizon => horizon.Id == run.HorizonId)
            .Select(horizon => (Guid?)horizon.DepartmentId)
            .FirstOrDefaultAsync(cancellationToken);

        var employeeIds = conflicts
            .SelectMany(conflict => conflict.Employees)
            .Select(employeeId => Guid.TryParse(employeeId, out var parsed) ? parsed : Guid.Empty)
            .Where(employeeId => employeeId != Guid.Empty)
            .Distinct()
            .ToArray();

        var employeeNames = employeeIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dataContext.Employees
                .Where(employee => employeeIds.Contains(employee.Id))
                .Select(employee => new { employee.Id, employee.Name })
                .ToDictionaryAsync(employee => employee.Id, employee => employee.Name, cancellationToken);

        var unavailabilities = employeeIds.Length == 0
            ? new List<Unavailability>()
            : await _dataContext.Unavailabilities
                .Where(item => employeeIds.Contains(item.EmployeeId))
                .Include(item => item.Employee)
                .ToListAsync(cancellationToken);

        var rules = departmentId is Guid department
            ? await _dataContext.Rules
                .Where(rule => rule.DepartmentId == department && rule.IsActive)
                .ToListAsync(cancellationToken)
            : new List<Rule>();

        var reasons = new List<string>();
        var fixes = new List<string>();
        foreach (var conflict in conflicts)
        {
            conflict.DepartmentId = departmentId;

            var matchingRule = rules.FirstOrDefault(rule =>
                CanonicalRuleName(rule.TypeCode) == CanonicalRuleName(conflict.Rule));
            if (matchingRule is not null)
            {
                conflict.RuleId = matchingRule.Id;
                conflict.RuleTypeCode = matchingRule.TypeCode;
            }

            var (message, fix) = ExplainConflict(conflict, employeeNames);
            conflict.Message = message;
            conflict.SuggestedFix = fix;
            reasons.Add(message);
            fixes.Add(fix);

            if (!DateOnly.TryParseExact(
                    conflict.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var conflictDate))
            {
                continue;
            }

            var conflictEmployees = conflict.Employees
                .Select(employeeId => Guid.TryParse(employeeId, out var parsed) ? parsed : Guid.Empty)
                .Where(employeeId => employeeId != Guid.Empty)
                .ToHashSet();
            if (conflictEmployees.Count == 0) continue;

            foreach (var unavailability in unavailabilities.Where(item =>
                         conflictEmployees.Contains(item.EmployeeId) &&
                         DateOnly.FromDateTime(item.StartDate) <= conflictDate &&
                         conflictDate <= DateOnly.FromDateTime(item.EndDate)))
            {
                conflict.Unavailabilities.Add(new SolverUnavailabilityRefDto
                {
                    Id = unavailability.Id,
                    EmployeeId = unavailability.EmployeeId,
                    EmployeeName = unavailability.Employee.Name,
                    Type = unavailability.Type,
                    From = DateOnly.FromDateTime(unavailability.StartDate)
                        .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    To = DateOnly.FromDateTime(unavailability.EndDate)
                        .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                });
            }
        }

        return (
            reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            fixes.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static (string Message, string Fix) ExplainConflict(
        SolverConflictDto conflict,
        IReadOnlyDictionary<Guid, string> employeeNames)
    {
        var people = conflict.Employees
            .Select(employeeId =>
                Guid.TryParse(employeeId, out var parsed) && employeeNames.TryGetValue(parsed, out var name)
                    ? name
                    : employeeId)
            .ToArray();
        var who = people.Length switch
        {
            0 => "no eligible employee",
            <= 3 => string.Join(", ", people),
            _ => $"{people.Length} employees"
        };
        var cell = string.Join(" ", new[] { conflict.Date, conflict.Shift }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var skill = string.IsNullOrWhiteSpace(conflict.Skill)
            ? string.Empty
            : $" with skill {conflict.Skill}";

        return conflict.Rule.ToUpperInvariant() switch
        {
            "COVERAGE" => (
                $"{cell}: the minimum staffing level{(conflict.Minimum is int required ? $" of {required}" : string.Empty)} cannot be met{skill}; qualified candidates: {who}.",
                "Add or reassign a qualified employee, reduce the minimum demand, or clear the blocking availability for this day."),
            "COVERAGE_MAX" => (
                $"{cell}: the maximum staffing level of {conflict.Maximum} conflicts with the other hard rules.",
                "Raise or remove the maximum headcount for this shift."),
            "LOCKED_ASSIGNMENT" => (
                $"{cell}: the locked assignment for {who} conflicts with another hard rule.",
                "Unlock the conflicting cell or relax the rule that blocks it."),
            "MAX_ONE_SHIFT_PER_DAY" => (
                $"{cell}: an employee would need more than one shift on the same day.",
                "Remove the duplicate date from locked or previous assignments."),
            "MIN_REST_HOURS" => (
                $"{cell}: the minimum rest time between shifts cannot be satisfied.",
                "Reduce the required rest hours or adjust the locked assignments around this day."),
            "COMPETENCY_AND_ALLOWED_SHIFT" => (
                $"{cell}: no eligible employee has the required competency or shift permission.",
                "Grant the needed competency or shift permission, or relax the demand's skill requirement."),
            "RESPECT_UNAVAILABILITY" => (
                $"{cell}: the affected employee is unavailable or locked on this day.",
                "Adjust the unavailability period or reduce the demand for this day."),
            "MAX_HOURS" => (
                $"{cell}: the contract-hour limit cannot be respected.",
                "Increase the contract factor or maximum hours, or reduce the demand."),
            "MAX_CONSECUTIVE_WORK_DAYS" or "MAX_CONSECUTIVE_NIGHTS" or "MIN_DAYS_OFF" => (
                $"{cell}: no roster satisfies the consecutive-work or days-off rule for the affected employees.",
                "Relax the consecutive-day/days-off rule or add more employees."),
            _ => (
                $"{cell}: {conflict.Details ?? $"hard rule {conflict.Rule} cannot be satisfied"}.",
                "Review the configured hard rules and demand for this horizon.")
        };
    }

    private static string CanonicalRuleName(string value)
    {
        var normalized = value.Trim().ToUpperInvariant();
        var suffixIndex = normalized.LastIndexOf('_');
        if (suffixIndex > 0 && int.TryParse(normalized[(suffixIndex + 1)..], out _))
        {
            normalized = normalized[..suffixIndex];
        }

        return CanonicalRuleNames.GetValueOrDefault(normalized, normalized);
    }

    private static readonly Dictionary<string, string> CanonicalRuleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["H1"] = "COVERAGE",
        ["H2"] = "MAX_ONE_SHIFT_PER_DAY",
        ["H3"] = "MIN_REST_HOURS",
        ["H4"] = "COMPETENCY_AND_ALLOWED_SHIFT",
        ["H5"] = "RESPECT_UNAVAILABILITY",
        ["H6"] = "MAX_HOURS",
        ["H7"] = "MAX_CONSECUTIVE_WORK_DAYS",
        ["H8"] = "MAX_CONSECUTIVE_NIGHTS",
        ["H9"] = "MIN_DAYS_OFF",
        ["S1"] = "EMPLOYEE_REQUESTS",
        ["S2"] = "WORKLOAD_EVENNESS",
        ["S3"] = "FAIR_NIGHT_DISTRIBUTION",
        ["S4"] = "FAIR_WEEKEND_DISTRIBUTION",
        ["S5"] = "PATTERN_STABILITY",
        ["S6"] = "OVER_COVERAGE",
        ["S7"] = "PREVIOUS_VERSION_DEVIATION",
        ["REQUESTS"] = "EMPLOYEE_REQUESTS",
        ["SHIFT_PREFERENCE"] = "EMPLOYEE_REQUESTS",
        ["PREVIOUS_PUBLISHED_DEVIATION"] = "PREVIOUS_VERSION_DEVIATION"
    };

    private static void SetFailed(SolverRun run, string message)
    {
        run.TransitionTo("FAILED");
        run.ErrorMessage = message;
        run.FinishedAt ??= DateTime.UtcNow;
    }

    private static void TransitionToFinalStatus(SolverRun run, string status)
    {
        if (run.Status == "QUEUED")
        {
            run.TransitionTo("RUNNING");
        }

        run.TransitionTo(status);
        run.FinishedAt ??= DateTime.UtcNow;
    }

    private static DateTime ToUtcDate(DateOnly date) =>
        DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);

    private static bool IsSolverFailure(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException or OperationCanceledException or
            InvalidDataException or JsonException or FormatException or NotSupportedException;

    private static string NormalizeSolverId(string? solverId)
    {
        var normalized = (solverId ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "greedy" or "greedy-baseline" => "greedy",
            "cpsat" or "cp-sat" or "cp_sat" or "ortools" => "cpsat",
            _ => "cpsat"
        };
    }

    private static string SolverDisplayName(string solverId) => solverId switch
    {
        "greedy" => "Greedy",
        "cpsat" => "CP-SAT",
        _ => "Solver"
    };

    private sealed record ParsedAssignment(Guid EmployeeId, DateOnly Date, string ShiftTypeCode);

    private sealed record SolverSolution(
        JsonElement Assignments,
        string Status,
        double? BestObjective,
        double? LowerBound,
        string RawSolution,
        string SolverId);
}
