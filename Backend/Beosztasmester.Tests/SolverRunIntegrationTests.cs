using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Beosztasmester;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Beosztasmester.Tests;

public sealed class SolverRunIntegrationTests
{
    [Fact]
    public async Task SolvePersistsDraftRosterAndAssignments()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var fixture = await SeedAsync(factory);

        var runId = await StartRunAsync(client, fixture.HorizonId);
        using var statusResponse = await client.GetAsync($"/api/solver-runs/{runId}");
        statusResponse.EnsureSuccessStatusCode();
        using var status = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        var versionId = status.RootElement.GetProperty("rosterVersionId").GetGuid();

        using var rosterResponse = await client.GetAsync($"/api/rosters/{versionId}");
        rosterResponse.EnsureSuccessStatusCode();
        using var roster = JsonDocument.Parse(await rosterResponse.Content.ReadAsStringAsync());
        var root = roster.RootElement;

        Assert.Equal("DONE", status.RootElement.GetProperty("status").GetString());
        Assert.Equal("OPTIMAL", status.RootElement.GetProperty("quality").GetString());
        Assert.Equal(12.5, status.RootElement.GetProperty("bestObjective").GetDouble());
        Assert.Equal(12.5, status.RootElement.GetProperty("lowerBound").GetDouble());
        Assert.Equal(0, status.RootElement.GetProperty("gapPercent").GetDouble());
        Assert.False(status.RootElement.GetProperty("isDemo").GetBoolean());
        Assert.Equal("DRAFT", root.GetProperty("status").GetString());
        Assert.Equal(1, root.GetProperty("versionNumber").GetInt32());
        Assert.Equal("cpsat", root.GetProperty("source").GetString());
        Assert.Equal("CP-SAT", root.GetProperty("createdBy").GetString());
        Assert.Equal("cpsat", root.GetProperty("solverId").GetString());
        Assert.Equal(12.5, root.GetProperty("objectiveValue").GetDouble());
        Assert.Contains(
            "\"quality\":\"OPTIMAL\"",
            root.GetProperty("solutionMetadataJson").GetString()!,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"solverId\":\"cpsat\"",
            root.GetProperty("solutionMetadataJson").GetString()!,
            StringComparison.Ordinal);
        var assignment = Assert.Single(root.GetProperty("assignments").EnumerateArray());
        Assert.Equal(fixture.EmployeeId, assignment.GetProperty("employeeId").GetGuid());
        Assert.Equal("Active Employee", assignment.GetProperty("employeeName").GetString());
        Assert.Equal(fixture.ShiftTypeId, assignment.GetProperty("shiftTypeId").GetGuid());
        Assert.Equal("D", assignment.GetProperty("shiftTypeCode").GetString());
        Assert.False(assignment.GetProperty("isLocked").GetBoolean());
        Assert.Equal("solver", assignment.GetProperty("source").GetString());
    }

    [Fact]
    public async Task SolvePersistsGreedyEngineIdentity()
    {
        await using var factory = new RosterApiFactory();
        factory.Solver.SolverId = "greedy";
        using var client = factory.CreateClient();
        var fixture = await SeedAsync(factory);

        var runId = await StartRunAsync(client, fixture.HorizonId);
        using var statusResponse = await client.GetAsync($"/api/solver-runs/{runId}");
        statusResponse.EnsureSuccessStatusCode();
        using var status = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        var versionId = status.RootElement.GetProperty("rosterVersionId").GetGuid();

        using var rosterResponse = await client.GetAsync($"/api/rosters/{versionId}");
        rosterResponse.EnsureSuccessStatusCode();
        using var roster = JsonDocument.Parse(await rosterResponse.Content.ReadAsStringAsync());
        Assert.Equal("greedy", roster.RootElement.GetProperty("source").GetString());
        Assert.Equal("Greedy", roster.RootElement.GetProperty("createdBy").GetString());
        Assert.Equal("greedy", roster.RootElement.GetProperty("solverId").GetString());

        using var listResponse = await client.GetAsync(
            $"/api/rosters/horizon/{fixture.HorizonId}");
        listResponse.EnsureSuccessStatusCode();
        using var list = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var summary = Assert.Single(list.RootElement.EnumerateArray());
        Assert.Equal("greedy", summary.GetProperty("source").GetString());
        Assert.Equal("Greedy", summary.GetProperty("createdBy").GetString());
        Assert.Equal("greedy", summary.GetProperty("solverId").GetString());
    }

    [Fact]
    public async Task SolverDownMarksRunFailedWithoutFakeRoster()
    {
        await using var factory = new RosterApiFactory();
        factory.Solver.IsOffline = true;
        using var client = factory.CreateClient();
        var fixture = await SeedAsync(factory);

        var runId = await StartRunAsync(client, fixture.HorizonId);
        using var response = await client.GetAsync($"/api/solver-runs/{runId}");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("FAILED", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("NONE", body.RootElement.GetProperty("quality").GetString());
        Assert.NotEmpty(body.RootElement.GetProperty("error").GetString()!);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("rosterVersionId").ValueKind);
    }

    [Fact]
    public async Task InvalidEmployeeIdRejectsWholeSolverResult()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        var fixture = await SeedAsync(factory);
        factory.Solver.EmployeeId = Guid.NewGuid();

        var runId = await StartRunAsync(client, fixture.HorizonId);
        using var response = await client.GetAsync($"/api/solver-runs/{runId}");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("FAILED", body.RootElement.GetProperty("status").GetString());
        Assert.Contains("employee", body.RootElement.GetProperty("error").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("rosterVersionId").ValueKind);
    }

    [Fact]
    public async Task CancellingRunPersistsAvailablePartialSolution()
    {
        await using var factory = new RosterApiFactory();
        factory.Solver.CancelReturnsPartial = true;
        using var client = factory.CreateClient();
        var fixture = await SeedAsync(factory);

        var runId = await StartRunAsync(client, fixture.HorizonId);
        using var response = await client.DeleteAsync($"/api/solver-runs/{runId}");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("CANCELLED", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("FEASIBLE", body.RootElement.GetProperty("quality").GetString());
        Assert.True(body.RootElement.GetProperty("rosterVersionId").GetGuid() != Guid.Empty);

        using var dataScope = factory.Services.CreateScope();
        var db = dataScope.ServiceProvider.GetRequiredService<DataContext>();
        var run = await db.SolverRuns.SingleAsync(item => item.Id == runId);
        Assert.Equal("CANCELLED", run.Status);
        Assert.NotNull(run.RosterVersionId);
        Assert.Single(await db.Assignments.Where(item => item.RosterVersionId == run.RosterVersionId).ToListAsync());
    }

    [Fact]
    public async Task StartupMarksRunWithoutLiveSolverCounterpartInterrupted()
    {
        await using var factory = new RosterApiFactory();
        factory.Solver.NoLiveCounterpart = true;
        await SeedInterruptedRunAsync(factory);

        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataContext>();
        var run = await db.SolverRuns.SingleAsync();

        Assert.Equal("FAILED", run.Status);
        Assert.Equal("interrupted", run.ErrorMessage);
        Assert.NotNull(run.FinishedAt);
    }

    private static async Task<Guid> StartRunAsync(HttpClient client, Guid horizonId)
    {
        using var response = await client.PostAsJsonAsync($"/api/horizons/{horizonId}/solve", new { });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("runId").GetGuid();
    }

    private static async Task<SeededRoster> SeedAsync(RosterApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataContext>();
        var department = new Department { Id = Guid.NewGuid(), Name = "Test Unit" };
        var horizon = new Horizon
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            Status = "DRAFT"
        };
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Name = "Active Employee",
            Status = "ACTIVE",
            EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var shift = new ShiftType
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            Code = "D",
            StartTime = TimeSpan.FromHours(8),
            EndTime = TimeSpan.FromHours(16),
            DurationMinutes = 480
        };

        db.AddRange(department, horizon, employee, shift);
        await db.SaveChangesAsync();
        factory.Solver.EmployeeId = employee.Id;
        factory.Solver.ShiftTypeCode = shift.Code;
        return new SeededRoster(horizon.Id, employee.Id, shift.Id);
    }

    private static async Task SeedInterruptedRunAsync(RosterApiFactory factory)
    {
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseInMemoryDatabase(factory.DatabaseName)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        await using var db = new DataContext(options);
        var department = new Department { Id = Guid.NewGuid(), Name = "Restart Unit" };
        var horizon = new Horizon
        {
            Id = Guid.NewGuid(),
            DepartmentId = department.Id,
            StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc)
        };
        db.AddRange(department, horizon, new SolverRun
        {
            Id = Guid.NewGuid(),
            HorizonId = horizon.Id,
            Status = "RUNNING",
            StartedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private sealed record SeededRoster(Guid HorizonId, Guid EmployeeId, Guid ShiftTypeId);
}

public sealed class RosterApiFactory : WebApplicationFactory<Program>
{
    public RosterApiFactory()
    {
        DatabaseName = $"roster-test-{Guid.NewGuid():N}";
        Solver = new FakeSolverState();
    }

    public string DatabaseName { get; }
    public FakeSolverState Solver { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DataContext>();
            services.RemoveAll<DbContextOptions<DataContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<DataContext>>();
            services.AddDbContext<DataContext>(options =>
                options.UseInMemoryDatabase(DatabaseName)
                    .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            services.RemoveAll<IHorizonsService>();
            services.AddSingleton(Solver);
            services.AddHttpClient<IHorizonsService, HorizonsService>()
                .ConfigurePrimaryHttpMessageHandler(provider =>
                    new FakeSolverHandler(provider.GetRequiredService<FakeSolverState>()));
        });
    }
}

public sealed class FakeSolverState
{
    public bool IsOffline { get; set; }
    public bool NoLiveCounterpart { get; set; }
    public bool CancelReturnsPartial { get; set; }
    public bool WasCancelled { get; set; }
    public string SolverId { get; set; } = "cpsat";
    public string? LastSolveRequestJson { get; set; }
    public Guid EmployeeId { get; set; } = Guid.NewGuid();
    public string ShiftTypeCode { get; set; } = "D";
}

internal sealed class FakeSolverHandler(FakeSolverState state) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (state.IsOffline) throw new HttpRequestException("Solver service is unavailable.");

        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Post && path == "/solve")
        {
            var payload = await request.Content!.ReadAsStringAsync(cancellationToken);
            state.LastSolveRequestJson = payload;
            using var json = JsonDocument.Parse(payload);
            var runId = json.RootElement.GetProperty("instance").GetProperty("instanceId").GetGuid();
            return JsonResponse(new { runId }, HttpStatusCode.Accepted);
        }

        if (request.Method == HttpMethod.Delete && path.StartsWith("/solver-runs/", StringComparison.Ordinal))
        {
            state.WasCancelled = true;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/solver-runs/", StringComparison.Ordinal))
        {
            if (state.NoLiveCounterpart)
            {
                return JsonResponse(new { detail = "Solver run not found" }, HttpStatusCode.NotFound);
            }

            if (path.EndsWith("/result", StringComparison.Ordinal))
            {
                var hasAssignments = !state.WasCancelled || state.CancelReturnsPartial;
                var assignments = hasAssignments
                    ? new[] { new { employeeId = state.EmployeeId, date = "2026-03-01", shiftType = state.ShiftTypeCode } }
                    : Array.Empty<object>();
                var isGreedy = state.SolverId == "greedy";
                return JsonResponse(new
                {
                    status = state.WasCancelled ? "cancelled" : "completed",
                    solverId = state.SolverId,
                    result = new
                    {
                        solverId = state.SolverId,
                        status = state.WasCancelled || isGreedy ? "FEASIBLE" : "OPTIMAL",
                        objective = state.WasCancelled ? (double?)null : 12.5,
                        lowerBound = state.WasCancelled || isGreedy ? (double?)null : 12.5,
                        assignments
                    }
                });
            }

            return JsonResponse(new { status = "completed", startedAt = DateTime.UtcNow });
        }

        return JsonResponse(new { error = "Unexpected solver request." }, HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage JsonResponse(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };
}
