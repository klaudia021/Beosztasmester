using System.Text.Json;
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
    Task<RosterVersionDto> CreateRosterVersionAsync(
        Guid horizonId,
        string createdBy,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
    Task<RosterVersionDto?> CreateNewVersionFromAsync(
        Guid sourceVersionId,
        string createdBy,
        Guid? userId = null,
        string? comment = null,
        CancellationToken cancellationToken = default);
    Task<bool> DeleteRosterVersionAsync(
        Guid versionId,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
    Task<PatchValidationResultDto?> PatchAssignmentsAsync(
        Guid versionId,
        List<PatchAssignmentDto> patchDtos,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
    Task<AssignmentDto?> SetAssignmentLockAsync(
        Guid versionId,
        Guid assignmentId,
        LockAssignmentDto dto,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
    Task<ValidationResultDto> ValidateRosterVersionAsync(Guid versionId);
    Task<RosterDiffDto?> CompareRosterVersionsAsync(Guid versionAId, Guid versionBId);
    Task<RosterVersionDto?> SubmitForApprovalAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default);
    Task<RosterVersionDto?> ReturnToDraftAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default);
    Task<RosterVersionDto?> PublishRosterVersionAsync(
        Guid versionId,
        PublishRosterRequestDto? request = null,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
    Task<RosterVersionDto?> ArchiveRosterVersionAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default);
    Task<RosterVersionDto?> TransitionRosterVersionAsync(
        Guid versionId,
        RosterTransitionRequestDto request,
        Guid? userId = null,
        CancellationToken cancellationToken = default);
}

public class RostersService : IRostersService
{
    private readonly DataContext _dataContext;
    private readonly IRosterValidator _rosterValidator;
    private readonly IConfiguration _configuration;
    private readonly IAuditService _auditService;

    public RostersService(
        DataContext dataContext,
        IRosterValidator rosterValidator,
        IConfiguration configuration,
        IAuditService auditService)
    {
        _dataContext = dataContext;
        _rosterValidator = rosterValidator;
        _configuration = configuration;
        _auditService = auditService;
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

        var status = RosterVersionStatus.Normalize(version.Status);
        var solverId = ResolveSolverId(version.SolutionMetadataJson, version.CreatedBy, version.Source);
        return new RosterVersionDto
        {
            Id = version.Id,
            HorizonId = version.HorizonId,
            VersionNumber = version.VersionNumber,
            Status = status,
            CreatedAt = version.CreatedDate,
            CreatedBy = ResolveCreator(version.CreatedBy, solverId),
            ObjectiveValue = version.ObjectiveValue,
            Source = ResolveSource(version.Source, solverId),
            SolverId = solverId,
            SolutionMetadataJson = version.SolutionMetadataJson,
            AllowedTransitions = RosterVersionStateMachine.GetAllowedTransitions(status).ToList(),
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

        return versions.Select(v =>
        {
            var status = RosterVersionStatus.Normalize(v.Status);
            var solverId = ResolveSolverId(v.SolutionMetadataJson, v.CreatedBy, v.Source);
            return new RosterVersionDto
            {
                Id = v.Id,
                HorizonId = v.HorizonId,
                VersionNumber = v.VersionNumber,
                Status = status,
                CreatedAt = v.CreatedDate,
                CreatedBy = ResolveCreator(v.CreatedBy, solverId),
                ObjectiveValue = v.ObjectiveValue,
                Source = ResolveSource(v.Source, solverId),
                SolverId = solverId,
                SolutionMetadataJson = v.SolutionMetadataJson,
                AllowedTransitions = RosterVersionStateMachine.GetAllowedTransitions(status).ToList()
            };
        });
    }

    public async Task<RosterVersionDto> CreateRosterVersionAsync(
        Guid horizonId,
        string createdBy,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        // Kiszámoljuk a következő verziószámot az adott horizonton belül
        var maxVersionNumber = await _dataContext.RosterVersions
            .IgnoreQueryFilters()
            .Where(v => v.HorizonId == horizonId)
            .MaxAsync(v => (int?)v.VersionNumber, cancellationToken) ?? 0;

        var newVersion = new RosterVersion
        {
            Id = Guid.NewGuid(),
            HorizonId = horizonId,
            VersionNumber = maxVersionNumber + 1,
            Status = RosterVersionStatus.Draft,
            CreatedDate = DateTime.UtcNow,
            CreatedBy = createdBy
        };

        _dataContext.RosterVersions.Add(newVersion);
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            newVersion.Id,
            "CREATE_VERSION",
            userId,
            new
            {
                horizonId = newVersion.HorizonId,
                versionNumber = newVersion.VersionNumber,
                status = newVersion.Status,
                source = newVersion.Source
            },
            null,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);

        return new RosterVersionDto
        {
            Id = newVersion.Id,
            HorizonId = newVersion.HorizonId,
            VersionNumber = newVersion.VersionNumber,
            Status = newVersion.Status,
            CreatedAt = newVersion.CreatedDate,
            CreatedBy = newVersion.CreatedBy,
            Source = newVersion.Source,
            AllowedTransitions = RosterVersionStateMachine.GetAllowedTransitions(newVersion.Status).ToList(),
            Assignments = new List<AssignmentDto>()
        };
    }

    /// <summary>
    /// Creates a new DRAFT copy of any existing version (DRAFT, PENDING_APPROVAL,
    /// PUBLISHED or ARCHIVED). Assignments, lock flags and comments are copied.
    /// </summary>
    public async Task<RosterVersionDto?> CreateNewVersionFromAsync(
        Guid sourceVersionId,
        string createdBy,
        Guid? userId = null,
        string? comment = null,
        CancellationToken cancellationToken = default)
    {
        var source = await _dataContext.RosterVersions
            .AsNoTracking()
            .Include(version => version.Assignments)
            .FirstOrDefaultAsync(version => version.Id == sourceVersionId, cancellationToken);
        if (source is null) return null;

        var maxVersionNumber = await _dataContext.RosterVersions
            .IgnoreQueryFilters()
            .Where(version => version.HorizonId == source.HorizonId)
            .MaxAsync(version => (int?)version.VersionNumber, cancellationToken) ?? 0;

        var newVersion = new RosterVersion
        {
            Id = Guid.NewGuid(),
            HorizonId = source.HorizonId,
            VersionNumber = maxVersionNumber + 1,
            Status = RosterVersionStatus.Draft,
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "Planner" : createdBy,
            CreatedDate = DateTime.UtcNow,
            ObjectiveValue = source.ObjectiveValue,
            Source = "copy",
            SolutionMetadataJson = source.SolutionMetadataJson
        };
        _dataContext.RosterVersions.Add(newVersion);

        var copiedAssignments = source.Assignments
            .Where(assignment => assignment.DeletedAtUtc is null)
            .ToList();
        foreach (var assignment in copiedAssignments)
        {
            _dataContext.Assignments.Add(new Assignment
            {
                Id = Guid.NewGuid(),
                RosterVersionId = newVersion.Id,
                EmployeeId = assignment.EmployeeId,
                Date = assignment.Date,
                ShiftTypeId = assignment.ShiftTypeId,
                IsLocked = assignment.IsLocked,
                Comment = assignment.Comment,
                Source = assignment.Source
            });
        }

        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            newVersion.Id,
            "NEW_VERSION",
            userId,
            new
            {
                sourceVersionId = source.Id,
                sourceVersionNumber = source.VersionNumber,
                sourceStatus = RosterVersionStatus.Normalize(source.Status),
                horizonId = source.HorizonId,
                versionNumber = newVersion.VersionNumber,
                assignmentCount = copiedAssignments.Count
            },
            comment,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);

        return await GetRosterVersionByIdAsync(newVersion.Id);
    }

    public async Task<bool> DeleteRosterVersionAsync(
        Guid versionId,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null) return false;

        version.DeletedAtUtc = DateTime.UtcNow;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            version.Id,
            "DELETE_VERSION",
            userId,
            new
            {
                versionNumber = version.VersionNumber,
                horizonId = version.HorizonId,
                status = RosterVersionStatus.Normalize(version.Status),
                deleted = true
            },
            null,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// F5: Kézi módosítások végrehajtása (zárolás/feloldás, műszak törlés/hozzáadás)
    /// </summary>
    public async Task<PatchValidationResultDto?> PatchAssignmentsAsync(
        Guid versionId,
        List<PatchAssignmentDto> patchDtos,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken);

        if (version is null)
            return null;
        RosterVersionStateMachine.EnsureEditable(version.Status, "modified");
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

        var allAssignments = await _dataContext.Assignments
            .IgnoreQueryFilters()
            .Where(assignment => assignment.RosterVersionId == versionId)
            .Include(assignment => assignment.ShiftType)
            .ToListAsync(cancellationToken);

        foreach (var dto in patchDtos)
        {
            var dateUtc = DateTime.SpecifyKind(dto.Date.Date, DateTimeKind.Utc);
            var matches = allAssignments
                .Where(assignment =>
                    assignment.RosterVersionId == versionId &&
                    assignment.EmployeeId == dto.EmployeeId &&
                    assignment.Date.Date == dateUtc.Date)
                .ToList();
            var activeMatches = matches
                .Where(assignment => assignment.DeletedAtUtc is null)
                .ToList();
            var primary = activeMatches.FirstOrDefault();
            var beforeShiftId = primary?.ShiftTypeId;
            var beforeShiftCode = primary?.ShiftType?.Code;
            var beforeLocked = primary?.IsLocked;
            var beforeComment = primary?.Comment;
            string? afterShiftCode = null;
            Guid? afterShiftId = null;
            var afterLocked = false;
            string? afterComment = dto.Comment ?? beforeComment;

            if (dto.ShiftTypeId is null || dto.ShiftTypeId == Guid.Empty)
            {
                foreach (var assignment in activeMatches)
                {
                    if (dto.Comment is not null) assignment.Comment = dto.Comment;
                    assignment.DeletedAtUtc = DateTime.UtcNow;
                }
            }
            else
            {
                var requestedLock = dto.IsLocked ?? dto.Locked;
                Assignment target;
                if (primary is not null)
                {
                    primary.ShiftTypeId = dto.ShiftTypeId.Value;
                    if (requestedLock.HasValue) primary.IsLocked = requestedLock.Value;
                    if (dto.Comment is not null) primary.Comment = dto.Comment;
                    primary.Source = "Manual";
                    foreach (var duplicate in activeMatches.Skip(1))
                    {
                        duplicate.DeletedAtUtc = DateTime.UtcNow;
                    }
                    target = primary;
                }
                else
                {
                    var deletedMatch = matches.FirstOrDefault(assignment => assignment.DeletedAtUtc is not null);
                    if (deletedMatch is not null)
                    {
                        deletedMatch.DeletedAtUtc = null;
                        deletedMatch.RosterVersionId = versionId;
                        deletedMatch.EmployeeId = dto.EmployeeId;
                        deletedMatch.Date = dateUtc;
                        deletedMatch.ShiftTypeId = dto.ShiftTypeId.Value;
                        deletedMatch.IsLocked = requestedLock ?? false;
                        if (dto.Comment is not null) deletedMatch.Comment = dto.Comment;
                        deletedMatch.Source = "Manual";
                        target = deletedMatch;
                    }
                    else
                    {
                        target = new Assignment
                        {
                            Id = Guid.NewGuid(),
                            RosterVersionId = versionId,
                            EmployeeId = dto.EmployeeId,
                            Date = dateUtc,
                            ShiftTypeId = dto.ShiftTypeId.Value,
                            IsLocked = requestedLock ?? false,
                            Comment = dto.Comment,
                            Source = "Manual"
                        };
                        _dataContext.Assignments.Add(target);
                        allAssignments.Add(target);
                    }
                }

                afterShiftId = target.ShiftTypeId;
                afterShiftCode = input.ShiftTypeCodes.TryGetValue(target.ShiftTypeId, out var code)
                    ? code
                    : null;
                afterLocked = target.IsLocked;
                afterComment = target.Comment;
            }

            await _auditService.AddEntryAsync(
                nameof(RosterVersion),
                versionId,
                "EDIT_ASSIGNMENT",
                userId,
                new
                {
                    employeeId = dto.EmployeeId,
                    date = dateUtc.ToString("yyyy-MM-dd"),
                    before = new
                    {
                        shiftTypeId = beforeShiftId,
                        shiftCode = beforeShiftCode,
                        isLocked = beforeLocked,
                        comment = beforeComment
                    },
                    after = new
                    {
                        shiftTypeId = afterShiftId,
                        shiftCode = afterShiftCode,
                        isLocked = afterLocked,
                        comment = afterComment
                    }
                },
                dto.Comment,
                cancellationToken);
        }

        await _dataContext.SaveChangesAsync(cancellationToken);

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
        LockAssignmentDto dto,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null)
            return null;
        RosterVersionStateMachine.EnsureEditable(version.Status, "modified");

        var assignment = await _dataContext.Assignments
            .Include(item => item.Employee)
            .Include(item => item.ShiftType)
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId && item.RosterVersionId == versionId, cancellationToken);
        if (assignment is null)
            return null;

        var beforeLocked = assignment.IsLocked;
        var beforeComment = assignment.Comment;
        assignment.IsLocked = dto.Locked ?? dto.IsLocked ?? false;
        if (dto.Comment is not null) assignment.Comment = dto.Comment;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            versionId,
            assignment.IsLocked ? "LOCK_ASSIGNMENT" : "UNLOCK_ASSIGNMENT",
            userId,
            new
            {
                assignmentId = assignment.Id,
                employeeId = assignment.EmployeeId,
                date = assignment.Date.ToString("yyyy-MM-dd"),
                before = new { isLocked = beforeLocked, comment = beforeComment },
                after = new { isLocked = assignment.IsLocked, comment = assignment.Comment }
            },
            dto.Comment,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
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
                item.Id != version.Id && item.Status.ToUpper() == RosterVersionStatus.Published)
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
            HasPreviousPublishedRoster = previousPublished != Guid.Empty,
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
    /// F7: Két beosztásverzió közötti eltérések (Diff) kiszámítása.
    /// A hozzárendelés azonossága verziók között a (dolgozó, nap) cella: a verziók
    /// új Assignment sorokat kapnak, miközben H2 miatt egy dolgozónak egy napon
    /// legfeljebb egy aktív műszakja lehet. Ezért az Assignment.Id nem stabil
    /// verzióközi azonosító, a cellakulcs viszont az.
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
            .Include(a => a.ShiftType)
            .ToListAsync();

        var assignmentsB = await _dataContext.Assignments
            .Where(a => a.RosterVersionId == versionBId)
            .Include(a => a.ShiftType)
            .ToListAsync();

        var byCellA = assignmentsA
            .GroupBy(a => (a.EmployeeId, Date: DateOnly.FromDateTime(a.Date)))
            .ToDictionary(group => group.Key, group => group.First());
        var byCellB = assignmentsB
            .GroupBy(b => (b.EmployeeId, Date: DateOnly.FromDateTime(b.Date)))
            .ToDictionary(group => group.Key, group => group.First());
        var allKeys = byCellA.Keys.Union(byCellB.Keys)
            .OrderBy(key => key.Date)
            .ThenBy(key => key.EmployeeId)
            .ToList();

        var employeeIds = allKeys.Select(key => key.EmployeeId).Distinct().ToArray();
        var employeeNames = employeeIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dataContext.Employees
                .IgnoreQueryFilters()
                .Where(employee => employeeIds.Contains(employee.Id))
                .Select(employee => new { employee.Id, employee.Name })
                .ToDictionaryAsync(employee => employee.Id, employee => employee.Name);

        var diff = new RosterDiffDto
        {
            VersionAId = versionAId,
            VersionBId = versionBId,
            Changes = new List<AssignmentChangeDto>()
        };

        foreach (var key in allKeys)
        {
            byCellA.TryGetValue(key, out var assignA);
            byCellB.TryGetValue(key, out var assignB);
            var dateUtc = DateTime.SpecifyKind(key.Date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            employeeNames.TryGetValue(key.EmployeeId, out var employeeName);

            if (assignA is null && assignB is not null)
            {
                diff.Summary.Added++;
                diff.Changes.Add(new AssignmentChangeDto
                {
                    EmployeeId = key.EmployeeId,
                    EmployeeName = employeeName,
                    Date = dateUtc,
                    OldShiftTypeId = null,
                    NewShiftTypeId = assignB.ShiftTypeId,
                    Before = null,
                    After = assignB.ShiftType?.Code,
                    ChangeType = "Added"
                });
            }
            else if (assignA is not null && assignB is null)
            {
                diff.Summary.Removed++;
                diff.Changes.Add(new AssignmentChangeDto
                {
                    EmployeeId = key.EmployeeId,
                    EmployeeName = employeeName,
                    Date = dateUtc,
                    OldShiftTypeId = assignA.ShiftTypeId,
                    NewShiftTypeId = null,
                    Before = assignA.ShiftType?.Code,
                    After = null,
                    ChangeType = "Removed"
                });
            }
            else if (assignA is not null && assignB is not null)
            {
                if (assignA.ShiftTypeId != assignB.ShiftTypeId)
                {
                    diff.Summary.Modified++;
                    diff.Changes.Add(new AssignmentChangeDto
                    {
                        EmployeeId = key.EmployeeId,
                        EmployeeName = employeeName,
                        Date = dateUtc,
                        OldShiftTypeId = assignA.ShiftTypeId,
                        NewShiftTypeId = assignB.ShiftTypeId,
                        Before = assignA.ShiftType?.Code,
                        After = assignB.ShiftType?.Code,
                        ChangeType = "Modified"
                    });
                }
                else
                {
                    diff.Summary.Unchanged++;
                }
            }
        }

        diff.Summary.TotalChanges =
            diff.Summary.Added + diff.Summary.Removed + diff.Summary.Modified;
        diff.Summary.TotalCells = allKeys.Count;
        diff.Summary.VersionACells = byCellA.Count;
        diff.Summary.VersionBCells = byCellB.Count;
        return diff;
    }

    public async Task<RosterVersionDto?> SubmitForApprovalAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null) return null;

        var fromStatus = RosterVersionStatus.Normalize(version.Status);
        RosterVersionStateMachine.EnsureTransition(fromStatus, RosterVersionStatus.PendingApproval);
        version.Status = RosterVersionStatus.PendingApproval;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            version.Id,
            "SUBMIT_FOR_APPROVAL",
            userId,
            new
            {
                fromStatus,
                toStatus = RosterVersionStatus.PendingApproval,
                versionNumber = version.VersionNumber,
                horizonId = version.HorizonId,
                reason
            },
            reason,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
        return await GetRosterVersionByIdAsync(version.Id);
    }

    public async Task<RosterVersionDto?> ReturnToDraftAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null) return null;

        var fromStatus = RosterVersionStatus.Normalize(version.Status);
        RosterVersionStateMachine.EnsureTransition(fromStatus, RosterVersionStatus.Draft);
        version.Status = RosterVersionStatus.Draft;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            version.Id,
            "RETURN_TO_DRAFT",
            userId,
            new
            {
                fromStatus,
                toStatus = RosterVersionStatus.Draft,
                versionNumber = version.VersionNumber,
                horizonId = version.HorizonId,
                reason
            },
            reason,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
        return await GetRosterVersionByIdAsync(version.Id);
    }

    public async Task<RosterVersionDto?> PublishRosterVersionAsync(
        Guid versionId,
        PublishRosterRequestDto? request = null,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null) return null;

        var fromStatus = RosterVersionStatus.Normalize(version.Status);
        RosterVersionStateMachine.EnsureTransition(fromStatus, RosterVersionStatus.Published);

        request ??= new PublishRosterRequestDto();
        var force = request.Force;
        var reason = !string.IsNullOrWhiteSpace(request.Reason) ? request.Reason : request.Comment;
        if (force && string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException(
                "A reason is required when force-publishing a roster version with hard rule violations.");
        }

        var input = await LoadValidationInputAsync(versionId);
        if (input is null) return null;
        var validation = _rosterValidator.Validate(input.Roster, input.Rules, input.Context);
        var hardViolations = validation.Violations
            .Where(violation => violation.Severity == "HARD")
            .ToList();
        if (hardViolations.Count > 0 && !force)
        {
            throw new ResourceConflictException(
                $"Cannot publish roster version: it has {hardViolations.Count} hard rule violation(s). " +
                "Resolve them or publish with force and a mandatory reason.");
        }

        var previousPublished = await _dataContext.RosterVersions
            .Where(item => item.HorizonId == version.HorizonId &&
                item.Id != version.Id &&
                item.Status.ToUpper() == RosterVersionStatus.Published)
            .ToListAsync(cancellationToken);
        foreach (var previous in previousPublished)
        {
            var previousFrom = RosterVersionStatus.Normalize(previous.Status);
            RosterVersionStateMachine.EnsureTransition(previousFrom, RosterVersionStatus.Archived);
            previous.Status = RosterVersionStatus.Archived;
            var supersedeReason = $"Superseded by version {version.VersionNumber}";
            await _auditService.AddEntryAsync(
                nameof(RosterVersion),
                previous.Id,
                "ARCHIVE",
                userId,
                new
                {
                    fromStatus = previousFrom,
                    toStatus = RosterVersionStatus.Archived,
                    versionNumber = previous.VersionNumber,
                    horizonId = previous.HorizonId,
                    reason = supersedeReason,
                    supersededByVersionId = version.Id,
                    supersededByVersionNumber = version.VersionNumber
                },
                supersedeReason,
                cancellationToken);
        }

        version.Status = RosterVersionStatus.Published;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            version.Id,
            "PUBLISH",
            userId,
            new
            {
                fromStatus,
                toStatus = RosterVersionStatus.Published,
                versionNumber = version.VersionNumber,
                horizonId = version.HorizonId,
                forced = force,
                reason,
                hardViolationCount = hardViolations.Count,
                archivedVersionIds = previousPublished.Select(item => item.Id).ToArray()
            },
            reason,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
        return await GetRosterVersionByIdAsync(version.Id);
    }

    public async Task<RosterVersionDto?> ArchiveRosterVersionAsync(
        Guid versionId,
        Guid? userId = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var version = await _dataContext.RosterVersions
            .FirstOrDefaultAsync(item => item.Id == versionId, cancellationToken);
        if (version is null) return null;

        var fromStatus = RosterVersionStatus.Normalize(version.Status);
        RosterVersionStateMachine.EnsureTransition(fromStatus, RosterVersionStatus.Archived);
        version.Status = RosterVersionStatus.Archived;
        await _auditService.AddEntryAsync(
            nameof(RosterVersion),
            version.Id,
            "ARCHIVE",
            userId,
            new
            {
                fromStatus,
                toStatus = RosterVersionStatus.Archived,
                versionNumber = version.VersionNumber,
                horizonId = version.HorizonId,
                reason
            },
            reason,
            cancellationToken);
        await _dataContext.SaveChangesAsync(cancellationToken);
        return await GetRosterVersionByIdAsync(version.Id);
    }

    private static string? ResolveSolverId(
        string? metadataJson,
        string? createdBy,
        string? source)
    {
        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var document = JsonDocument.Parse(metadataJson);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("solverId", out var topLevel) &&
                        topLevel.ValueKind == JsonValueKind.String)
                    {
                        var normalized = NormalizeSolverId(topLevel.GetString());
                        if (normalized is not null) return normalized;
                    }

                    if (root.TryGetProperty("solverResult", out var result) &&
                        result.ValueKind == JsonValueKind.Object &&
                        result.TryGetProperty("solverId", out var nested) &&
                        nested.ValueKind == JsonValueKind.String)
                    {
                        var normalized = NormalizeSolverId(nested.GetString());
                        if (normalized is not null) return normalized;
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed metadata and fall back to stored source fields.
            }
        }

        foreach (var value in new[] { source, createdBy })
        {
            var normalized = NormalizeSolverId(value);
            if (normalized is not null) return normalized;
        }

        return null;
    }

    private static string? NormalizeSolverId(string? value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "greedy" or "greedy-baseline" => "greedy",
            "cpsat" or "cp-sat" or "cp_sat" or "ortools" => "cpsat",
            _ => null
        };
    }

    private static string ResolveCreator(string createdBy, string? solverId)
    {
        if (!string.IsNullOrWhiteSpace(createdBy) &&
            !createdBy.Equals("solver", StringComparison.OrdinalIgnoreCase))
        {
            return createdBy;
        }

        return solverId switch
        {
            "greedy" => "Greedy",
            "cpsat" => "CP-SAT",
            _ => string.IsNullOrWhiteSpace(createdBy) ? "Solver" : createdBy
        };
    }

    private static string ResolveSource(string source, string? solverId)
    {
        if (solverId is not null &&
            (string.IsNullOrWhiteSpace(source) ||
             source.Equals("solver", StringComparison.OrdinalIgnoreCase)))
        {
            return solverId;
        }

        return source;
    }

    public async Task<RosterVersionDto?> TransitionRosterVersionAsync(
        Guid versionId,
        RosterTransitionRequestDto request,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        var requestedStatus = request?.TargetStatus ?? request?.Status ?? request?.ToStatus;
        if (request is null || string.IsNullOrWhiteSpace(requestedStatus))
        {
            throw new ArgumentException("A targetStatus is required.");
        }

        var targetStatus = RosterVersionStatus.Normalize(requestedStatus);
        var reason = !string.IsNullOrWhiteSpace(request.Reason) ? request.Reason : request.Comment;
        var effectiveUserId = userId ?? request.UserId;

        return targetStatus switch
        {
            RosterVersionStatus.Draft => await ReturnToDraftAsync(
                versionId,
                effectiveUserId,
                reason,
                cancellationToken),
            RosterVersionStatus.PendingApproval => await SubmitForApprovalAsync(
                versionId,
                effectiveUserId,
                reason,
                cancellationToken),
            RosterVersionStatus.Published => await PublishRosterVersionAsync(
                versionId,
                new PublishRosterRequestDto
                {
                    Force = request.Force,
                    Reason = reason,
                    Comment = request.Comment,
                    UserId = effectiveUserId
                },
                effectiveUserId,
                cancellationToken),
            RosterVersionStatus.Archived => await ArchiveRosterVersionAsync(
                versionId,
                effectiveUserId,
                reason,
                cancellationToken),
            _ => throw new ArgumentException($"Unsupported roster version target status '{requestedStatus}'.")
        };
    }
}
