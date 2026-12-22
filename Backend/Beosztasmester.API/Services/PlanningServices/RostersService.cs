using Beosztasmester.Exceptions;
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
    Task<PatchValidationResultDto?> PatchAssignmentsAsync(Guid versionId, List<PatchAssignmentDto> patchDtos);
    Task<AssignmentDto?> SetAssignmentLockAsync(Guid versionId, Guid assignmentId, LockAssignmentDto dto);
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

        var departmentId = await _dataContext.Horizons
            .Where(horizon => horizon.Id == version.HorizonId)
            .Select(horizon => (Guid?)horizon.DepartmentId)
            .FirstOrDefaultAsync();
        var departmentShiftTypes = departmentId is Guid department
            ? await _dataContext.ShiftTypes
                .Where(shiftType => shiftType.DepartmentId == department)
                .OrderBy(shiftType => shiftType.StartTime)
                .ToListAsync()
            : new List<ShiftType>();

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
            ShiftTypes = departmentShiftTypes.Select(shiftType => new RosterShiftTypeDto
            {
                Id = shiftType.Id,
                Code = shiftType.Code,
                Start = shiftType.StartTime,
                DurationMinutes = shiftType.DurationMinutes,
                IsNight = shiftType.IsNightShift
            }).ToList(),
            Assignments = version.Assignments.Select(ToAssignmentDto).ToList()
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
    public async Task<PatchValidationResultDto?> PatchAssignmentsAsync(Guid versionId, List<PatchAssignmentDto> patchDtos)
    {
        var version = await _dataContext.RosterVersions
            .Include(v => v.Assignments)
                .ThenInclude(assignment => assignment.ShiftType)
            .FirstOrDefaultAsync(v => v.Id == versionId);

        if (version is null)
            return null;
        if (!string.Equals(version.Status, "DRAFT", StringComparison.OrdinalIgnoreCase))
            throw new ResourceConflictException("Only DRAFT roster versions can be modified.");
        if (patchDtos is null)
            throw new ArgumentException("A patch list is required.");

        var input = await LoadValidationInputAsync(versionId);
        if (input is null)
            return null;

        foreach (var dto in patchDtos)
        {
            if (!input.Context.Employees.ContainsKey(dto.EmployeeId.ToString()))
            {
                throw new ArgumentException(
                    $"Employee '{dto.EmployeeId}' is not part of the horizon's organizational unit.");
            }

            if (dto.ShiftTypeId is Guid shiftId &&
                shiftId != Guid.Empty &&
                !input.ShiftTypeCodes.ContainsKey(shiftId))
            {
                throw new ArgumentException(
                    $"Shift type '{shiftId}' does not belong to the horizon's organizational unit.");
            }

            var date = DateOnly.FromDateTime(dto.Date);
            if (date < input.Context.HorizonStart || date > input.Context.HorizonEnd)
            {
                throw new ArgumentException($"Date '{date:yyyy-MM-dd}' is outside the horizon.");
            }
        }

        foreach (var dto in patchDtos)
        {
            var dateUtc = DateTime.SpecifyKind(dto.Date.Date, DateTimeKind.Utc);
            var matches = version.Assignments
                .Where(assignment =>
                    assignment.DeletedAtUtc is null &&
                    assignment.EmployeeId == dto.EmployeeId &&
                    assignment.Date.Date == dateUtc.Date)
                .ToList();

            if (dto.ShiftTypeId is null || dto.ShiftTypeId == Guid.Empty)
            {
                foreach (var assignment in matches)
                {
                    if (dto.Comment is not null) assignment.Comment = dto.Comment;
                    assignment.DeletedAtUtc = DateTime.UtcNow;
                }
                continue;
            }

            var existing = matches.FirstOrDefault();
            var requestedLock = dto.IsLocked ?? dto.Locked;
            if (existing is not null)
            {
                existing.ShiftTypeId = dto.ShiftTypeId.Value;
                if (requestedLock.HasValue) existing.IsLocked = requestedLock.Value;
                if (dto.Comment is not null) existing.Comment = dto.Comment;
                existing.Source = "Manual";
                foreach (var duplicate in matches.Skip(1))
                {
                    duplicate.DeletedAtUtc = DateTime.UtcNow;
                }
            }
            else
            {
                version.Assignments.Add(new Assignment
                {
                    RosterVersionId = versionId,
                    EmployeeId = dto.EmployeeId,
                    Date = dateUtc,
                    ShiftTypeId = dto.ShiftTypeId.Value,
                    IsLocked = requestedLock ?? false,
                    Comment = dto.Comment,
                    Source = "Manual"
                });
            }
        }

        await _dataContext.SaveChangesAsync();

        var changes = new List<RosterChange>();
        var workingRoster = input.Roster.ToList();
        foreach (var dto in patchDtos)
        {
            var date = DateOnly.FromDateTime(dto.Date);
            var shiftCode = dto.ShiftTypeId is Guid shiftId &&
                            shiftId != Guid.Empty &&
                            input.ShiftTypeCodes.TryGetValue(shiftId, out var code)
                ? code
                : null;
            var change = new RosterChange(dto.EmployeeId.ToString(), date, shiftCode);
            changes.Add(change);
            workingRoster = ApplyRosterChange(workingRoster, change);
        }

        if (changes.Count == 0)
        {
            var current = _rosterValidator.Validate(workingRoster, input.Rules, input.Context);
            return new PatchValidationResultDto
            {
                IsValid = current.IsValid,
                Violations = current.Violations.Select(ToViolationDto).ToList(),
                HardViolations = current.Violations.Where(item => item.Severity == "HARD")
                    .Select(ToViolationDto).ToList(),
                SoftViolations = current.Violations.Where(item => item.Severity == "SOFT")
                    .Select(ToViolationDto).ToList(),
                TotalSoftPenalty = current.TotalPenalty,
                SoftPenaltyBreakdown = current.SoftPenaltyBreakdown.Select(item => new SoftPenaltyDto
                {
                    RuleCode = item.RuleCode,
                    RuleKey = item.RuleKey,
                    Penalty = item.Penalty
                }).ToList(),
                CoverageGaps = current.CoverageGaps.Select(item => new CoverageGapDto
                {
                    Date = item.Date,
                    ShiftType = item.ShiftType,
                    Skill = item.Skill,
                    Required = item.Required,
                    Assigned = item.Assigned
                }).ToList(),
                Coverage = current.Coverage?.Select(item => new CoverageStatusDto
                {
                    Date = item.Date,
                    ShiftType = item.ShiftType,
                    Skill = item.Skill,
                    Required = item.Required,
                    Maximum = item.Maximum,
                    Assigned = item.Assigned
                }).ToList() ?? new(),
                FullValidation = ToValidationDto(current)
            };
        }

        var initialViolations = new List<RosterRuleViolation>();
        var finalViolations = new List<RosterRuleViolation>();
        var finalGaps = new List<CoverageGap>();
        var finalCoverage = new List<CoverageStatus>();
        foreach (var change in changes)
        {
            initialViolations.AddRange(_rosterValidator.ValidateChangeScope(
                input.Roster, input.Roster, change, input.Rules, input.Context).Violations);
            var after = _rosterValidator.ValidateChangeScope(
                workingRoster, input.Roster, change, input.Rules, input.Context);
            finalViolations.AddRange(after.Violations);
            finalGaps.AddRange(after.CoverageGaps);
            if (after.Coverage is not null) finalCoverage.AddRange(after.Coverage);
        }

        var initialDistinct = initialViolations.Distinct().ToList();
        var finalDistinct = finalViolations.Distinct().ToList();
        var initialKeys = initialDistinct.Select(ViolationKey).ToHashSet();
        var finalKeys = finalDistinct.Select(ViolationKey).ToHashSet();
        var newViolations = finalDistinct
            .Where(violation => !initialKeys.Contains(ViolationKey(violation)))
            .ToList();
        var resolvedViolations = initialDistinct
            .Where(violation => !finalKeys.Contains(ViolationKey(violation)))
            .ToList();
        var finalBreakdown = finalDistinct
            .Where(violation => violation.Severity == "SOFT")
            .GroupBy(violation => (violation.RuleCode, violation.RuleKey))
            .Select(group => new SoftRulePenalty(group.Key.RuleCode, group.Key.RuleKey,
                group.Sum(violation => violation.Penalty)))
            .OrderBy(item => item.RuleCode)
            .ToArray();
        var finalPenalty = finalDistinct
            .Where(violation => violation.Severity == "SOFT")
            .Sum(violation => violation.Penalty);
        var initialPenalty = initialDistinct
            .Where(violation => violation.Severity == "SOFT")
            .Sum(violation => violation.Penalty);
        var merged = new RosterValidationResult(
            finalDistinct,
            finalBreakdown,
            finalPenalty,
            finalGaps.Distinct().ToArray(),
            finalCoverage.Distinct().ToArray());
        var result = ToValidationDto<PatchValidationResultDto>(merged);
        result.NewViolations = newViolations.Select(ToViolationDto).ToList();
        result.ResolvedViolations = resolvedViolations.Select(ToViolationDto).ToList();
        result.PenaltyDelta = finalPenalty - initialPenalty;
        result.FullValidation = ToValidationDto(
            _rosterValidator.Validate(workingRoster, input.Rules, input.Context));
        return result;
    }

    public async Task<AssignmentDto?> SetAssignmentLockAsync(
        Guid versionId,
        Guid assignmentId,
        LockAssignmentDto dto)
    {
        var version = await _dataContext.RosterVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == versionId);
        if (version is null)
            return null;
        if (!string.Equals(version.Status, "DRAFT", StringComparison.OrdinalIgnoreCase))
            throw new ResourceConflictException("Only DRAFT roster versions can be modified.");

        var assignment = await _dataContext.Assignments
            .Include(item => item.Employee)
            .Include(item => item.ShiftType)
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId && item.RosterVersionId == versionId);
        if (assignment is null)
            return null;

        assignment.IsLocked = dto.Locked ?? dto.IsLocked ?? false;
        if (dto.Comment is not null) assignment.Comment = dto.Comment;
        await _dataContext.SaveChangesAsync();
        return ToAssignmentDto(assignment);
    }

    private static List<RosterAssignment> ApplyRosterChange(
        IReadOnlyList<RosterAssignment> roster,
        RosterChange change)
    {
        var result = roster
            .Where(item => item.EmployeeId != change.EmployeeId || item.Date != change.Date)
            .ToList();
        if (!string.IsNullOrWhiteSpace(change.ShiftType))
            result.Add(new RosterAssignment(change.EmployeeId, change.Date, change.ShiftType));
        return result;
    }

    private static (string RuleCode, string RuleKey, string? EmployeeId, DateOnly? Date, string? Shift)
        ViolationKey(RosterRuleViolation violation) =>
        (violation.RuleCode, violation.RuleKey, violation.EmployeeId, violation.Date, violation.Shift);

    private static AssignmentDto ToAssignmentDto(Assignment assignment) => new()
    {
        Id = assignment.Id,
        RosterVersionId = assignment.RosterVersionId,
        EmployeeId = assignment.EmployeeId,
        EmployeeName = assignment.Employee?.Name ?? string.Empty,
        Date = assignment.Date,
        ShiftTypeId = assignment.ShiftTypeId,
        ShiftTypeCode = assignment.ShiftType?.Code,
        IsLocked = assignment.IsLocked,
        Comment = assignment.Comment,
        Source = assignment.Source
    };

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

    private static ValidationResultDto ToValidationDto(RosterValidationResult result) =>
        ToValidationDto<ValidationResultDto>(result);

    private static T ToValidationDto<T>(RosterValidationResult result)
        where T : ValidationResultDto, new() => new()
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
        }).ToList(),
        Coverage = result.Coverage?.Select(item => new CoverageStatusDto
        {
            Date = item.Date,
            ShiftType = item.ShiftType,
            Skill = item.Skill,
            Required = item.Required,
            Maximum = item.Maximum,
            Assigned = item.Assigned
        }).ToList() ?? new()
    };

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
