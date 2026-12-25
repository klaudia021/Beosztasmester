using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Beosztasmester.Tests;

public sealed class RosterLifecycleApiTests
{
    [Fact]
    public async Task LifecycleTransitionsAreEnforcedAndPublishingArchivesPreviousVersion()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);

        var v1 = await CreateVersionAsync(client, seed.HorizonId);
        await AssertStatusAsync(client.PostAsync($"/api/rosters/{v1}/publish", null), HttpStatusCode.Conflict);
        await AssertStatusAsync(client.PostAsync($"/api/rosters/{v1}/archive", null), HttpStatusCode.Conflict);

        var submitted = await PostJsonAsync(client, $"/api/rosters/{v1}/submit");
        Assert.Equal("PENDING_APPROVAL", submitted.GetProperty("status").GetString());
        await AssertStatusAsync(client.PostAsync($"/api/rosters/{v1}/submit", null), HttpStatusCode.Conflict);

        var published = await PostJsonAsync(client, $"/api/rosters/{v1}/publish");
        Assert.Equal("PUBLISHED", published.GetProperty("status").GetString());
        await AssertStatusAsync(client.PostAsync($"/api/rosters/{v1}/publish", null), HttpStatusCode.Conflict);

        var v2 = await CreateVersionAsync(client, seed.HorizonId);
        await PostJsonAsync(client, $"/api/rosters/{v2}/submit");
        var publishedV2 = await PostJsonAsync(client, $"/api/rosters/{v2}/publish");
        Assert.Equal("PUBLISHED", publishedV2.GetProperty("status").GetString());

        using (var v1AfterV2 = await GetJsonAsync(client, $"/api/rosters/{v1}"))
        {
            Assert.Equal("ARCHIVED", v1AfterV2.RootElement.GetProperty("status").GetString());
        }

        var v3 = await CreateVersionAsync(client, seed.HorizonId);
        await PostJsonAsync(client, $"/api/rosters/{v3}/submit");
        var returned = await PostJsonAsync(client, $"/api/rosters/{v3}/return-to-draft");
        Assert.Equal("DRAFT", returned.GetProperty("status").GetString());
        await PostJsonAsync(client, $"/api/rosters/{v3}/submit");
        var publishedV3 = await PostJsonAsync(client, $"/api/rosters/{v3}/publish");
        Assert.Equal("PUBLISHED", publishedV3.GetProperty("status").GetString());

        using (var v2AfterV3 = await GetJsonAsync(client, $"/api/rosters/{v2}"))
        {
            Assert.Equal("ARCHIVED", v2AfterV3.RootElement.GetProperty("status").GetString());
        }

        var archivedV3 = await PostJsonAsync(client, $"/api/rosters/{v3}/archive");
        Assert.Equal("ARCHIVED", archivedV3.GetProperty("status").GetString());
        await AssertStatusAsync(client.PostAsync($"/api/rosters/{v3}/submit", null), HttpStatusCode.Conflict);

        using var v2Audit = await GetJsonAsync(client, $"/api/audit?entity=RosterVersion&entityId={v2}");
        var v2Actions = v2Audit.RootElement.EnumerateArray()
            .Select(entry => entry.GetProperty("action").GetString())
            .ToList();
        Assert.Contains("SUBMIT_FOR_APPROVAL", v2Actions);
        Assert.Contains("PUBLISH", v2Actions);
        Assert.Contains("ARCHIVE", v2Actions);
    }

    [Fact]
    public async Task PublishedVersionIsImmutableAndNewVersionCreatesEditableDraftCopy()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var versionId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1), true, "keep me"));

        var assignmentId = await GetSingleAssignmentIdAsync(client, versionId);
        await PostJsonAsync(client, $"/api/rosters/{versionId}/submit");
        var published = await PostJsonAsync(client, $"/api/rosters/{versionId}/publish");
        Assert.Equal("PUBLISHED", published.GetProperty("status").GetString());

        var patch = new[]
        {
            new PatchAssignmentDto
            {
                EmployeeId = seed.EmployeeId,
                Date = Day(1),
                ShiftTypeId = seed.ShiftNId,
                IsLocked = false
            }
        };
        await AssertStatusAsync(
            client.PatchAsJsonAsync($"/api/rosters/{versionId}/assignments", patch),
            HttpStatusCode.Conflict);
        await AssertStatusAsync(
            client.PatchAsJsonAsync(
                $"/api/rosters/{versionId}/assignments/{assignmentId}/lock",
                new LockAssignmentDto { Locked = false }),
            HttpStatusCode.Conflict);

        using var createdResponse = await client.PostAsync(
            $"/api/rosters/{versionId}/new-version?createdBy=Planner",
            null);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        using var copy = JsonDocument.Parse(await createdResponse.Content.ReadAsStringAsync());
        var copyRoot = copy.RootElement;
        var copyId = copyRoot.GetProperty("id").GetGuid();
        Assert.NotEqual(versionId, copyId);
        Assert.Equal("DRAFT", copyRoot.GetProperty("status").GetString());
        Assert.Equal(2, copyRoot.GetProperty("versionNumber").GetInt32());
        var copiedAssignment = Assert.Single(copyRoot.GetProperty("assignments").EnumerateArray());
        Assert.Equal(seed.EmployeeId, copiedAssignment.GetProperty("employeeId").GetGuid());
        Assert.Equal(seed.ShiftDId, copiedAssignment.GetProperty("shiftTypeId").GetGuid());
        Assert.True(copiedAssignment.GetProperty("isLocked").GetBoolean());
        Assert.Equal("keep me", copiedAssignment.GetProperty("comment").GetString());

        var editCopy = new[]
        {
            new PatchAssignmentDto
            {
                EmployeeId = seed.EmployeeId,
                Date = Day(1),
                ShiftTypeId = seed.ShiftNId,
                IsLocked = true
            }
        };
        using var editResponse = await client.PatchAsJsonAsync($"/api/rosters/{copyId}/assignments", editCopy);
        editResponse.EnsureSuccessStatusCode();

        using var originalAfterCopyEdit = await GetJsonAsync(client, $"/api/rosters/{versionId}");
        var originalAssignment = Assert.Single(
            originalAfterCopyEdit.RootElement.GetProperty("assignments").EnumerateArray());
        Assert.Equal(seed.ShiftDId, originalAssignment.GetProperty("shiftTypeId").GetGuid());

        await PostJsonAsync(client, $"/api/rosters/{versionId}/archive");
        using var fromArchivedResponse = await client.PostAsync(
            $"/api/rosters/{versionId}/new-version",
            null);
        Assert.Equal(HttpStatusCode.Created, fromArchivedResponse.StatusCode);
        using var fromArchived = JsonDocument.Parse(await fromArchivedResponse.Content.ReadAsStringAsync());
        Assert.Equal("DRAFT", fromArchived.RootElement.GetProperty("status").GetString());
        Assert.Equal(3, fromArchived.RootElement.GetProperty("versionNumber").GetInt32());
        Assert.Single(fromArchived.RootElement.GetProperty("assignments").EnumerateArray());
    }

    [Fact]
    public async Task DeletingVersionSoftDeletesAndHidesItFromQueries()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var versionId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "PUBLISHED",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)));
        var userId = Guid.NewGuid();

        using var deleteResponse = await client.DeleteAsync(
            $"/api/rosters/{versionId}?userId={userId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        await AssertStatusAsync(
            client.GetAsync($"/api/rosters/{versionId}"),
            HttpStatusCode.NotFound);
        using var list = await GetJsonAsync(
            client,
            $"/api/rosters/horizon/{seed.HorizonId}");
        Assert.Empty(list.RootElement.EnumerateArray());
        using var audit = await GetJsonAsync(
            client,
            $"/api/audit?entity=RosterVersion&entityId={versionId}&action=DELETE_VERSION");
        var deleteEntry = Assert.Single(audit.RootElement.EnumerateArray());
        Assert.Equal(userId, deleteEntry.GetProperty("userId").GetGuid());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataContext>();
        var deletedVersion = await db.RosterVersions
            .IgnoreQueryFilters()
            .SingleAsync(item => item.Id == versionId);
        Assert.NotNull(deletedVersion.DeletedAtUtc);
        Assert.Single(await db.Assignments
            .Where(item => item.RosterVersionId == versionId)
            .ToListAsync());
    }

    [Fact]
    public async Task DiffReportsChangedCellsByEmployeeAndDateWithSummary()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var versionA = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)),
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(2)),
            new AssignmentSeed(seed.SecondEmployeeId, seed.ShiftDId, Day(1)));
        var versionB = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            2,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)),
            new AssignmentSeed(seed.EmployeeId, seed.ShiftAId, Day(2)),
            new AssignmentSeed(seed.SecondEmployeeId, seed.ShiftNId, Day(2)));

        using var response = await client.GetAsync($"/api/rosters/{versionA}/diff/{versionB}");
        response.EnsureSuccessStatusCode();
        using var diff = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = diff.RootElement;
        var summary = root.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("added").GetInt32());
        Assert.Equal(1, summary.GetProperty("removed").GetInt32());
        Assert.Equal(1, summary.GetProperty("modified").GetInt32());
        Assert.Equal(1, summary.GetProperty("unchanged").GetInt32());
        Assert.Equal(3, summary.GetProperty("totalChanges").GetInt32());
        Assert.Equal(4, summary.GetProperty("totalCells").GetInt32());
        Assert.Equal(3, summary.GetProperty("versionACells").GetInt32());
        Assert.Equal(3, summary.GetProperty("versionBCells").GetInt32());

        var changes = root.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal(3, changes.Count);

        var modified = changes.Single(change =>
            change.GetProperty("employeeId").GetGuid() == seed.EmployeeId &&
            change.GetProperty("date").GetDateTime().Day == 2);
        Assert.Equal("Modified", modified.GetProperty("changeType").GetString());
        Assert.Equal("D", modified.GetProperty("before").GetString());
        Assert.Equal("A", modified.GetProperty("after").GetString());
        Assert.Equal(seed.ShiftDId, modified.GetProperty("oldShiftTypeId").GetGuid());
        Assert.Equal(seed.ShiftAId, modified.GetProperty("newShiftTypeId").GetGuid());

        var removed = changes.Single(change =>
            change.GetProperty("employeeId").GetGuid() == seed.SecondEmployeeId &&
            change.GetProperty("date").GetDateTime().Day == 1);
        Assert.Equal("Removed", removed.GetProperty("changeType").GetString());
        Assert.Equal("D", removed.GetProperty("before").GetString());
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("after").ValueKind);

        var added = changes.Single(change =>
            change.GetProperty("employeeId").GetGuid() == seed.SecondEmployeeId &&
            change.GetProperty("date").GetDateTime().Day == 2);
        Assert.Equal("Added", added.GetProperty("changeType").GetString());
        Assert.Equal(JsonValueKind.Null, added.GetProperty("before").ValueKind);
        Assert.Equal("N", added.GetProperty("after").GetString());

        using var queryRoute = await GetJsonAsync(
            client,
            $"/api/rosters/diff?versionAId={versionA}&versionBId={versionB}");
        Assert.Equal(3, queryRoute.RootElement.GetProperty("changes").GetArrayLength());

        using var sameVersion = await GetJsonAsync(client, $"/api/rosters/{versionA}/diff/{versionA}");
        Assert.Equal(0, sameVersion.RootElement.GetProperty("changes").GetArrayLength());
        Assert.Equal(3, sameVersion.RootElement.GetProperty("summary").GetProperty("unchanged").GetInt32());

        await AssertStatusAsync(
            client.GetAsync($"/api/rosters/{versionA}/diff/{Guid.NewGuid()}"),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AuditEntriesAreWrittenForStateTransitionsAndManualEdits()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var userId = Guid.NewGuid();
        var versionId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)));

        var edit = new[]
        {
            new PatchAssignmentDto
            {
                EmployeeId = seed.EmployeeId,
                Date = Day(1),
                ShiftTypeId = seed.ShiftNId,
                IsLocked = false,
                Comment = "coverage fix"
            }
        };
        using var patchResponse = await client.PatchAsJsonAsync(
            $"/api/rosters/{versionId}/assignments?userId={userId}",
            edit);
        patchResponse.EnsureSuccessStatusCode();

        var assignmentId = await GetSingleAssignmentIdAsync(client, versionId);
        using var lockResponse = await client.PatchAsJsonAsync(
            $"/api/rosters/{versionId}/assignments/{assignmentId}/lock?userId={userId}",
            new LockAssignmentDto { Locked = true, Comment = "fixed by planner" });
        lockResponse.EnsureSuccessStatusCode();

        await PostJsonAsync(client, $"/api/rosters/{versionId}/submit?userId={userId}&reason=ready");
        await PostJsonAsync(client, $"/api/rosters/{versionId}/publish?userId={userId}");

        using var response = await client.GetAsync(
            $"/api/audit?entity=RosterVersion&entityId={versionId}");
        response.EnsureSuccessStatusCode();
        using var audit = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var entries = audit.RootElement.EnumerateArray().ToList();

        var editEntry = entries.Single(entry =>
            entry.GetProperty("action").GetString() == "EDIT_ASSIGNMENT");
        Assert.Equal(userId, editEntry.GetProperty("userId").GetGuid());
        Assert.Equal("coverage fix", editEntry.GetProperty("comment").GetString());
        using (var editChange = JsonDocument.Parse(editEntry.GetProperty("changeJson").GetString()!))
        {
            Assert.Equal("D", editChange.RootElement.GetProperty("before").GetProperty("shiftCode").GetString());
            Assert.Equal("N", editChange.RootElement.GetProperty("after").GetProperty("shiftCode").GetString());
        }

        var lockEntry = entries.Single(entry =>
            entry.GetProperty("action").GetString() == "LOCK_ASSIGNMENT");
        Assert.Equal(userId, lockEntry.GetProperty("userId").GetGuid());
        Assert.Equal("fixed by planner", lockEntry.GetProperty("comment").GetString());

        var submitEntry = entries.Single(entry =>
            entry.GetProperty("action").GetString() == "SUBMIT_FOR_APPROVAL");
        Assert.Equal("ready", submitEntry.GetProperty("comment").GetString());
        var publishEntry = entries.Single(entry =>
            entry.GetProperty("action").GetString() == "PUBLISH");
        Assert.Equal(userId, publishEntry.GetProperty("userId").GetGuid());

        using var filtered = await GetJsonAsync(
            client,
            $"/api/audit?entity=RosterVersion&entityId={versionId}&action=PUBLISH");
        Assert.Single(filtered.RootElement.EnumerateArray());

        using var missing = await GetJsonAsync(
            client,
            $"/api/audit?entity=RosterVersion&entityId={Guid.NewGuid()}");
        Assert.Empty(missing.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task PublishingWithHardViolationsRequiresForceAndMandatoryReason()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory, addUnavailability: true);
        var userId = Guid.NewGuid();
        var versionId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)));
        await PostJsonAsync(client, $"/api/rosters/{versionId}/submit?userId={userId}");

        using var blocked = await client.PostAsync($"/api/rosters/{versionId}/publish", null);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        using (var blockedBody = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync()))
        {
            Assert.Contains(
                "hard rule violation",
                blockedBody.RootElement.GetProperty("error").GetString(),
                StringComparison.OrdinalIgnoreCase);
        }

        using (var stillPending = await GetJsonAsync(client, $"/api/rosters/{versionId}"))
        {
            Assert.Equal("PENDING_APPROVAL", stillPending.RootElement.GetProperty("status").GetString());
        }

        using var noReason = await client.PostAsJsonAsync(
            $"/api/rosters/{versionId}/publish",
            new PublishRosterRequestDto { Force = true, UserId = userId });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        using var forcedResponse = await client.PostAsJsonAsync(
            $"/api/rosters/{versionId}/publish",
            new PublishRosterRequestDto
            {
                Force = true,
                Reason = "Manager sign-off for uncovered day",
                UserId = userId
            });
        forcedResponse.EnsureSuccessStatusCode();
        using var forced = JsonDocument.Parse(await forcedResponse.Content.ReadAsStringAsync());
        Assert.Equal("PUBLISHED", forced.RootElement.GetProperty("status").GetString());

        using var audit = await GetJsonAsync(
            client,
            $"/api/audit?entity=RosterVersion&entityId={versionId}&action=PUBLISH");
        var publishEntry = Assert.Single(audit.RootElement.EnumerateArray());
        Assert.Equal("Manager sign-off for uncovered day", publishEntry.GetProperty("comment").GetString());
        Assert.Equal(userId, publishEntry.GetProperty("userId").GetGuid());
        using var change = JsonDocument.Parse(publishEntry.GetProperty("changeJson").GetString()!);
        Assert.True(change.RootElement.GetProperty("forced").GetBoolean());
        Assert.Equal(
            "Manager sign-off for uncovered day",
            change.RootElement.GetProperty("reason").GetString());
        Assert.True(change.RootElement.GetProperty("hardViolationCount").GetInt32() >= 1);
    }

    [Fact]
    public async Task PublishingRefreshesPublishedAssignmentsInICalFeed()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var versionId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1)));
        await PostJsonAsync(client, $"/api/rosters/{versionId}/submit");

        using (var before = await client.GetAsync($"/api/integration/ical/{seed.EmployeeId}.ics"))
        {
            before.EnsureSuccessStatusCode();
            var calendar = await before.Content.ReadAsStringAsync();
            Assert.DoesNotContain("BEGIN:VEVENT", calendar, StringComparison.Ordinal);
        }

        await PostJsonAsync(client, $"/api/rosters/{versionId}/publish");

        using var after = await client.GetAsync($"/api/integration/ical/{seed.EmployeeId}.ics");
        after.EnsureSuccessStatusCode();
        var publishedCalendar = await after.Content.ReadAsStringAsync();
        Assert.Contains("BEGIN:VEVENT", publishedCalendar, StringComparison.Ordinal);
        Assert.Contains("SUMMARY:Műszak: D", publishedCalendar, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LockedAssignmentsAreSentToSolverAndPreservedOnReSolve()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var seed = await SeedBaseAsync(factory);
        var draftId = await AddVersionAsync(
            factory,
            seed.HorizonId,
            "DRAFT",
            1,
            new AssignmentSeed(seed.EmployeeId, seed.ShiftDId, Day(1), true, "fixed shift"));

        factory.Solver.EmployeeId = seed.EmployeeId;
        // The fake solver answers with A on the same cell; the locked D cell must win.
        factory.Solver.ShiftTypeCode = "A";

        using var solveResponse = await client.PostAsJsonAsync(
            $"/api/horizons/{seed.HorizonId}/solve",
            new { });
        Assert.Equal(HttpStatusCode.Accepted, solveResponse.StatusCode);
        using var solve = JsonDocument.Parse(await solveResponse.Content.ReadAsStringAsync());
        var runId = solve.RootElement.GetProperty("runId").GetGuid();

        using var statusResponse = await client.GetAsync($"/api/solver-runs/{runId}");
        statusResponse.EnsureSuccessStatusCode();
        using var status = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        Assert.Equal("DONE", status.RootElement.GetProperty("status").GetString());
        var newVersionId = status.RootElement.GetProperty("rosterVersionId").GetGuid();
        Assert.NotEqual(draftId, newVersionId);

        Assert.NotNull(factory.Solver.LastSolveRequestJson);
        using var requestPayload = JsonDocument.Parse(factory.Solver.LastSolveRequestJson!);
        var lockedAssignments = requestPayload.RootElement
            .GetProperty("instance")
            .GetProperty("lockedAssignments")
            .EnumerateArray()
            .ToList();
        var locked = Assert.Single(lockedAssignments);
        Assert.Equal(seed.EmployeeId.ToString(), locked.GetProperty("employeeId").GetString());
        Assert.Equal("2026-03-01", locked.GetProperty("date").GetString());
        Assert.Equal("D", locked.GetProperty("shiftType").GetString());

        using var rosterResponse = await client.GetAsync($"/api/rosters/{newVersionId}");
        rosterResponse.EnsureSuccessStatusCode();
        using var roster = JsonDocument.Parse(await rosterResponse.Content.ReadAsStringAsync());
        Assert.Equal(2, roster.RootElement.GetProperty("versionNumber").GetInt32());
        Assert.Equal("DRAFT", roster.RootElement.GetProperty("status").GetString());
        var assignment = Assert.Single(roster.RootElement.GetProperty("assignments").EnumerateArray());
        Assert.Equal("D", assignment.GetProperty("shiftTypeCode").GetString());
        Assert.True(assignment.GetProperty("isLocked").GetBoolean());
        Assert.Equal("fixed shift", assignment.GetProperty("comment").GetString());
    }

    private sealed record BaseData(
        Guid DepartmentId,
        Guid HorizonId,
        Guid EmployeeId,
        Guid SecondEmployeeId,
        Guid ShiftDId,
        Guid ShiftAId,
        Guid ShiftNId);

    private sealed record AssignmentSeed(
        Guid EmployeeId,
        Guid ShiftTypeId,
        DateTime Date,
        bool IsLocked = false,
        string? Comment = null);

    private static DateTime Day(int day) => new(2026, 3, day, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<BaseData> SeedBaseAsync(
        RosterApiFactory factory,
        bool addUnavailability = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataContext>();
        var department = new Department { Id = Guid.NewGuid(), Name = "Lifecycle Unit" };
        var horizon = new Horizon
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 3, 28, 0, 0, 0, DateTimeKind.Utc),
            Status = "DRAFT"
        };
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Name = "Primary Employee",
            Status = "ACTIVE",
            ContractHoursPerWeek = 40,
            EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var secondEmployee = new Employee
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Name = "Second Employee",
            Status = "ACTIVE",
            ContractHoursPerWeek = 40,
            EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var dayShift = new ShiftType
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Code = "D",
            StartTime = TimeSpan.FromHours(6),
            EndTime = TimeSpan.FromHours(14),
            DurationMinutes = 480
        };
        var afternoonShift = new ShiftType
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Code = "A",
            StartTime = TimeSpan.FromHours(14),
            EndTime = TimeSpan.FromHours(22),
            DurationMinutes = 480
        };
        var nightShift = new ShiftType
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Code = "N",
            StartTime = TimeSpan.FromHours(22),
            EndTime = TimeSpan.FromHours(6),
            DurationMinutes = 480,
            IsNightShift = true
        };
        db.AddRange(department, horizon, employee, secondEmployee, dayShift, afternoonShift, nightShift);
        if (addUnavailability)
        {
            db.Unavailabilities.Add(new Unavailability
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Type = "Vacation",
                StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc),
                Reason = "Test absence"
            });
        }

        await db.SaveChangesAsync();
        return new BaseData(
            department.Id,
            horizon.Id,
            employee.Id,
            secondEmployee.Id,
            dayShift.Id,
            afternoonShift.Id,
            nightShift.Id);
    }

    private static async Task<Guid> AddVersionAsync(
        RosterApiFactory factory,
        Guid horizonId,
        string status,
        int versionNumber,
        params AssignmentSeed[] assignments)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataContext>();
        var version = new RosterVersion
        {
            Id = Guid.NewGuid(),
            HorizonId = horizonId,
            VersionNumber = versionNumber,
            Status = status,
            CreatedBy = "Tester",
            CreatedDate = DateTime.UtcNow
        };
        db.RosterVersions.Add(version);
        foreach (var assignment in assignments)
        {
            db.Assignments.Add(new Assignment
            {
                Id = Guid.NewGuid(),
                RosterVersionId = version.Id,
                EmployeeId = assignment.EmployeeId,
                Date = assignment.Date,
                ShiftTypeId = assignment.ShiftTypeId,
                IsLocked = assignment.IsLocked,
                Comment = assignment.Comment,
                Source = "Manual"
            });
        }

        await db.SaveChangesAsync();
        return version.Id;
    }

    private static async Task<Guid> CreateVersionAsync(HttpClient client, Guid horizonId)
    {
        using var response = await client.PostAsync(
            $"/api/rosters/horizon/{horizonId}?createdBy=Tester",
            null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> GetSingleAssignmentIdAsync(HttpClient client, Guid versionId)
    {
        using var roster = await GetJsonAsync(client, $"/api/rosters/{versionId}");
        return Assert.Single(roster.RootElement.GetProperty("assignments").EnumerateArray())
            .GetProperty("id").GetGuid();
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string url)
    {
        using var response = await client.PostAsync(url, null);
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.Clone();
    }

    private static async Task AssertStatusAsync(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }
}
