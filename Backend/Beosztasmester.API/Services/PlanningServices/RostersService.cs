using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Models.Validation;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IRostersService
{
    Task<RosterVersionDto?> GetRosterVersionByIdAsync(Guid versionId);
    Task<IEnumerable<RosterVersionDto>> GetRostersByHorizonAsync(Guid horizonId);
    Task<RosterVersionDto> CreateRosterVersionAsync(Guid horizonId, string createdBy);
    Task<bool> DeleteRosterVersionAsync(Guid versionId);
    Task<ValidationResultDto> PatchAssignmentsAsync(Guid versionId, List<PatchAssignmentDto> patchDtos);
    Task<ValidationResultDto> ValidateRosterVersionAsync(Guid versionId);
    Task<RosterDiffDto?> CompareRosterVersionsAsync(Guid versionAId, Guid versionBId);
    Task<bool> PublishRosterVersionAsync(Guid versionId);
}
public class RostersService: IRostersService
{
    private readonly DataContext _dataContext;
    private readonly IRosterValidator _rosterValidator;
    private readonly IConfiguration _configuration;

    public RostersService(
        DataContext dataContext,
        IRosterValidator rosterValidator,
        IConfiguration configuration)
    {
        _dataContext = dataContext;
        _rosterValidator = rosterValidator;
        _configuration = configuration;
    }

    public async Task<RosterVersionDto?> GetRosterVersionByIdAsync(Guid versionId)
    {
        var version = await _dataContext.RosterVersions
            .Include(v => v.Assignments)
                .ThenInclude(assignment => assignment.Employee)
            .Include(v => v.Assignments)
                .ThenInclude(assignment => assignment.ShiftType)
            .FirstOrDefaultAsync(v => v.Id == versionId);

        if (version == null) return null;

        return new RosterVersionDto
        {
            Id = version.Id,
            HorizonId = version.HorizonId,
            VersionNumber = version.VersionNumber,
            Status = version.Status,
            CreatedAt = version.CreatedDate,
            CreatedBy = version.CreatedBy,
            ObjectiveValue = version.ObjectiveValue,
            Source = version.Source,
            SolutionMetadataJson = version.SolutionMetadataJson,
            Assignments = version.Assignments.Select(a => new AssignmentDto
            {
                Id = a.Id,
                RosterVersionId = a.RosterVersionId,
                EmployeeId = a.EmployeeId,
                EmployeeName = a.Employee.Name,
                Date = a.Date,
                ShiftTypeId = a.ShiftTypeId,
                ShiftTypeCode = a.ShiftType.Code,
                IsLocked = a.IsLocked,
                Source = a.Source
            }).ToList()
        };
    }

    public async Task<IEnumerable<RosterVersionDto>> GetRostersByHorizonAsync(Guid horizonId)
    {
        if (!await _dataContext.Horizons.AnyAsync(horizon => horizon.Id == horizonId))
        {
            return [];
        }

        var versions = await _dataContext.RosterVersions
            .Where(v => v.HorizonId == horizonId)
            .OrderByDescending(v => v.VersionNumber)
            .ToListAsync();

        return versions.Select(v => new RosterVersionDto
        {
            Id = v.Id,
            HorizonId = v.HorizonId,
            VersionNumber = v.VersionNumber,
            Status = v.Status,
            CreatedAt = v.CreatedDate,
            CreatedBy = v.CreatedBy,
            ObjectiveValue = v.ObjectiveValue,
            Source = v.Source,
            SolutionMetadataJson = v.SolutionMetadataJson
        });
    }

    public async Task<RosterVersionDto> CreateRosterVersionAsync(Guid horizonId, string createdBy)
    {
        // Kiszámoljuk a következő verziószámot az adott horizonton belül
        var maxVersionNumber = await _dataContext.RosterVersions
            .IgnoreQueryFilters()
            .Where(v => v.HorizonId == horizonId)
            .MaxAsync(v => (int?)v.VersionNumber) ?? 0;

        var newVersion = new RosterVersion
        {
            HorizonId = horizonId,
            VersionNumber = maxVersionNumber + 1,
            Status = "Draft",
            CreatedDate = DateTime.UtcNow,
            CreatedBy = createdBy
        };

        _dataContext.RosterVersions.Add(newVersion);
        await _dataContext.SaveChangesAsync();

        return new RosterVersionDto
        {
            Id = newVersion.Id,
            HorizonId = newVersion.HorizonId,
            VersionNumber = newVersion.VersionNumber,
            Status = newVersion.Status,
            CreatedAt = newVersion.CreatedDate,
            CreatedBy = newVersion.CreatedBy,
            Source = newVersion.Source,
            Assignments = new List<AssignmentDto>()
        };
    }

    public async Task<bool> DeleteRosterVersionAsync(Guid versionId)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId);
        if (version is null) return false;

        version.DeletedAtUtc = DateTime.UtcNow;
        await _dataContext.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// F5: Kézi módosítások végrehajtása (zárolás/feloldás, műszak törlés/hozzáadás)
    /// </summary>
    public async Task<ValidationResultDto> PatchAssignmentsAsync(Guid versionId, List<PatchAssignmentDto> patchDtos)
    {
        var version = await _dataContext.RosterVersions
            .Include(v => v.Assignments)
                .ThenInclude(assignment => assignment.ShiftType)
            .FirstOrDefaultAsync(v => v.Id == versionId);

        if (version == null)
        {
            return new ValidationResultDto { IsValid = false };
        }

        var rosterBefore = version.Assignments.Select(assignment => new RosterAssignment(
            assignment.EmployeeId.ToString(),
            DateOnly.FromDateTime(assignment.Date),
            assignment.ShiftType.Code)).ToList();

        foreach (var dto in patchDtos)
        {
            var dateUtc = DateTime.SpecifyKind(dto.Date, DateTimeKind.Utc);
            var existingAssignment = version.Assignments
                .FirstOrDefault(a => a.EmployeeId == dto.EmployeeId && a.Date.Date == dateUtc.Date);

            if (dto.ShiftTypeId == null || dto.ShiftTypeId == Guid.Empty)
            {
                // Műszak törlése
                if (existingAssignment != null)
                {
                    existingAssignment.DeletedAtUtc = DateTime.UtcNow;
                }
            }
            else
            {
                if (existingAssignment != null)
                {
                    // Módosítás
                    existingAssignment.ShiftTypeId = dto.ShiftTypeId.Value;
                    existingAssignment.IsLocked = dto.IsLocked;
                    existingAssignment.Source = "Manual";
                }
                else
                {
                    // Új hozzárendelés kézzel
                    var newAssignment = new Assignment
                    {
                        RosterVersionId = versionId,
                        EmployeeId = dto.EmployeeId,
                        Date = dateUtc,
                        ShiftTypeId = dto.ShiftTypeId.Value,
                        IsLocked = dto.IsLocked,
                        Source = "Manual"
                    };
                    _dataContext.Assignments.Add(newAssignment);
                }
            }
        }

        await _dataContext.SaveChangesAsync();

        if (patchDtos.Count == 0)
            return await ValidateRosterVersionAsync(versionId);

        var input = await LoadValidationInputAsync(versionId);
        if (input is null)
            return new ValidationResultDto { IsValid = false };

        var workingRoster = rosterBefore;
        var incrementalResults = new List<RosterValidationResult>(patchDtos.Count);
        foreach (var dto in patchDtos)
        {
            var date = DateOnly.FromDateTime(dto.Date);
            var shiftCode = dto.ShiftTypeId is Guid shiftId &&
                            input.ShiftTypeCodes.TryGetValue(shiftId, out var code)
                ? code
                : null;
            var change = new RosterChange(dto.EmployeeId.ToString(), date, shiftCode);
            incrementalResults.Add(_rosterValidator.ValidateChange(
                workingRoster, change, input.Rules, input.Context));
            workingRoster = workingRoster
                .Where(item => item.EmployeeId != change.EmployeeId || item.Date != change.Date)
                .ToList();
            if (shiftCode is not null)
                workingRoster.Add(new RosterAssignment(change.EmployeeId, change.Date, shiftCode));
        }

        return ToValidationDto(MergeValidationResults(incrementalResults));
    }

    /// <summary>
    /// F5: Beosztás érvényességének ellenőrzése (Hard és Soft szabályok vizsgálata)
    /// </summary>
    public async Task<ValidationResultDto> ValidateRosterVersionAsync(Guid versionId)
    {
        var input = await LoadValidationInputAsync(versionId);
        return input is null
            ? new ValidationResultDto { IsValid = false }
            : ToValidationDto(_rosterValidator.Validate(input.Roster, input.Rules, input.Context));
    }

    private async Task<ValidationInput?> LoadValidationInputAsync(Guid versionId)
    {
        var version = await _dataContext.RosterVersions
            .Include(item => item.Horizon)
            .FirstOrDefaultAsync(item => item.Id == versionId);
        if (version is null)
            return null;

        var assignments = await _dataContext.Assignments
            .Where(item => item.RosterVersionId == versionId)
            .Include(item => item.ShiftType)
            .ToListAsync();
        var employees = await _dataContext.Employees
            .Where(item => item.DepartmentId == version.Horizon.DepartmentId)
            .Include(item => item.EmployeeCompetencies)
                .ThenInclude(item => item.Competency)
            .Include(item => item.Unavailabilities)
            .ToListAsync();
        var shiftTypes = await _dataContext.ShiftTypes
            .Where(item => item.DepartmentId == version.Horizon.DepartmentId)
            .ToListAsync();
        var demands = await _dataContext.Demands
            .Where(item => item.DepartmentId == version.Horizon.DepartmentId &&
                item.Date >= version.Horizon.StartDate && item.Date <= version.Horizon.EndDate)
            .Include(item => item.ShiftType)
            .Include(item => item.Competency)
            .ToListAsync();
        var requests = await _dataContext.Requests
            .Where(item => employees.Select(employee => employee.Id).Contains(item.EmployeeId) &&
                item.Date >= version.Horizon.StartDate && item.Date <= version.Horizon.EndDate &&
                item.Status.ToLower() != "rejected")
            .Include(item => item.ShiftType)
            .ToListAsync();
        var rules = await _dataContext.Rules
            .Where(item => item.DepartmentId == version.Horizon.DepartmentId)
            .ToListAsync();
        var previousPublished = await _dataContext.RosterVersions
            .Where(item => item.HorizonId == version.HorizonId &&
                item.Id != version.Id && item.Status.ToLower() == "published")
            .OrderByDescending(item => item.VersionNumber)
            .Select(item => item.Id)
            .FirstOrDefaultAsync();
        var previousAssignments = previousPublished == Guid.Empty
            ? []
            : await _dataContext.Assignments
                .Where(item => item.RosterVersionId == previousPublished)
                .Include(item => item.ShiftType)
                .ToListAsync();

        var timeZoneId = _configuration["Planning:TimeZoneId"];
        var timeZone = string.IsNullOrWhiteSpace(timeZoneId)
            ? TimeZoneInfo.Utc
            : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var context = new RosterValidationContext
        {
            HorizonStart = DateOnly.FromDateTime(version.Horizon.StartDate),
            HorizonEnd = DateOnly.FromDateTime(version.Horizon.EndDate),
            OrgUnitId = version.Horizon.DepartmentId.ToString(),
            TimeZone = timeZone,
            Employees = employees.ToDictionary(employee => employee.Id.ToString(), employee =>
                new RosterEmployee(
                    employee.Id.ToString(),
                    employee.ContractHoursPerWeek,
                    employee.EmployeeCompetencies.Select(item => item.Competency.Code)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase),
                    null,
                    employee.Unavailabilities.Select(item => new UnavailableRange(
                        DateOnly.FromDateTime(item.StartDate),
                        DateOnly.FromDateTime(item.EndDate))).ToArray())),
            ShiftTypes = shiftTypes.ToDictionary(item => item.Code, item =>
                new RosterShiftType(item.Code, TimeOnly.FromTimeSpan(item.StartTime),
                    item.DurationMinutes, item.IsNightShift), StringComparer.OrdinalIgnoreCase),
            Demand = demands.Select(item => new CoverageDemand(
                DateOnly.FromDateTime(item.Date),
                item.ShiftType.Code,
                item.Competency?.Code,
                item.MinHeadcount,
                item.MaxHeadcount)).ToArray(),
            Requests = requests.Select(item => new EmployeeRequest(
                item.EmployeeId.ToString(),
                DateOnly.FromDateTime(item.Date),
                item.Type,
                item.Priority,
                item.ShiftType?.Code)).ToArray(),
            PreviousPublishedRoster = previousAssignments.Select(item => new RosterAssignment(
                item.EmployeeId.ToString(),
                DateOnly.FromDateTime(item.Date),
                item.ShiftType.Code)).ToArray()
        };
        var roster = assignments.Select(item => new RosterAssignment(
            item.EmployeeId.ToString(),
            DateOnly.FromDateTime(item.Date),
            item.ShiftType.Code,
            employees.FirstOrDefault(employee => employee.Id == item.EmployeeId)?.Name)).ToArray();
        var configurations = rules.Select(item => new RuleConfiguration(
            item.TypeCode,
            item.IsHard,
            item.Weight,
            item.ParametersJson,
            item.Scope,
            item.ScopeRefId?.ToString(),
            item.IsActive)).ToArray();
        var shiftTypeCodes = shiftTypes.ToDictionary(item => item.Id, item => item.Code);
        return new ValidationInput(roster, configurations, context, shiftTypeCodes);
    }

    private static ValidationResultDto ToValidationDto(RosterValidationResult result) => new()
    {
        IsValid = result.IsValid,
        Violations = result.Violations.Select(ToViolationDto).ToList(),
        HardViolations = result.Violations.Where(item => item.Severity == "HARD")
            .Select(ToViolationDto).ToList(),
        SoftViolations = result.Violations.Where(item => item.Severity == "SOFT")
            .Select(ToViolationDto).ToList(),
        TotalSoftPenalty = result.TotalPenalty,
        SoftPenaltyBreakdown = result.SoftPenaltyBreakdown.Select(item => new SoftPenaltyDto
        {
            RuleCode = item.RuleCode,
            RuleKey = item.RuleKey,
            Penalty = item.Penalty
        }).ToList(),
        CoverageGaps = result.CoverageGaps.Select(item => new CoverageGapDto
        {
            Date = item.Date,
            ShiftType = item.ShiftType,
            Skill = item.Skill,
            Required = item.Required,
            Assigned = item.Assigned
        }).ToList()
    };

    private static RosterValidationResult MergeValidationResults(
        IEnumerable<RosterValidationResult> results)
    {
        var violations = results.SelectMany(item => item.Violations).Distinct().ToArray();
        var breakdown = violations.Where(item => item.Severity == "SOFT")
            .GroupBy(item => (item.RuleCode, item.RuleKey))
            .Select(group => new SoftRulePenalty(group.Key.RuleCode, group.Key.RuleKey,
                group.Sum(item => item.Penalty)))
            .ToArray();
        var coverageGaps = results.SelectMany(item => item.CoverageGaps).Distinct().ToArray();
        return new RosterValidationResult(violations, breakdown,
            breakdown.Sum(item => item.Penalty), coverageGaps);
    }

    private static RuleViolationDto ToViolationDto(RosterRuleViolation item) => new()
    {
        RuleCode = item.RuleCode,
        RuleTypeCode = item.RuleCode,
        RuleKey = item.RuleKey,
        Severity = item.Severity,
        Message = item.Message,
        EmployeeId = ParseEmployeeId(item.EmployeeId),
        AffectedEmployeeId = ParseEmployeeId(item.EmployeeId),
        Date = item.Date,
        AffectedDate = item.Date,
        Shift = item.Shift,
        Penalty = item.Penalty
    };

    private static Guid? ParseEmployeeId(string? employeeId) =>
        Guid.TryParse(employeeId, out var parsed) ? parsed : null;

    private sealed record ValidationInput(
        IReadOnlyList<RosterAssignment> Roster,
        IReadOnlyList<RuleConfiguration> Rules,
        RosterValidationContext Context,
        IReadOnlyDictionary<Guid, string> ShiftTypeCodes);

    /// <summary>
    /// F7: Két beosztásverzió közötti eltérések (Diff) kiszámítása
    /// </summary>
    public async Task<RosterDiffDto?> CompareRosterVersionsAsync(Guid versionAId, Guid versionBId)
    {
        var existingVersionCount = await _dataContext.RosterVersions
            .Where(version => version.Id == versionAId || version.Id == versionBId)
            .Select(version => version.Id)
            .Distinct()
            .CountAsync();
        if (existingVersionCount != (versionAId == versionBId ? 1 : 2))
        {
            return null;
        }

        var assignmentsA = await _dataContext.Assignments
            .Where(a => a.RosterVersionId == versionAId)
            .ToListAsync();

        var assignmentsB = await _dataContext.Assignments
            .Where(a => a.RosterVersionId == versionBId)
            .ToListAsync();

        var diff = new RosterDiffDto
        {
            VersionAId = versionAId,
            VersionBId = versionBId,
            Changes = new List<AssignmentChangeDto>()
        };

        var allKeys = assignmentsA.Select(a => new { a.EmployeeId, Date = a.Date.Date })
            .Union(assignmentsB.Select(b => new { b.EmployeeId, Date = b.Date.Date }))
            .Distinct();

        foreach (var key in allKeys)
        {
            var assignA = assignmentsA.FirstOrDefault(a => a.EmployeeId == key.EmployeeId && a.Date.Date == key.Date);
            var assignB = assignmentsB.FirstOrDefault(b => b.EmployeeId == key.EmployeeId && b.Date.Date == key.Date);

            if (assignA == null && assignB != null)
            {
                diff.Changes.Add(new AssignmentChangeDto
                {
                    EmployeeId = key.EmployeeId,
                    Date = key.Date,
                    OldShiftTypeId = null,
                    NewShiftTypeId = assignB.ShiftTypeId,
                    ChangeType = "Added"
                });
            }
            else if (assignA != null && assignB == null)
            {
                diff.Changes.Add(new AssignmentChangeDto
                {
                    EmployeeId = key.EmployeeId,
                    Date = key.Date,
                    OldShiftTypeId = assignA.ShiftTypeId,
                    NewShiftTypeId = null,
                    ChangeType = "Removed"
                });
            }
            else if (assignA != null && assignB != null && assignA.ShiftTypeId != assignB.ShiftTypeId)
            {
                diff.Changes.Add(new AssignmentChangeDto
                {
                    EmployeeId = key.EmployeeId,
                    Date = key.Date,
                    OldShiftTypeId = assignA.ShiftTypeId,
                    NewShiftTypeId = assignB.ShiftTypeId,
                    ChangeType = "Modified"
                });
            }
        }

        return diff;
    }

    public async Task<bool> PublishRosterVersionAsync(Guid versionId)
    {
        var version = await _dataContext.RosterVersions.FirstOrDefaultAsync(item => item.Id == versionId);
        if (version == null) return false;

        version.Status = "Published";
        await _dataContext.SaveChangesAsync();
        return true;
    }
}
