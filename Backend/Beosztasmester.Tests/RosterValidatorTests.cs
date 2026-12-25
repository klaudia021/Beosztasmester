using System.Diagnostics;
using System.Text.Json;
using Beosztasmester.Models.Validation;
using Beosztasmester.Services;
using Beosztasmester.Services.RuleCatalog;
using Xunit;

namespace Beosztasmester.Tests;

public sealed class RosterValidatorTests
{
    public static IEnumerable<object[]> RuleCases()
    {
        yield return ["COVERAGE"];
        yield return ["MAX_ONE_SHIFT_PER_DAY"];
        yield return ["MIN_REST_HOURS"];
        yield return ["COMPETENCY_AND_ALLOWED_SHIFT"];
        yield return ["RESPECT_UNAVAILABILITY"];
        yield return ["MAX_HOURS"];
        yield return ["MAX_CONSECUTIVE_WORK_DAYS"];
        yield return ["MAX_CONSECUTIVE_NIGHTS"];
        yield return ["MIN_DAYS_OFF"];
        yield return ["REQUESTS"];
        yield return ["WORKLOAD_EVENNESS"];
        yield return ["FAIR_NIGHT_DISTRIBUTION"];
        yield return ["FAIR_WEEKEND_DISTRIBUTION"];
        yield return ["PATTERN_STABILITY"];
        yield return ["OVER_COVERAGE"];
        yield return ["PREVIOUS_PUBLISHED_DEVIATION"];
    }

    [Theory]
    [MemberData(nameof(RuleCases))]
    public void EveryRuleHasPassingAndFailingRosterCases(string key)
    {
        var (passing, failing, context, parameters) = BuildCase(key);
        var validator = CreateValidator();
        var rules = IsolateRule(key, parameters);

        var passingResult = validator.Validate(passing, rules, context);
        var failingResult = validator.Validate(failing, rules, context);

        Assert.DoesNotContain(passingResult.Violations, item => item.RuleKey == key);
        Assert.Contains(failingResult.Violations, item => item.RuleKey == key);
    }

    [Fact]
    public void PreviousVersionDeviationIsSilentWhenNoPublishedVersionExists()
    {
        var context = Context();
        var roster = new[]
        {
            new RosterAssignment("e1", context.HorizonStart, "D"),
            new RosterAssignment("e1", context.HorizonStart.AddDays(1), "N")
        };

        var result = CreateValidator().Validate(
            roster,
            IsolateRule("PREVIOUS_PUBLISHED_DEVIATION", "{}"),
            context);

        Assert.DoesNotContain(result.Violations,
            item => item.RuleKey == "PREVIOUS_PUBLISHED_DEVIATION");
    }

    [Fact]
    public void PreviousVersionDeviationOnlyRunsWhenConfigured()
    {
        var baseContext = Context();
        var start = baseContext.HorizonStart;
        var context = baseContext with
        {
            HasPreviousPublishedRoster = true,
            PreviousPublishedRoster = [new RosterAssignment("e1", start, "D")]
        };
        var roster = new[] { new RosterAssignment("e1", start, "N") };
        var validator = CreateValidator();

        var defaultResult = validator.Validate(roster, [], context);
        var configuredResult = validator.Validate(
            roster,
            IsolateRule("PREVIOUS_PUBLISHED_DEVIATION", "{}"),
            context);

        Assert.DoesNotContain(defaultResult.Violations,
            item => item.RuleKey == "PREVIOUS_PUBLISHED_DEVIATION");
        Assert.Contains(configuredResult.Violations,
            item => item.RuleKey == "PREVIOUS_PUBLISHED_DEVIATION");
    }

    [Fact]
    public void MinimumRestUsesElapsedTimeAcrossNightShiftAndSpringDstTransition()
    {
        var context = Context() with
        {
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
            ShiftTypes = new Dictionary<string, RosterShiftType>
            {
                ["N"] = new("N", new TimeOnly(22, 0), 480, true),
                ["D"] = new("D", new TimeOnly(17, 0), 480, false)
            }
        };
        var roster = new[]
        {
            new RosterAssignment("e1", new DateOnly(2026, 3, 7), "N"),
            new RosterAssignment("e1", new DateOnly(2026, 3, 8), "D")
        };

        var result = CreateValidator().Validate(roster,
            IsolateRule("MIN_REST_HOURS", """{"hours":11}"""), context);

        var violation = Assert.Single(result.Violations);
        Assert.Equal("H3", violation.RuleCode);
        Assert.Equal(new DateOnly(2026, 3, 8), violation.Date);
        Assert.Contains("10 óra", violation.Message);
    }

    [Fact]
    public void MinimumRestAccountsForTheAutumnDstExtraHour()
    {
        var context = Context() with
        {
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
            ShiftTypes = new Dictionary<string, RosterShiftType>
            {
                ["N"] = new("N", new TimeOnly(22, 0), 480, true),
                ["D"] = new("D", new TimeOnly(16, 0), 480, false)
            }
        };
        var roster = new[]
        {
            new RosterAssignment("e1", new DateOnly(2026, 10, 31), "N"),
            new RosterAssignment("e1", new DateOnly(2026, 11, 1), "D")
        };

        var result = CreateValidator().Validate(roster,
            IsolateRule("MIN_REST_HOURS", """{"hours":11}"""), context);

        Assert.DoesNotContain(result.Violations, item => item.RuleKey == "MIN_REST_HOURS");
    }

    [Fact]
    public void NightShiftIsAssignedToTheDateItStartsOn()
    {
        var roster = new[]
        {
            new RosterAssignment("e1", new DateOnly(2026, 3, 1), "N"),
            new RosterAssignment("e1", new DateOnly(2026, 3, 2), "D")
        };

        var result = CreateValidator().Validate(roster,
            IsolateRule("MIN_REST_HOURS", """{"hours":11}"""), Context());

        Assert.Equal(new DateOnly(2026, 3, 2), Assert.Single(result.Violations).Date);
    }

    [Fact]
    public void EmployeeGroupScopeLimitsRuleChecksToItsMembers()
    {
        var context = Context() with
        {
            EmployeeGroups = new Dictionary<string, IReadOnlySet<string>>
            {
                ["group-a"] = new HashSet<string> { "e1" }
            }
        };
        var start = context.HorizonStart;
        var roster = new[]
        {
            new RosterAssignment("e1", start, "N"),
            new RosterAssignment("e1", start.AddDays(1), "D"),
            new RosterAssignment("e2", start, "N"),
            new RosterAssignment("e2", start.AddDays(1), "D")
        };
        var rules = IsolateRule("MIN_REST_HOURS", """{"hours":11}""")
            .Select(rule => rule.Type == "MIN_REST_HOURS"
                ? rule with { Scope = "EmployeeGroup", ScopeRefId = "group-a" }
                : rule)
            .ToArray();

        var result = CreateValidator().Validate(roster, rules, context);

        var violation = Assert.Single(result.Violations);
        Assert.Equal("e1", violation.EmployeeId);
    }

    [Fact]
    public void EmptyAllowedShiftListRejectsEveryShift()
    {
        var context = Context() with { Employees = Employees(allowed: []) };

        var result = CreateValidator().Validate(
            [new RosterAssignment("e1", context.HorizonStart, "D")],
            IsolateRule("COMPETENCY_AND_ALLOWED_SHIFT", "{}"),
            context);

        Assert.Contains(result.Violations, item => item.RuleKey == "COMPETENCY_AND_ALLOWED_SHIFT");
    }

    [Fact]
    public void IncrementalChangeChecksOldAndNewCoverageCellsAndNearbyEmployeeRules()
    {
        var context = Context() with
        {
            Demand =
            [
                new CoverageDemand(new DateOnly(2026, 3, 1), "D", null, 1, null),
                new CoverageDemand(new DateOnly(2026, 3, 1), "N", null, 1, null)
            ]
        };
        var roster = new[]
        {
            new RosterAssignment("e1", new DateOnly(2026, 3, 1), "D"),
            new RosterAssignment("e1", new DateOnly(2026, 3, 2), "D")
        };
        var rules = IsolateRules(
            ("COVERAGE", true, "{}"),
            ("MIN_REST_HOURS", true, """{"hours":11}"""));

        var result = CreateValidator().ValidateChange(
            roster,
            new RosterChange("e1", new DateOnly(2026, 3, 1), "N"),
            rules,
            context);

        Assert.Contains(result.CoverageGaps, item => item.ShiftType == "D");
        Assert.Contains(result.Violations, item => item.RuleCode == "H3");
    }

    [Fact]
    public void ValidateChangeCompletesUnderHalfASecondForMediumRoster()
    {
        var employees = Enumerable.Range(0, 40)
            .Select(index => new RosterEmployee($"e{index}", 40,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RN" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "D", "A", "N" }, []))
            .ToDictionary(item => item.Id);
        var context = Context() with
        {
            HorizonEnd = new DateOnly(2026, 3, 28),
            Employees = employees,
            Demand = Enumerable.Range(0, 28)
                .SelectMany(offset => new[] { "D", "A", "N" }
                    .Select(code => new CoverageDemand(new DateOnly(2026, 3, 1).AddDays(offset), code, null, 1, 3)))
                .ToArray()
        };
        var roster = Enumerable.Range(0, 40)
            .SelectMany(employee => Enumerable.Range(0, 28)
                .Select(day => new RosterAssignment(
                    $"e{employee}",
                    new DateOnly(2026, 3, 1).AddDays(day),
                    new[] { "D", "A", "N" }[(employee + day) % 3])))
            .ToArray();
        var rules = IsolateRules(
            ("COVERAGE", true, "{}"),
            ("MAX_ONE_SHIFT_PER_DAY", true, "{}"),
            ("MIN_REST_HOURS", true, """{"hours":11}"""),
            ("MAX_CONSECUTIVE_WORK_DAYS", true, """{"max":6}"""),
            ("MAX_CONSECUTIVE_NIGHTS", true, """{"max":3}"""),
            ("OVER_COVERAGE", false, "{}"));

        var stopwatch = Stopwatch.StartNew();
        var result = CreateValidator().ValidateChange(
            roster, new RosterChange("e0", new DateOnly(2026, 3, 14), "N"), rules, context);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(500),
            $"Incremental validation took {stopwatch.Elapsed.TotalMilliseconds:0.##} ms.");
        Assert.NotNull(result);
    }

    [Fact]
    public void SoftRuleBreakdownIncludesPriorityAndConfiguredWeight()
    {
        var context = Context() with
        {
            Requests = [new EmployeeRequest("e1", new DateOnly(2026, 3, 1), "DAY_OFF", 3)]
        };
        var rules = IsolateRule("REQUESTS", "{}")
            .Select(rule => rule.Type == "REQUESTS" ? rule with { Weight = 5 } : rule)
            .ToArray();

        var result = CreateValidator().Validate(
            [new RosterAssignment("e1", new DateOnly(2026, 3, 1), "D")],
            rules,
            context);

        Assert.Equal(15, result.TotalPenalty);
        Assert.Equal(15, Assert.Single(result.SoftPenaltyBreakdown).Penalty);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void MonthlyHoursUseTheContractWeeklyHoursAsTheirBaseline()
    {
        var context = Context() with { HorizonEnd = new DateOnly(2026, 3, 31) };
        var days = new[]
        {
            2, 3, 4, 5, 6, 9, 10, 11, 12, 13, 16,
            17, 18, 19, 20, 23, 24, 25, 26, 27, 30, 31
        };
        var roster = days.Select(day => new RosterAssignment(
            "e1", new DateOnly(2026, 3, day), "D")).ToArray();

        var result = CreateValidator().Validate(
            roster,
            IsolateRule("MAX_HOURS", """{"period":"month"}"""),
            context);

        Assert.Contains(result.Violations, item => item.RuleKey == "MAX_HOURS");
    }

    [Fact]
    public void SoftMinimumDaysOffPenaltyScalesWithTheNumberOfMissingDays()
    {
        var context = Context();
        var roster = Enumerable.Range(0, 28)
            .Select(offset => new RosterAssignment(
                "e1", context.HorizonStart.AddDays(offset), "D"))
            .ToArray();
        var rules = IsolateRule("MIN_DAYS_OFF", """{"days":3}""")
            .Select(rule => rule.Type == "MIN_DAYS_OFF"
                ? rule with { IsHard = false, Weight = 4 }
                : rule)
            .ToArray();

        var result = CreateValidator().Validate(roster, rules, context);

        Assert.Equal(12, result.TotalPenalty);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void SharedInstanceFixtureUsesSolverRuleKeysAndProducesViolations()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "rules", "shared-instance.json");
        using var document = JsonDocument.Parse(File.ReadAllText(fixturePath));
        var root = document.RootElement;
        var start = DateOnly.Parse(root.GetProperty("horizon").GetProperty("start").GetString()!);
        var days = root.GetProperty("horizon").GetProperty("days").GetInt32();
        var shiftTypes = root.GetProperty("shiftTypes").EnumerateArray().ToDictionary(
            item => item.GetProperty("code").GetString()!,
            item => new RosterShiftType(
                item.GetProperty("code").GetString()!,
                TimeOnly.Parse(item.GetProperty("start").GetString()!),
                item.GetProperty("durationMin").GetInt32(),
                item.GetProperty("night").GetBoolean()));
        var employees = root.GetProperty("employees").EnumerateArray().ToDictionary(
            item => item.GetProperty("id").GetString()!,
            item => new RosterEmployee(
                item.GetProperty("id").GetString()!,
                item.GetProperty("contractHoursPerWeek").GetInt32(),
                item.GetProperty("skills").EnumerateArray().Select(skill => skill.GetString()!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase),
                item.GetProperty("allowedShiftTypes").EnumerateArray().Select(code => code.GetString()!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase),
                item.GetProperty("unavailable").EnumerateArray().Select(period =>
                    new UnavailableRange(
                        DateOnly.Parse(period.GetProperty("from").GetString()!),
                        DateOnly.Parse(period.GetProperty("to").GetString()!))).ToArray()));
        var rules = root.GetProperty("rules").EnumerateArray().Select(item => new RuleConfiguration(
            item.GetProperty("type").GetString()!,
            item.GetProperty("hard").GetBoolean(),
            item.TryGetProperty("weight", out var weight) ? weight.GetInt32() : 1,
            item.GetProperty("params").GetRawText())).ToArray();
        using var assignmentsDocument = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "rules", "roster.json")));
        var assignments = assignmentsDocument.RootElement.EnumerateArray().Select(item =>
            new RosterAssignment(item.GetProperty("employeeId").GetString()!,
                DateOnly.Parse(item.GetProperty("date").GetString()!),
                item.GetProperty("shiftType").GetString()!)).ToArray();
        var context = Context() with
        {
            HorizonStart = start,
            HorizonEnd = start.AddDays(days - 1),
            Employees = employees,
            ShiftTypes = shiftTypes,
            Demand = root.GetProperty("demand").EnumerateArray().Select(item => new CoverageDemand(
                DateOnly.Parse(item.GetProperty("date").GetString()!),
                item.GetProperty("shiftType").GetString()!,
                item.GetProperty("skill").ValueKind == JsonValueKind.Null
                    ? null
                    : item.GetProperty("skill").GetString(),
                item.GetProperty("min").GetInt32(),
                item.GetProperty("max").ValueKind == JsonValueKind.Null
                    ? null
                    : item.GetProperty("max").GetInt32())).ToArray(),
            Requests = root.GetProperty("requests").EnumerateArray().Select(item =>
                new EmployeeRequest(
                    item.GetProperty("employeeId").GetString()!,
                    DateOnly.Parse(item.GetProperty("date").GetString()!),
                    item.GetProperty("type").GetString()!,
                    item.GetProperty("priority").GetInt32(),
                    item.TryGetProperty("shiftType", out var shiftType) ? shiftType.GetString() : null))
                .ToArray()
        };

        var result = CreateValidator().Validate(assignments, rules, context);

        Assert.Contains(result.Violations, item => item.RuleCode == "H3");
        Assert.Contains(result.Violations, item => item.RuleKey == "MIN_REST_HOURS");
        Assert.Contains(result.Violations, item => item.RuleCode == "S1");
    }

    private static (IReadOnlyList<RosterAssignment> Passing,
        IReadOnlyList<RosterAssignment> Failing,
        RosterValidationContext Context,
        string Parameters) BuildCase(string key)
    {
        var start = new DateOnly(2026, 3, 1);
        RosterAssignment d(int offset, string employee = "e1", string shift = "D") =>
            new(employee, start.AddDays(offset), shift);
        var context = Context();
        IReadOnlyList<RosterAssignment> pass = [d(0)];
        IReadOnlyList<RosterAssignment> fail = [];
        var parameters = "{}";

        switch (key)
        {
            case "COVERAGE":
                context = context with { Demand = [new CoverageDemand(start, "D", null, 1, null)] };
                fail = [];
                break;
            case "MAX_ONE_SHIFT_PER_DAY":
                fail = [d(0), d(0, shift: "N")];
                break;
            case "MIN_REST_HOURS":
                pass = [d(0, shift: "N")];
                fail = [d(0, shift: "N"), d(1)];
                parameters = """{"hours":11}""";
                break;
            case "COMPETENCY_AND_ALLOWED_SHIFT":
                context = context with
                {
                    Employees = Employees(allowed: ["D"])
                };
                fail = [d(0, shift: "N")];
                break;
            case "RESPECT_UNAVAILABILITY":
                context = context with
                {
                    Employees = Employees(unavailable: [new UnavailableRange(start, start.AddDays(1))])
                };
                pass = [d(2)];
                fail = [d(0)];
                break;
            case "MAX_HOURS":
                pass = Enumerable.Range(1, 5).Select(offset => d(offset)).ToArray();
                fail = Enumerable.Range(1, 6).Select(offset => d(offset)).ToArray();
                parameters = """{"period":"week"}""";
                break;
            case "MAX_CONSECUTIVE_WORK_DAYS":
                pass = Enumerable.Range(0, 6).Select(offset => d(offset)).ToArray();
                fail = Enumerable.Range(0, 7).Select(offset => d(offset)).ToArray();
                parameters = """{"max":6}""";
                break;
            case "MAX_CONSECUTIVE_NIGHTS":
                pass = Enumerable.Range(0, 3).Select(offset => d(offset, shift: "N")).ToArray();
                fail = Enumerable.Range(0, 4).Select(offset => d(offset, shift: "N")).ToArray();
                parameters = """{"max":3}""";
                break;
            case "MIN_DAYS_OFF":
                pass = [d(0)];
                fail = Enumerable.Range(0, 26).Select(offset => d(offset)).ToArray();
                parameters = """{"days":3}""";
                break;
            case "REQUESTS":
                context = context with { Requests = [new EmployeeRequest("e1", start, "DAY_OFF", 2)] };
                pass = [d(1)];
                fail = [d(0)];
                break;
            case "WORKLOAD_EVENNESS":
                context = context with { HorizonEnd = start.AddDays(6) };
                pass = Enumerable.Range(0, 5).SelectMany(offset =>
                    new[] { d(offset), d(offset, employee: "e2") }).ToArray();
                fail = Enumerable.Range(0, 4).Select(offset => d(offset))
                    .Concat(Enumerable.Range(0, 5).Select(offset => d(offset, employee: "e2")))
                    .ToArray();
                break;
            case "FAIR_NIGHT_DISTRIBUTION":
                pass = [d(0, shift: "N"), d(0, employee: "e2", shift: "N")];
                fail = [d(0, shift: "N"), d(1, shift: "N")];
                break;
            case "FAIR_WEEKEND_DISTRIBUTION":
                pass = [d(6), d(6, employee: "e2")];
                fail = [d(6), d(7)];
                break;
            case "PATTERN_STABILITY":
                pass = [d(0), d(1)];
                fail = [d(0), d(1, shift: "N")];
                break;
            case "OVER_COVERAGE":
                context = context with { Demand = [new CoverageDemand(start, "D", null, 0, 1)] };
                pass = [d(0)];
                fail = [d(0), d(0, employee: "e2")];
                break;
            case "PREVIOUS_PUBLISHED_DEVIATION":
                context = context with { PreviousPublishedRoster = [d(0)] };
                pass = [d(0)];
                fail = [d(0, shift: "N")];
                break;
        }

        return (pass, fail, context, parameters);
    }

    private static IReadOnlyDictionary<string, RosterEmployee> Employees(
        IReadOnlyList<string>? allowed = null,
        IReadOnlyList<UnavailableRange>? unavailable = null) =>
        new[]
        {
            new RosterEmployee("e1", 40, new HashSet<string>(["RN"]),
                new HashSet<string>(allowed ?? ["D", "N"]), unavailable ?? []),
            new RosterEmployee("e2", 40, new HashSet<string>(["RN"]),
                new HashSet<string>(["D", "N"]), [])
        }.ToDictionary(item => item.Id);

    private static RosterValidationContext Context() => new()
    {
        HorizonStart = new DateOnly(2026, 3, 1),
        HorizonEnd = new DateOnly(2026, 3, 28),
        TimeZone = TimeZoneInfo.Utc,
        Employees = Employees(),
        ShiftTypes = new Dictionary<string, RosterShiftType>(StringComparer.OrdinalIgnoreCase)
        {
            ["D"] = new("D", new TimeOnly(8, 0), 480, false),
            ["A"] = new("A", new TimeOnly(14, 0), 480, false),
            ["N"] = new("N", new TimeOnly(22, 0), 480, true)
        }
    };

    private static IReadOnlyList<RuleConfiguration> IsolateRule(string key, string parameters)
    {
        var definitions = CreateDefinitions();
        return definitions.Select(item => new RuleConfiguration(
            item.Key, item.DefaultIsHard, 1, item.Key == key ? parameters : "{}",
            IsActive: item.Key == key)
        {
            RuleCode = item.Code
        }).ToArray();
    }

    private static IReadOnlyList<RuleConfiguration> IsolateRules(params (string Key, bool Hard, string Parameters)[] active)
    {
        var selected = active.ToDictionary(item => item.Key);
        return CreateDefinitions().Select(item =>
        {
            var isActive = selected.TryGetValue(item.Key, out var selectedRule);
            return new RuleConfiguration(item.Key, isActive ? selectedRule.Hard : item.DefaultIsHard,
                1, isActive ? selectedRule.Parameters : "{}", IsActive: isActive)
            {
                RuleCode = item.Code
            };
        }).ToArray();
    }

    private static RosterValidator CreateValidator() => new(new RuleTypeRegistry(CreateDefinitions()));

    private static IRuleTypeDefinition[] CreateDefinitions() =>
    [
        new CoverageRule(), new OneShiftPerDayRule(), new MinimumRestRule(), new CompetencyRule(),
        new UnavailabilityRule(), new MaximumHoursRule(), new MaximumConsecutiveWorkDaysRule(),
        new MaximumConsecutiveNightsRule(), new MinimumDaysOffRule(), new RequestsRule(),
        new WorkloadEvennessRule(), new FairNightDistributionRule(), new FairWeekendDistributionRule(),
        new PatternStabilityRule(), new OverCoverageRule(), new PreviousVersionDeviationRule()
    ];
}
